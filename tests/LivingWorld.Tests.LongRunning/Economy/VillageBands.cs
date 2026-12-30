using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LivingWorld.Tests.LongRunning.Economy;

/// <summary>As faixas do século por vila (o menor e o maior valor de vinte seeds), em <c>tests/baselines/&lt;arquivo&gt;</c>: as dez vilas do meio têm de caber. Com
/// <c>LW_RECORD_VILLAGE_BANDS=nome,nome:década</c> só as faixas pedidas vão para a mediana das vilas de agora, com a largura que tinham (#1338), e cada uma leva
/// a causa de <c>LW_RECORD_WHY_VILLAGE_BANDS</c> em <c>_why</c>. Nenhuma alarga.</summary>
internal static class VillageBands
{
    private const string Reasons = "_why";

    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>A faixa <paramref name="name"/> (ou a da década, <c>nome:9</c>) no arquivo.</summary>
    public static double[] Of(JsonObject bands, string name) => At(bands, name).Deserialize<double[]>()!;

    public static JsonObject Load(string file, IReadOnlyDictionary<string, double[]> villages)
    {
        string path = Path.Combine(Root(), "tests", "baselines", file);
        var bands = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        string[] asked = [.. (Environment.GetEnvironmentVariable("LW_RECORD_VILLAGE_BANDS") ?? "").Split(',').Where(villages.ContainsKey)];
        if (asked.Length == 0) return bands;
        foreach (string name in asked) Move(bands, name, villages[name], Environment.GetEnvironmentVariable("LW_RECORD_WHY_VILLAGE_BANDS"));
        File.WriteAllText(path, Text(bands));
        return bands;
    }

    /// <summary>Uma série por linha, e uma causa por linha.</summary>
    internal static string Text(JsonObject bands) => "{\n" + string.Join(",\n", bands.Select(b => $"  \"{b.Key}\": " + (b.Key == Reasons
        ? "{\n" + string.Join(",\n", b.Value!.AsObject().Select(w => $"    \"{w.Key}\": {w.Value!.ToJsonString(Json)}")) + "\n  }"
        : b.Value!.ToJsonString(Json).Replace(",", ", ", StringComparison.Ordinal)))) + "\n}\n";

    internal static void Move(JsonObject bands, string name, double[] villages, string? why)
    {
        if (string.IsNullOrWhiteSpace(why)) throw new InvalidOperationException("faixa movida sem a causa: preencha LW_RECORD_WHY_VILLAGE_BANDS");
        double[] sorted = [.. villages.Order()], old = Of(bands, name);
        double half = (old[1] - old[0]) / 2, middle = (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;
        double low = old[0] >= 0 ? Math.Max(0, middle - half) : middle - half; // a parcela não é negativa: ali a faixa só estreita
        At(bands, name).ReplaceWith(new JsonArray(Math.Round(low, 4), Math.Round(middle + half, 4)));
        if (bands[Reasons] is not JsonObject reasons) bands[Reasons] = reasons = [];
        reasons[name] = why;
    }

    private static JsonNode At(JsonObject bands, string name) =>
        name.Split(':') is [var series, var decade] ? bands[series]![int.Parse(decade)]! : bands[name]!;

    /// <summary>As faixas em que as dez vilas do meio não cabem.</summary>
    public static List<string> Outside(JsonObject bands, IReadOnlyDictionary<string, double[]> villages)
    {
        var outside = new List<string>();
        foreach (var (name, values) in villages)
        {
            double[] sorted = [.. values.Order()], band = Of(bands, name);
            double low = sorted[sorted.Length / 4], high = sorted[sorted.Length - 1 - sorted.Length / 4];
            if (low < band[0] || high > band[1]) outside.Add($"{name}: [{low:F4}; {high:F4}] fora de [{band[0]}; {band[1]}]");
        }
        return outside;
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir!.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        return dir.FullName;
    }
}

/// <summary>A faixa que se muda de lugar não alarga, e não muda sem a causa.</summary>
public class VillageBandsTests
{
    [Fact]
    public void A_moved_band_keeps_its_width_and_carries_the_cause()
    {
        var bands = JsonNode.Parse("""{ "gini": [0.2, 0.6], "fazenda": [[1, 2], [3, 7]] }""")!.AsObject();
        double[] villages = [5, 6, 8, 9];

        VillageBands.Move(bands, "fazenda:1", villages, "a causa");

        Assert.Equal([5, 9], VillageBands.Of(bands, "fazenda:1"));
        Assert.Equal("""{"gini":[0.2,0.6],"fazenda":[[1,2],[5,9]],"_why":{"fazenda:1":"a causa"}}""", JsonNode.Parse(VillageBands.Text(bands))!.ToJsonString());
        Assert.Equal([1, 2], VillageBands.Of(bands, "fazenda:0"));
        Assert.Equal([0.2, 0.6], VillageBands.Of(bands, "gini"));
        Assert.Equal("a causa", (string?)bands["_why"]!["fazenda:1"]);
        VillageBands.Move(bands, "fazenda:0", [0.1, 0.2], "outra");
        Assert.Equal([0, 0.65], VillageBands.Of(bands, "fazenda:0")); // 0,15 ± 0,5
        Assert.Throws<InvalidOperationException>(() => VillageBands.Move(bands, "gini", villages, " "));
        Assert.Empty(VillageBands.Outside(bands, new Dictionary<string, double[]> { ["fazenda:1"] = villages }));
        Assert.Single(VillageBands.Outside(bands, new Dictionary<string, double[]> { ["gini"] = villages }));
    }
}
