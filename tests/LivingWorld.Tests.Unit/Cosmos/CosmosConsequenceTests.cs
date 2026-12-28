using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cosmos;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Cosmos.CosmosFixtures;

namespace LivingWorld.Tests.Unit.Cosmos;

/// <summary>#688: o que vem do céu muda o mundo pelos sistemas que já existem: morte, moradia, comida, clima, psique e luz elétrica.</summary>
public sealed class CosmosConsequenceTests
{
    private const double Lat = 51.8; // a latitude do tempo padrão; longitude 0

    private sealed class Log : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    /// <summary>Um universo calmo: nada sorteado, só o que o teste declara.</summary>
    private static CosmosRules Calm(Func<CosmosEventRules, CosmosEventRules>? change = null)
    {
        var quiet = new CosmosEventRules
        {
            Eclipses = false,
            Impacts = new ImpactRules { PerYearAbove1Kt = 0 },
            Storms = new SolarStormRules { PerYear = 0 },
            Supernovae = new SupernovaRules { PerCentury = 0 },
            Ends = new WorldEndRules { PerCentury = 0 },
        };
        return new CosmosRules { Home = new HomeSystemRules { Bodies = [] }, Events = change?.Invoke(quiet) ?? quiet };
    }

    private static CosmosRules Falling(double meters, double kmNorth, double day = 20, double warning = 0) =>
        Calm(e => e with { Impacts = e.Impacts with { Declared = [new() { Id = "rock", AtDay = day, Lat = Lat + kmNorth / 111.2, Lon = 0, DiameterM = meters, VelocityKmS = 20, WarningDays = warning }] } });

    private static (WorldState World, WorldClock Clock, Log Log) Village(CosmosRules? cosmos, ulong seed = 7, int people = 40)
    {
        var log = new Log();
        var (world, _) = ScenarioRunner.Create(seed: seed, initialPopulation: people, historyRules: HistoryRules.Default);
        world.UseCosmos(cosmos);
        return (world, new WorldClock(ScenarioRunner.DefaultSystems(), sink: log), log);
    }

    private static void Days((WorldState World, WorldClock Clock, Log Log) v, int days)
    {
        for (int h = 0; h < days * 24; h++) v.Clock.Tick(v.World);
    }

