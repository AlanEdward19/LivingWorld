using System.Text.Json.Nodes;
using LivingWorld.Simulation.Geography;
using LivingWorld.Simulation.Packs.Presentation;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Geography;

/// <summary>#1369: a estrada com curva por dado (<c>Settlements[].Streets[].Path</c>) e o desenho dela (<c>Presentation.highways</c>).</summary>
public sealed class RoadPath1369Tests
{
    private static JsonNode Line(string json) => JsonNode.Parse(json)!;

    [Fact]
    public void A_straight_path_is_the_same_strip_as_a_rectangle()
    {
        var cells = RoadPath.CellsOf(Line("[[2,6],[12,6]]"), 4, 40, 40)!;
        foreach (int x in Enumerable.Range(2, 10))
            Assert.Equal([4, 5, 6, 7], cells.Where(c => c.X == x).Select(c => c.Y));
        Assert.Equal(cells.Count, cells.Distinct().Count());
    }

    [Fact]
    public void A_bent_path_never_breaks_in_the_middle()
    {
        var cells = RoadPath.CellsOf(Line("[[3,4],[15,7],[24,18],[36,20]]"), 3, 40, 40)!.ToHashSet();
        var seen = new HashSet<LivingWorld.Domain.Geography.CellCoord> { cells.First() };
        var next = new Queue<LivingWorld.Domain.Geography.CellCoord>(seen);
        while (next.TryDequeue(out var at))
            foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                if (new LivingWorld.Domain.Geography.CellCoord(at.X + dx, at.Y + dy) is var near && cells.Contains(near) && seen.Add(near)) next.Enqueue(near);
        Assert.Equal(cells.Count, seen.Count);
    }

    [Theory]
    [InlineData("[[2,6]]", 4)]
    [InlineData("[[2,6],[50,6]]", 4)]
    [InlineData("[[2,6],[\"a\",6]]", 4)]
    [InlineData("[[2,6],[12,6]]", 0)]
    [InlineData("[[2,6],[12,6]]", 99)]
    public void A_wrong_path_is_refused(string line, int wide) => Assert.Null(RoadPath.CellsOf(Line(line), wide, 40, 40));

    [Theory]
    [InlineData("""{"path":[[1,1]]}""", "highways[0].path")]
    [InlineData("""{"path":[[1,1],[9,1]],"style":"trilho"}""", "highways[0].style")]
    [InlineData("""{"path":[[1,1],[9,1]],"signs":[{"kind":"nada"}]}""", "signs[0].kind")]
    [InlineData("""{"path":[[1,1],[9,1]],"signs":[{"kind":"guide","text":["a","b","c","d","e"]}]}""", "signs[0].text")]
    [InlineData("""{"path":[[1,1],[9,1]],"cor":"azul"}""", "cor")]
    public void A_wrong_highway_says_where(string highway, string where)
    {
        var root = JsonNode.Parse("{\"Presentation\":{\"highways\":[" + highway + "]}}")!.AsObject();
        var read = PresentationLoader.Load(root);
        Assert.False(read.IsSuccess);
        Assert.Contains(where, read.Error);
    }

    [Fact]
    public void The_highway_of_the_country_town_lies_on_streets_the_engine_knows()
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "periods", "campina-do-poente.json")))!.AsObject();
        var shown = PresentationLoader.Load(root).Value!.Highways!;
        root.Remove("Packs");
        var world = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value.World;
        var streets = world.Map.Settlements.SelectMany(s => s.Streets).ToHashSet();
        Assert.NotEmpty(shown);
        foreach (var way in shown)
            foreach (var p in way.Path.Take(way.Path.Count - 1))
                Assert.Contains(new LivingWorld.Domain.Geography.CellCoord((int)p[0], (int)p[1]), streets);
    }
}
