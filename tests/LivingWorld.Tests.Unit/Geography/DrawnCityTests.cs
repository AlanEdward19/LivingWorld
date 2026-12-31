using System.Text.Json.Nodes;
using LivingWorld.Api.Visual.Layers;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Geography;
using LivingWorld.Simulation.Packs;
using LivingWorld.Tests.Unit.Packs;

namespace LivingWorld.Tests.Unit.Geography;

/// <summary>#1369: a cidade que o cenário desenha: o mapa em letras, a avenida inteira num item, o asfalto só dela e a torre declarada.</summary>
public class DrawnCityTests
{
    private const string Head = """
        "Seed": 1, "Width": 6, "Height": 3, "RegionSize": 3, "TerrainIds": [1, 2], "BiomeIds": [1], "ResourceIds": [],
        "CostWeights": { "Base": 1.0, "AltitudeWeight": 0.5, "TerrainWeight": { "1": 1.0, "2": 2.0 } },
        """;

    private const string Legend = """{ ".": {"Terrain": 1, "Biome": 1}, "=": {"Terrain": 2, "Biome": 1}, "~": {"Terrain": 1, "Biome": 1, "Water": true} }""";

    private static string Map(string rows, string settlements = "[]", string legend = Legend) =>
        $$"""{ {{Head}} "Settlements": {{settlements}}, "Cells": { "Legend": {{legend}}, "Rows": {{rows}} } }""";

    [Fact]
    public void A_map_drawn_with_letters_is_the_same_map_as_the_list_of_cells()
    {
        var drawn = MapScenarioLoader.Load(Map("""["2.=2.~", "6.", "......"]"""));
        var cells = new JsonArray();
        for (int y = 0; y < 3; y++)
            for (int x = 0; x < 6; x++)
                cells.Add(new JsonObject { ["X"] = x, ["Y"] = y, ["Terrain"] = (x, y) == (2, 0) ? 2 : 1, ["Biome"] = 1, ["Altitude"] = 0, ["Water"] = (x, y) == (5, 0) });
        var listed = MapScenarioLoader.Load($$"""{ {{Head}} "Settlements": [], "Cells": {{cells.ToJsonString()}} }""");

        Assert.True(drawn.IsSuccess, drawn.Error);
        Assert.True(listed.IsSuccess, listed.Error);
        Assert.Equal(listed.Value!.Cells.Select(c => (c.Coord, c.Terrain, c.Biome, c.Altitude, c.HasWater, c.Temperature)),
            drawn.Value!.Cells.Select(c => (c.Coord, c.Terrain, c.Biome, c.Altitude, c.HasWater, c.Temperature)));
    }

    [Theory]
    [InlineData("""["6.", "6."]""", "Rows")]
    [InlineData("""["6.", "5.", "6."]""", "Rows[1]")]
    [InlineData("""["6.", "7.", "6."]""", "Rows[1]")]
    [InlineData("""["6.", "5.?", "6."]""", "'?'")]
    [InlineData("""["6.", "6.3", "6."]""", "Rows[1]")]
    [InlineData("""["6.", 4, "6."]""", "Rows[1]")]
    public void A_row_that_does_not_fit_is_refused_naming_it(string rows, string says)
    {
        var map = MapScenarioLoader.Load(Map(rows));

        Assert.False(map.IsSuccess);
        Assert.Contains(says, map.Error);
    }

    [Theory]
    [InlineData("""{ "ab": {"Terrain": 1} }""")]
    [InlineData("""{ "3": {"Terrain": 1} }""")]
    [InlineData("""{ ".": {"Biome": 1} }""")]
    [InlineData("""{ ".": {"Terrain": 1, "Water": "sim"} }""")]
    public void A_letter_badly_described_is_refused(string legend)
    {
        var map = MapScenarioLoader.Load(Map("""["6.", "6.", "6."]""", legend: legend));

        Assert.False(map.IsSuccess);
        Assert.Contains("Legend", map.Error);
    }

    [Fact]
    public void A_whole_avenue_is_one_item_with_its_own_pavement()
    {
        var map = MapScenarioLoader.Load(Map("""["6.", "6.", "6."]""",
            """[{ "Name": "Prumo", "X": 1, "Y": 1, "Pavement": {"Street": "Asphalt", "Sidewalk": "Stone", "SidewalkWidth": 1}, "Streets": [{"X": 1, "Y": 0, "Width": 4, "Depth": 2}] }]"""));

        Assert.True(map.IsSuccess, map.Error);
        var city = Assert.Single(map.Value!.Settlements);
        Assert.Equal(8, city.Streets.Distinct().Count());
        Assert.Equal(3, city.StreetReach);
        Assert.Equal("Asphalt", city.Pavement!.Street);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    public void An_avenue_wider_than_the_map_is_refused(int width)
    {
        var map = MapScenarioLoader.Load(Map("""["6.", "6.", "6."]""", $$"""[{ "Name": "Prumo", "X": 1, "Y": 1, "Streets": [{"X": 0, "Y": 0, "Width": {{width}}}] }]"""));

        Assert.False(map.IsSuccess);
        Assert.Contains("Width", map.Error);
    }

    [Theory]
    [InlineData("aaab", 4, "3ab")]
    [InlineData("abab", 2, "ab|ab")]
    [InlineData("aaaa", 2, "2a|2a")]
    public void Rows_count_repeated_letters_line_by_line(string letters, int width, string expected) =>
        Assert.Equal(expected, string.Join('|', MapRows.Lines(letters.ToCharArray(), width)));

    [Theory]
    [InlineData(40, true)]
    [InlineData(41, false)]
    public void A_scenario_may_declare_a_tower_of_up_to_forty_floors(int floors, bool valid) => Assert.Equal(valid, new BuildingShape(12, 12, floors).IsValid);

    /// <summary>As duas cidades do filho das estrelas: a de campo segue de terra, a grande é asfaltada, contém todos os prédios dela dos dois lados dos rios e fica a cerca de meia
    /// hora a pé (1,4 m/s, célula de 1,5 m).</summary>
    [Fact]
    public void The_big_city_owns_every_block_and_lies_half_an_hour_away_from_the_farm_town()
    {
        var world = PackFixtures.World(PackFixtures.Edit(PackFixtures.Read("periods", "campina-do-poente.json"), root => root.Remove(PeriodPacks.Key)), HeroPacksTests.Read("filho-do-poente")).World;
        var town = world.Cities.MinBy(c => c.Location.X)!;
        var big = world.Cities.Single(c => c.Name == "Prumo");

        var bounds = CityOccupancy.ResolveGrownBounds(world, big, 0).Bounds;
        var streets = world.Map.Settlements.Single(s => s.Cell == big.Location).Streets;
        Assert.True(world.Buildings.Count(b => b.Position is { } at && bounds.Contains(at)) >= 200);
        Assert.True(StreetPavement.IsAsphalt(world, big));
        Assert.True(StreetPavement.IsAsphalt(world, town)); // a cidade pequena também tem rua desenhada; a terra fica nas estradas dos sítios

        double minutes = (streets.Min(c => c.X) - town.Location.X) * 1.5 / 1.4 / 60;
        Assert.InRange(minutes, 25, 35);

        var avenue = Assert.Single(AvenueRows.In(world, [big])!);
        Assert.Contains(avenue.Rows, r => r.Contains('a'));
        Assert.Contains(avenue.Rows, r => r.Contains('c'));
        Assert.DoesNotContain(AvenueRows.RestOf(world, big), c => c.Surface == StreetSurface.Paved && c.Work is null);
    }
}
