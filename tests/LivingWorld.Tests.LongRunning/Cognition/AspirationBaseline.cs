using System.Text.Json;
using System.Text.Json.Nodes;

namespace LivingWorld.Tests.LongRunning.Cognition;

/// <summary>#148: a faixa gravada (<c>tests/baselines/aspirations.json</c>: média ± três erros-padrão entre 20 seeds).
/// Regravar: <c>LW_RECORD_ASPIRATIONS=1 bash scripts/test.sh --project longrunning --filter Ten_years_of_wishes</c>.</summary>
internal static class AspirationBaseline
{
    public static void Check(string name, double[] values)
    {
        string path = Path.Combine(RepoRoot(), "tests", "baselines", "aspirations.json");
        double mean = values.Average();
        if (Environment.GetEnvironmentVariable("LW_RECORD_ASPIRATIONS") == "1")
        {
            double error = Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / (values.Length - 1) / values.Length);
            var record = new JsonObject { [name] = new JsonObject { ["Min"] = Math.Round(mean - 3 * error, 3), ["Max"] = Math.Round(mean + 3 * error, 3) } };
            File.WriteAllText(path, record.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        }

        var range = JsonNode.Parse(File.ReadAllText(path))![name]!;
        Assert.InRange(mean, (double)range["Min"]!, (double)range["Max"]!);
        Assert.InRange(mean, 0.01, 0.99);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "tests", "baselines"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("tests/baselines não encontrado");
    }
}
