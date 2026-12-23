using System.Globalization;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Body;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Population.Naming;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cosmos;

/// <summary>#697 (ADR-0076): alguém de outro mundo entre nós, e o que o corpo dele traz de lá. É daqui que as outras origens leem para que
/// gravidade e para que luz o corpo foi feito (1 g; 1 = a luz que a Terra recebe).</summary>
public sealed record Stranger(long Npc, string Body, string Species, double GravityG, double Starlight)
{
    /// <summary>O registro de quando foi achado: causa do que vier depois. 0 = nasceu aqui, filho de quem veio.</summary>
    public long FoundEvent { get; init; }

    /// <summary>Já tem quem o crie.</summary>
    public bool Raised { get; init; }
}

/// <summary>#697 (ADR-0076): a queda, a busca, o achado e o que vem depois, pelos sistemas que já existem: o susto é o do céu, quem acolhe sai de
/// <see cref="OrphanCareSystem"/>, o corpo cresce por <see cref="BodyGrowth"/>. Sem bloco <c>Cosmos</c> nada aqui roda.</summary>
internal static class Strangers
{
    private const string Source = CosmosSystem.SystemName;
    internal const double EarthGravity = 9.80665;
    private const double CellKm = WorldScale.CellMeters / 1000;

    // ---- a queda ----

    /// <summary>Cai perto da maior povoação, quem está perto vê, e alguém sai a procurar. Devolve quando chega lá; nulo = ninguém vai.</summary>
    public static (long AtMs, string Payload)? Fall(WorldState world, TickContext ctx, CosmosWorld cosmos, Castaway who)
    {
        var rules = cosmos.Rules.Events.Flight;
        long ended = ctx.LogEvent(WorldEventKind.DistantWorldEnded,
            $"{who.End.Id}|{who.End.Data.Type}|{who.From.Id}|{who.People.Species}|{Num(who.People.Population)}|{who.End.StartMs}|{Num(who.Voyage.DistanceLy)}", Source);
        var living = world.AliveNpcIndex.Alive.GroupBy(n => n.City).ToDictionary(g => g.Key, g => g.Count());
        var aim = world.ActiveCities().OrderByDescending(c => living.GetValueOrDefault(c.Id)).ThenBy(c => c.Id.Value).FirstOrDefault();
        var rng = ctx.OneShot($"{who.Id}-fall");
        double Off() => rules.SpreadKm / CellKm * QuantitativeGenetics.Normal(rng);
        var center = aim?.Location ?? new CellCoord(world.Map.Width / 2, world.Map.Height / 2);
        var (x, y) = ((long)Math.Round(center.X + Off()), (long)Math.Round(center.Y + Off()));
        long fell = ctx.LogEvent(WorldEventKind.StrangerFell,
            $"{who.Id}|{who.From.Id}|{who.Voyage.DepartMs}|{Num(who.Voyage.ShipYears)}|{Num(who.Voyage.DistanceLy)}|{x}|{y}", Source, ended);

        var omens = cosmos.Rules.Events.Omens;
        if (rules.SeenKm > 0)
            SkyDamage.Feel(world, ctx.CurrentTick, LifeEventKind.SkySign, omens.Sign, omens,
                npc => omens.Approaching * Math.Max(0, 1 - Km(npc, x, y) / rules.SeenKm));

        if (Nearest(world, x, y) is not { } seeker || Km(seeker, x, y) > rules.SeenKm) return Lost(ctx, who, "unseen", fell);
        double hours = Km(seeker, x, y) / rules.SearchKmPerHour;
        return hours > rules.SurvivalHours ? Lost(ctx, who, "late", fell)
            : (ctx.CurrentMs + (long)(hours * WorldMillis.PerHour), string.Create(CultureInfo.InvariantCulture, $"{x},{y},{fell}"));
    }

    private static (long, string)? Lost(TickContext ctx, Castaway who, string why, long cause)
    {
        ctx.LogEvent(WorldEventKind.StrangerLost, $"{who.Id}|{why}", Source, cause);
        return null;
    }

