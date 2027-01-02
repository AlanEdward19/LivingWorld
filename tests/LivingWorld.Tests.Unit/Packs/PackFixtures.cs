using System.Text.Json.Nodes;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Packs;

/// <summary>#106: cenários de base e pacotes de teste.</summary>
internal static class PackFixtures
{
    public static string Village { get; } = Read("default.json");

    public static string Sandbox { get; } = Read("periods", "sandbox-casal.json");

    public static string Read(params string[] path) => File.ReadAllText(Path.Combine([SandboxFixtures.RepoRoot(), "scenarios", .. path]));

    public static string Json(string id, string blocks, string replaces = "", string requires = "") =>
        $$"""{"format":1,"id":"{{id}}","version":1,"name":"Teste {{id}}","requires":[{{requires}}],"replaces":[{{replaces}}],"blocks":{{blocks}}}""";

    public static WorldPack Pack(string id, string blocks, string replaces = "", string requires = "", PackBlockRegistry? registry = null)
    {
        var pack = WorldPack.Parse(Json(id, blocks, replaces, requires), registry);
        Assert.True(pack.IsSuccess, pack.Error);
        return pack.Value!;
    }

    public static JsonObject Merged(string scenario, params WorldPack[] packs)
    {
        var merged = WorldPackMerger.Apply(scenario, packs);
        Assert.True(merged.IsSuccess, merged.Error);
        return JsonNode.Parse(merged.Value!.Json)!.AsObject();
    }

    public static string Refusal(string scenario, params WorldPack[] packs)
    {
        var merged = WorldPackMerger.Apply(scenario, packs);
        Assert.False(merged.IsSuccess);
        return merged.Error!;
    }

    public static (WorldState World, WorldClock Clock) World(string scenario, params WorldPack[] packs)
    {
        Exception? thrown = null; // a recusa ao jogador não diz onde o loader lançou; o teste diz
        var merged = Merged(scenario, packs, e => thrown ??= e, () => $"{thrown}");
        var loaded = ScenarioLoaderV2.LoadWorld(merged.Json);
        Assert.True(loaded.IsSuccess, loaded.Error);
        loaded.Value.World.AssignPacks(merged.Packs);
        return loaded.Value;
    }

    /// <summary>O cenário já somado aos pacotes dele: dezenas de testes abrem o mesmo, e a soma é um quarto do tempo de abrir um mundo grande. Cada teste ainda abre o seu mundo. Guarda só os
    /// últimos <see cref="Kept"/>: um mundo grande somado são uns 10 MB de texto.</summary>
    private static PackedScenario Merged(string scenario, WorldPack[] packs, Action<Exception> threw, Func<string> why)
    {
        string key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            scenario + string.Concat(packs.Select(p => $"\n{p.Id} {p.Version} {p.Name} {string.Join(',', p.Replaces)} {p.Blocks.ToJsonString()}")))));
        lock (Sums)
            if (Sums.FirstOrDefault(s => s.Key == key).Sum is { } known) return known;
        var sum = WorldPackMerger.Apply(scenario, packs, report: (_, e) => threw(e));
        Assert.True(sum.IsSuccess, $"{sum.Error} {why()}");
        lock (Sums)
        {
            if (Sums.Count >= Kept) Sums.RemoveAt(0);
            Sums.Add((key, sum.Value!));
        }
        return sum.Value!;
    }

    private const int Kept = 12;
    private static readonly List<(string Key, PackedScenario Sum)> Sums = [];

    public static string Edit(string scenario, Action<JsonObject> change)
    {
        var root = JsonNode.Parse(scenario)!.AsObject();
        change(root);
        return root.ToJsonString();
    }
}
