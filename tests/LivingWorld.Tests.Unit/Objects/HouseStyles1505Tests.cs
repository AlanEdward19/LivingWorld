using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Objects;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Packs.Presentation;
using LivingWorld.Tests.Unit.Packs;

namespace LivingWorld.Tests.Unit.Objects;

/// <summary>#1505: duas casas do mesmo tipo não são iguais por dentro: os móveis trocam pelo dado, e madeira, tecido, piso e parede são do gosto de cada uma.</summary>
public class HouseStyles1505Tests
{
    private static readonly string Map = PackFixtures.Edit(PackFixtures.Read("periods", "campina-do-poente.json"), root => root.Remove(PeriodPacks.Key));

    private static IReadOnlyList<FloorRooms> Rooms(Building b, ObjectCatalog c) => BuildingRooms.Of(b, c).Floors;

    [Fact]
    public void Homes_of_one_type_differ_and_the_same_world_gives_the_same_homes()
    {
        var world = PackFixtures.World(Map).World;
        var again = PackFixtures.World(Map).World;
        var catalog = world.ObjectCatalog!;
        var flats = world.Buildings.Where(b => catalog.RepeatedFurnishingFor(b, false).Contains("stove") && HouseStyles.Of(world, b, Rooms(b, catalog)).Count > 1).ToList();
        Assert.True(flats.Count > 20, $"{flats.Count} prédios");
        Assert.True(flats.Select(b => string.Join(",", catalog.RepeatedFurnishingFor(b, false))).Distinct().Count() > 8);
        Assert.True(flats.Select(b => HouseStyles.Of(world, b, Rooms(b, catalog))[1].Id).Distinct().Count() > 6);

        var tall = flats.MaxBy(b => Rooms(b, catalog).Count)!;
        var floors = HouseStyles.Of(world, tall, Rooms(tall, catalog));
        Assert.True(floors.Select(s => s.Id).Distinct().Count() > 1, "cada andar é um lar");
        int mixed = flats.Count(b => !catalog.RepeatedFurnishingFor(b, false, 1).SequenceEqual(catalog.RepeatedFurnishingFor(b, false, 2)));
        Assert.True(mixed > flats.Count * 0.8, $"{mixed} de {flats.Count} prédios com andares diferentes entre si");

        var twin = again.FindBuilding(tall.Id)!;
        Assert.Equal(floors.Select(s => s.Id), HouseStyles.Of(again, twin, Rooms(twin, again.ObjectCatalog!)).Select(s => s.Id));
        Assert.Equal(HomeFurniture.Of(tall, catalog, 0), HomeFurniture.Of(twin, again.ObjectCatalog!, 0));
    }

    [Fact]
    public void A_workplace_keeps_its_own_floor_and_a_house_has_one_taste()
    {
        var world = PackFixtures.World(Map).World;
        var catalog = world.ObjectCatalog!;
        foreach (var b in world.Buildings)
        {
            var rooms = Rooms(b, catalog);
            var styles = HouseStyles.Of(world, b, rooms);
            if (!rooms.Any(f => f.Rooms.Any(r => r.Kind == "quarto"))) Assert.Empty(styles);
            else if (rooms.Count(f => f.Rooms.Any(r => r.Kind == "cozinha")) < 2) Assert.Single(styles.Distinct());
        }
    }

    [Theory]
    [InlineData("""[{"id":"a","pieces":{"wood":"azul"}}]""", "pieces.wood")]
    [InlineData("""[{"id":"a","floors":{"sala":{"kind":"lama","color":"aabbcc"}}}]""", "floors.sala")]
    [InlineData("""[{"id":"a","teto":1}]""", "teto")]
    [InlineData("""[{"id":"a"},{"id":"a"}]""", "houseStyles")]
    public void A_wrong_style_says_where(string styles, string where)
    {
        var read = PresentationLoader.Load(JsonNode.Parse("{\"Presentation\":{\"houseStyles\":" + styles + "}}")!.AsObject());
        Assert.False(read.IsSuccess);
        Assert.Contains(where, read.Error);
    }

    /// <summary>A troca é de gosto, não de uso: quem perde o sofá por uma poltrona deixaria de poder sentar junto.</summary>
    [Fact]
    public void A_swap_that_takes_a_use_away_from_the_house_is_refused()
    {
        var wrong = PackFixtures.Edit(Map, root => root["FurnishingSwaps"] = JsonNode.Parse("""{"sofa":["armchair"]}"""));
        Assert.Contains("'armchair' não tem o uso", LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(WorldPackMerger.Apply(wrong, []).Value!.Json).Error);
    }

    [Fact]
    public void The_scenario_brings_its_own_styles_and_a_swap_must_exist()
    {
        var mine = PackFixtures.Edit(Map, root => root["Presentation"]!["houseStyles"] = JsonNode.Parse("""[{"id":"so-este","walls":{"sala":"112233"}}]"""));
        Assert.Equal("so-este", Assert.Single(HouseStyles.Of(PackFixtures.World(mine).World)).Id);

        var wrong = PackFixtures.Edit(Map, root => root["FurnishingSwaps"] = JsonNode.Parse("""{"sofa":["nada"]}"""));
        Assert.Contains("FurnishingSwaps.sofa", WorldPackMerger.Apply(wrong, []) is { IsSuccess: true } merged ? LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(merged.Value!.Json).Error : WorldPackMerger.Apply(wrong, []).Error);
    }

