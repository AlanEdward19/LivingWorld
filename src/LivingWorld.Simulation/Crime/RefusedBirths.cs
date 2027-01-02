using System.Globalization;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Crime;

/// <summary>#1436: a gestação interrompida e o recém-nascido que não foi deixado viver, só como estado e consequência. A decisão é da gestante
/// adulta e sai das causas que o mundo já tem; o costume e o temperamento pesam contra. Depois ficam o corpo, o luto, o segredo e, onde é crime,
/// a corte. Quem o jogador conduz não decide por aqui, e a gravidez de quem é menor não passa por esta regra.</summary>
internal static class RefusedBirths
{
    /// <summary>Prefixos dos eventos: ela já sabe da gestação (<c>gestacao|mae|pai</c>) e a criança nasceu há pouco (<c>recem|mae|crianca</c>).</summary>
    public const string KnowsPrefix = "gestacao", NewbornPrefix = "recem";

    /// <summary>A causa no payload da morte: a gestação interrompida (a mãe) e o recém-nascido.</summary>
    public const string MotherDeathCause = "gestacao_interrompida", NewbornDeathCause = "recem_nascido";

    /// <summary>A soma das causas não passa disto, por pior que seja a casa.</summary>
    private const double MaxPressure = 2.0;

    // --- os dois momentos em que se decide ---

    public static void Conceived(WorldState world, TickContext ctx, Npc mother, Npc father, long conceivedTick, long endTick)
    {
        if (world.CrimeRules?.RefusedBirthOn is not { } rules || !CanDecide(world, rules, mother)) return;
        long knows = Math.Max(ctx.CurrentTick + 1, conceivedTick + (long)rules.KnowsAfterDays * world.Calendar.HoursPerDay);
        if (knows < endTick) ctx.ScheduleEvent(knows, CrimeSystem.SystemName, $"{KnowsPrefix}|{mother.Id.Value}|{father.Id.Value}");
    }

    public static void Born(WorldState world, TickContext ctx, Npc mother, Npc child)
    {
        if (world.CrimeRules?.RefusedBirthOn is not { } rules || !CanDecide(world, rules, mother)) return;
        ctx.ScheduleEvent(ctx.CurrentTick + (long)rules.InfanticideAfterDays * world.Calendar.HoursPerDay, CrimeSystem.SystemName,
            $"{NewbornPrefix}|{mother.Id.Value}|{child.Id.Value}");
    }

    private static bool CanDecide(WorldState world, RefusedBirthRules rules, Npc mother) =>
        mother is { IsAlive: true, IsAway: false, ControllerId: null, PlayerCharacterOf: null }
        && mother.AgeYears(world.CurrentDate) >= Math.Max(RefusedBirthRules.AdultYears, rules.MinAgeYears);

    /// <summary>Um caso destes corre em segredo: não vira notícia de jornal, que menor também lê.</summary>
    internal static bool IsSecret(CrimeKind kind) => kind is CrimeKind.EndedPregnancy or CrimeKind.Infanticide;

    /// <summary>O mesmo, pelo nome que o crime leva no evento (<see cref="Justice.KindName"/>).</summary>
    internal static bool IsSecret(string crime) => crime == Justice.KindName(CrimeKind.EndedPregnancy) || crime == Justice.KindName(CrimeKind.Infanticide);

    /// <summary>Quem o boato pode apontar por engano num caso destes: quem poderia saber dele e, na gestação interrompida, só mulher. Nulo nos outros crimes.</summary>
    internal static Func<Npc, bool>? Blamable(WorldState world, CrimeKind kind) => !IsSecret(kind) ? null
        : npc => MayHear(world, kind, npc) && (kind == CrimeKind.Infanticide || npc.Sex == Sex.Female);

    /// <summary>Quem pode saber de um caso destes, denunciar, julgar ou pagar por ele: só adulto, e nunca o personagem de um jogador, que não faz nada disso sem escolher.
    /// Os outros crimes não mudam.</summary>
    internal static bool MayHear(WorldState world, CrimeKind kind, Npc npc) => !IsSecret(kind)
        || (npc.AgeYears(world.CurrentDate) >= RefusedBirthRules.AdultYears && !HouseholdCare.IsPlayers(npc));