    private static bool Is(WorldEvent e, WorldEventKind kind, string payload) => e.Kind == kind && e.Payload.Contains(payload, StringComparison.Ordinal);

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    public void A_declared_impact_changes_deaths_and_climate_against_the_same_world_without_it(ulong seed)
    {
        // 400 m a 60 km: ~4.800 Mt, ~50 kPa na vila e alguns graus a menos na média do planeta
        var hit = Village(Falling(400, 60), seed);
        var safe = Village(Calm(), seed);
        Days(hit, 19);
        Days(safe, 19);
        Assert.Equal(safe.World.AliveNpcIndex.Alive.Select(n => n.Id), hit.World.AliveNpcIndex.Alive.Select(n => n.Id)); // antes, o mesmo mundo
        double cold = 0;
        for (int d = 19; d < 80; d++)
        {
            Days(hit, 1);
            Days(safe, 1);
            if (d >= 40) cold += (safe.World.Weather!.Regions[0].MeanCenti - hit.World.Weather!.Regions[0].MeanCenti) / 100.0 / 40;
        }
        int killed = hit.Log.Events.Count(e => Is(e, WorldEventKind.Death, "|impacto"));
        Assert.True(killed >= 3, $"semente {seed}: {killed} mortos pelo impacto");
        Assert.True(hit.World.AliveNpcIndex.Alive.Count < safe.World.AliveNpcIndex.Alive.Count, $"semente {seed}: {hit.World.AliveNpcIndex.Alive.Count} contra {safe.World.AliveNpcIndex.Alive.Count} vivos");
        Assert.True(cold > 1, $"semente {seed}: só {cold:0.00} °C a menos");
        Assert.DoesNotContain(safe.Log.Events, e => e.Kind is WorldEventKind.AsteroidImpact or WorldEventKind.HouseDestroyed);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_blast_brings_houses_down_and_the_families_find_a_roof_again()
    {
        var v = Village(Falling(400, 60));
        Days(v, 19);
        var homes = v.World.Buildings.Select(b => b.Id).ToHashSet();
        Days(v, 2);
        var fallen = v.Log.Events.Where(e => e.Kind == WorldEventKind.HouseDestroyed).ToList();
        Assert.NotEmpty(fallen);
        long impact = v.Log.Events.Single(e => e.Kind == WorldEventKind.AsteroidImpact).EventId;
        Assert.All(fallen, e => Assert.Equal(impact, e.CauseEventId));
        Assert.Equal(homes.Count - fallen.Count, v.World.Buildings.Count(b => homes.Contains(b.Id)));
        Assert.All(v.World.Households, h => Assert.True(h.Dwelling is not { } d || v.World.FindBuilding(d) is not null, "ninguém mora numa casa que caiu"));
        Assert.All(v.World.AliveNpcIndex.Alive, n => Assert.True(n.Interior is not { } i || v.World.FindBuilding(i.Building) is not null, "ninguém está dentro de uma casa que caiu"));
        Assert.Contains(v.World.AliveNpcIndex.Alive, n => n.Psyche?.Memories.Any(m => m.Kind == LifeEventKind.SkyStruck) == true);

        int homeless = v.World.Households.Count(h => h is { IsHomeless: true, IsEmpty: false });
        Assert.True(homeless > 0);
        Days(v, 240);
        Assert.True(v.World.Households.Count(h => h is { IsHomeless: true, IsEmpty: false }) < homeless, "a cidade reabriga quem perdeu a casa");
        string saved = WorldSnapshot.Serialize(v.World);
        Assert.Equal(WorldSnapshot.CanonicalHash(v.World), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(saved)));
    }

    /// <summary>#210: a casa que o calor alcança e a onda de choque poupa pega fogo no motor do incêndio (dá para fugir e apagar); sem o bloco <c>Fire</c>, some na hora.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_heat_of_the_impact_sets_houses_on_fire_when_the_world_has_fire(bool burns)
    {
        var rules = Falling(400, 60, day: 2);
        var effects = rules.Events.Impacts.Effects with { HousesByPressure = [new(1000, 0), new(2000, 1)], FiresByHeat = [new(0, 1), new(1, 1)] }; // só o calor
        var v = Village(rules with { Events = rules.Events with { Impacts = rules.Events.Impacts with { Effects = effects } } });
        if (burns) v.World.UseFire(new LivingWorld.Domain.Fire.FireRules { Causes = [new("impacto", LivingWorld.Domain.Fire.FireCause.External, 0, 700)] });
        Days(v, 3);
        long impact = v.Log.Events.Single(e => e.Kind == WorldEventKind.AsteroidImpact).EventId;
        var lit = v.Log.Events.Where(e => Is(e, WorldEventKind.FireStarted, "|impacto|")).ToList();
        Assert.Equal(burns, lit.Count > 0);
        Assert.All(lit, e => Assert.Equal(impact, e.CauseEventId));
        Assert.Equal(!burns, v.Log.Events.Any(e => e.Kind == WorldEventKind.HouseDestroyed));
    }

    [Fact]
    public void A_far_or_small_rock_does_nothing_and_a_big_one_far_away_only_chills_the_air()
    {
        var small = Village(Falling(20, 5000, day: 2));
        var big = Village(Falling(800, 9000, day: 2));
        Days(small, 4);
        Days(big, 4);
        Assert.DoesNotContain(small.Log.Events, e => e.Kind == WorldEventKind.AsteroidImpact);
        Assert.Null(small.World.Sky!.Dust);
        Assert.Contains(big.Log.Events, e => e.Kind == WorldEventKind.AsteroidImpact);
        Assert.DoesNotContain(big.Log.Events, e => Is(e, WorldEventKind.Death, "|impacto") || e.Kind == WorldEventKind.HouseDestroyed);
        long later = big.World.CurrentDate.TotalMilliseconds + 60 * Day;
        Assert.True(big.World.DustCoolingC(later) > 2);
        Assert.True(big.World.DustCoolingC(later + 3000 * Day) < 0.1);
    }

