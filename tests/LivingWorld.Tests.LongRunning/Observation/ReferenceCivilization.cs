using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Simulation.Observation;

namespace LivingWorld.Tests.LongRunning.Observation;

/// <summary>#141: a corrida do cenário de referência (bloco <c>Reference</c> de <c>tests/baselines/civilization-diversity.json</c>), uma
/// seed por arquivo. Os séculos de todas as seeds não cabem num runner da noite, então ela se divide como o século (AD-371): com
/// <c>LW_REFERENCE_SHARD=k/n</c> cada runner simula as seeds com <c>índice % n == k</c> e grava em <c>LW_REFERENCE_DIR</c>; sem o
/// shard e com a pasta, o teste lê as corridas de lá; sem nenhum dos dois, simula todas neste processo.</summary>
public static class ReferenceCivilization
{
    /// <summary>Uma seed: a série anual (a do <c>civ-report</c>) e as propriedades violadas em algum ano.</summary>
    public sealed record SeedResult(SeedRun Run, IReadOnlyList<string> Violations);

    /// <summary>O que o baseline pede.</summary>
    public sealed record Request(string Scenario, ulong FirstSeed, int Seeds, int Years);

    public static string? ShardSpec => Environment.GetEnvironmentVariable("LW_REFERENCE_SHARD");

    public static string? RunsDir => Environment.GetEnvironmentVariable("LW_REFERENCE_DIR");

    public static string FileOf(string dir, ulong seed) => Path.Combine(dir, $"reference-seed-{seed:D2}.json");

    /// <summary>As seeds do shard <c>k/n</c>, na ordem.</summary>
    public static ulong[] SeedsOf(string shard, Request request)
    {
        var parts = shard.Split('/');
        if (parts.Length != 2 || !int.TryParse(parts[0], out int k) || !int.TryParse(parts[1], out int n) || n < 1 || k < 0 || k >= n)
            throw new ArgumentException($"LW_REFERENCE_SHARD inválido: '{shard}' (esperado k/n, 0 <= k < n)");
        return Enumerable.Range(0, request.Seeds).Where(i => i % n == k).Select(i => request.FirstSeed + (ulong)i).ToArray();
    }

    public static SeedResult Simulate(string scenarioJson, ulong seed, int years)
    {
        long initialNet = 0;
        var violations = new List<string>();
        var run = CivilizationRunner.Run(scenarioJson, seed, years,
            onStart: w => initialNet = ReferenceCivilizationTests.NetCoin(w),
            afterYear: (w, sample) =>
            {
                foreach (var v in new[]
                {
                    ReferenceCivilizationTests.ExtinctionViolation(sample), ReferenceCivilizationTests.LongevityViolation(w),
                    ReferenceCivilizationTests.CoinViolation(w, initialNet),
                })
                    if (v is not null) violations.Add($"seed {seed}: {v}");
            });
        return new SeedResult(run, violations);
    }

    /// <summary>Todas as seeds do pedido, na ordem: da pasta dos shards, se houver, ou simuladas aqui em paralelo.</summary>
    public static SeedResult[] All(string scenarioJson, Request request)
    {
        var seeds = SeedsOf("0/1", request);
        if (ShardSpec is null && RunsDir is { } dir)
            return seeds.Select(seed => FileOf(dir, seed)).Select(file => File.Exists(file)
                ? Deserialize(File.ReadAllText(file))
                : throw new InvalidOperationException($"LW_REFERENCE_DIR sem {Path.GetFileName(file)}: rode os shards antes")).ToArray();
        var results = new SeedResult[seeds.Length];
        Parallel.For(0, seeds.Length, i => results[i] = Simulate(scenarioJson, seeds[i], request.Years));
        return results;
    }

    /// <summary>O arquivo é o próprio relatório da seed, mais as violações: o double volta ao mesmo valor (formato mais curto do .NET).</summary>
    public static string Serialize(string scenario, SeedResult result)
    {
        var root = JsonNode.Parse(CivilizationReport.ToJson(scenario, [result.Run]))!.AsObject();
        root["violations"] = new JsonArray(result.Violations.Select(v => (JsonNode)v).ToArray());
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n";
    }

    public static SeedResult Deserialize(string json)
    {
        var root = JsonNode.Parse(json)!;
        var seed = root["seeds"]!.AsArray().Single()!;
        var years = seed["years"]!.AsArray().Select(y => new WorldYearSample(
            y!["year"]!.GetValue<int>(), y["tick"]!.GetValue<long>(), Metrics(y["world"]!),
            y["cities"]!.AsArray().Select(c => new CitySample(c!["id"]!.GetValue<string>(), Metrics(c["metrics"]!))).ToList())).ToList();
        return new SeedResult(new SeedRun(seed["seed"]!.GetValue<ulong>(), years),
            root["violations"]!.AsArray().Select(v => v!.GetValue<string>()).ToList());
    }

    private static Dictionary<string, double> Metrics(JsonNode node) =>
        node.AsObject().ToDictionary(kv => kv.Key, kv => kv.Value!.GetValue<double>(), StringComparer.Ordinal);
}