    /// <summary>Num caso destes, denuncia quem pode saber dele, e nunca contra quem foi apontado por engano e desde então virou personagem de um jogador.</summary>
    internal static bool MayReport(WorldState world, CrimeCase crime, Npc teller, long accused) => MayHear(world, crime.Kind, teller)
        && (accused == crime.Offender || Blamable(world, crime.Kind) is not { } fits || world.FindNpc(new NpcId(accused)) is not { } blamed || fits(blamed));

    // --- por quê ---

    /// <summary>A soma das causas (0..2) e a que mais pesa. Zero = nada a leva a isso.</summary>
    internal static double Pressure(WorldState world, RefusedBirthRules rules, Npc mother, long fatherId, Npc? newborn, long now, out string cause)
    {
        string main = "";
        double top = 0, sum = 0;
        void Weigh(bool on, double weight, string name)
        {
            if (!on || weight <= 0) return;
            sum += weight;
            if (weight > top) (top, main) = (weight, name);
        }
        Weigh(CrimeSystem.FamilyHunger(world, mother, now) >= 0, rules.Hunger, "fome");
        Weigh(CrimeSystem.IsPoor(world, mother), rules.Poverty, "miseria");
        int extra = SmallChildren(world, mother, newborn) - rules.ChildrenKept;
        Weigh(extra > 0, rules.ManyChildren * extra, "filhos");
        var known = world.Crime?.Unwanted?.Find(u => u.Mother == mother.Id.Value && u.Father == fatherId && u.Child == (newborn?.Id.Value ?? 0));
        Weigh(known is not null || (world.NeedsRules.Psyche.Enabled && PsycheMechanic.Strongest(world, mother, LifeEventKind.SexualAssault, now, fatherId) > 0),
            rules.Violence, "violencia");
        bool hasSpouse = mother.Spouse is { } s && world.FindNpc(s) is { IsAlive: true };
        bool courted = !hasSpouse && mother.CourtingWith is { } c && c.Value == fatherId;
        Weigh(!hasSpouse && !courted, rules.Alone, "sozinha");
        Weigh(known is { Shunned: true }, rules.Rejected, "rejeitada");
        Weigh(newborn is not null && PostpartumCare.IsLowAfterBirth(world, mother, newborn.BirthDate.TotalHours), rules.BirthSadness, "tristeza");
        cause = main;
        return Math.Min(MaxPressure, sum);
    }

    private static int SmallChildren(WorldState world, Npc mother, Npc? newborn)
    {
        if (mother.Household is not { } id || world.FindHousehold(id) is not { } home) return 0;
        int count = 0;
        foreach (var member in home.Members)
            if (member != newborn?.Id && world.FindNpc(member) is { IsAlive: true } child
                && world.LifeStageRules.LifeStageOf(child.AgeYears(world.CurrentDate)) == LifeStage.Child) count++;
        return count;
    }

    /// <summary>A chance de ela decidir por isso: as causas, o temperamento (a amável resiste mais) e o costume do lugar.</summary>
    internal static double ChanceOf(RefusedBirthRules rules, double basis, RefusedBirthNorm norm, Npc mother, double pressure) =>
        Math.Clamp(basis * pressure * (1.5 - mother.Personality.Agreeableness / 100.0) * rules.FactorOf(norm), 0, 1);

    // --- interromper a gestação ---

