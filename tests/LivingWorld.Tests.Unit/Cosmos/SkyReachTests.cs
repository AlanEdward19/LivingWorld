using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.Fauna;
using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Cosmos;

/// <summary>#739: o que faltava ao céu alcançar: a oficina e o prédio público, a mata e os bichos, a safra do mundo sem tempo diário, e a radiação de uma supernova perto. Sempre contra o
/// mesmo mundo sem aquilo, em dez sementes.</summary>
public sealed class SkyReachTests
{
    public static TheoryData<ulong> Seeds => [.. Enumerable.Range(1, 10).Select(s => (ulong)s)];

    private sealed class Log : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
        public int Count(WorldEventKind kind) => Events.Count(e => e.Kind == kind);
    }

    private static readonly CosmosEventRules Quiet = new()
    {
        Eclipses = false,
        Impacts = new ImpactRules { PerYearAbove1Kt = 0 },
        Storms = new SolarStormRules { PerYear = 0 },
        Supernovae = new SupernovaRules { PerCentury = 0 },
        Ends = new WorldEndRules { PerCentury = 0 },
    };

    private static CosmosRules Falling(double meters, double kmNorth) => new()
    {
        Home = new HomeSystemRules { Bodies = [] },
        Events = Quiet with { Impacts = Quiet.Impacts with { Declared = [new() { Id = "rock", AtDay = 2, Lat = 51.8 + kmNorth / 111.2, Lon = 0, DiameterM = meters, VelocityKmS = 20 }] } },
    };

    /// <summary>Uma estrela de quinze sóis a <paramref name="lightYears"/>, que explodiu no dia 0.</summary>
    private static CosmosRules Dying(double lightYears, NovaRadiation? radiation = null)
    {
        var home = CosmosFixtures.Of(new CosmosRules { Home = new HomeSystemRules { Bodies = [] }, Events = Quiet }).Home.Star.PosLy;
        return new CosmosRules
        {
            Home = new HomeSystemRules { Bodies = [] },
            Systems = [new DeclaredSystem { Id = "neighbor", PositionLy = [home.X + lightYears, home.Y, home.Z], Star = new StarSpec { MassSolar = 15, AgeGyr = 0.01 }, Bodies = [] }],
            Events = Quiet with
            {
                Ends = new WorldEndRules { PerCentury = 0, Declared = [new() { Id = "boom", Target = "neighbor", Cause = WorldEndCause.Supernova, AtDay = 0 }] },
                Supernovae = Quiet.Supernovae with { Radiation = radiation },
            },
        };
    }

    private static (WorldState World, WorldClock Clock, Log Log) Village(CosmosRules cosmos, ulong seed, bool fire = true, ClimateRules? climate = null)
    {
        var log = new Log();
        var (world, _) = ScenarioRunner.Create(seed: seed, initialPopulation: 40, historyRules: HistoryRules.Default, climateRules: climate);
        world.UseCosmos(cosmos);
        if (fire) world.UseFire(new FireRules { Causes = [] });
        return (world, new WorldClock(ScenarioRunner.DefaultSystems(), sink: log), log);
    }

    private static int Trees(WorldState world)
    {
        int standing = 0;
        for (int y = 0; y < world.Map.Height; y++)
            for (int x = 0; x < world.Map.Width; x++)
                if (new CellCoord(x, y) is var cell && PlayerNature.TreeAt(world, cell) is not null && PlayerNature.Left(world, cell, world.CurrentDate.TotalMilliseconds) > 0) standing++;
        return standing;
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void The_blast_wrecks_workshops_and_levels_the_woods_and_the_animals(ulong seed)
    {
        var hit = Village(Falling(400, 60), seed);
        var safe = Village(new CosmosRules { Home = new HomeSystemRules { Bodies = [] }, Events = Quiet }, seed);
        foreach (var v in new[] { hit, safe })
        {
            for (int i = 0; i < 12; i++) v.World.AddAnimal(new Animal(new AnimalId(9000 + i), "rabbit", ScenarioRunner.DefaultVillageLocation, true, null, LazyNeed.Initial(80, 0, 0)));
            v.Clock.Run(v.World, 24 * 3);
        }

        var wrecked = hit.Log.Events.Where(e => e.Kind == WorldEventKind.BuildingWrecked).ToList();
        Assert.NotEmpty(wrecked);
        long impact = hit.Log.Events.Single(e => e.Kind == WorldEventKind.AsteroidImpact).EventId;
        Assert.All(wrecked, e => Assert.Equal(impact, e.CauseEventId));
        foreach (long id in wrecked.Select(e => long.Parse(e.Payload.Split('|')[1])))
        {
            Assert.NotNull(hit.World.FindBuilding(new(id))); // continua no lugar, em ruína
            foreach (var shop in hit.World.Workplaces.Where(w => w.Building?.Value == id))
            {
                Assert.Equal(0, Fires.OutputFactor(hit.World, shop));
                Assert.Equal(safe.World.Workplaces.Single(w => w.Id == shop.Id).Location, shop.Location);
            }
        }

        Assert.True(Trees(hit.World) < Trees(safe.World), "a mata caiu");
        Assert.True(hit.World.Fauna.Count(a => a.IsAlive) < safe.World.Fauna.Count(a => a.IsAlive), "bichos morreram");
        Assert.Equal(0, safe.Log.Count(WorldEventKind.BuildingWrecked));
        Assert.Equal(WorldSnapshot.CanonicalHash(hit.World), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(hit.World))));
    }

    [Fact]
    public void Who_works_there_puts_the_workshop_back_on_its_feet_and_keeps_the_job()
    {
        // só a onda, sem matar: a gente fica para consertar
        var rules = Falling(400, 60);
        var effects = rules.Events.Impacts.Effects with { DeathsByPressure = [new(1000, 0)], DeathsByHeat = [new(1e6, 0)], FiresByHeat = [new(1e6, 0)] };
        var v = Village(rules with { Events = rules.Events with { Impacts = rules.Events.Impacts with { Effects = effects } } }, 3);
        v.Clock.Run(v.World, 24 * 3);
        var shops = v.World.Workplaces.Where(w => w.Employees.Count > 0 && w.Building is { } b && v.World.Fire!.DamageOf(b.Value) > 0).ToList();
        Assert.NotEmpty(shops);
        for (int d = 0; d < 400 && v.World.Fire!.Damage.Count > 0; d++) v.Clock.Run(v.World, 24);
        Assert.Contains(shops, w => Fires.OutputFactor(v.World, w) == 1 && w.Employees.Count > 0);
    }

    [Fact]
    public void Without_the_fire_block_the_workshop_stays_up()
    {
        var v = Village(Falling(400, 60), 1, fire: false);
        v.Clock.Run(v.World, 24 * 3);
        Assert.Equal(1, v.Log.Count(WorldEventKind.AsteroidImpact));
        Assert.Equal(0, v.Log.Count(WorldEventKind.BuildingWrecked));
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void The_dust_takes_the_harvest_where_the_daily_weather_is_off_and_the_draw_of_the_year_stays(ulong seed)
    {
        var climate = new ClimateRules(true, 600, 1300, StdDevMilli: 120, Persistence: 0.5, SharedShare: 0.5);
        var cold = Village(Falling(800, 9000), seed, climate: climate);
        var clear = Village(new CosmosRules { Home = new HomeSystemRules { Bodies = [] }, Events = Quiet }, seed, climate: climate);
        foreach (var v in new[] { cold, clear }) v.Clock.Run(v.World, 24 * 3);
        long year = clear.World.ClimateYearOf(clear.World.CurrentDate.TotalHours);
        foreach (var region in clear.World.Map.Regions)
        {
            Assert.Equal(clear.World.DrawnClimateMilli(region.Id, year), cold.World.DrawnClimateMilli(region.Id, year));
            Assert.True(cold.World.ClimateFactorMilli(region.Id, year + 1) < 950, "o ano seguinte ainda é de poeira");
            Assert.Equal(1000, clear.World.ClimateFactorMilli(region.Id, year + 1));
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void A_supernova_next_door_kills_for_years_and_thins_the_harvest(ulong seed)
    {
        var near = Village(Dying(0.02), seed); // uma semana de luz: longe do real, para a luz chegar logo
        var off = Village(Dying(0.02, new NovaRadiation { OzoneLoss = 0 }), seed);
        foreach (var v in new[] { near, off }) v.Clock.Run(v.World, 24 * 365);
        Assert.Contains(near.Log.Events, e => e.Kind == WorldEventKind.Death && e.Payload.EndsWith("|radiacao", StringComparison.Ordinal));
        Assert.DoesNotContain(off.Log.Events, e => e.Payload.EndsWith("|radiacao", StringComparison.Ordinal));
        Assert.True(near.World.OzoneMissing(near.World.CurrentDate.TotalMilliseconds) > 0.5);
        var body = near.World.Npcs.First(n => n.IsAlive);
        Assert.Contains(LivingWorld.Simulation.Players.BodyPeril.Of(near.World, body) ?? [], d => d is { Id: "radiation", Early: false }); // quem joga é avisado antes de morrer disso
        long tick = near.World.CurrentDate.TotalHours;
        Assert.True(near.World.ClimateFactorAt(new CellCoord(1, 1), tick) < off.World.ClimateFactorAt(new CellCoord(1, 1), tick) * 0.8);
        Assert.Null(off.World.Sky!.Ozone);
        Assert.DoesNotContain(LivingWorld.Simulation.Players.BodyPeril.Of(off.World, off.World.Npcs.First(n => n.IsAlive)) ?? [], d => d.Id == "radiation");
        Assert.Equal(WorldSnapshot.CanonicalHash(near.World), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(near.World))));
    }

    [Fact]
    public void The_dose_falls_with_the_distance_and_the_ozone_heals()
    {
        var usual = NovaRadiation.Usual;
        Assert.Equal(0.47, usual.LossAt(26), 6);
        Assert.True(usual.LossAt(10) > usual.LossAt(26) && usual.LossAt(100) is > 0 and < 0.05);
        Assert.Equal(0, usual.LossAt(300));
        Assert.True(usual.LossAfter(0.47, 1800) < 0.18);
        var bad = Quiet with { Supernovae = Quiet.Supernovae with { Radiation = new NovaRadiation { HarvestLoss = 2 } } };
        Assert.Contains("Events.Supernovae.Radiation.HarvestLoss", CosmosValidation.Validate(new CosmosRules { Events = bad }));
    }
}
