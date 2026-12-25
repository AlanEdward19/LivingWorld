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
        var merged = WorldPackMerger.Apply(scenario, packs, report: (_, e) => thrown ??= e);
        Assert.True(merged.IsSuccess, $"{merged.Error} {thrown}");
        var loaded = ScenarioLoaderV2.LoadWorld(merged.Value!.Json);
        Assert.True(loaded.IsSuccess, loaded.Error);
        loaded.Value.World.AssignPacks(merged.Value.Packs);
        return loaded.Value;
    }

    public static string Edit(string scenario, Action<JsonObject> change)
    {
        var root = JsonNode.Parse(scenario)!.AsObject();
        change(root);
        return root.ToJsonString();
    }
}