    public static void Knows(WorldState world, TickContext ctx, Npc mother, long fatherId)
    {
        if (world.CrimeRules?.RefusedBirthOn is not { } rules || !CanDecide(world, rules, mother) || world.IsHeld(mother.Id)) return;
        if (mother.Reproduction?.Pregnancy is not { } pregnancy || pregnancy.FatherId != fatherId) return; // não vingou, ou é outra
        long now = ctx.CurrentTick;
        double pressure = Pressure(world, rules, mother, fatherId, null, now, out string cause);
        if (pressure <= 0) return;
        var rng = ctx.OneShot($"refused-birth-{mother.Id.Value}-{pregnancy.ConceivedTick}");
        if (rng.NextDouble() >= ChanceOf(rules, rules.EndingChance, rules.EndingNorm, mother, pressure)) return;

        bool dies = rng.NextDouble() < rules.DeathRisk, fails = rng.NextDouble() < rules.FailChance, hurt = rng.NextDouble() < rules.HarmChance;
        var knowers = Knowers(world, rules, mother, CrimeKind.EndedPregnancy, rng);
        long caseId = Settle(world, ctx, rules, CrimeKind.EndedPregnancy, rules.EndingNorm, mother, -1, "gestacao", cause, knowers);
        string outcome = dies ? "morte" : fails ? "seguiu" : "interrompida";
        int lost = hurt && !dies ? Math.Max(0, mother.Health - Math.Max(AliveNpcIndex.EndangeredHealth + 1, mother.Health - rules.Harm)) : 0;
        bool named = world.FindNpc(new NpcId(fatherId)) is { } man && man.AgeYears(world.CurrentDate) >= RefusedBirthRules.AdultYears; // menor nunca entra no registro
        ctx.LogEvent(WorldEventKind.PregnancyEnded,
            $"{mother.Id.Value}|{(named ? fatherId : -1)}|{cause}|{outcome}|{lost}|{knowers.Count}|{caseId}", Theft.SourceName);
        if (dies)
        {
            NpcDeath.Apply(world, ctx, mother, WorldEventKind.Death, MotherDeathCause);
            return;
        }
        if (lost > 0) mother.SetHealth(mother.Health - lost);
        if (fails) return; // a gestação segue, e a criança nasce

        End(world, ctx, mother, now);
        Feel(world, rules, rules.EndingNorm, mother, named ? fatherId : 0, now);
    }

    /// <summary>A gestação acaba aqui: o parto marcado não acontece, e o corpo dela leva o tempo de uma perda para voltar a conceber.</summary>
    private static void End(WorldState world, TickContext ctx, Npc mother, long now)
    {
        List<long>? due = null;
        foreach (var evt in world.PendingEvents)
            if (NatalitySystem.IsPregnancyOf(evt, mother.Id)) (due ??= []).Add(evt.Id);
        if (due is not null) foreach (long id in due) ctx.CancelEvent(id);
        mother.ClearPregnancy();
        mother.SetReproduction((mother.Reproduction ?? new ReproductiveState()) with
        {
            Pregnancy = null,
            InfecundUntilTick = now + (long)world.PopulationRules.Fertility.PregnancyLossInfecundDays * world.Calendar.HoursPerDay,
        });
        if (world.Crime?.Unwanted is not null) UnwantedPregnancies.OnLoss(world, mother.Id.Value.ToString(CultureInfo.InvariantCulture));
    }

    // --- o recém-nascido ---

    public static void Newborn(WorldState world, TickContext ctx, Npc mother, Npc child)
    {
        if (world.CrimeRules?.RefusedBirthOn is not { } rules || !CanDecide(world, rules, mother)) return;
        if (!child.IsAlive || child.IsAway || child.ControllerId is not null || child.PlayerCharacterOf is not null || child.Household != mother.Household || world.IsHeld(mother.Id)) return;
        long now = ctx.CurrentTick, fatherId = child.FatherId?.Value ?? -1;
        double pressure = Pressure(world, rules, mother, fatherId, child, now, out string cause);
        if (pressure <= 0) return;
        var rng = ctx.OneShot($"refused-newborn-{child.Id.Value}");
        if (rng.NextDouble() >= ChanceOf(rules, rules.InfanticideChance, rules.InfanticideNorm, mother, pressure)) return;
        if (UnwantedPregnancies.HandOver(world, ctx, mother, child, now)) return; // alguém a quis: ela vive noutra casa

        var knowers = Knowers(world, rules, mother, CrimeKind.Infanticide, rng);
        long caseId = Settle(world, ctx, rules, CrimeKind.Infanticide, rules.InfanticideNorm, mother, child.Id.Value, "crianca", cause, knowers);
        ctx.LogEvent(WorldEventKind.NewbornRefused, $"{child.Id.Value}|{mother.Id.Value}|{cause}|{knowers.Count}|{caseId}", Theft.SourceName);
        NpcDeath.Apply(world, ctx, child, WorldEventKind.Death, NewbornDeathCause, unseen: true); // o luto da casa é o de sempre
        Feel(world, rules, rules.InfanticideNorm, mother, child.Id.Value, now);
    }

