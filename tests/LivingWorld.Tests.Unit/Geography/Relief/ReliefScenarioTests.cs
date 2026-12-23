using System.Diagnostics;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Geography;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Geography.Relief;

/// <summary>#308: o bloco <c>Relief</c> do cenário: validado na borda, ausente não muda nada, e o save o reconstrói igual.</summary>
public class ReliefScenarioTests
{
    private static JsonObject Scenario(string? relief) => JsonNode.Parse($$"""
        { "Width": 60, "Height": 60, "Seed": 9, "RegionSize": 10, "TerrainIds": [1, 2], "BiomeIds": [1], "ResourceIds": [1, 2],
          "CostWeights": { "Base": 1.0, "AltitudeWeight": 0.05, "TerrainWeight": { "1": 1.0, "2": 1.2 } },
          "Settlements": [ { "Name": "Vale", "X": 30, "Y": 30 } ]{{(relief is null ? "" : ", \"Relief\": " + relief)}} }
        """)!.AsObject();

    private static WorldState WorldOn(WorldMap map) => new(
        ScenarioRunner.DefaultCalendar, 9, map, ScenarioRunner.DefaultPopulationCatalog, ScenarioRunner.DefaultPopulationRules,
        ScenarioRunner.DefaultNeedsRules, ScenarioRunner.DefaultActionCatalog, ScenarioRunner.DefaultLifeStageRules);

    private const string Full = """
        { "ReliefM": 40, "RangeSpacingM": 120, "SettlementRadiusM": 18, "Covers": [ { "Terrain": 2, "Biome": 1, "MinSlope": 0.5 }, { "Terrain": 1, "Biome": 1 } ],
          "Subsoil": { "Rock": "Sedimentary", "StoneResourceId": 2, "Ores": [ { "ResourceId": 1, "Setting": "Fault", "Hosts": ["Limestone", "Shale", "Sandstone"] } ] } }
        """;

    [Fact]
    public void The_block_gives_continuous_relief_and_subsoil()
    {
        var map = MapScenarioLoader.Load(Scenario(Full).ToJsonString()).Value!;
        Assert.True(map.Geology!.HasSubsoil);
        Assert.Equal(2, map.Cells.Select(c => c.Terrain).Distinct().Count());
    }

    [Fact]
    public void The_cover_says_where_trees_grow()
    {
        var root = Scenario(Full);
        root["Relief"]!["Covers"]![0]!["Trees"] = 0; // a encosta de rocha, nua; a outra cobertura não diz: como em todo mundo
        var world = WorldOn(MapScenarioLoader.Load(root.ToJsonString()).Value!);
        var plain = WorldOn(MapScenarioLoader.Load(Scenario(Full).ToJsonString()).Value!);
        int Count(WorldState w, int terrain) => w.Map.Cells.Count(c => c.Terrain.Id == terrain && PlayerNature.TreeAt(w, c.Coord) is not null);
        Assert.Equal(0, Count(world, 2));
        Assert.True(Count(plain, 2) > 0);
        Assert.Equal(Count(plain, 1), Count(world, 1));
    }

    [Fact]
    public void Authored_cells_win_over_the_block()
    {
        var root = Scenario(Full);
        root["Width"] = 1; root["Height"] = 1; root["Settlements"] = new JsonArray();
        root["Cells"] = new JsonArray(new JsonObject { ["X"] = 0, ["Y"] = 0, ["Terrain"] = 1, ["Biome"] = 1, ["Altitude"] = 3 });
        var map = MapScenarioLoader.Load(root.ToJsonString()).Value!;
        Assert.Null(map.Geology);
        Assert.Equal(3, map.Cells[0].Altitude);
    }

    [Theory]
    [InlineData("""{ "Covers": [] }""", "Relief.Covers")]
    [InlineData("""{ "ReliefM": -1, "Covers": [ { "Terrain": 1, "Biome": 1 } ] }""", "Relief.ReliefM")]
    [InlineData("""{ "Covers": [ { "Terrain": 9, "Biome": 1 } ] }""", "Relief.Covers[0].Terrain")]
    [InlineData("""{ "Covers": [ { "Terrain": 1, "Biome": 1, "MinSlope": 0.1 } ] }""", "Relief.Covers[0]")]
    [InlineData("""{ "Covers": [ { "Terrain": 1, "Biome": 1, "Trees": 1.5 } ] }""", "Relief.Covers[0].Trees")]
    [InlineData("""{ "Relevo": 3, "Covers": [ { "Terrain": 1, "Biome": 1 } ] }""", "Relief")]
    [InlineData("""{ "Covers": [ { "Terrain": 1, "Biome": 1 } ], "Subsoil": { "Ores": [ { "ResourceId": 7 } ] } }""", "Relief.Subsoil.Ores[0].ResourceId")]
    [InlineData("""{ "Covers": [ { "Terrain": 1, "Biome": 1 } ], "Subsoil": { "Ores": [ { "ResourceId": 1, "Setting": "Magia" } ] } }""", "Relief.Subsoil")]
    public void An_invalid_block_fails_naming_the_field(string relief, string field)
    {
        var result = MapScenarioLoader.Load(Scenario(relief).ToJsonString());
        Assert.False(result.IsSuccess);
        Assert.StartsWith(field, result.Error);
    }

    [Fact]
    public void Save_and_load_rebuild_the_same_ground_from_the_spec()
    {
        var map = MapScenarioLoader.Load(Scenario(Full).ToJsonString()).Value!;
        var world = WorldOn(map);
        string json = WorldSnapshot.Serialize(world);
        var back = WorldSnapshot.Deserialize(json);
        Assert.Equal(map.Geology!.ContentHash(), back.Map.Geology!.ContentHash());
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(back));
        Assert.True(JsonNode.Parse(json)!["Map"]!["Geology"]!.ToJsonString().Length < 4000, "o save guarda a receita, não a grade");
    }

    [Fact]
    public void A_world_without_the_block_does_not_mention_it_in_the_save()
    {
        var map = MapScenarioLoader.Load(Scenario(null).ToJsonString()).Value!;
        Assert.DoesNotContain("Geology", WorldSnapshot.Serialize(WorldOn(map)));
    }

    [Fact]
    public void A_village_map_generates_in_well_under_a_second()
    {
        _ = ReliefMapTests.Generate(3, side: 64); // aquece o JIT
        var clock = Stopwatch.StartNew();
        _ = ReliefMapTests.Generate(4, side: 128);
        Assert.True(clock.Elapsed.TotalSeconds < 2, $"{clock.ElapsedMilliseconds} ms para 128 × 128");
    }
}
