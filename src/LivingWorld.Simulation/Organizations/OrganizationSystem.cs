using LivingWorld.Domain.History;
using LivingWorld.Domain.Organizations;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Organizations;

/// <summary>O mês das organizações (#116): sai quem deixou de poder ser membro, cobra-se a cota, refaz-se a reputação, entra quem é
/// aceito e funda-se onde há gente bastante em confiança mútua. A morte não espera o mês (<see cref="OrganizationMechanic.OnDeath"/>).
/// Sem o bloco, nada roda.</summary>
[LivingCapability("ORGANIZATIONS",
    Events = [WorldEventKind.OrganizationFounded, WorldEventKind.OrganizationJoined, WorldEventKind.OrganizationLeft,
        WorldEventKind.OrganizationLeaderChanged, WorldEventKind.OrganizationDissolved],
    Consumers = ["family.mutual-aid", "economy.employment", "economy.credit", "population.skills"])]
[RunsAfter(typeof(RelationshipSystem))]
public sealed class OrganizationSystem : ISimulationSystem
{
    public string Name => OrganizationMechanic.SourceSystem;
    public TickFrequency Frequency => TickFrequency.Monthly;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (world.Organizations is not { } ledger || world.OrganizationRules is not { } rules) return;
        var active = new List<Organization>();
        foreach (var organization in ledger.All) if (organization.IsActive) active.Add(organization);

