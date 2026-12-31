using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cosmos;
using LivingWorld.Simulation.Extraordinary.Inheritance;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Cosmos;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>#697 (ADR-0076): o poder que chega a alguém por uma cadeia de causas do mundo: a pedra que cai e altera quem fica perto, o objeto que alguém
/// faz dela, o que vem com quem fugiu de outro mundo, o corpo feito para outro planeta e o esforço de anos. Tudo sai do dado passado aqui.</summary>
public sealed class PowerArrivalTests
{
    private const string Sensitive = "\"Genetics\": { \"Mode\": \"Dominant\", \"AlleleFrequency\": 0.4, \"Penetrance\": 0, \"TriggerRequiresGenotype\": true }";
    private const string Pebble = "[{ \"Shape\": \"Sphere\", \"LengthMm\": 90, \"WidthMm\": 90, \"HeightMm\": 90, \"Material\": 5 }]";
    private const string Hoop = "[{ \"Shape\": \"Cylinder\", \"LengthMm\": 8, \"WidthMm\": 70, \"HeightMm\": 70, \"WallMm\": 5, \"Material\": 5 }]";

    private static readonly string Powers = string.Join(", ", Power("sentido", "\"attribute.reaction-speed:1.5\"", "Passive", extra: Sensitive),
        Power("aro", "\"attribute.strength:3\"", "Passive"), Power("corpo", "\"body.native:origin\"", "Passive"), Power("mestre", "\"attribute.strength:2\"", "Passive", extra: Sensitive));

    private static string Rock(double perKm2Year = 1, double radiusM = 500) => FormattableString.Invariant($$"""
        "Emitters": [{ "Id": "pedra", "Type": "brilho", "Source": "artifact:pedra", "RadiusM": {{radiusM}}, "DosePerHour": 1 }],
        "Exposures": [{ "Type": "brilho", "Threshold": 48, "Powers": ["sentido"] }],
        "Artifacts": [
          { "Id": "pedra", "Parts": {{Pebble}}, "LifeHours": 900000, "Arrival": { "From": "fall", "PerKm2Year": {{perKm2Year}}, "SeenKm": 1 } },
          { "Id": "aro", "Parts": {{Hoop}}, "Powers": ["aro"], "LifeHours": 900000, "Arrival": { "From": "made:pedra", "Skill": 7, "Hours": 240 } }]
        """);

    private static readonly CosmosRules Quiet = StrangerTests.Doomed(ends: false);

    private static CosmosRules Stones(double perYear) => Quiet with { Events = Quiet.Events with { Impacts = new ImpactRules { PerYearAbove1Kt = perYear, MinEnergyMt = 1e7 } } };

    private static (WorldState World, WorldClock Clock, AllEvents Sink) Village(string origins, CosmosRules? cosmos, ulong seed = 3)
    {
        var data = Load(Powers, $"\"Origins\": {{ {origins} }}");
        var (world, _) = ScenarioRunner.Create(seed, 40, extraordinary: data, historyRules: HistoryRules.Default with { SkeletonSignificanceThreshold = 0.4 });
        world.UseCosmos(cosmos);
        var sink = new AllEvents();
        return (world, new WorldClock(ScenarioRunner.DefaultSystems(extraordinary: data), sink: sink), sink);
    }

    private static List<WorldEvent> Of(AllEvents sink, WorldEventKind kind) => sink.Events.Where(e => e.Kind == kind).ToList();

    private static bool Has(WorldState world, Npc npc, string power) => world.CarrierOf(npc.Id)?.PowerIds.Contains(power) == true;

