using System.Reflection;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Snapshot;
using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.Unit.Snapshot;

/// <summary>snapshot-positional-binary: o codec posicional devolve o mesmo mundo (hash canônico) e os mesmos bytes ao
/// recodificar, cobre toda propriedade persistível do mundo, e o diff aplicado à base reconstrói a árvore atual.</summary>
public class PositionalSnapshotTests
{
    private const long TwoYears = 2 * 12 * 30 * 24;

    [Trait("Speed", "Slow")]
    [Fact]
    public void Codec_round_trips_many_seeds_with_equal_hash_and_equal_bytes()
    {
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var (world, clock) = ScenarioRunner.Create(seed: seed, initialPopulation: 12);
            clock.Run(world, TwoYears / 4);

            var bytes = PositionalSnapshot.EncodeFull(world, out _);
            var restored = PositionalSnapshot.DecodeFull(bytes);

            Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(restored));
            Assert.Equal(
                WorldSnapshot.VolatileHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world))), WorldSnapshot.VolatileHash(restored));
            var body = PositionalSnapshot.Body(bytes);
            Assert.Equal(body, PositionalTreeCodec.Encode(PositionalTreeCodec.Decode(body))); // a recodificação não muda um byte
        }
    }

    [Fact]
    public void Block_written_before_compression_still_decodes_to_the_same_world()
    {
        var (world, clock) = ScenarioRunner.Create(seed: 3, initialPopulation: 12);
        clock.Run(world, TwoYears / 4);
        var compressed = PositionalSnapshot.EncodeFull(world, out _);

        // formato anterior: magic, tipo sem o bit de compressão, corpo cru
        var body = PositionalSnapshot.Body(compressed);
        var legacy = new byte[9 + body.Length];
        compressed.AsSpan(0, 8).CopyTo(legacy);
        legacy[8] = 0;
        body.CopyTo(legacy, 9);

        Assert.True(compressed.Length < legacy.Length);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(PositionalSnapshot.DecodeFull(legacy)));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(PositionalSnapshot.DecodeFull(compressed)));
    }

    /// <summary>#522: o bloco gravado antes das colunas (a tabela linha a linha) segue legível, e o mesmo mundo gravado agora ocupa menos de dois terços dele.</summary>
    [Fact]
    public void Block_written_with_row_tables_still_decodes_and_columns_are_much_smaller()
    {
        var (world, clock) = LivingWorld.Tests.Shared.Performance.ScaleScenarioFixture.CreateWorld(42, 200);
        clock.Run(world, 24);

        var legacy = SnapshotWriteReference.Block(0, SnapshotWriteReference.LegacyFullBody(world));
        var now = PositionalSnapshot.EncodeFull(world, out _);

        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(PositionalSnapshot.DecodeFull(legacy)));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(PositionalSnapshot.DecodeFull(now)));
        Assert.True(now.Length * 3 <= legacy.Length * 2, $"por coluna {now.Length} B, por linha {legacy.Length} B");
    }

    /// <summary>#1338: a linha da lareira de cada casa e a da roupa de inverno de cada pessoa vão por coluna: o mesmo livro ocupa ao menos um quinto menos do que ocupava
    /// linha a linha, e a lista larga demais segue como era.</summary>
    [Fact]
    public void The_hearth_rows_go_by_column_and_a_very_wide_list_does_not()
    {
        var (world, clock) = LivingWorld.Tests.Shared.Performance.ScaleScenarioFixture.CreateWorld(42, 200);
        clock.Run(world, 24 * 5);
        var hearth = WorldSnapshot.BuildPersistentTree(world)["Hearth"]!;
        Assert.True(hearth["Houses"]!.AsArray().Count > 20 && hearth["Garments"]!.AsArray().Count > 50, "a vila não tem lareira nem roupa que chegue para medir");

        int now = SnapshotWriteReference.Block(0, PositionalTreeCodec.Encode(hearth)).Length;
        int before = SnapshotWriteReference.Block(0, SnapshotWriteReference.Encode(hearth, columns: false)).Length;
        Assert.True(now * 5 < before * 4, $"por coluna {now} B, por linha {before} B");

        var wide = new System.Text.Json.Nodes.JsonArray(Enumerable.Range(0, 2).Select(_ =>
            (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonArray(Enumerable.Range(0, 65).Select(i => (System.Text.Json.Nodes.JsonNode)i).ToArray())).ToArray());
        Assert.Equal(SnapshotWriteReference.Encode(wide, columns: false), PositionalTreeCodec.Encode(wide));
    }

    /// <summary>#522: os casos de borda da coluna: inteiros nos extremos (a diferença dá a volta), sem sinal, inteiro ao lado de fracionário e de nulo, objeto dentro de objeto (iguais, com
    /// chave diferente, vazios), chave e texto com escape e tabela dentro de coluna. A árvore volta igual, a recodificação não muda um byte e são os bytes da referência.</summary>
    [Theory]
    [InlineData("""[{"a":9223372036854775807},{"a":-9223372036854775808},{"a":0}]""")]
    [InlineData("""[{"a":18446744073709551615},{"a":1}]""")]
    [InlineData("""[{"a":1},{"a":18446744073709551615}]""")]
    [InlineData("""[{"a":1,"b":null},{"a":0.5,"b":2},{"a":3,"b":true}]""")]
    [InlineData("""[{"p":{"x":1,"y":{"z":"s"}}},{"p":{"x":2,"y":{"z":"t"}}}]""")]
    [InlineData("""[{"p":{"x":1}},{"p":{"y":1}},{"p":{"x":1,"y":2}}]""")]
    [InlineData("""[{"p":{}},{"p":{}}]""")]
    [InlineData("""[{},{}]""")]
    [InlineData("""[{"a\"b":"c\"d"},{"a\"b":"é"}]""")]
    [InlineData("""{"t":[{"r":[{"k":5},{"k":6}],"e":[]},{"r":[{"k":7}],"e":[1,2]}],"u":[{"k":1}]}""")]
    [InlineData("""[[0,9223372036854775807,-5],[3],[],[1,-9223372036854775808,7,8]]""")] // #1338: listas de inteiros de tamanhos diferentes
    [InlineData("""[[1,2],[3,18446744073709551615]]""")]
    [InlineData("""[[1,2],[3,0.5]]""")]
    [InlineData("""[[1,2],[3,null]]""")]
    [InlineData("""[[1,2],{"a":1}]""")]
    [InlineData("""[[],[]]""")]
    [InlineData("""[[1,2]]""")]
    [InlineData("""[[[1,2],[3,4]],[[5],[6,7]]]""")]
    [InlineData("""[{"r":[[1,2],[3]],"s":"x"},{"r":[[4],[5,6]],"s":"y"}]""")]
    public void Columns_round_trip_edge_cases(string json)
    {
        var tree = System.Text.Json.Nodes.JsonNode.Parse(json)!;

        var bytes = PositionalTreeCodec.Encode(tree);
        var back = PositionalTreeCodec.Decode(bytes);

        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(tree, back), back!.ToJsonString());
        Assert.Equal(bytes, PositionalTreeCodec.Encode(back));
        Assert.Equal(SnapshotWriteReference.Encode(tree), bytes);
        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(tree, PositionalTreeCodec.Decode(SnapshotWriteReference.Encode(tree, columns: false))));
    }

    [Fact]
    [Trait("Category", "Scenario")]
    public void Codec_round_trips_twenty_seeds_after_ten_years()
    {
        ParallelSeeds.ForEach(1, 20, seed =>
        {
            var (world, clock) = ScenarioRunner.Create(seed: seed, initialPopulation: 12);
            clock.Run(world, 10 * 12 * 30 * 24);

            var restored = PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(world, out _));

            Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(restored));
        });
    }

    [Fact]
    public void Every_persistable_world_property_is_in_the_encoded_tree()
    {
        var (world, _) = ScenarioRunner.Create(seed: 7, initialPopulation: 8, appearanceRules: new AppearanceRules(0.6),
            objectCatalog: LivingWorld.Tests.Unit.Objects.ObjectCatalogTests.SampleCatalog());
        world.UseBrain(LivingWorld.Domain.Cognition.BrainRules.Default); // AD-142: experimento desligado por padrão some do snapshot
        world.UsePlayers(LivingWorld.Domain.Population.PlayerRules.Default with { Abandonment = LivingWorld.Domain.Population.AbandonmentPolicy.DeclareDead }); // AD-196: regra padrão some do snapshot
        world.RestoreTrades(new([new(9, 21, new([0, 1], 0.5))], [new(21, false, 1.5, [0, 7])]), new() { MinMonths = 7 }, // #96: sem ofício próprio some do snapshot
            new() { Practices = [new() { Npc = 1, Key = "k", Months = 2, Hours = 3 }], Trades = [new() { ProfessionId = 9, SkillId = 21, Key = "k", LocationTypeId = 2, Activity = "SiteWork", FromProfessionId = 1, Skills = [0, 7], Founder = 1, City = world.Cities[0].Id, Culture = 1, FoundedTick = 5, IdleMonths = 1 }] },
            new() { Items = [new("trade:9", 1, 77, 5, 1)] }, new() { ["1|trade:9"] = new("Oleiro", "t") });
        world.UseEmergentNames(new() { NoWordLossPm = 250 }, new() { MinParts = 3 }); // #61: sem os blocos some do snapshot
        world.UseLineages(new() { MinMembers = 9 }, new() { LastCountTick = 7, Lineages = [new(1_000_001, 0, world.Cities[0].Id, 5, 9, 310, [1, 2], [3, 4])], Settlements = [new() { City = world.Cities[0].Id, IsolatedYears = 2, Residents = [1, 2] }] });
        world.UsePresence(LivingWorld.Domain.Population.Presence.PresenceRules.Default, new LivingWorld.Simulation.Population.Presence.EncounterLedger { NextId = 4, Items = [new() { Id = 3, Actor = 1, House = 2, Units = 5, DueTick = 90 }] }); // #68: sem a regra ou sem ida marcada some do snapshot
        var dearth = new LivingWorld.Simulation.Economy.Relief.DearthLedger(); // #191: sem o bloco, ou em ano normal, some do snapshot
        dearth.Set(3, 10, 5);
        dearth.PutOnRoll(1, 3);
        dearth.Ate(2, 6);
        dearth.Take(1);
        dearth.LearnOver(2, 3);
        dearth.Remember(2, 7);
        world.UseDearth(LivingWorld.Domain.Economy.DearthRules.Default, dearth);
        world.UsePoolLife(LivingWorld.Domain.Cities.PoolLifeRules.Default); // #212: sem o bloco some do snapshot
        world.SetTownYear([new(world.Npcs[0].City, "famine", LivingWorld.Domain.History.WorldEventKind.Starvation, 2, 5, 9)]); // #827: ano sem série some do snapshot
        world.SetCityYears([new(world.Npcs[0].City, 1, 8760, new Dictionary<string, double> { ["population"] = 3 })]); // #1195
        world.UsePeriodRules([new(LivingWorld.Simulation.Periods.PeriodTransformationKind.Disappear, [1], [], 9_000)]); // #910: sem regra declarada some do snapshot
        world.UseCosmos(new LivingWorld.Domain.Cosmos.CosmosRules()); // #688: sem o bloco some do snapshot
        world.RestoreSky(new LivingWorld.Simulation.Cosmos.SkyLedger { ScannedToMs = 9, Agenda = [new(7, "a")], BlackoutUntilMs = 5, Dust = [new() { Id = "d", StartMs = 3, PeakCenti = 200 }] }); // #688: só existe com o bloco Cosmos
        world.RestorePossession(new LivingWorld.Simulation.Players.PossessionLedger { Suspicions = [new() { Observer = 1, Body = 2, Value = 10, Tick = 3, Seen = new(1, 2, 0, 0, 5), Untold = [4] }] }); // AD-197f: livro vazio some do snapshot
        world.UseMultiverse(new LivingWorld.Domain.Multiverse.MultiverseRules()); // #690: sem o bloco Multiverse some do snapshot
        world.RestoreAfterlife(new LivingWorld.Simulation.Extraordinary.Afterlife.AfterlifeLedger // #217: livro vazio some do snapshot
        {
            Fallen = [new() { Npc = 1, Tick = 2, RetryTick = 3, Shares = [new(2, 5)], Shops = [new(1, 2)] }],
            Hauntings = [new() { Ghost = 1, Building = 1, X = 1, Y = 1, EveryHours = 6, Strength = 50, AppearedAtTick = 3, DepartsAtTick = 90, RetryTick = 4, Witnesses = [2], Dread = [new() { Household = 1, Value = 10 }] }],
            PastLives = [new() { Child = 2, Donor = 1, X = 1, Y = 1, Kept = new([new(3, 10, 10, 10)], [new(LivingWorld.Domain.Extraordinary.PastLifeTrace.Mother, 40, 3)], [new(LivingWorld.Domain.Cognition.LifeEventKind.PastLifeMet, 1, 2, 3, 4)]) }],
        });
        world.RestoreReturnNews(new LivingWorld.Simulation.Players.ReturnNewsLedger { Entries = [new() { Npc = 1, BackTick = 2, Days = 3, Unaware = [new() { Id = 2, Strength = 50 }], Knowers = [3] }] }); // #63: sem notícia correndo o livro some do snapshot
        world.RestoreDeathNews(new LivingWorld.Simulation.Cognition.DeathNewsLedger { Entries = [new() { Dead = 1, Tick = 2, Home = 3, Waiting = [new() { Id = 2, Scale = 1 }], Knowers = [3] }] }); // #144: sem morte por saber o livro some do snapshot
        world.RestoreStranded(new LivingWorld.Simulation.Population.Family.StrandedLedger { Children = [new() { Child = 1, Carrier = 2, SinceTick = 3 }] }); // #201
        world.SetDoubleLife(new LivingWorld.Simulation.Players.HiddenLife(1, "a", "vigilant") { Knowers = [new(2, 40, 1)] }); // #1369: sem vida dupla some do snapshot
        world.SetGroundMarks([new LivingWorld.Simulation.Extraordinary.Realtime.ElementMark(1, "ice", 2, 3, 4, 5)]); // #1369: sem marca de poder no chão some do snapshot
        LivingWorld.Simulation.Extraordinary.Study.StudyPeople.Edit(world, new(1)).Skill["x"] = 5; // #1371: sem quem estude poder some do snapshot
        world.SetSnares([new LivingWorld.Simulation.Players.Snare(1, 2, 3, 4, 5, 0.2)]); // #1361: sem armadilha no chão some do snapshot
        world.SetHotbar(new LivingWorld.Simulation.Players.Hotbar(world.Npcs[0].Id.Value, ["item:1", null, null, null, null, null, null, null, null])); // #1452
        world.SetLifts([new LivingWorld.Simulation.Players.LiftAsk(1, 2, 3)]); // #1361
        world.RestoreTrees(new LivingWorld.Simulation.Players.TreeLedger { Cuts = [new() { X = 3, Y = 4, Left = 2, AtMs = 5000 }] }); // #243: livro de árvores vazio some do snapshot
        world.RestoreMines(new LivingWorld.Simulation.Economy.Mining.MineLedger { Mines = [new() { Workplace = 1, Cuts = [new() { X = 1, Y = 2, DepthCm = 300, Ore = 6, Left = 5 }] }] }); // #308: sem mina aberta o livro some do snapshot
        world.RestoreLights(new LivingWorld.Simulation.Objects.LightLedger { On = [new() { Building = 1, Piece = 2 }] }); // #258: sem luz ligada some do snapshot
        world.RestoreDoors(new LivingWorld.Simulation.Objects.DoorLedger { Marks = [new() { Building = 1, Ax = 1, Ay = 1, Bx = 2, By = 1, State = 1, Who = 1, Why = "privacy", SinceMs = 1, Knocks = [2] }] }); // #325: sem porta mexida o livro some do snapshot
        world.RestoreFood(new LivingWorld.Simulation.Objects.FoodLedger { NextSeq = 2, Houses = [new() { Household = 1, Lots = [new() { Seq = 1, Resource = 1, Units = 3, Wear = 0.5 }] }] }); // #322: sem casa no livro da comida some do snapshot
        world.RestoreIllness(new LivingWorld.Simulation.Objects.IllnessLedger { Cases = [new() { Npc = 1, Profile = "cold", Via = "ambient" }] }); // #321: sem doença no livro some do snapshot
        world.RestoreFaith(new LivingWorld.Simulation.Objects.FaithLedger { Shifts = [new() { Npc = 1, Points = 2.5, AtMs = 7 }], Tally = new(StringComparer.Ordinal) { ["pray"] = 1 } }); // #305: sem prática o livro some do snapshot
        world.RestoreMakings(new LivingWorld.Simulation.Objects.MakingLedger { Kinds = [new() { Id = "made-1", Inventor = 1 }] }); // #304: sem peça inventada some do snapshot
        world.RestoreCareers(new LivingWorld.Simulation.Careers.CareerLedger { Jobs = [new() { Npc = 1, Career = "escritorio", Employer = 1 }] }); // #263: livro de carreiras vazio some do snapshot
        world.UseCultures(new LivingWorld.Domain.Cultures.CultureRules(), new LivingWorld.Simulation.Cultures.CultureLedger { Cultures = [new() { Id = 1, Reference = new int[11] }] }); // #115: sem o bloco some do snapshot
        world.UseOrganizations(new LivingWorld.Domain.Organizations.OrganizationRules()); // #116: sem o bloco some do snapshot
        world.AssignPacks([new LivingWorld.Simulation.Packs.AppliedPack("exemplo", 1, "Exemplo")]); // #106: sem pacote some do snapshot
        world.DeclareNames(new LivingWorld.Domain.Naming.WorldNames(Professions: new Dictionary<int, string> { [91] = "Faroleiro" })); // #732: sem nome próprio some do snapshot
        world.UsePresentation(new LivingWorld.Simulation.Packs.Presentation.WorldPresentation([], [new("forma", "Forma", 1, null, null, null, null, null, [], null)])); // #106: sem o bloco some do snapshot
        world.RestoreLifeOffers(new LivingWorld.Simulation.Players.LifeOfferLedger { NextId = 2 }); // #955: sem proposta some do snapshot
        world.FavorBook().Entries.Add(new() { Id = 1, Kind = "food", From = 1, Oaths = [new() { Npc = 2 }] }); // #1444: sem pedido some do snapshot
        world.CreditBook.AddArrear(1, 2, 3); // AD-155: livro do crédito vazio some do snapshot
        world.RestoreDayLabour(new LivingWorld.Simulation.Economy.Labor.Daily.DayLabourLedger { Jobs = [new() { Npc = 1, Payer = 2, UntilTick = 3 }] }); // #172: livro sem tratos some do snapshot
        world.TitleBook.Add(new LivingWorld.Simulation.Economy.Tenure.HomeTitle { Building = 1, City = new Guid("00000000-0000-0000-0000-000000000001"), Owner = 1 }); // #171: livro de posses vazio some do snapshot
        world.RestoreHonor(new LivingWorld.Simulation.Population.Naming.HonorLedger { Records = [new() { Npc = 1, Honor = 5 }] }); // AD-183
        world.SetPowerOrigins(new LivingWorld.Domain.Extraordinary.PowerOriginState([], [new(1, "brasa", 500, 3)]) { Placed = true }); // ADR-0073: sem origem declarada some do snapshot
        world.RestoreDiseases(new LivingWorld.Domain.Health.DiseaseLedger(1001, 1, [], [])); // #166: sem doença nascida o livro some do snapshot
        world.SetLyingDead([new(1, 2, 3, 4, 5)]); // #1188: sem corpo no chão some do snapshot
        world.SetBurials([new(2, "Ana", world.Cities[0].Id.Value, 2, 3, 4, LivingWorld.Domain.Population.BurialStage.Carried)]); // #1461: sem ninguém a caminho da terra some do snapshot
        world.SetGraves([new(3, "Rui", world.Cities[0].Id.Value, 2, 3, 4, LivingWorld.Domain.Population.BurialStage.Grave)]); // #1461: sem túmulo some do snapshot
        world.RestoreHouseholdCare(new LivingWorld.Simulation.Population.Family.CareLedger { Elders = [new() { Npc = 1, SinceTick = 3, Dependent = true, Caregiver = 2 }] }); // #151: sem ninguém para cuidar o livro some do snapshot
        world.LegacyCityTechnology = "{}"; // #175: só um mundo da época da tecnologia por cidade tem
        LivingWorld.Tests.Unit.Core.WorldSnapshotTests.FillFineStepMemory(world); // #771: sem nada a lembrar do meio da hora, somem do snapshot
        world.UseFire(new LivingWorld.Domain.Fire.FireRules(), new LivingWorld.Simulation.Fire.FireLedger { Active = [new() { Id = 1, Kind = LivingWorld.Simulation.Fire.FireTarget.Building, Cause = "cozinha", HeatPm = 200 }] }); // #210: incêndio desligado some do snapshot
        world.UseNeighborhoods(new LivingWorld.Domain.Cities.NeighborhoodRules { Areas = [new("Vila", 0, 0, 4, 4) { Patrol = 0.5 }] }); // #1367: sem bairros some do snapshot
        world.UseTransit(new LivingWorld.Domain.Transit.TransitRules(), new LivingWorld.Simulation.Transit.TransitLedger { Made = 3 }); // #1367: sem linha de ônibus some do snapshot
        world.UseEmergencies(new LivingWorld.Domain.Emergencies.EmergencyRules()); // #1369: emergências desligadas somem do snapshot
        world.UsePress(new LivingWorld.Domain.Press.PressRules { Outlets = [new("folha", "Folha") { Voice = true }] }); // #1566: sem jornal somem do snapshot
        world.UseRailways(new LivingWorld.Domain.Railways.RailRules { Lines = [new("linha", "Linha", [[0.0, 0.0], [50.0, 0.0]], [new("A", [1, 1]), new("B", [49, 1])])] }); // #1505: sem trem somem do snapshot
        var tree = WorldSnapshot.BuildPersistentTree(world);

        var expected = WorldSnapshot.ReflectedProperties
            .Where(p => p.GetCustomAttribute<EphemeralAttribute>() is null)
            .Select(p => p.Name);

        Assert.All(expected, name => Assert.True(tree.ContainsKey(name), $"{name} ficou de fora do snapshot"));
    }

    [Fact]
    public void Same_seed_and_ticks_write_identical_bytes()
    {
        static byte[] Run()
        {
            var (w, c) = ScenarioRunner.Create(seed: 5, initialPopulation: 20);
            c.Run(w, 24 * 90);
            return PositionalSnapshot.EncodeFull(w, out _);
        }

        Assert.Equal(Run(), Run());
    }

    [Fact]
    public void Encoded_bytes_are_far_smaller_than_the_json_snapshot()
    {
        var (world, clock) = ScenarioRunner.Create(seed: 9, initialPopulation: 40);
        clock.Run(world, 24 * 60);

        long json = System.Text.Encoding.UTF8.GetByteCount(WorldSnapshot.Serialize(world));
        long binary = PositionalSnapshot.EncodeFull(world, out _).Length;

        Assert.True(binary * 2 <= json, $"binário {binary} B contra JSON {json} B");
    }

    [Fact]
    public void Delta_applied_to_the_base_rebuilds_the_current_world_across_a_year()
    {
        var (world, clock) = ScenarioRunner.Create(seed: 13, initialPopulation: 30);
        clock.Run(world, 24 * 30);
        var baseBytes = PositionalSnapshot.EncodeFull(world, out var snapshotBase);

        for (int step = 0; step < 4; step++)
        {
            clock.Run(world, 24 * 90);
            var delta = PositionalSnapshot.EncodeDelta(world, snapshotBase);
            var restored = PositionalSnapshot.DecodeDelta(delta, baseBytes);

            Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(restored));
            Assert.Equal(
                WorldSnapshot.VolatileHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world))), WorldSnapshot.VolatileHash(restored));
        }
    }

    [Fact]
    public void Delta_is_smaller_than_a_full_snapshot_when_little_changed()
    {
        var (world, clock) = ScenarioRunner.Create(seed: 17, initialPopulation: 60);
        clock.Run(world, 24 * 30);
        var full = PositionalSnapshot.EncodeFull(world, out var snapshotBase);
        clock.Run(world, 24);

        Assert.True(PositionalSnapshot.EncodeDelta(world, snapshotBase).Length < full.Length);
    }

    [Fact]
    public void A_snapshot_base_only_fits_its_own_world_and_later_ticks()
    {
        var (world, clock) = ScenarioRunner.Create(seed: 19, initialPopulation: 6);
        clock.Run(world, 48);
        PositionalSnapshot.EncodeFull(world, out var snapshotBase);
        var (other, _) = ScenarioRunner.Create(seed: 19, initialPopulation: 6);

        Assert.False(snapshotBase.Fits(world)); // no próprio tick da base o diff sobrescreveria a base gravada
        clock.Run(world, 24);
        Assert.True(snapshotBase.Fits(world));
        Assert.False(snapshotBase.Fits(other));
    }

    [Fact]
    public void Invalid_or_mismatched_blocks_are_rejected()
    {
        var (world, _) = ScenarioRunner.Create(seed: 3, initialPopulation: 4);
        var full = PositionalSnapshot.EncodeFull(world, out var snapshotBase);
        var delta = PositionalSnapshot.EncodeDelta(world, snapshotBase);

        Assert.Throws<InvalidDataException>(() => PositionalSnapshot.DecodeFull("not a snapshot at all"u8.ToArray()));
        Assert.Throws<InvalidDataException>(() => PositionalSnapshot.DecodeFull(delta));
        Assert.Throws<InvalidDataException>(() => PositionalSnapshot.DecodeDelta(full, full));
    }

    /// <summary>#522: save de uma versão mais nova (uma tag que este programa não conhece): a mensagem diz o que houve e o que fazer.</summary>
    [Fact]
    public void A_save_from_a_newer_version_says_so()
    {
        var bytes = PositionalTreeCodec.Encode(System.Text.Json.Nodes.JsonValue.Create(true));
        bytes[^1] = 99;
        var error = Assert.Throws<InvalidDataException>(() => PositionalTreeCodec.Decode(bytes));
        Assert.Contains("versão mais nova", error.Message);
        Assert.Contains("atualize", error.Message);
    }
}
