using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Fire;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Fire;

/// <summary>#210: a vila de código com o incêndio ligado e sem causa sorteada (o teste acende o que quer), já com um dia vivido.</summary>
internal sealed class FireWorlds
{
    internal sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    internal static readonly FireRules Quiet = new() { Causes = [new("cozinha", FireCause.Hearth, 0, 120), new("raio", FireCause.Lightning, 0, 200)] };

    public WorldState World { get; private set; }
    public WorldClock Clock { get; }
    public Sink Log { get; } = new();

    public FireWorlds(ulong seed = 3, FireRules? rules = null, int hours = 27, LivingRhythmRules? rhythm = null, NeedsRules? needs = null,
        LivingWorld.Domain.Cities.CityLayoutRules? layout = null, bool burns = true)
    {
        var (world, clock) = ScenarioRunner.Create(seed, needsRules: needs, cityLayout: layout, actionCatalog: rhythm is null ? null : ScenarioRunner.DefaultActionCatalog with { Rhythm = rhythm });
        World = world;
        world.UseFire(burns ? rules ?? Quiet : null);
        Clock = new WorldClock(clock.Systems, clock.MaxIterationsPerTick, Log);
        Clock.Run(world, hours);
    }

    public TickContext Ctx => new(World, World.Rng, World.Scheduler, Log);

    public void Reload() => World = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(World));

    /// <summary>#831: a cidade inteira gosta desta família (ou ninguém, com <paramref name="affection"/> negativo): só assim alguém a acolhe.</summary>
    internal static void Liked(WorldState world, LivingWorld.Domain.Population.Family.Household home, double affection = 100)
    {
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (npc.Household != home.Id)
                world.GetOrCreateRelationship(new(npc.Id, home.Head), world.CurrentDate.TotalHours).Shift(LivingWorld.Domain.Population.Family.RelationshipAxis.Affection, affection);
    }

    public void Weather(bool dry)
    {
        foreach (var r in World.Weather!.Regions)
        {
            r.Kind = dry ? Precipitation.None : Precipitation.Rain;
            r.PrecipTenths = dry ? 0 : 80;
            r.SoilPm = dry ? 0 : 900;
            r.SnowMm = 0;
            r.Storm = false;
            r.WindDecims = dry ? 120 : 20;
        }
    }

    public IEnumerable<Npc> Sleepers(long building) =>
        World.AliveNpcIndex.Alive.Where(n => n.CurrentAction == ActionType.Sleep && PlayerGround.InsideBuilding(World, n) == building);

    /// <summary>A casa com mais gente dormindo agora.</summary>
    public Building SleepingHouse() => World.Buildings.OrderByDescending(b => Sleepers(b.Id.Value).Count()).ThenBy(b => b.Id.Value).First();

    public IEnumerable<string[]> Of(WorldEventKind kind) => Log.Events.Where(e => e.Kind == kind).Select(e => e.Payload.Split('|'));
}