    [Fact]
    public void People_fear_the_eclipse_they_can_see_and_less_when_they_can_explain_it()
    {
        // o primeiro eclipse que escurece o lugar do mundo; o mundo começa sem outro sinal no céu
        var rules = SolarRules();
        rules = rules with { Events = Calm().Events with { Eclipses = true, Showers = new() { FromComets = false } } };
        var probe = Village(rules).World.Cosmos!;
        var seen = probe.Events.Window(0, 200 * 365 * Day, k => k == CosmosEventKind.SolarEclipse)
            .Select(e => Eclipses.SeenFrom(probe.Home, probe.World, e, Lat, 0)).First(s => s.Covered >= 0.9);

        double Fear(CosmosRules r)
        {
            var v = Village(r, people: 20);
            // sem viver os anos até lá: o sistema aplica o sinal pelo mesmo caminho do dia
            var e = probe.Events.Window(seen.AtMs, seen.AtMs + 1, k => k == CosmosEventKind.SolarEclipse).Single();
            var ctx = new LivingWorld.Simulation.Scheduling.TickContext(v.World, v.World.Rng, v.World.Scheduler, v.Log);
            new CosmosSystem().HandleEvent(v.World, ctx, new LivingWorld.Simulation.Scheduling.ScheduledEvent(1, 0, CosmosSystem.SystemName, $"sign|SolarEclipse|{e.StartMs}|{e.Id}|1"));
            Assert.Contains(v.Log.Events, x => x.Kind == WorldEventKind.SkySign);
            return v.World.AliveNpcIndex.Alive.Sum(n => n.Psyche?.Memories.Where(m => m.Kind == LifeEventKind.SkySign).Sum(m => m.Salience) ?? 0);
        }

        double afraid = Fear(rules);
        Assert.True(afraid > 0);
        Assert.True(Fear(rules with { Events = rules.Events with { Omens = new OmenRules { KnowledgeSkill = 0 } } }) < afraid);
    }

    [Fact]
    public void A_rock_that_falls_early_in_the_next_window_is_seen_coming_in_this_one()
    {
        // 10 km, sem aviso declarado: vê-se a olho nu ~4 dias antes; a janela acaba no dia 360 e a queda é no 362
        var v = Village(Falling(10_000, 9000, day: 362), people: 4);
        Days(v, 1);
        var date = Assert.Single(v.World.Sky!.Agenda!);
        Assert.StartsWith("sign|Impact|", date.Payload);
        Assert.InRange(date.AtMs, 355 * Day, 360 * Day);
    }

    [Fact]
    public void What_was_already_visible_when_the_sky_is_declared_is_seen_that_day()
    {
        var v = Village(null, people: 4);
        Days(v, 3);
        v.World.UseCosmos(Falling(800, 9000, day: 9, warning: 8));
        Days(v, 2);
        Assert.Single(v.Log.Events, e => Is(e, WorldEventKind.SkySign, "|Impact|"));
    }

