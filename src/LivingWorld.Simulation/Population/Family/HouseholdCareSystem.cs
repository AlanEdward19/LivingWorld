using System.Globalization;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Population.Family;

/// <summary>Cuidado da casa (#151), <c>Daily</c>: olha só quem está no livro (<see cref="CareLedger"/>), nunca as casas todas. Escolhe quem
/// cobre a gestante e quem cuida do velho, troca quem morreu, se mudou ou caiu de cama, e leva o idoso dependente sem ninguém para a
/// casa de um parente. Quem entra: a grávida na concepção (<see cref="NatalitySystem"/>) e o velho quando a capacidade do corpo cai, no
/// acerto mensal do corpo (<see cref="OnMonthlyBody"/>).</summary>
[LivingCapability("FAMILY", Events = [WorldEventKind.RetiredFromWork, WorldEventKind.ElderTakenIn], Consumers = ["inspector.npc.household", "timeline.family"])]
[RunsAfter(typeof(OrphanCareSystem))]
public sealed class HouseholdCareSystem : ISimulationSystem
{
    public const string SystemName = "population-household-care";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Daily;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (world.HouseholdCare is not { } book || HouseholdCare.Rules(world) is not { } rules) return;
        long now = ctx.CurrentTick;
        bool changed = false;
        for (int i = book.Mothers.Count - 1; i >= 0; i--)
        {
            var record = book.Mothers[i];
            if (world.FindNpc(new NpcId(record.Npc)) is not { IsAlive: true } mother || !StillMother(world, rules, mother, now))
            {
                book.Mothers.RemoveAt(i);
                changed = true;
                continue;
            }
            if (HouseholdCare.MotherRestShare(world, rules, mother, now) <= 0) continue; // ainda não chegou o último terço
            if (StillCares(world, rules, mother, record.Helper, now)) continue;
            // #165: presa, ela não está em casa para ser coberta
            long? helper = !world.IsHeld(mother.Id) && HomeOf(world, mother) is { } home ? HouseholdCare.ChooseHelper(world, rules, mother, home, now)?.Value : null;
            if (helper == record.Helper) continue;
            record.Helper = helper;
            changed = true;
        }
        for (int i = book.Elders.Count - 1; i >= 0; i--)
            if (world.FindNpc(new NpcId(book.Elders[i].Npc)) is not { IsAlive: true })
            {
                book.Elders.RemoveAt(i);
                changed = true;
            }
        for (int i = 0; i < book.Elders.Count; i++) // em ordem de id
        {
            var record = book.Elders[i];
            if (!record.Dependent) continue;
            var elder = world.FindNpc(new NpcId(record.Npc))!;
            if (StillCares(world, rules, elder, record.Caregiver, now)) continue;
            bool held = world.IsHeld(elder.Id); // #165: o velho preso é sustentado na prisão; em casa ninguém deixa o trabalho por ele nem a casa se desfaz
            long? caregiver = !held && HomeOf(world, elder) is { } own ? HouseholdCare.ChooseCaregiver(world, rules, elder, own, now)?.Value : null;
            changed |= caregiver != record.Caregiver;
            record.Caregiver = caregiver;
            if (caregiver is not null || held || !rules.KinTakeIn || now < record.SearchAgainTick) continue;
            record.SearchAgainTick = now + rules.TakeInRetryDays * (long)world.Calendar.HoursPerDay;
            changed = true;
            if (TakeIn(world, ctx, rules, elder, now) && HomeOf(world, elder) is { } taken)
                record.Caregiver = HouseholdCare.ChooseCaregiver(world, rules, elder, taken, now)?.Value;
        }
        if (changed) HouseholdCare.Changed(world);
    }

    private static bool StillMother(WorldState world, HouseholdCareRules rules, Npc mother, long now) =>
        mother.Reproduction is { } history && (history.Pregnancy is not null
            || (history.LastBirthTick is { } birth && now - birth < rules.ConfinementDays * (long)world.Calendar.HoursPerDay));

    /// <summary>Quem já cuida ainda mora na casa e pode: não se escolhe outro.</summary>
    private static bool StillCares(WorldState world, HouseholdCareRules rules, Npc person, long? current, long now) =>
        current is { } id && !world.IsHeld(person.Id) && world.FindNpc(new NpcId(id)) is { } who && person.Household is { } same && who.Household == same
            && HouseholdCare.CanCare(world, rules, who, now) && !SickBehavior.IsBedridden(world, who.Id);

    private static Household? HomeOf(WorldState world, Npc person) => person.Household is { } id ? world.FindHousehold(id) : null;

    /// <summary>Uma vez por mês, no acerto do corpo de quem já passou de <see cref="HouseholdCareRules.OldAgeFromYears"/>: a capacidade que
    /// cai abaixo do limiar tira a pessoa do trabalho pesado e, mais abaixo, a torna dependente; a que volta (com folga) desfaz.</summary>
    internal static void OnMonthlyBody(WorldState world, TickContext ctx, HouseholdCareRules rules, Npc npc, long now)
    {
        if (now - npc.BirthDate.TotalHours < rules.OldAgeFromYears * world.Calendar.HoursPerYear) return;
        double capacity = HouseholdCare.Capacity(world, npc);
        var record = world.HouseholdCare?.ElderOf(npc.Id.Value);
        if (record is null)
        {
            bool players = HouseholdCare.IsPlayers(npc); // largar o trabalho é decisão do jogador; só a dependência do corpo é vista
            if (capacity >= (players ? rules.DependentBelowCapacity : rules.HeavyWorkMinCapacity)) return;
            bool light = npc.Employer is not null && rules.LightProfessionIds.Contains(LivingWorld.Simulation.Population.Trades.TradeWork.RootOf(world, npc.Profession.Id));
            bool dependent = capacity < rules.DependentBelowCapacity;
            if (light && !dependent) return; // o ofício leve segue enquanto a pessoa se vira
            world.HouseholdCareBook.EnsureElder(npc.Id.Value, now).Dependent = dependent;
            HouseholdCare.Changed(world);
            if (players) return;
            LeaveJob(world, ctx, npc);
            ctx.LogEvent(WorldEventKind.RetiredFromWork,
                string.Create(CultureInfo.InvariantCulture, $"{npc.Id.Value}|{(int)Math.Round(capacity * 100)}"), sourceSystem: SystemName);
            return;
        }
        if (capacity >= rules.HeavyWorkMinCapacity + rules.RecoveryMargin)
        {
            world.HouseholdCareBook.Elders.Remove(record);
            HouseholdCare.Changed(world);
            return;
        }
        bool depends = capacity < rules.DependentBelowCapacity + (record.Dependent ? rules.RecoveryMargin : 0);
        if (depends == record.Dependent) return;
        record.Dependent = depends;
        record.SearchAgainTick = 0;
        if (!depends) record.Caregiver = null;
        HouseholdCare.Changed(world);
    }

    /// <summary>Deixa a vaga a outro; o dono da oficina fica com ela (quem trabalha nela são os empregados).</summary>
    private static void LeaveJob(WorldState world, TickContext ctx, Npc npc)
    {
        if (npc.Employer is not { } employer || world.FindWorkplace(employer) is not { } workplace || workplace.Owner == npc.Id) return;
        workplace.Fire(npc.Id);
        npc.Fire();
        ctx.LogEvent(WorldEventKind.Fired, $"{npc.Id.Value}|{employer.Value}", sourceSystem: SystemName);
    }

    /// <summary>O idoso dependente que mora só (ou só com quem também depende ou é criança) vai, com os da casa dele e a despensa, para a casa
    /// do parente que aceitar: laço × meios × casa cheia escolhe quem é chamado, e o altruísmo dele decide. Sem parente ou com recusa, fica; a
    /// ajuda de sempre (<see cref="MutualAidSystem"/>: parentes, vizinhos, esmola do tesouro) alcança a casa dele. Nova procura no mês.</summary>
    private static bool TakeIn(WorldState world, TickContext ctx, HouseholdCareRules rules, Npc elder, long now)
    {
        var old = elder.Household is { } oldId ? world.FindHousehold(oldId) : null;
        // a casa em que mora um personagem de jogador, presente ou fora do mundo, não é desfeita nem esvaziada pelo motor
        if (HouseholdCare.IsPlayers(elder) || old is not null && HouseholdCare.IsPlayersHome(world, old)) return false;
        if (old is not null)
            for (int i = 0; i < old.Members.Count; i++)
                if (old.Members[i] != elder.Id && world.FindNpc(old.Members[i]) is { } member && HouseholdCare.CanCare(world, rules, member, now)) return false; // há quem cuide: só está de cama
        if (ChooseHost(world, elder, old, rules, now) is not var (host, bond)) return false;
        double willing = rules.HostWillingFloor + (1 - rules.HostWillingFloor) * host.Personality.Altruism / 100.0;
        if (ctx.DrawFor("elder-take-in", unchecked(elder.Id.Value * 1_000_003L + now / world.Calendar.HoursPerDay)) >= willing) return false;

        var target = world.FindHousehold(host.Household!.Value)!;
        if (old is not null) ServiceSystem.Dismiss(world, ctx, old, "mudanca"); // #192: a casa se desfaz: o criado volta para a dele
        var movers = old is null ? [elder] : old.Members.Select(world.FindNpc).OfType<Npc>().Where(n => n.IsAlive).OrderBy(n => n.Id.Value).ToList();
        foreach (var mover in movers)
        {
            if (old is not null)
            {
                HouseholdHead.Leave(world, old, mover);
                mover.LeaveHousehold(world.CurrentDate);
            }
            target.AddMember(mover.Id);
            mover.JoinHousehold(target.Id);
            if (world.Crime?.WardOf(mover.Id.Value) is { } ward) ward.Home = target.Id.Value; // #165: a criança acolhida segue com quem a acolheu
        }
        if (old is not null)
        {
            // depois das pessoas: a carga que alguém tinha pousado em casa (#1228) cai na despensa quando ele sai, e vai junto
            foreach (var (resource, amount) in old.Stock.OrderBy(s => s.Key.Id).ToList())
                if (amount > 0 && old.Withdraw(resource, amount).IsSuccess) target.Deposit(resource, amount);
            HouseholdCleanup.DissolveIfEmpty(world, ctx, old);
        }
        ctx.LogEvent(WorldEventKind.ElderTakenIn, $"{elder.Id.Value}|{host.Id.Value}|{target.Id.Value}|{bond}", sourceSystem: SystemName);
        return true;
    }

    private static (Npc Host, string Bond)? ChooseHost(WorldState world, Npc elder, Household? old, HouseholdCareRules rules, long now)
    {
        long minWage = world.EconomyRules.WageByProfession.Count == 0 ? 0 : world.EconomyRules.WageByProfession.Values.Min();
        double half = Math.Max(1, rules.HostMeansHalfMonths * minWage);
        Npc? best = null;
        string bestBond = "";
        double bestScore = 0;
        foreach (var npc in world.AliveNpcIndex.Alive) // em ordem de id: o empate fica com o menor
        {
            if (npc.Id == elder.Id || npc.City != elder.City || npc.Household is not { } hid || hid == elder.Household || npc.Service is not null) continue; // #192: quem serve mora na casa do dono: não tem casa a oferecer
            var (bond, name) = BondOf(world, rules, elder, npc);
            if (bond <= 0 || world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Child
                || !HouseholdCare.CanCare(world, rules, npc, now) || world.FindHousehold(hid) is not { IsHomeless: false } home
                || HouseholdCare.IsPlayersHome(world, home)) continue; // receber alguém na casa do jogador é decisão dele
            long wealth = 0;
            for (int i = 0; i < home.Members.Count; i++)
                if (world.FindNpc(home.Members[i]) is { IsAlive: true, Service: null } member) wealth += member.Wallet.Amount; // #192: a moeda do criado é dele
            double perMouth = wealth / (double)Math.Max(1, home.Members.Count + (old?.Members.Count ?? 1));
            double score = bond * (rules.HostPoorWeight + (1 - rules.HostPoorWeight) * perMouth / (perMouth + half)) / (1 + rules.HostCrowding * home.Members.Count);
            if (score > bestScore) (best, bestBond, bestScore) = (npc, name, score);
        }
        return best is null ? null : (best, bestBond);
    }

    private static (double Bond, string Name) BondOf(WorldState world, HouseholdCareRules rules, Npc elder, Npc other)
    {
        if (other.MotherId == elder.Id || Fatherhood.Role(world, other) == elder.Id) return (rules.ChildBond, "filho");
        var mother = other.MotherId is { } m ? world.FindNpc(m) : null;
        var father = other.FatherId is { } f ? world.FindNpc(f) : null;
        if (IsChildOf(mother, elder.Id) || IsChildOf(father, elder.Id)) return (rules.GrandchildBond, "neto");
        if (SameParents(other, elder)) return (rules.SiblingBond, "irmao");
        if (mother is not null && SameParents(mother, elder) || father is not null && SameParents(father, elder)) return (rules.NephewBond, "sobrinho");
        return world.Relationships.TryGetValue(new RelationshipKey(other.Id, elder.Id), out var relation) && relation.Affection >= rules.MinimumAffection
            ? (rules.AffectionBond * relation.Affection / 100.0, "afeto") : (0, "");
    }

    private static bool IsChildOf(Npc? npc, NpcId parent) => npc is not null && (npc.MotherId == parent || npc.FatherId == parent);

    private static bool SameParents(Npc a, Npc b) =>
        (a.MotherId is { } mother && mother == b.MotherId) || (a.FatherId is { } father && father == b.FatherId);
}