    private static string Num(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    internal static double Km(Npc npc, long x, long y)
    {
        double dx = npc.CurrentLocation.X - x, dy = npc.CurrentLocation.Y - y;
        return Math.Sqrt(dx * dx + dy * dy) * CellKm;
    }

    /// <summary>O adulto mais perto: é quem procura e quem acha.</summary>
    internal static Npc? Nearest(WorldState world, long x, long y)
    {
        Npc? best = null;
        double nearest = double.MaxValue;
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (npc.IsAlive && npc.DisappearedAtTick is null && Stage(world, npc) != LifeStage.Child && Km(npc, x, y) is var km && km < nearest) (best, nearest) = (npc, km);
        return best;
    }

    private static LifeStage Stage(WorldState world, Npc npc) => world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate));

    // ---- o achado ----

    /// <summary>Quem procurava chegou: a pessoa entra no mundo com a idade, o corpo e os genes dela, e a criança vai para quem a acolher.</summary>
    public static void Found(WorldState world, TickContext ctx, CosmosWorld cosmos, Castaway who, string place)
    {
        var at = place.Split(',').Select(v => long.Parse(v, CultureInfo.InvariantCulture)).ToArray();
        var rules = cosmos.Rules.Events.Flight;
        if (Nearest(world, at[0], at[1]) is not { } finder)
        {
            Lost(ctx, who, "unseen", at[2]);
            return;
        }
        if (world.PopulationRules.RemainingAliveSlots(world.AliveNpcIndex.Alive.Count) <= 0)
        {
            Lost(ctx, who, "full", at[2]); // o teto de gente do mundo vale para todo nascimento
            return;
        }

        var id = world.NextNpcIdAndAdvance();
        var body = world.BodyRules;
        WorldRng Rng(string of) => ctx.StreamFor($"stranger-{of}", id.Value);
        var sex = Rng("sex").NextDouble() < 0.5 ? Sex.Female : Sex.Male;
        var npc = new Npc(
            id, PersonNaming.NameStranger(world, finder.Culture, sex, id), sex,
            world.CurrentDate.AddHours(-(long)(who.ArriveAgeYears * world.Calendar.HoursPerYear)), finder.Culture, finder.CurrentLocation,
            motherId: null, fatherId: null, household: null, health: 100,
            personality: Personality.RollFrom(Rng("personality")), profession: ProfessionType.None, currentLocation: finder.CurrentLocation,
            rateGene: RateGene.RollInitial(Rng("rategene")), vitality: HeredityService.RollInitialVitality(Rng("vitality")),
            upbringing: HeredityService.RollInitialUpbringing(Rng("upbringing")), city: finder.City,
            height: BodyGeneration.RollHeight(Rng("height"), body), weight: BodyGeneration.RollWeight(Rng("weight"), body),
            muscleMass: BodyGeneration.RollMuscleMass(Rng("musclemass"), body),
            appearance: world.AppearanceRules is null ? null : Appearance.RollFrom(Rng("appearance")));
        long found = ctx.LogEvent(WorldEventKind.StrangerFound,
            $"{id.Value}|{finder.Id.Value}|{who.Id}|{Num(who.ArriveAgeYears)}", Source, at[2]);
        (world.SkyBook().Strangers ??= []).Add(new Stranger(id.Value, who.From.Id, who.People.Species, who.From.GravityMs2 / EarthGravity, who.Insolation) { FoundEvent = found });

        BodyGrowth.InitializeFounder(world, npc);
        npc.ConfigureNeedDecay(world.NeedsRules, world.CurrentDate.TotalHours);
        LivingWorld.Simulation.Objects.HomeLife.Seed(world, npc);
        world.AddNpc(npc);
        LivingWorld.Simulation.Ontogeny.OntogenyMechanic.Initialize(world, npc);
        npc.MarkArrived(ctx.CurrentTick);
        foreach (var key in new[] { new RelationshipKey(id, finder.Id), new RelationshipKey(finder.Id, id) })
            world.GetOrCreateRelationship(key, ctx.CurrentTick).Shift(RelationshipAxis.Affection, rules.RescueBond);
        // o adulto se instala como qualquer recém-chegado; a criança precisa de casa, e quem não a acha hoje segue na conta diária dos órfãos
        if (Stage(world, npc) == LifeStage.Child) OrphanCareSystem.TryTakeIn(world, ctx, npc);
        LivingWorld.Simulation.Extraordinary.Realtime.PowerArrivals.OnStranger(world, ctx, who.Id, npc, finder, found);
        npc.MoveTo(LivingWorld.Simulation.Cities.ArrivalSpot.For(world, npc).Cell, ctx.CurrentTick);
        MortalitySystem.CoverUntilNextSweep(world, ctx, npc);
        NpcWakeScheduler.ScheduleWake(world, ctx, id.Value, world.CurrentDate.TotalHours + 1);
    }

    // ---- depois ----

    public static Stranger? Of(WorldState world, Npc npc) => Of(world, npc.Id);

    public static Stranger? Of(WorldState world, NpcId npc)
    {
        if (world.Sky?.Strangers is not { } all) return null;
        foreach (var s in all) if (s.Npc == npc.Value) return s;
        return null;
    }

    /// <summary>A causa do acolhimento de <paramref name="child"/>, se ela veio de fora: o achado.</summary>
    public static long? CauseOf(WorldState world, Npc child) => Of(world, child) is { FoundEvent: > 0 } s ? s.FoundEvent : null;

    /// <summary>Alguém passou a criá-la: chegou sem nome que se saiba, e leva o da casa.</summary>
    public static void OnTakenIn(WorldState world, TickContext ctx, Npc child, Npc caregiver, string bond, long cause)
    {
        if (Of(world, child) is not { Raised: false, FoundEvent: > 0 } s) return;
        var all = world.SkyBook().Strangers!;
        all[all.IndexOf(s)] = s with { Raised = true };
        child.Rename(PersonNaming.Full(child.GivenName, PersonNaming.FamilyOf(world, caregiver)));
        ctx.LogEvent(WorldEventKind.StrangerRaised, $"{child.Id.Value}|{caregiver.Id.Value}|{bond}", Source, cause);
    }

    /// <summary>O filho de quem veio de fora traz a metade de cada um: pai ou mãe daqui conta com a gravidade e a luz daqui.</summary>
    public static void OnBirth(WorldState world, NpcId baby, Npc mother, Npc? father)
    {
        if (world.Sky?.Strangers is null) return;
        var (m, f) = (Of(world, mother), father is null ? null : Of(world, father));
        if ((m ?? f) is not { } line) return;
        var home = world.Cosmos!;
        double Mean(Func<Stranger, double> of, double here) => ((m is null ? here : of(m)) + (f is null ? here : of(f))) / 2;
        world.SkyBook().Strangers!.Add(new Stranger(baby.Value, line.Body, line.Species,
            Mean(s => s.GravityG, home.World.GravityMs2 / EarthGravity), Mean(s => s.Starlight, home.Home.Insolation(home.World))));
    }

    /// <summary>1 entre gente da mesma espécie; entre espécies, a do dado.</summary>
    public static double Fertility(WorldState world, Npc a, Npc b) =>
        world.Sky?.Strangers is null || Of(world, a)?.Species == Of(world, b)?.Species ? 1 : world.CosmosRules!.Events.Flight.Interfertility;

    public static double MuscleFactor(WorldState world, Npc npc) => Factor(world, npc, r => r.MuscleByGravity);

    public static double HeightFactor(WorldState world, Npc npc) => Factor(world, npc, r => r.HeightByGravity);

    private static double Factor(WorldState world, Npc npc, Func<ExodusRules, double> exponent) => Of(world, npc) is { } s
        ? CosmosMath.Pow(s.GravityG * EarthGravity / world.Cosmos!.World.GravityMs2, exponent(world.CosmosRules!.Events.Flight)) : 1;
}
