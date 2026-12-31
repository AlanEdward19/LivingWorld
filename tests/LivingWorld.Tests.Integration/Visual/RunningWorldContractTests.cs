using System.Text.Json.Nodes;

namespace LivingWorld.Tests.Integration.Visual;

/// <summary>AD-172: o cliente confere cada snapshot e cada delta contra as formas gravadas e descarta o que diverge. Um mundo
/// rodando (mais ticks do que os usados para gravar), com assinante nos escopos Mundo e Cidade: toda resposta cumpre a forma.</summary>
public class RunningWorldContractTests
{
    internal static JsonNode Recorded(string file)
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "LivingWorld.sln"))) dir = Directory.GetParent(dir)?.FullName;
        return JsonNode.Parse(File.ReadAllText(Path.Combine(dir!, "tests", "contracts", file)))!;
    }

    [Fact]
    public void Every_snapshot_and_delta_of_a_running_world_matches_the_recorded_shapes()
    {
        string[] files = ["shape.world-subscribe.json", "shape.city-subscribe.json", "shape.visual-delta.json"]; // na ordem de Kind
        var shapes = files.Select(Recorded).ToArray();
        var seen = new int[files.Length];
        var divergences = new List<string>();
        RunningWorldSamples.Collect(RunningWorldSamples.RecordedTicks + 60, (kind, sample) =>
        {
            int k = (int)kind;
            divergences.AddRange(ContractShapes.Divergences(sample, shapes[k], $"{files[k]}#{seen[k]++}"));
        });

        int deltas = seen[(int)RunningWorldSamples.Kind.Delta];
        Assert.True(deltas >= 2 * RunningWorldSamples.RecordedTicks, $"poucos deltas: {deltas}");
        Assert.True(divergences.Count == 0, $"{divergences.Count} divergências:\n{string.Join('\n', divergences.Distinct().Take(40))}");
    }
}
