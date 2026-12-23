using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cosmos;
using LivingWorld.Simulation.Scenarios;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Cosmos.CosmosFixtures;

namespace LivingWorld.Tests.Unit.Cosmos;

/// <summary>#697 (ADR-0076): alguém enviado de um mundo que acaba cai aqui, é achado e criado por uma família. Cada elo lê o de antes.</summary>
public sealed class StrangerTests(ITestOutputHelper output)
{
    private sealed class Log : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
        public WorldEvent One(WorldEventKind kind) => Assert.Single(Events, e => e.Kind == kind);
        public bool Any(WorldEventKind kind) => Events.Any(e => e.Kind == kind);
    }

    /// <summary>O cenário acelerado: um vizinho do mesmo sol, com gente que viaja, que acaba no dia 12. De lá aqui são dias.</summary>
    internal static CosmosRules Doomed(int stage = 4, bool ends = true, double massEarths = 2, Func<ExodusRules, ExodusRules>? change = null)
    {
        var exodus = new ExodusRules { PerEnd = 1, SpreadKm = 1 };
        return new CosmosRules
        {
            Home = new HomeSystemRules
            {
                Bodies = [new BodySpec
                {
                    Id = "neighbour", Kind = BodyKind.Rocky, SemiMajorAxisKm = 2.3e8, MassKg = massEarths * 5.9722e24, RadiusKm = 6371, RotationHours = 24,
                    Civilization = new Civilization("sp-far", 8e9, stage),
                }],
            },
            Events = new CosmosEventRules
            {
                Eclipses = false,
                Impacts = new ImpactRules { PerYearAbove1Kt = 0 },
                Storms = new SolarStormRules { PerYear = 0 },
                Supernovae = new SupernovaRules { PerCentury = 0 },
                Ends = new WorldEndRules
                {
                    PerCentury = 0,
                    Declared = ends ? [new WorldEndSpec { Id = "far", Target = "home_neighbour", Cause = WorldEndCause.GiantImpact, AtDay = 12, WarningDays = 8, ImpactorMassKg = 6e23 }] : [],
                },
                Exodus = change?.Invoke(exodus) ?? exodus,
            },
        };
    }

    private static (WorldState World, WorldClock Clock, Log Log) Village(CosmosRules? cosmos, ulong seed = 1)
    {
        var log = new Log();
        var (world, _) = ScenarioRunner.Create(seed: seed, initialPopulation: 40, historyRules: HistoryRules.Default with { SkeletonSignificanceThreshold = 0.4 });
        world.UseCosmos(cosmos);
        return (world, new WorldClock(ScenarioRunner.DefaultSystems(), sink: log), log);
    }

    private static void Days((WorldState World, WorldClock Clock, Log Log) v, int days)
    {
        for (int h = 0; h < days * 24; h++) v.Clock.Tick(v.World);
    }

    /// <summary>A primeira semente em que exatamente um foge: o sorteio é da semente, não do teste.</summary>
    internal static ulong SeedWithOne(CosmosRules rules) =>
        Enumerable.Range(1, 200).Select(s => (ulong)s).First(s => Of(rules, s).Events.Castaways(0, 40 * Day).Count == 1);

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_child_of_a_dying_world_falls_is_found_and_is_raised_with_every_link_on_record()
    {
        var rules = Doomed();
        ulong seed = SeedWithOne(rules);
        var v = Village(rules, seed);
        Days(v, 40);

        var ended = v.Log.One(WorldEventKind.DistantWorldEnded);
        var fell = v.Log.One(WorldEventKind.StrangerFell);
        var found = v.Log.One(WorldEventKind.StrangerFound);
        var raised = v.Log.One(WorldEventKind.StrangerRaised);
        var id = new NpcId(long.Parse(found.Payload.Split('|')[0]));
        var taken = Assert.Single(v.Log.Events, e => e.Kind == WorldEventKind.OrphanTakenIn && e.Payload.StartsWith($"{id.Value}|", StringComparison.Ordinal));
        Assert.Equal((ended.EventId, fell.EventId, found.EventId, taken.EventId), (fell.CauseEventId, found.CauseEventId, taken.CauseEventId, raised.CauseEventId));
        foreach (var kind in new[] { ended.Kind, fell.Kind, found.Kind, raised.Kind }) Assert.Contains(v.World.Facts, f => f.Kind == kind);

        var child = v.World.FindNpc(id)!;
        Assert.True(child.IsAlive);
        Assert.InRange(child.AgeYears(v.World.CurrentDate), 0, 2);
        Assert.Null(child.MotherId);
        var home = v.World.FindHousehold(child.Household!.Value)!;
        Assert.Contains(home.Members, m => m != id && v.World.FindNpc(m)!.AgeYears(v.World.CurrentDate) >= 18);
        var caregiver = v.World.FindNpc(new NpcId(long.Parse(raised.Payload.Split('|')[1])))!;
        Assert.Equal(caregiver.FamilyName, child.FamilyName);
        var origin = Assert.Single(v.World.Sky!.Strangers!);
        Assert.Equal(("home_neighbour", "sp-far"), (origin.Body, origin.Species));
        Assert.Equal(2, origin.GravityG, 1);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("nada acaba")]
    [InlineData("não viajam")]
    [InlineData("desligado")]
    public void Without_the_cause_nobody_comes(string change)
    {
        ulong seed = SeedWithOne(Doomed());
        var v = Village(change switch
        {
            "nada acaba" => Doomed(ends: false),
            "não viajam" => Doomed(stage: 3),
            _ => Doomed(change: e => e with { PerEnd = 0 }),
        }, seed);
        Days(v, 40);
        Assert.False(v.Log.Any(WorldEventKind.StrangerFell));
        Assert.Null(v.World.Sky!.Strangers);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("unseen")]
    [InlineData("late")]
    public void Nobody_is_raised_when_nobody_gets_there(string why)
    {
        var rules = Doomed(change: e => why == "unseen" ? e with { SeenKm = 0 } : e with { SurvivalHours = 0 });
        var v = Village(rules, SeedWithOne(rules));
        Days(v, 40);
        Assert.EndsWith(why, v.Log.One(WorldEventKind.StrangerLost).Payload);
        Assert.False(v.Log.Any(WorldEventKind.StrangerFound));
    }

    /// <summary>A mesma pessoa, de um mundo com o dobro da gravidade: mais músculo e menos altura, pelos expoentes do dado, e assim fica depois
    /// de um ano crescendo aqui.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void The_body_is_made_for_the_gravity_it_came_from()
    {
        ulong seed = SeedWithOne(Doomed());
        (Npc Child, WorldState World) Raise(double earths)
        {
            var v = Village(Doomed(massEarths: earths), seed);
            Days(v, 400);
            return (v.World.FindNpc(new NpcId(Assert.Single(v.World.Sky!.Strangers!).Npc))!, v.World);
        }
        var (light, _) = Raise(1);
        var (heavy, world) = Raise(2);
        Assert.Equal((light.Id, light.Sex, light.StatureGene), (heavy.Id, heavy.Sex, heavy.StatureGene));
        Assert.Equal(Math.Pow(2, -0.1), heavy.AdultHeight / light.AdultHeight, 2);
        Assert.InRange(heavy.MuscleMass / heavy.Weight / (light.MuscleMass / light.Weight), 1.3, 1.5); // 2^0,5 = 1,41
        Assert.True(heavy.IsAlive && heavy.Height > 0.6, $"{heavy.Height:0.00} m");

        var here = world.AliveNpcIndex.Alive.First(n => n.Sex != heavy.Sex);
        Assert.Equal((1.0, 0.0, 1.0), (Strangers.Fertility(world, here, here), Strangers.Fertility(world, heavy, here), Strangers.Fertility(world, heavy, heavy)));
        var (mother, father) = heavy.Sex == Sex.Female ? (heavy, here) : (here, heavy);
        var baby = new NpcId(world.NextNpcId);
        Strangers.OnBirth(world, baby, mother, father);
        var half = world.Sky!.Strangers![^1];
        Assert.Equal((baby.Value, "sp-far", 0L), (half.Npc, half.Species, half.FoundEvent));
        Assert.Equal(1.5, half.GravityG, 2); // metade de cada um

        string saved = WorldSnapshot.Serialize(world);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(saved)));
        var binary = LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(world, out _));
        Assert.Equal(world.Sky.Strangers, binary.Sky!.Strangers); // o formato dos saves
    }

    /// <summary>O mundo como o jogador cria pelo menu, sem pacote nem dado do teste: a semente 692 é uma em que a chegada é no primeiro mês.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void It_happens_in_a_world_made_from_the_menu()
    {
        var (world, clock) = LivingWorld.Tests.Shared.Cities.MenuWorlds.Load("vila-pequena", 692);
        clock.Run(world, 40 * 24);
        WorldEventKind[] links = [WorldEventKind.DistantWorldEnded, WorldEventKind.StrangerFell, WorldEventKind.StrangerFound, WorldEventKind.StrangerRaised];
        Assert.Equal(links, world.Facts.Where(f => links.Contains(f.Kind)).OrderBy(f => f.Id.Value).Select(f => f.Kind));
        var stranger = Assert.Single(world.Sky!.Strangers!);
        var child = world.FindNpc(new NpcId(stranger.Npc))!;
        Assert.True(child.IsAlive);
        Assert.NotNull(child.Household);
        Assert.True(stranger.GravityG > 1.5, $"{stranger.GravityG:0.00} g");
    }

    /// <summary>O mundo salvo antes de o bloco existir segue como era: a mesma semente do menu, sem o bloco, não recebe ninguém.</summary>
    [Fact]
    public void Without_the_block_nobody_comes()
    {
        var (world, _) = LivingWorld.Tests.Shared.Cities.MenuWorlds.Load("vila-pequena", 692);
        var rules = world.CosmosRules!;
        Assert.NotEmpty(Of(rules, 692).Events.Castaways(0, 40 * Day));
        Assert.Empty(Of(rules with { Events = rules.Events with { Exodus = null } }, 692).Events.Castaways(0, 40 * Day));
    }

    /// <summary>Enquanto ninguém chega, ter a regra ligada não muda a vida de ninguém.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Until_someone_comes_the_world_is_the_same()
    {
        ulong seed = SeedWithOne(Doomed());
        var on = Village(Doomed(), seed);
        var off = Village(Doomed(change: e => e with { PerEnd = 0 }), seed);
        long arrives = Of(Doomed(), seed).Events.Castaways(0, 40 * Day)[0].Voyage.ArriveMs;
        int before = (int)(arrives / Day) - 1;
        Days(on, before);
        Days(off, before);
        string Life(WorldState w) => string.Join(';', w.Npcs.Select(n => $"{n.Id.Value},{n.CurrentLocation},{n.Weight},{n.Wallet.Amount},{n.Health}"));
        Assert.Equal(Life(off.World), Life(on.World));
        Days(on, 10);
        Days(off, 10);
        Assert.NotEqual(WorldSnapshot.CanonicalHash(off.World), WorldSnapshot.CanonicalHash(on.World));
        Assert.Equal(off.World.Npcs.Count + 1, on.World.Npcs.Count);
    }

    [Fact]
    public void The_sky_lists_who_is_coming_and_the_same_window_gives_the_same_answer()
    {
        var rules = Doomed();
        ulong seed = SeedWithOne(rules);
        var events = Of(rules, seed).Events;
        var who = Assert.Single(events.Castaways(0, 40 * Day));
        var arrival = Assert.Single(events.Window(0, 40 * Day, k => k == CosmosEventKind.Arrival));
        Assert.Equal(("home_neighbour", "giantImpact", who.Voyage.ArriveMs), (arrival.Data.SourceId, arrival.Data.Type, arrival.StartMs));
        Assert.Null(arrival.Lat); // onde cai depende de onde houver gente no dia
        Assert.InRange(who.Voyage.DepartMs, 4 * Day, 12 * Day); // entre o aviso e o fim
        Assert.True(who.Voyage.ArriveMs > who.Voyage.DepartMs);
        Assert.Equal(who, Of(rules, seed).Events.Castaways(0, 40 * Day)[0] with { End = who.End, From = who.From, People = who.People });
        Assert.Single(events.Castaways(who.Voyage.ArriveMs, who.Voyage.ArriveMs + 1));
        Assert.Empty(events.Castaways(who.Voyage.ArriveMs + 1, 40 * Day));
    }

    [Theory]
    [InlineData("{\"PerEnd\":-1}", "Events.Exodus.PerEnd")]
    [InlineData("{\"AgeYears\":{\"Min\":5,\"Max\":2}}", "Events.Exodus.AgeYears")]
    [InlineData("{\"SearchKmPerHour\":0}", "Events.Exodus.SearchKmPerHour")]
    [InlineData("{\"Interfertility\":2}", "Events.Exodus.Interfertility")]
    public void Bad_data_is_refused_with_the_field(string exodus, string field)
    {
        var loaded = CosmosScenarioBlock.Load($"{{\"Cosmos\":{{\"Events\":{{\"Exodus\":{exodus}}}}}}}");
        Assert.False(loaded.IsSuccess);
        Assert.Contains(field, loaded.Error);
    }

    [Fact]
    public void How_often_it_happens_in_normal_worlds()
    {
        const long century = 36525L * Day;
        var rules = new CosmosRules { Events = new() { Exodus = new() } };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        int worlds = 0, people = 0;
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var found = new CosmosWorld(rules, seed, PlanetRules.Earth, PlanetAstronomy.Calendar(PlanetRules.Earth)).Events.Castaways(0, century);
            if (found.Count > 0) worlds++;
            people += found.Count;
            foreach (var c in found) output.WriteLine($"{seed}: {c.Id} {c.Voyage.DistanceLy:0} al, {c.Voyage.ShipYears:0.0} anos a bordo, {c.From.GravityMs2:0.0} m/s2, chega no ano {c.Voyage.ArriveMs / Voyage.YearMs:0.0} com {c.ArriveAgeYears:0.0}");
        }
        output.WriteLine($"{people} em {worlds} de 20 mundos; {watch.ElapsedMilliseconds / 20.0:0.0} ms por mundo");
        Assert.InRange(worlds, 1, 10); // raro, não impossível
    }
}
