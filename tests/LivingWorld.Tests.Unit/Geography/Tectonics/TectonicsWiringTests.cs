using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Tectonics;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Geography;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Observation;

namespace LivingWorld.Tests.Unit.Geography.Tectonics;

/// <summary>#310: a tectônica chega ao mundo pelo mapa local. O cenário com <c>Climate.Weather.Planet.Tectonics</c> põe o mapa
/// num lugar do planeta (terra firme) e o mapa herda dali a altitude da base (que esfria a célula: tempo, conforto) e a
/// amplitude do relevo (custo de subir). Sem tectônica o mapa é byte a byte o de antes; o mapa autorado não muda.</summary>
public sealed class TectonicsWiringTests
{
    /// <summary>Continentes colidindo em 0° (cordilheira) e se afastando em 180°, sem ruído: lugar de serra × lugar de planície.</summary>
    private static readonly TectonicsRules Colliding = TectonicsRules.Earth with
    {
        HotspotCount = 0,
        BoundaryWarp = 0,
        InteriorReliefM = 0,
        ContinentalFraction = 1,
        Plates =
        [
            new PlateRules { CenterLonDeg = -90, SpeedCmPerYear = 2, HeadingDeg = 90, Continental = true },
            new PlateRules { CenterLonDeg = 90, SpeedCmPerYear = 2, HeadingDeg = 270, Continental = true },
        ],
    };