    [Fact]
    public void A_bigger_floor_has_more_rooms_and_more_furniture_and_a_small_one_has_the_list_it_always_had()
    {
        var grown = PackFixtures.World(Map).World;
        var plain = PackFixtures.World(PackFixtures.Edit(Map, root => root["HomesBySize"] = Off())).World;
        var (after, before) = (grown.ObjectCatalog!, plain.ObjectCatalog!);
        int small = 0, big = 0;
        foreach (var b in grown.Buildings.Where(b => after.RepeatedFurnishingFor(b, false).Contains("stove")))
        {
            var twin = plain.FindBuilding(b.Id)!;
            int cells = ObjectCatalog.CellsOf(b);
            int more = after.RepeatedFurnishingFor(b, false).Count - before.RepeatedFurnishingFor(twin, false).Count;
            if (cells < 60) { small++; Assert.Equal(0, more); }
            if (cells < 100) continue;
            big++;
            Assert.True(more >= 10, $"{cells} células, {more} móveis a mais");
            Assert.True(Rooms(b, after)[1].Rooms.Count > Rooms(twin, before)[1].Rooms.Count, $"{cells} células");
        }
        Assert.True(big > 0, $"pequenos {small}, grandes {big}");

        // no banheiro só o que é dele
        foreach (var b in grown.Buildings.Where(b => after.RepeatedFurnishingFor(b, false).Contains("stove")))
            foreach (var piece in HomeFurniture.Of(b, after))
                if (piece.Spot is { } spot && HomeFurniture.RoomOf(b, after, spot) == "banheiro")
                    Assert.Contains("banheiro", after.Find(piece.Id)!.Rooms ?? []);

        // tamanho maior nunca tem menos
        var byType = grown.Buildings.Where(b => after.RepeatedFurnishingFor(b, false).Contains("stove")).OrderBy(ObjectCatalog.CellsOf).Select(b => after.RepeatedFurnishingFor(b, false).Count).ToList();
        Assert.True(byType[^1] > byType[0]);
    }

    /// <summary>As regras dos catálogos, todas desligadas pelo id.</summary>
    private static JsonArray Off()
    {
        var rules = new JsonArray();
        foreach (var file in new[] { "home-build", "work-places", "hero-places" })
            foreach (var rule in JsonNode.Parse(PackFixtures.Read("catalog", file + ".json"))!["HomesBySize"]!.AsArray())
                rules.Add(new JsonObject { ["id"] = rule!["id"]!.ToString(), ["has"] = rule["has"]!.DeepClone(), ["fromCells"] = 10_000 });
        return rules;
    }

    [Fact]
    public void A_big_hall_repeats_its_pieces_by_the_space_and_spreads_them_over_the_floor()
    {
        var world = PackFixtures.World(Map).World;
        var catalog = world.ObjectCatalog!;
        var rule = new HomeGrowth("salao-grande", ["salao"], 100, [], ["a", "b"], 50);
        Assert.Equal([2, 4, 6, 16], new[] { 100, 150, 249, 9_000 }.Select(c => rule.FurnitureFor(c).Count()));

        var museum = world.Buildings.First(b => catalog.RepeatedFurnishingFor(b, false).Contains("gang-case-cold"));
        var cases = HomeFurniture.Of(museum, catalog).Where(p => p.Id.StartsWith("gang-case") && p.Spot is { Floor: 1 }).Select(p => p.Spot!.Value.Cell).ToList();
        Assert.True(cases.Count >= 10, $"{cases.Count} vitrines");
        Assert.All(cases, c => Assert.True(cases.Where(o => o != c).Min(o => Math.Abs(o.X - c.X) + Math.Abs(o.Y - c.Y)) >= 3)); // dá para andar em volta
    }

    [Theory]
    [InlineData("""[{"has":["quarto"],"fromCells":9,"every":0}]""", "HomesBySize[0].every")]
    [InlineData("""[{"has":["quarto"],"fromCells":0}]""", "HomesBySize[0].fromCells")]
    [InlineData("""[{"has":["quarto"],"fromCells":9,"rooms":["porao"]}]""", "HomesBySize[0].rooms")]
    [InlineData("""[{"has":["quarto"],"fromCells":9,"furniture":["nada"]}]""", "HomesBySize[0].furniture")]
    [InlineData("""[{"has":["quarto"],"fromCells":9,"teto":1}]""", "teto")]
    public void A_wrong_size_rule_says_where(string rules, string where)
    {
        var merged = WorldPackMerger.Apply(PackFixtures.Edit(Map, root => root["HomesBySize"] = JsonNode.Parse(rules)), []);
        Assert.Contains(where, merged.IsSuccess ? LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(merged.Value!.Json).Error : merged.Error);
    }
}