    [Fact]
    public void Only_what_is_seen_from_here_is_scheduled()
    {
        var rules = Calm(e => e with { Storms = new SolarStormRules { MinNt = 250, PerYear = 200 } });
        var v = Village(rules, people: 10);
        Days(v, 40);
        var signs = v.Log.Events.Where(e => e.Kind == WorldEventKind.SkySign).ToList();
        Assert.NotEmpty(signs);
        Assert.All(signs, s => Assert.True(v.World.Cosmos!.Events.Window(0, 40 * Day).Single(e => s.Payload.StartsWith(e.Id + "|", StringComparison.Ordinal)).Data.AuroraLatDeg <= Lat));
        Assert.DoesNotContain(v.Log.Events, e => e.Kind == WorldEventKind.GridFailure); // a vila não tem rede elétrica
        Assert.True(v.World.Sky!.ScannedToMs >= 360 * Day);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // uma queda marcada para daqui a um ano, com aviso só na véspera, ainda não mudou nada
    public void Present_but_calm_the_cosmos_leaves_everything_else_byte_for_byte_the_same(bool waiting)
    {
        var with = Village(waiting ? Falling(400, 60, day: 300, warning: 30) : Calm());
        var without = Village(null);
        Days(with, 45);
        Days(without, 45);
        Assert.Equal(waiting ? 2 : 0, with.World.Sky!.Agenda?.Count ?? 0);
        with.World.UseCosmos(null);
        with.World.RestoreSky(null);
        Assert.Equal(WorldSnapshot.Serialize(without.World), WorldSnapshot.Serialize(with.World));
        Assert.Equal(without.Log.Events, with.Log.Events);
    }

    [Fact]
    public void The_end_of_the_world_is_announced_and_nobody_survives()
    {
        var rules = Calm(e => e with { Ends = e.Ends with { Declared = [new() { Id = "last", Target = "home_world", Cause = WorldEndCause.GiantImpact, ImpactorMassKg = 6e23, AtDay = 6, WarningDays = 4 }] } });
        var v = Village(rules, people: 12);
        Assert.Null(WorldEnds.Error(v.World.Cosmos!));
        Days(v, 5);
        Assert.Single(v.Log.Events, e => Is(e, WorldEventKind.SkySign, "end-last|WorldEnd"));
        Assert.NotEmpty(v.World.AliveNpcIndex.Alive);
        Days(v, 3);
        Assert.Empty(v.World.AliveNpcIndex.Alive);
        Assert.Single(v.Log.Events, e => e.Kind == WorldEventKind.WorldEnded);
    }

    [Fact]
    public void A_strong_solar_storm_turns_the_lights_off_where_there_is_a_grid()
    {
        var run = Cities.Playtest13Tests.Couple(body: false, startHour: 21);
        var world = run.World;
        world.UseCosmos(Calm(e => e with { Storms = new SolarStormRules { PerYear = 5, MinNt = 550 } }));
        long home = world.FindHousehold(run.Marina.Household!.Value)!.Dwelling!.Value.Value;
        var pieces = LivingWorld.Simulation.Objects.HomeFurniture.Of(world.FindBuilding(new(home))!, world.ObjectCatalog!);
        int lamp = pieces.ToList().FindIndex(p => p.Spot is not null && p.Id == "lamp");
        world.SetLight(home, lamp, true);
        var turnOn = world.ObjectCatalog!.Find("lamp")!.Uses!.Single(u => u.Toggle == "light:on");
        Assert.Null(LivingWorld.Simulation.Careers.CareerWork.BlockedUse(world, run.Marina, turnOn));

        var storm = world.Cosmos!.Events.Window(0, 100 * 366 * Day, k => k == CosmosEventKind.SolarStorm)[0];
        var log = new Log();
        new CosmosSystem().HandleEvent(world, new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler, log),
            new LivingWorld.Simulation.Scheduling.ScheduledEvent(1, 0, CosmosSystem.SystemName, $"storm|SolarStorm|{storm.StartMs}|{storm.Id}|0"));

        Assert.Single(log.Events, e => e.Kind == WorldEventKind.GridFailure);
        Assert.False(world.LightIsOn(home, lamp));
        Assert.Contains("tempestade solar", LivingWorld.Simulation.Careers.CareerWork.BlockedUse(world, run.Marina, turnOn));
        Assert.True(LivingWorld.Simulation.Careers.CareerWork.ServiceCut(world, run.Marina.Household!.Value.Value, "light:on")); // a geladeira para de gelar
        double hours = (world.Sky!.BlackoutUntilMs - world.CurrentDate.TotalMilliseconds) / 3_600_000.0;
        Assert.Equal(9 * Math.Pow(storm.Magnitude / 550, 2), hours, 3);
        world.SkyBook().BlackoutUntilMs = world.CurrentDate.TotalMilliseconds; // a rede voltou
        Assert.Null(LivingWorld.Simulation.Careers.CareerWork.BlockedUse(world, run.Marina, turnOn));
    }
}
