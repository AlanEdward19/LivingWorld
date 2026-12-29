using System.Globalization;
using LivingWorld.Domain.Behavior;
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
    /// <summary>O registro de quando foi achado: causa do que vier depois. 0 = ninguém o achou ainda, ou nasceu aqui, filho de quem veio.</summary>
    public long FoundEvent { get; init; }

    /// <summary>Já tem quem o crie.</summary>
    public bool Raised { get; init; }
}

/// <summary>#697 (ADR-0076): a queda, o achado e o que vem depois, pelos sistemas que já existem: o susto é o do céu, a busca é de <see cref="Landings"/>, quem acolhe sai de
/// <see cref="OrphanCareSystem"/>, o corpo cresce por <see cref="BodyGrowth"/>. Sem bloco <c>Cosmos</c> nada aqui roda.</summary>
internal static class Strangers
{
    private const string Source = CosmosSystem.SystemName;
    internal const double EarthGravity = 9.80665;
    private const double CellKm = WorldScale.CellMeters / 1000;

    // ---- a queda ----

    /// <summary>Procura sinal de gente e mira a maior povoação, com um erro pequeno: o lugar fica certo antes de chegar. #1179: o que houve no caminho
    /// pode tirá-la do rumo, e uma ordem pode dizer a célula; falso = desce longe do mapa.</summary>
    public static bool Aim(WorldState world, TickContext ctx, CosmosWorld cosmos, Castaway who)
    {
        if (who.Passage is { Away: true }) return false;
        var rng = ctx.OneShot($"{who.Id}-fall");
        double Off() => cosmos.Rules.Events.Flight.AimErrorKm / CellKm * QuantitativeGenetics.Normal(rng);
        var center = Settlement(world) ?? new CellCoord(world.Map.Width / 2, world.Map.Height / 2);
        long x = (long)Math.Round(center.X + Off()), y = (long)Math.Round(center.Y + Off());
        if (who.Passage is { Cell: { } cell }) (x, y) = cell;
        else if (who.Passage is { OffKm: > 0 and var off })
        {
            double turns = rng.NextDouble();
            x += (long)Math.Round(off / CellKm * DeterministicMath.CosTurns(turns));
            y += (long)Math.Round(off / CellKm * DeterministicMath.SinTurns(turns));
            if (x < 0 || y < 0 || x >= world.Map.Width || y >= world.Map.Height) return false;
        }
        Landings.Aim(world, who.Id, CosmosEventKind.Arrival, who.EndMs, x, y);
        return true;
    }

    private static CellCoord? Settlement(WorldState world)
    {
        var living = world.AliveNpcIndex.Alive.GroupBy(n => n.City).ToDictionary(g => g.Key, g => g.Count());
        return world.ActiveCities().OrderByDescending(c => living.GetValueOrDefault(c.Id)).ThenBy(c => c.Id.Value).FirstOrDefault()?.Location;
    }

    /// <summary>Cai: quem está perto e acordado vê e se assusta, e quem veio fica ali, no frio e com fome, até alguém decidir ir.</summary>
    public static void Fall(WorldState world, TickContext ctx, CosmosWorld cosmos, Castaway who)
    {
        var rules = cosmos.Rules.Events.Flight;
        if (Landings.Find(world, who.Id) is null && !Aim(world, ctx, cosmos, who))
        {
            // desceu onde ninguém daqui a vê: só o registro sabe, e a causa dele é o fim do mundo de que fugiu
            if (who.End.StartMs <= ctx.CurrentMs) Lost(ctx, who.Id, "far", End(world, ctx, who));
            else CosmosSystem.Later(world, who.End.StartMs, CosmosSystem.Fall, who);
            return;
        }
        var fall = Landings.Touch(world, Landings.Find(world, who.Id)!);
        // quem partiu no primeiro aviso pode chegar antes do fim: aí o fim entra no registro no dia dele
        long? ended = who.End.StartMs <= ctx.CurrentMs ? End(world, ctx, who) : null;
        if (ended is null) CosmosSystem.Later(world, who.End.StartMs, CosmosSystem.Ended, who);
        long fell = ctx.LogEvent(WorldEventKind.StrangerFell,
            $"{who.Id}|{who.From.Id}|{who.Voyage.DepartMs}|{Num(who.AboardYears)}|{Num(who.Voyage.DistanceLy)}|{fall.X}|{fall.Y}|{who.End.Id}|{who.End.StartMs}", Source, ended);
        fall = fall with { Event = fell, Stage = SkyFallStage.Done };

        var (omens, seen) = (cosmos.Rules.Events.Omens, cosmos.Rules.Events.Falling.SeenKm);
        if (seen > 0)
            SkyDamage.Feel(world, ctx.CurrentTick, LifeEventKind.SkySign, omens.Sign, omens,
                npc => npc.CurrentAction == ActionType.Sleep ? 0 : omens.Approaching * Math.Max(0, 1 - Km(npc, fall.X, fall.Y) / seen));

        var near = Nearest(world, fall.X, fall.Y);
        fall = Landings.Put(world, fall with { Leaving = Landings.Hull(world, ctx, rules, fall, near?.City ?? default) });
        if (near is null) Lost(ctx, who.Id, "empty", fell); // não há mais ninguém no mundo
        else if (world.PopulationRules.RemainingAliveSlots(world.AliveNpcIndex.Alive.Count) <= 0) Lost(ctx, who.Id, "full", fell); // o teto de gente do mundo vale para todo nascimento
        else
        {
            var npc = Arrive(world, ctx, who, near, new CellCoord(fall.X, fall.Y));
            fall = fall with { Npc = npc.Id.Value };
            if (Stage(world, npc) == LifeStage.Child) Landings.Open(world, ctx, Landings.Put(world, fall with { Stage = SkyFallStage.Waiting }), seen);
            else
            {
                // o adulto sai andando e se instala como qualquer recém-chegado
                Landings.Put(world, fall);
                LivingWorld.Simulation.Extraordinary.Realtime.PowerArrivals.OnStranger(world, ctx, who.Id, npc, npc, Meet(world, ctx, npc, npc, who.Id, fell));
            }
        }
    }