    /// <summary>Com muitas pedras por ano (13,7 por dia em média em 3 km²), a primeira cai logo; o teste segue essa.</summary>
    private static readonly CosmosRules Hail = Stones(new ImpactRules().PerYearAbove1Kt * 100);

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_rock_falls_is_found_changes_who_lives_near_and_becomes_an_object_with_every_link_on_record()
    {
        var (world, clock, sink) = Village(Rock(), Hail);
        clock.Run(world, 24 * 30);

        var found = Of(sink, WorldEventKind.RelicFound)[0];
        var fell = sink.Events.Single(e => e.EventId == found.CauseEventId);
        Assert.Equal(WorldEventKind.RelicFell, fell.Kind);
        Assert.True(found.Tick > fell.Tick);

        var changed = Of(sink, WorldEventKind.PowerAwakened);
        Assert.NotEmpty(changed);
        var arrivals = Of(sink, WorldEventKind.RelicFound).Select(e => (long?)e.EventId).ToHashSet();
        foreach (var e in changed)
        {
            Assert.EndsWith("|sentido|exposure:brilho", e.Payload);
            Assert.Contains(e.CauseEventId, arrivals);
            Assert.True(e.Tick - found.Tick >= 24, "a dose leva tempo");
            Assert.True(PowerGeneticsMechanic.HasAffectedGenotype(world, world.FindNpc(new NpcId(long.Parse(e.Payload.Split('|')[0])))!, PowerGenome.Find(world, "sentido")!));
        }
        Assert.True(changed.Count < world.Npcs.Count, "nem todo mundo tem a genética");

        var made = Of(sink, WorldEventKind.RelicMade)[0];
        Assert.Contains(made.CauseEventId, arrivals);
        var worn = sink.Events.First(e => e.Kind == WorldEventKind.ExtraordinaryAcquired && e.Payload.EndsWith("|aro|artifact:aro", StringComparison.Ordinal));
        Assert.Contains(worn.CauseEventId, Of(sink, WorldEventKind.RelicMade).Select(e => (long?)e.EventId));
        long maker = long.Parse(made.Payload.Split('|')[0]);
        Assert.Contains(world.Invention!.Designs, d => d.InventorId == maker);
        foreach (var kind in new[] { WorldEventKind.RelicFell, WorldEventKind.RelicFound, WorldEventKind.PowerAwakened, WorldEventKind.RelicMade }) Assert.Contains(world.Facts, f => f.Kind == kind);

        var copy = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(copy));
        Assert.Equal(world.PowerOrigins!.Artifacts.Select(a => a.Event), copy.PowerOrigins!.Artifacts.Select(a => a.Event));
        var binary = LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(world, out _));
        Assert.Equal(world.PowerOrigins.Artifacts.Select(a => a.Event), binary.PowerOrigins!.Artifacts.Select(a => a.Event));
    }

    /// <summary>#904: quem olha o céu lê a queda pelo menos um dia antes, com o lugar certo, e depois o objeto no chão até alguém o levar.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void The_fall_is_known_a_day_before_and_leaves_the_object_on_the_ground()
    {
        var (world, clock, sink) = Village(Rock(perKm2Year: 0.05), Hail);
        CosmosEvent? Next(long? at = null) => Landings.Window(world, at ?? world.CurrentDate.TotalMilliseconds, long.MaxValue / 4, k => k == CosmosEventKind.Fall).FirstOrDefault();
        for (int h = 0; h < 24 * 60 && Next() is null; h++) clock.Tick(world);
        var coming = Next()!;
        Assert.True(coming.StartMs - world.CurrentDate.TotalMilliseconds >= 23 * WorldMillis.PerHour);
        Assert.Null(coming.Data.LeavingId);
        Assert.InRange(coming.Data.DiameterM!.Value, 0.089, 0.091);
        Assert.InRange(coming.Data.CraterKm!.Value * 1000, 0.3, 1.5); // a pedra de 9 cm, à velocidade limite, abre uma cova de um passo
        Assert.InRange(coming.Data.EntryAzimuthDeg!.Value, 0, 360);
        Assert.InRange(coming.Data.EntryAltitudeDeg!.Value, 0, 90);

        for (int h = 0; h < 72 && Of(sink, WorldEventKind.RelicFell).Count == 0; h++) clock.Tick(world);
        var fell = Of(sink, WorldEventKind.RelicFell)[0].Payload.Split('|');
        var fall = world.Sky!.Falls!.Single(f => f.Id == coming.Id);
        Assert.Equal([fell[2], fell[3]], new[] { fall.X, fall.Y }.Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal(coming.StartMs, Next(coming.StartMs)!.StartMs);
        Assert.Equal(coming.Data.EntryAzimuthDeg, Next(coming.StartMs)!.Data.EntryAzimuthDeg);
        if (fall.Stage != SkyFallStage.Done) Assert.Contains(world.Invention!.Leavings!, l => l.Id == Next(coming.StartMs)!.Data.LeavingId);
        // #904: o que caiu do céu sai com a hora da queda, mesmo com a cidade aberta longe dali; o que alguém largou, só no recorte
        var seen = LivingWorld.Api.Visual.Observable.ObservableProjector.Leavings(new(world), _ => false);
        Assert.Equal(world.Invention!.Leavings!.Where(l => l.Id == fall.Leaving).Select(l => (l.Id, (long?)coming.StartMs)), seen.Select(l => (l.Id, l.FellMs)));
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("céu sem pedras")]
    [InlineData("sem cosmo")]
    [InlineData("raridade zero")]
    public void Without_the_cause_nothing_falls_and_nobody_changes(string change)
    {
        var (world, clock, sink) = Village(Rock(change == "raridade zero" ? 0 : 1), change switch { "céu sem pedras" => Stones(0), "sem cosmo" => null, _ => Hail });
        clock.Run(world, 24 * 20);
        Assert.DoesNotContain(sink.Events, e => e.Kind is WorldEventKind.RelicFell or WorldEventKind.PowerAwakened or WorldEventKind.ExtraordinaryAcquired);
    }

    /// <summary>As mesmas pedras, na mesma semente: o que não alcança ninguém não muda ninguém.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Without_contact_there_is_no_mutation()
    {
        var far = Rock().Replace("artifact:pedra", "place:0:0", StringComparison.Ordinal).Replace("\"RadiusM\": 500", "\"RadiusM\": 0.1", StringComparison.Ordinal);
        var (world, clock, sink) = Village(far, Hail);
        clock.Run(world, 24 * 20);
        Assert.NotEmpty(Of(sink, WorldEventKind.RelicFound));
        Assert.Empty(Of(sink, WorldEventKind.PowerAwakened));
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(2, true)]
    [InlineData(1, false)]
    public void A_body_made_for_a_heavier_world_is_strong_here_and_brings_what_the_data_says(double earths, bool strong)
    {
        const string origins = "\"Biology\": [{ \"Powers\": [\"corpo\"], \"GravityRatio\": 1.5 }], \"Artifacts\": [{ \"Id\": \"peca\", \"Parts\": " + Pebble
            + ", \"Powers\": [\"aro\"], \"LifeHours\": 900000, \"Arrival\": { \"From\": \"stranger\" } }]";
        var rules = StrangerTests.Doomed(massEarths: earths);
        var (world, clock, sink) = Village(origins, rules, StrangerTests.SeedWithOne(rules));
        clock.Run(world, 24 * 40);

        var origin = Assert.Single(world.Sky!.Strangers!);
        var child = world.FindNpc(new NpcId(origin.Npc))!;
        Assert.Equal(strong, Has(world, child, "corpo"));
        Assert.DoesNotContain(world.Npcs, n => n.Id != child.Id && Has(world, n, "corpo")); // quem é daqui tem razão 1
        Assert.Equal(1, PowerBody.EnvironmentOf(world).GravityG, 2); // o planeta do cosmo, sem ninguém o declarar
        if (strong)
        {
            Assert.Equal(origin.GravityG / PowerBody.EnvironmentOf(world).GravityG, AttributeMechanic.StrengthMultiplier(world, child), 6);
            Assert.Equal(origin.FoundEvent, Assert.Single(Of(sink, WorldEventKind.PowerAwakened)).CauseEventId);
        }

        var relic = Assert.Single(Of(sink, WorldEventKind.RelicFound));
        Assert.Equal(origin.FoundEvent, relic.CauseEventId);
        var item = Assert.Single(world.Invention!.Items, i => i.Id == Assert.Single(world.PowerOrigins!.Artifacts).ItemId);
        Assert.Equal(child.Household!.Value.Value, item.HouseholdId);
        Assert.Contains(world.Npcs, n => n.Household == child.Household && Has(world, n, "aro"));
    }

    /// <summary>O esforço desperta só quem tem o alelo; o filho o herda e desperta pelo próprio esforço. Quem um jogador conduz passa pela mesma regra.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Years_of_effort_awaken_a_lineage_and_a_player_goes_through_the_same_rule()
    {
        var (world, clock, sink) = Village("\"Training\": [{ \"Power\": \"mestre\", \"Skill\": 7, \"Level\": 80 }]", null);
        clock.Run(world, 24);
        var locus = PowerGenome.Find(world, "mestre")!;
        var adults = world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 18).ToList();
        var with = adults.Where(n => PowerGeneticsMechanic.HasAffectedGenotype(world, n, locus)).Take(2).ToList();
        var without = adults.First(n => !PowerGeneticsMechanic.HasAffectedGenotype(world, n, locus));
        world.UsePlayers(LivingWorld.Tests.Unit.Players.PlayerControlTests.NoPace);
        foreach (var npc in with.Append(without)) npc.GainSkills([(new SkillType(7), 95)], 100);
        clock.Run(world, 24 * 28); // a véspera do dia da conta
        Assert.True(new LivingWorld.Simulation.Players.PlayerService(sink).Incarnate(world, with[1].Id, "alan", LivingWorld.Domain.Population.PossessionMode.Full).IsSuccess);
        clock.Run(world, 48);

        Assert.All(with, n => Assert.True(Has(world, n, "mestre")));
        Assert.False(Has(world, without, "mestre"));
        Assert.All(Of(sink, WorldEventKind.PowerAwakened), e => Assert.EndsWith("|mestre|training:7", e.Payload));
        Assert.All(world.Npcs.Where(n => Has(world, n, "mestre")), n => Assert.True(PowerGeneticsMechanic.HasAffectedGenotype(world, n, locus)));
        ulong genome = PowerGenome.Of(world, with[0]);
        var children = Enumerable.Range(0, 40).Select(i => PowerGenome.Inherit(PowerGenome.Layout(world.Extraordinary), genome, null, Sex.Male, world.Rng.OneShot($"filho-{i}")));
        Assert.Contains(children, c => PowerGenome.Dose(locus, c) > 0);
    }

    [Theory]
    [InlineData("\"Biology\": [{ \"Powers\": [\"corpo\"], \"GravityRatio\": 1 }]", "Biology[0].GravityRatio")]
    [InlineData("\"Biology\": [{ \"Powers\": [\"corpo\"] }]", "Biology[0].GravityRatio")]
    [InlineData("\"Biology\": [{ \"Powers\": [\"nada\"], \"LightRatio\": 2 }]", "Biology[0].Powers")]
    [InlineData("\"Training\": [{ \"Power\": \"mestre\", \"Skill\": 7 }]", "Training[0].Level")]
    [InlineData("\"Training\": [{ \"Power\": \"nada\", \"Skill\": 7, \"Level\": 5 }]", "Training[0].Power")]
    [InlineData("\"Artifacts\": [{ \"Id\": \"a\", \"Parts\": PARTS, \"LifeHours\": 9, \"Arrival\": { \"From\": \"rain\" } }]", "Artifacts[0].Arrival.From")]
    [InlineData("\"Artifacts\": [{ \"Id\": \"a\", \"Parts\": PARTS, \"LifeHours\": 9, \"Arrival\": { \"From\": \"made:b\" } }]", "Artifacts[0].Arrival.From")]
    [InlineData("\"Artifacts\": [{ \"Id\": \"a\", \"Parts\": PARTS, \"LifeHours\": 9, \"Arrival\": { \"From\": \"made:a\" } }]", "Artifacts[0].Arrival.From")]
    [InlineData("\"Artifacts\": [{ \"Id\": \"a\", \"Parts\": PARTS, \"LifeHours\": 9, \"At\": { \"X\": 1, \"Y\": 1 }, \"Arrival\": { \"From\": \"fall\" } }]", "Artifacts[0].At")]
    [InlineData("\"Artifacts\": [{ \"Id\": \"a\", \"Parts\": PARTS, \"LifeHours\": 9 }]", "Artifacts[0].Powers")]
    public void Bad_data_is_refused_with_the_field(string origins, string field) =>
        Assert.Contains($"Extraordinary.Origins.{field}", LoadError(Powers, $"\"Origins\": {{ {origins.Replace("PARTS", Pebble, StringComparison.Ordinal)} }}"));

    /// <summary>O pacote soma as origens dele às do mundo do menu, e desligar é um campo.</summary>
    [Fact]
    public void A_pack_adds_its_origins_to_the_ones_of_the_menu()
    {
        string menu = LivingWorld.Api.Periods.DefaultPeriodSeeder.PayloadFor("vila-pequena");
        var pack = LivingWorld.Tests.Unit.Packs.PackFixtures.Pack("raio", """
            {"Extraordinary":{"Enabled":true,"Descriptors":[{"Id":"faisca","Source":"raio","Effects":["attribute.strength:2"],"Mode":"Passive","Reliability":"Guaranteed"}],
             "Origins":{"Biology":[{"Powers":["faisca"],"GravityRatio":2}],"Training":[{"Power":"faisca","Skill":0,"Level":90}],
              "Exposures":[{"Type":"raio","Threshold":5,"Powers":["faisca"]}],"Emitters":[{"Id":"raio","Type":"raio","Source":"place:1:1","RadiusM":5,"DosePerHour":1}]}}}
            """);
        var before = LivingWorld.Tests.Unit.Packs.PackFixtures.World(menu).World.Extraordinary.Origins!;
        var after = LivingWorld.Tests.Unit.Packs.PackFixtures.World(menu, pack).World.Extraordinary.Origins!;
        Assert.Equal(before.Biology!.Count + 1, after.Biology!.Count);
        Assert.Equal(before.Training!.Count + 1, after.Training!.Count);
        Assert.Equal(before.Exposures.Count + 1, after.Exposures.Count);
        Assert.Equal(before.Emitters.Count + 1, after.Emitters.Count);
        Assert.Equal(before.Artifacts.Count, after.Artifacts.Count);
        string off = LivingWorld.Tests.Unit.Packs.PackFixtures.Edit(menu, root => root["Extraordinary"]!["Enabled"] = false);
        Assert.False(LivingWorld.Tests.Unit.Packs.PackFixtures.World(off).World.Extraordinary.Enabled);
    }

    /// <summary>O mundo salvo antes desta regra: o que ele não declara não aparece no que se grava, e o ambiente que ele gravou continua valendo.</summary>
    [Fact]
    public void What_the_data_does_not_declare_stays_out_of_the_saved_world()
    {
        var old = Load(Powers, "\"Origins\": { \"Environment\": { \"GravityG\": 1, \"Star\": 1 }, \"Artifacts\": [{ \"Id\": \"a\", \"Parts\": " + Hoop + ", \"Powers\": [\"aro\"], \"LifeHours\": 9 }] }");
        string json = System.Text.Json.JsonSerializer.Serialize(old);
        foreach (string field in new[] { "Biology", "Training", "Arrival" }) Assert.DoesNotContain($"\"{field}\"", json);
        Assert.DoesNotContain("\"Event\"", System.Text.Json.JsonSerializer.Serialize(new PowerArtifactState(1, "a")));
        var (world, _) = ScenarioRunner.Create(1, 10, extraordinary: old);
        world.UseCosmos(Quiet);
        Assert.Equal(PowerEnvironment.Usual, PowerBody.EnvironmentOf(world));
    }
}
