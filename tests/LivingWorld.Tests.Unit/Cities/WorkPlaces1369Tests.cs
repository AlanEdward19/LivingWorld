using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Snapshot;
using LivingWorld.Tests.Unit.Sandbox;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1369: a mobília do trabalho por dado: o prédio alto com elevador e andares iguais, a gente na mesa dela, e o mundo salvo que reabre com tudo isso.</summary>
public sealed class WorkPlaces1369Tests
{
    private const int Newspaper = 20;

    private static WorldState Town(Func<WorldState, bool>? until = null)
    {
        string scenarios = Path.Combine(SandboxFixtures.RepoRoot(), "scenarios");
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(scenarios, "periods", "campina-do-poente.json")))!.AsObject();
        var ids = root["Packs"]?.AsArray().Select(x => x!.GetValue<string>()).ToArray() ?? [];
        root.Remove("Packs");
        string json = root.ToJsonString();
        foreach (var id in ids)
            json = WorldPackMerger.Apply(json, [WorldPack.Parse(File.ReadAllText(Path.Combine(scenarios, "packs", id, "pack.json"))).Value!]).Value!.Json;
        var (world, clock) = ScenarioLoaderV2.LoadWorld(json).Value;
        for (int h = 0; h < 72 && until?.Invoke(world) == false; h++) clock.Tick(world); // as vagas se preenchem nos primeiros dias
        return world;
    }

    [Fact]
    public void The_town_with_its_furniture_reopens_as_it_was_saved()
    {
        var world = Town();
        var saved = JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject();
        var back = PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(world, out _));
        var read = JsonNode.Parse(WorldSnapshot.Serialize(back))!.AsObject();
        Assert.Equal("", Different(saved, read, ""));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(back));
    }

    /// <summary>O caminho do primeiro valor que mudou.</summary>
    private static string Different(JsonNode? a, JsonNode? b, string at)
    {
        if (JsonNode.DeepEquals(a, b)) return "";
        if (a is JsonObject x && b is JsonObject y)
            foreach (var key in x.Select(p => p.Key).Union(y.Select(p => p.Key)))
                if (Different(x[key], y[key], $"{at}.{key}") is { Length: > 0 } inner) return inner;
        if (a is JsonArray p1 && b is JsonArray p2 && p1.Count == p2.Count)
            for (int i = 0; i < p1.Count; i++)
                if (Different(p1[i], p2[i], $"{at}[{i}]") is { Length: > 0 } inner) return inner;
        return $"{at}: {a?.ToJsonString()[..Math.Min(80, a.ToJsonString().Length)]} | {b?.ToJsonString()[..Math.Min(80, b.ToJsonString().Length)]}";
    }

    [Fact]
    public void Every_upper_floor_of_the_newspaper_is_furnished_the_same_and_the_last_is_the_boss()
    {
        var world = Town();
        var building = world.Buildings.First(b => b.BuildingTypeId == Newspaper);
        var pieces = HomeFurniture.Of(building, world.ObjectCatalog!);
        int floors = BuildingLayoutCache.Of(building).Layout.Floors;
        Assert.True(world.ObjectCatalog!.Rooms!.HasElevator(floors));
        List<(string, CellCoord, int)> On(int floor) => [.. pieces.Where(p => p.Spot?.Floor == floor).Select(p => (p.Id, p.Spot!.Value.Cell, p.Spot.Value.Facing))];
        Assert.True(On(1).Count(p => p.Item1 == "news-desk") >= 12);
        for (int floor = 2; floor < floors - 1; floor++) Assert.Equal(On(1), On(floor));
        Assert.Contains(On(floors - 1), p => p.Item1 == "boss-desk");
        Assert.DoesNotContain(On(floors - 1), p => p.Item1 == "news-desk");
        Assert.Contains(On(0), p => p.Item1 == "printing-press");
    }

    [Fact]
    public void Each_journalist_has_a_place_of_their_own()
    {
        static Workplace Paper(WorldState w) => w.Workplaces.First(p => p.LocationType.Id == Newspaper);
        static int Busy(WorldState w) => Paper(w).Employees.Count(id => WorkPosts.At(w, w.FindBuilding(Paper(w).Building!.Value)!, w.FindNpc(id)!) is not null);
        var world = Town(until: w => Busy(w) > 3); // a redação enche no expediente: ninguém trabalha fora do mapa
        Assert.True(Busy(world) > 3, $"{Busy(world)} na mesa, de {Paper(world).Employees.Count}");
        var paper = Paper(world);
        var building = world.FindBuilding(paper.Building!.Value)!;
        var spots = paper.Employees.Select(id => WorkPosts.For(world, world.FindNpc(id)!, building, paper)).ToList();
        Assert.True(spots.Count > 1, $"{spots.Count} no jornal");
        Assert.All(spots, s => Assert.NotNull(s));
        Assert.Equal(spots.Count, spots.Select(s => (s!.Value.Floor, s.Value.Cell)).Distinct().Count());
        Assert.Contains(spots, s => s!.Value.Object == "news-desk");
        Assert.All(spots, s => Assert.Contains(world.ObjectCatalog!.Find(s!.Value.Object)!.Uses!, u => u.Id == s.Value.Use));
    }
}
