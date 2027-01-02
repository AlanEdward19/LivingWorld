using System.Text.Json.Nodes;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1369: a mobília do trabalho por dado: o prédio alto com elevador e andares iguais, a gente na mesa dela, e o mundo salvo que reabre com tudo isso.</summary>
public sealed class WorkPlaces1369Tests
{
    private const int Newspaper = 26;

    private static WorldState Town(Func<WorldState, bool>? until = null)
    {
        var (world, clock) = Load();
        for (int h = 0; h < 72 && until?.Invoke(world) == false; h++) clock.Tick(world); // as vagas se preenchem nos primeiros dias
        return world;
    }

    internal static (WorldState World, WorldClock Clock) Load()
    {
        string scenarios = Path.Combine(SandboxFixtures.RepoRoot(), "scenarios");
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(scenarios, "periods", "campina-do-poente.json")))!.AsObject();
        var ids = root["Packs"]?.AsArray().Select(x => x!.GetValue<string>()).ToArray() ?? [];
        root.Remove("Packs");
        string json = root.ToJsonString();
        foreach (var id in ids)
            json = WorldPackMerger.Apply(json, [WorldPack.Parse(File.ReadAllText(Path.Combine(scenarios, "packs", id, "pack.json"))).Value!]).Value!.Json;
        return ScenarioLoaderV2.LoadWorld(json).Value;
    }

    [Fact]
    public void The_town_with_its_furniture_reopens_as_it_was_saved()
    {
        var world = Town();
        string saved = WorldSnapshot.Serialize(world);
        var back = PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(world, out _));
        string read = WorldSnapshot.Serialize(back);
        Assert.Equal("", Different(saved, read));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(back));
    }

    /// <summary>O pedaço em que os dois textos dizem outra coisa; vazio se dizem o mesmo (2.0 e 2 são o mesmo número). Lê os dois juntos, sem montar a árvore: são 135 MB cada um.</summary>
    private static string Different(string a, string b)
    {
        byte[] one = System.Text.Encoding.UTF8.GetBytes(a), two = System.Text.Encoding.UTF8.GetBytes(b);
        var options = new System.Text.Json.JsonReaderOptions { MaxDepth = 256 };
        var x = new System.Text.Json.Utf8JsonReader(one, options);
        var y = new System.Text.Json.Utf8JsonReader(two, options);
        while (true)
        {
            bool more = x.Read();
            if (more != y.Read()) return "um acaba antes do outro";
            if (!more) return "";
            bool same = x.TokenType == y.TokenType && (x.ValueSpan.SequenceEqual(y.ValueSpan)
                || (x.TokenType == System.Text.Json.JsonTokenType.Number ? x.GetDouble() == y.GetDouble()
                    : x.TokenType is System.Text.Json.JsonTokenType.String or System.Text.Json.JsonTokenType.PropertyName && x.GetString() == y.GetString()));
            if (!same) return $"{Near(one, x.TokenStartIndex)}\n|\n{Near(two, y.TokenStartIndex)}";
        }

        static string Near(byte[] text, long at) => System.Text.Encoding.UTF8.GetString(text, (int)Math.Max(0, at - 200), (int)Math.Min(300, text.Length - Math.Max(0, at - 200)));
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