    /// <summary>O fim do mundo distante no registro, uma vez só: a causa de todos os que fugiram dele.</summary>
    public static long End(WorldState world, TickContext ctx, Castaway who)
    {
        foreach (var known in world.Sky!.Ended ?? []) if (known.Id == who.End.Id) return known.Event;
        long ended = ctx.LogEvent(WorldEventKind.DistantWorldEnded,
            $"{who.End.Id}|{who.End.Data.Type}|{who.From.Id}|{who.People.Species}|{Num(who.People.Population)}|{who.End.StartMs}|{Num(who.Voyage.DistanceLy)}", Source);
        (world.SkyBook().Ended ??= []).Add(new EndedWorld(who.End.Id, ended));
        return ended;
    }

    public static void Lost(TickContext ctx, string id, string why, long? cause) => ctx.LogEvent(WorldEventKind.StrangerLost, $"{id}|{why}", Source, cause);

    private static string Num(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    internal static double Km(Npc npc, long x, long y)
    {
        double dx = npc.CurrentLocation.X - x, dy = npc.CurrentLocation.Y - y;
        return Math.Sqrt(dx * dx + dy * dy) * CellKm;
    }

    /// <summary>O adulto mais perto: a cultura e a cidade em que quem veio vai crescer.</summary>
    private static Npc? Nearest(WorldState world, long x, long y)
    {
        Npc? best = null;
        double nearest = double.MaxValue;
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (npc.IsAlive && npc.DisappearedAtTick is null && Stage(world, npc) != LifeStage.Child && Km(npc, x, y) is var km && km < nearest) (best, nearest) = (npc, km);
        return best;
    }

    private static LifeStage Stage(WorldState world, Npc npc) => world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate));

    /// <summary>A pessoa entra no mundo onde caiu, com a idade, o corpo e os genes dela.</summary>
    private static Npc Arrive(WorldState world, TickContext ctx, Castaway who, Npc near, CellCoord at)
    {
        var id = world.NextNpcIdAndAdvance();
        var body = world.BodyRules;
        WorldRng Rng(string of) => ctx.StreamFor($"stranger-{of}", id.Value);
        var sex = Rng("sex").NextDouble() < 0.5 ? Sex.Female : Sex.Male;
        var npc = new Npc(
            id, PersonNaming.NameStranger(world, near.Culture, sex, id), sex,
            world.CurrentDate.AddHours(-(long)(who.ArriveAgeYears * world.Calendar.HoursPerYear)), near.Culture, at,
            motherId: null, fatherId: null, household: null, health: who.Passage is { } trip ? Math.Clamp((int)Math.Ceiling(100 * trip.Health), 1, 100) : 100,
            personality: Personality.RollFrom(Rng("personality"), world.NeedsRules.Psyche.PersonalityOrDefault.BirthSpread), profession: ProfessionType.None, currentLocation: at,
            rateGene: RateGene.RollInitial(Rng("rategene")), vitality: HeredityService.RollInitialVitality(Rng("vitality")),
            upbringing: HeredityService.RollInitialUpbringing(Rng("upbringing")), city: near.City,
            height: BodyGeneration.RollHeight(Rng("height"), body), weight: BodyGeneration.RollWeight(Rng("weight"), body),
            muscleMass: BodyGeneration.RollMuscleMass(Rng("musclemass"), body),
            appearance: world.AppearanceRules is null ? null : Appearance.RollFrom(Rng("appearance")));
        (world.SkyBook().Strangers ??= []).Add(new Stranger(id.Value, who.From.Id, who.People.Species, who.From.GravityMs2 / EarthGravity, who.Insolation));

        BodyGrowth.InitializeFounder(world, npc);
        LivingWorld.Simulation.Cognition.PersonalityMechanic.Settle(world, npc); // #150: a personalidade da idade que tem
        npc.ConfigureNeedDecay(world.NeedsRules, world.CurrentDate.TotalHours);
        LivingWorld.Simulation.Objects.HomeLife.Seed(world, npc);
        world.AddNpc(npc);
        LivingWorld.Simulation.Ontogeny.OntogenyMechanic.Initialize(world, npc);
        npc.MarkArrived(ctx.CurrentTick);
        MortalitySystem.CoverUntilNextSweep(world, ctx, npc);
        NpcWakeScheduler.ScheduleWake(world, ctx, id.Value, world.CurrentDate.TotalHours + 1);
        return npc;
    }

    // ---- o achado ----

    /// <summary>Quem foi buscar chegou, ou o jogador o tomou nos braços: o laço nasce ali, e ele leva a criança a pé para quem a acolher. A casa de
    /// quem o jogador conduz, se há uma, é a que ele escolhe.</summary>
    public static void Found(WorldState world, TickContext ctx, SkyFall fall, Npc finder)
    {
        var child = world.FindNpc(new NpcId(fall.Npc!.Value))!;
        Meet(world, ctx, child, finder, fall.Id, fall.Event);
        bool own = finder.ControllerId is not null && finder.Household is { } h && world.FindHousehold(h) is { IsHomeless: false };
        if ((own ? (finder, "afeto") : OrphanCareSystem.CaregiverFor(world, child)) is var (caregiver, bond))
        {
            Landings.Carry(world, ctx, fall, finder, caregiver, bond);
            return;
        }
        // ninguém a acolhe hoje: vai com quem a achou até a povoação e segue na conta diária dos órfãos
        Landings.Close(world, fall);
        child.MoveTo(LivingWorld.Simulation.Cities.ArrivalSpot.For(world, child).Cell, ctx.CurrentTick);
        Settled(world, ctx, fall, child, finder);
    }

    /// <summary>O primeiro encontro, uma vez: o registro e o laço dos dois.</summary>
    private static long Meet(WorldState world, TickContext ctx, Npc npc, Npc finder, string voyage, long? fell)
    {
        var s = Of(world, npc)!;
        if (s.FoundEvent > 0) return s.FoundEvent;
        long found = ctx.LogEvent(WorldEventKind.StrangerFound, $"{npc.Id.Value}|{finder.Id.Value}|{voyage}|{Num(npc.AgeYears(world.CurrentDate))}", Source, fell);
        var all = world.SkyBook().Strangers!;
        all[all.IndexOf(s)] = s with { FoundEvent = found };
        if (finder != npc)
            foreach (var key in new[] { new RelationshipKey(npc.Id, finder.Id), new RelationshipKey(finder.Id, npc.Id) })
                world.GetOrCreateRelationship(key, ctx.CurrentTick).Shift(RelationshipAxis.Affection, world.CosmosRules!.Events.Flight.RescueBond);
        return found;
    }

    /// <summary>Chegou à casa com ela: entra, e quem ia criá-la a cria. Se quem ia já não pode, escolhe-se outro.</summary>
    public static void Deliver(WorldState world, TickContext ctx, SkyFall fall, Npc finder)
    {
        var child = world.FindNpc(new NpcId(fall.Npc!.Value))!;
        child.MoveTo(finder.CurrentLocation, ctx.CurrentTick);
        if (world.FindNpc(new NpcId(fall.Caregiver!.Value)) is not { IsAlive: true, Household: { } home } caregiver || home.Value != fall.House)
        {
            Found(world, ctx, fall, finder);
            return;
        }
        Landings.Close(world, fall);
        OrphanCareSystem.Move(world, ctx, child, caregiver, fall.Bond!, detach: true);
        Settled(world, ctx, fall, child, finder);
    }

    private static void Settled(WorldState world, TickContext ctx, SkyFall fall, Npc child, Npc finder)
    {
        child.SetCurrentActionAtMs(ActionType.Idle, ctx.CurrentMs);
        LivingWorld.Simulation.Extraordinary.Realtime.PowerArrivals.OnStranger(world, ctx, fall.Id, child, finder, Of(world, child)!.FoundEvent);
        NpcWakeScheduler.ScheduleWake(world, ctx, child.Id.Value, world.CurrentDate.TotalHours + 1);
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