    private static JsonObject Scenario(string file = "default.json") =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(ObservatoryFixture.RepoRoot(), "scenarios", file)))!.AsObject();

    private static JsonObject WithTectonics(JsonObject root, TectonicsRules tectonics, double latitude = -1)
    {
        var climate = root["Climate"] as JsonObject ?? new JsonObject { ["Enabled"] = true };
        var weather = climate["Weather"] as JsonObject ?? new JsonObject();
        weather["LatitudeDeg"] = latitude;
        weather["Planet"] = new JsonObject { ["Tectonics"] = JsonSerializer.SerializeToNode(tectonics) };
        climate["Weather"] = weather;
        root["Climate"] = climate;
        return root;
    }

    private static WorldMap Map(JsonObject root) => MapScenarioLoader.Load(root.ToJsonString()).Value!;

    private static IEnumerable<string> Shape(WorldMap map) => map.Cells.Select(c =>
        $"{c.Coord} {c.Terrain.Id} {c.Biome.Id} {c.Altitude} {c.HasWater} {string.Join(',', c.Resources.Select(r => r.Id))} {c.Temperature}");

    [Fact]
    public void Without_tectonics_the_procedural_map_is_the_one_from_before_byte_for_byte()
    {
        var root = Scenario();
        var loaded = Map(root);
        var before = MapGenerator.Generate(loaded.Seed, loaded.Width, loaded.Height, root["RegionSize"]!.GetValue<int>(),
            loaded.Catalog, loaded.Cost, loaded.Settlements).Value!;
        Assert.Equal(Shape(before), Shape(loaded));
        root["Climate"] = new JsonObject { ["Enabled"] = true, ["Weather"] = new JsonObject { ["Planet"] = new JsonObject() } };
        Assert.Equal(Shape(before), Shape(Map(root))); // planeta declarado sem tectônica: o mesmo mapa
    }

    [Fact]
    public void With_tectonics_only_the_altitude_changes_and_it_follows_the_site()
    {
        var plain = Map(Scenario());
        var mountain = Map(WithTectonics(Scenario(), Colliding with { SiteLongitudeDeg = -1 }));
        var site = PlanetTectonics.Site(PlanetTectonics.Generate(Colliding, 6371, plain.Seed), Colliding, -1, -1).Value!;
        Assert.Equal(Landform.MountainBelt, site.Landform);
        Assert.True(site.Relief.BaseAltitude >= 13, $"serra a {site.ElevationM} m");
        Assert.Equal(PlanetTectonics.MaxLocalReliefSteps, site.Relief.ReliefSteps);

        Assert.Equal(plain.Cells.Select(c => (c.Coord, c.Terrain, c.Biome, c.HasWater, c.Resources.Count)),
            mountain.Cells.Select(c => (c.Coord, c.Terrain, c.Biome, c.HasWater, c.Resources.Count)));
        Assert.All(mountain.Cells.Zip(plain.Cells), pair =>
            Assert.Equal(site.Relief.BaseAltitude + pair.Second.Altitude, pair.First.Altitude)); // amplitude 9 = o sorteio 0–9 de antes
    }

    [Fact]
    public void A_mountain_site_is_colder_and_steeper_than_a_lowland_site()
    {
        var mountain = Map(WithTectonics(Scenario(), Colliding with { SiteLongitudeDeg = -1 }));
        var lowland = Map(WithTectonics(Scenario(), Colliding with { SiteLongitudeDeg = -89 }));

        Assert.Single(lowland.Cells.Select(c => c.Altitude).Distinct()); // planície longe do limite: plana
        Assert.True(mountain.Cells.Average(c => c.Temperature) < lowland.Cells.Average(c => c.Temperature) - 10);
        double Climb(WorldMap map) => map.Cells.Where(c => c.Coord.X + 1 < map.Width)
            .Sum(c => MovementCost.Between(map, c.Coord, new CellCoord(c.Coord.X + 1, c.Coord.Y)));
        Assert.True(Climb(mountain) > Climb(lowland), "subir a serra custa mais que andar na planície");
        Assert.True(mountain.TryGetBaseClimate(new CellCoord(5, 5), out float cold, out _));
        Assert.True(lowland.TryGetBaseClimate(new CellCoord(5, 5), out float warm, out _));
        Assert.True(cold < warm, "a base fria do lugar alto é a que o tempo e o conforto leem");
    }

    [Fact]
    public void A_site_at_sea_moves_to_the_nearest_land_on_the_same_latitude()
    {
        var rules = Colliding with
        {
            ContinentalFraction = 0.6,
            Plates = [Colliding.Plates![0], Colliding.Plates[1] with { Continental = false }],
        };
        var map = PlanetTectonics.Generate(rules, 6371, 1);
        var site = PlanetTectonics.Site(map, rules, -1, 45).Value!;
        Assert.True(map.IsLand(site.Cell));
        Assert.Equal(map.LatitudeOf(map.RowOf(-1)), site.LatitudeDeg);
        Assert.Equal(-1, site.LongitudeDeg, 6); // a costa do continente a oeste de 0°
        Assert.True(site.Volcanic, "costa de subducção: arco vulcânico");

        var ocean = Colliding with { ContinentalFraction = 0, Plates = [rules.Plates[1], rules.Plates[1] with { CenterLonDeg = -90 }] };
        Assert.StartsWith("Tectonics: nenhuma terra", PlanetTectonics.Site(PlanetTectonics.Generate(ocean, 6371, 1), ocean, -1, 0).Error);
    }

    [Fact]
    public void The_world_loads_with_tectonics_and_bad_data_fails_naming_the_field()
    {
        var loaded = ScenarioLoaderV2.LoadWorld(WithTectonics(Scenario(), Colliding with { SiteLongitudeDeg = -1 }).ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        Assert.NotNull(loaded.Value.World.ClimateRules.Weather?.Planet?.Tectonics);
        Assert.True(loaded.Value.World.Map.Cells.Min(c => c.Altitude) >= 13);
        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(loaded.Value.World));
        Assert.Equal(Colliding.Plates!, reopened.ClimateRules.Weather!.Planet!.Tectonics!.Plates!);
        Assert.Equal(WorldSnapshot.CanonicalHash(loaded.Value.World), WorldSnapshot.CanonicalHash(reopened));

        var bad = ScenarioLoaderV2.LoadWorld(WithTectonics(Scenario(), TectonicsRules.Earth with { PlateCount = 0 }).ToJsonString());
        Assert.False(bad.IsSuccess);
        Assert.Contains("Climate.Weather.Planet.Tectonics.PlateCount", bad.Error);
    }

    [Fact]
    public void An_authored_map_keeps_its_cells_and_a_planet_without_tectonics_stays_out_of_the_snapshot()
    {
        var authored = Map(Scenario(Path.Combine("periods", "sandbox-casal.json")));
        var withPlates = Map(WithTectonics(Scenario(Path.Combine("periods", "sandbox-casal.json")), TectonicsRules.Earth, 51.8));
        Assert.Equal(Shape(authored), Shape(withPlates));
        Assert.DoesNotContain("Tectonics", JsonSerializer.Serialize(PlanetRules.Default));
    }
}