        foreach (var organization in active)
        {
            if (OrganizationMechanic.SeatOf(world, organization.City) is not { } seat || seat.Id == organization.City) continue;
            // a cidade se fundiu: a organização vai junto; se lá houver uma igual, as duas viram uma
            if (active.Find(o => o.IsActive && o.City == seat.Id && o.Type == organization.Type && o.Profession == organization.Profession) is { } same)
                OrganizationMechanic.Merge(world, ctx, organization, same);
            else organization.MoveSeat(seat.Id);
        }
        active.RemoveAll(o => !o.IsActive);
        foreach (var organization in active) ReleaseTheDeparted(world, ctx, rules, organization);
        active.RemoveAll(o => !o.IsActive);
        foreach (var organization in active) CollectDues(world, rules.Find(organization.Type)!, organization);
        Rackets.Month(world, ctx, active); // #1504
        Rate(world, ledger, active);
        AdmitAndFound(world, ctx, rules, active);
    }

    private static void ReleaseTheDeparted(WorldState world, TickContext ctx, OrganizationRules rules, Organization organization)
    {
        var type = rules.Find(organization.Type);
        foreach (var member in organization.Members.ToList())
        {
            if (!organization.IsActive) return;
            var npc = world.FindNpc(new NpcId(member.Npc));
            string? why = npc is null || type is null ? "Npc: sumiu"
                : OrganizationMechanic.Ineligible(world, type, organization.City, organization.Profession, npc);
            if (why is null) continue;
            long left = ctx.LogEvent(WorldEventKind.OrganizationLeft, $"{organization.Id}|{member.Npc}|{organization.Type}",
                sourceSystem: OrganizationMechanic.SourceSystem);
            OrganizationMechanic.Depart(world, ctx, organization, member.Npc, left);
        }
    }

    /// <summary>A cota do mês: uma parte da sobra de cada um, até a caixa cobrir o alvo. Se todos juntos passariam dele, cada um paga
    /// menos na mesma proporção. Do personagem de um jogador nada se cobra: a bolsa é de quem o conduz.</summary>
    private static void CollectDues(WorldState world, OrganizationType type, Organization organization)
    {
        if (type.DuesShare <= 0) return;
        long daily = DailyCost(world);
        long missing = Missing(type, organization, daily);
        if (missing <= 0) return;

        double Share(Npc npc) => ShareOf(type, npc, daily);
        double total = 0;
        foreach (var member in organization.Members)
            if (world.FindNpc(new NpcId(member.Npc)) is { IsAlive: true, ControllerId: null } npc) total += Share(npc);
        double scale = total > missing ? missing / total : 1;
        foreach (var member in organization.Members)
        {
            if (world.FindNpc(new NpcId(member.Npc)) is not { IsAlive: true, ControllerId: null } npc) continue;
            long due = (long)Math.Floor(Share(npc) * scale);
            if (due > 0 && npc.TryDebitWallet(new Money(due)).IsSuccess) organization.Credit(new Money(due));
        }
    }

    /// <summary>Comida e água, uma unidade de cada por dia (como a ajuda mútua).</summary>
    private static long DailyCost(WorldState world) => 2 * Math.Max(1, world.EconomyRules.PriceFloor.GetValueOrDefault(world.EconomyRules.FoodResourceId, 1));

    private static long Missing(OrganizationType type, Organization organization, long daily) =>
        daily * type.TreasuryTargetDays * organization.Members.Count - organization.Treasury.Amount;

    private static double ShareOf(OrganizationType type, Npc npc, long daily) => Math.Max(0, npc.Wallet.Amount - daily * type.DuesReserveDays) * type.DuesShare;

    /// <summary>#813: a cota que este membro pagaria agora, pela conta dos moradores; 0 = nada a pagar.</summary>
    internal static long DuesOf(WorldState world, OrganizationType type, Organization organization, Npc npc)
    {
        long daily = DailyCost(world);
        return (long)Math.Floor(Math.Min(ShareOf(type, npc, daily), Math.Max(0, Missing(type, organization, daily))));
    }

    /// <summary>Reputação: quanto os de fora da organização, na cidade-sede, confiam nos membros que conhecem, contra quanto confiam nos
    /// outros moradores que conhecem. A confiança começa em zero ("não conheço"), então só a comparação diz se o nome é bom. Uma passada
    /// só pelas relações da cidade serve a todas.</summary>
    private static void Rate(WorldState world, OrganizationLedger ledger, List<Organization> active)
    {
        if (active.Count == 0) return;
        var cities = new Dictionary<CityId, Regard>();                       // de qualquer morador em qualquer outro
        var ofMembers = new Dictionary<long, (Regard By, Regard In)>();      // o que os membros sentem; o que os de fora sentem deles
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (world.RelationshipsFrom(npc.Id) is not { } ties) continue;
            var targets = world.RelationshipTargetsOf(npc.Id);
            var mine = new Regard();
            for (int i = 0; i < ties.Count; i++)
            {
                if (world.FindNpc(targets[i]) is not { IsAlive: true } other || other.City != npc.City) continue;
                if (npc.Household is { } home && other.Household == home) continue; // o que a própria casa pensa não é nome na cidade
                mine = mine.Plus(ties[i].Trust, 1);
                foreach (var organization in ledger.Of(targets[i].Value))
                {
                    if (organization.City != npc.City || organization.Has(npc.Id.Value)) continue;
                    var (by, inside) = ofMembers.GetValueOrDefault(organization.Id);
                    ofMembers[organization.Id] = (by, inside.Plus(ties[i].Trust, 1));
                }
            }
            cities[npc.City] = cities.GetValueOrDefault(npc.City).Plus(mine.Trust, mine.Ties);
            foreach (var organization in ledger.Of(npc.Id.Value))
            {
                if (organization.City != npc.City) continue;
                var (by, inside) = ofMembers.GetValueOrDefault(organization.Id);
                ofMembers[organization.Id] = (by.Plus(mine.Trust, mine.Ties), inside);
            }
        }
        foreach (var organization in active)
        {
            var (by, inside) = ofMembers.GetValueOrDefault(organization.Id);
            var others = cities.GetValueOrDefault(organization.City).Plus(-by.Trust - inside.Trust, -by.Ties - inside.Ties);
            organization.SetReputation(inside.Ties == 0 || others.Ties == 0 ? Organization.NeutralReputation
                : Organization.NeutralReputation + inside.Mean - others.Mean);
        }
    }

    private readonly record struct Regard(double Trust, int Ties)
    {
        public double Mean => Trust / Ties;
        public Regard Plus(double trust, int ties) => new(Trust + trust, Ties + ties);
    }

    private static void AdmitAndFound(WorldState world, TickContext ctx, OrganizationRules rules, List<Organization> active)
    {
        long month = ctx.CurrentTick / world.Calendar.HoursPerMonth;
        foreach (var type in rules.Types)
        {
            var seats = new Dictionary<(CityId City, int? Trade), List<Organization>>();
            foreach (var organization in active)
            {
                if (organization.Type != type.Id) continue;
                if (!seats.TryGetValue((organization.City, organization.Profession), out var there)) seats[(organization.City, organization.Profession)] = there = [];
                there.Add(organization);
            }

            var free = new SortedDictionary<(Guid City, int Trade), List<Npc>>();
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                if (npc.ControllerId is not null) continue; // quem conduz o personagem é que escolhe entrar
                int? trade = type.SameProfession ? LivingWorld.Simulation.Population.Trades.TradeWork.RootOf(world, npc.Profession.Id) : null;
                if (OrganizationMechanic.Ineligible(world, type, npc.City, trade, npc) is not null || world.FindActiveCity(npc.City) is null) continue;
                if (type.Racket is { } racket && Rackets.Ineligible(world, racket, npc) is not null) continue; // #1504
                var doors = seats.GetValueOrDefault((npc.City, trade)) ?? [];
                int open = doors.Count;
                bool inside = doors.Any(o => o.Has(npc.Id.Value)); // #1504: quem já é de uma não bate em outra, seja qual for a ordem das portas
                foreach (var organization in inside ? [] : doors)
                    if (inside = Knock(world, ctx, type, organization, npc, month)) break; // uma por vez, e só se entra numa
                if (!inside && open < type.PerCity)
                {
                    var key = (npc.City.Value, trade ?? 0);
                    if (!free.TryGetValue(key, out var list)) free[key] = list = [];
                    list.Add(npc);
                }
            }
            foreach (var ((city, _), people) in free) TryFound(world, ctx, type, new CityId(city), people);
        }
    }

    /// <summary>Bate à porta quem quer entrar (mais gente quer a de bom nome), e os membros que o conhecem decidem.</summary>
    private static bool Knock(WorldState world, TickContext ctx, OrganizationType type, Organization organization, Npc npc, long month)
    {
        if (OrganizationMechanic.Refusal(world, ctx, type, organization, npc) is not null) return false;
        double chance = type.JoinPerMonth * organization.Reputation / Organization.NeutralReputation;
        if (ctx.DrawFor("organization-join", unchecked((npc.Id.Value * 1_000_003L + organization.Id) * 1_000_003L + month)) >= chance) return false;
        return OrganizationMechanic.Admit(world, ctx, organization.Id, npc).IsSuccess;
    }

    /// <summary>Funda em volta de quem tem o maior círculo de confiança mútua entre os do ofício (empate: menor id).</summary>
    private static void TryFound(WorldState world, TickContext ctx, OrganizationType type, CityId city, List<Npc> people)
    {
        if (people.Count < type.FoundingMembers) return;
        var byId = people.ToDictionary(n => n.Id);
        List<Npc>? best = null;
        foreach (var npc in people.OrderBy(n => n.Id.Value))
        {
            if (world.RelationshipsFrom(npc.Id) is not { } ties) continue;
            var targets = world.RelationshipTargetsOf(npc.Id);
            var circle = new List<Npc> { npc };
            for (int i = 0; i < ties.Count; i++)
                if (ties[i].Trust >= type.FoundingTrust && byId.TryGetValue(targets[i], out var other)
                    && OrganizationMechanic.Trust(world, other.Id, npc.Id) >= type.FoundingTrust)
                    circle.Add(other);
            if (circle.Count > (best?.Count ?? type.FoundingMembers - 1)) best = circle;
        }
        if (best is not null) OrganizationMechanic.Found(world, ctx, type.Id, city, best);
    }
}