    // --- o que fica ---

    /// <summary>A lembrança que ela guarda; onde o costume tolera, a vergonha é menor, a tristeza não.</summary>
    private static void Feel(WorldState world, RefusedBirthRules rules, RefusedBirthNorm norm, Npc mother, long other, long now)
    {
        if (!world.NeedsRules.Psyche.Enabled) return;
        double shame = norm == RefusedBirthNorm.Tolerated ? rules.Shame / 3 : rules.Shame;
        PsycheMechanic.Experience(world, mother, LifeEventKind.RefusedBirth, other, now, 1.0,
            new LifeEventImpact(rules.Salience, Grief: rules.Grief, Shame: shame));
    }

    /// <summary>Quem percebeu: os adultos da casa e os conhecidos da cidade. Uma criança que some, qualquer conhecido nota; uma gestação interrompida só sai
    /// da casa se alguém de dentro soube. Os de fora vêm primeiro na lista: são eles que podem denunciar (a família cala), em ordem de id.</summary>
    private static List<Npc> Knowers(WorldState world, RefusedBirthRules rules, Npc mother, CrimeKind kind, WorldRng rng)
    {
        var inside = new SortedDictionary<long, Npc>();
        var outside = new SortedDictionary<long, Npc>();
        if (mother.Household is { } id && world.FindHousehold(id) is { } home)
            foreach (var member in home.Members)
                if (member != mother.Id && !world.IsHeld(member) && world.FindNpc(member) is { IsAlive: true, IsAway: false } other && MayHear(world, kind, other)) inside[member.Value] = other;
        foreach (var target in world.RelationshipTargetsOf(mother.Id))
            if (!inside.ContainsKey(target.Value) && target != mother.Id && world.FindNpc(target) is { IsAlive: true, IsAway: false } other && other.City == mother.City
                && (other.Household is not { } lives || lives != mother.Household) && MayHear(world, kind, other))
                outside[target.Value] = other;
        var (near, far) = (new List<Npc>(), new List<Npc>());
        foreach (var other in inside.Values) if (rng.NextDouble() < rules.HouseNoticeChance) near.Add(other);
        if (kind == CrimeKind.Infanticide || near.Count > 0)
            foreach (var other in outside.Values) if (rng.NextDouble() < rules.NeighbourNoticeChance) far.Add(other);
        return [.. far, .. near];
    }

    /// <summary>O que quem soube faz: o marido guarda mágoa; onde é vergonha, a fama dela sofre se alguém de fora soube; onde é crime, o caso abre com
    /// quem sabe, que denuncia ou cala pelas regras de sempre. Devolve o caso (-1 = nenhum).</summary>
    private static long Settle(WorldState world, TickContext ctx, RefusedBirthRules rules, CrimeKind kind, RefusedBirthNorm norm, Npc mother, long victimId,
        string good, string cause, List<Npc> knowers)
    {
        long now = ctx.CurrentTick;
        bool outsider = false;
        foreach (var knower in knowers)
        {
            if (knower.Id == mother.Spouse)
            {
                if (knower.Union is { } union) knower.SetUnion(union with { Grievance = Math.Min(100, union.Grievance + rules.SpouseGrievance) });
            }
            else if (knower.Household != mother.Household) outsider = true;
        }
        if (norm == RefusedBirthNorm.Shameful && outsider) Justice.Shame(world, mother.Id.Value, world.CrimeRules!.Justice.InfamyPerCrime / 2, now);
        return norm == RefusedBirthNorm.Crime && knowers.Count > 0 ? Justice.OpenKnown(world, ctx, kind, mother, victimId, good, cause, knowers) : -1;
    }
}
