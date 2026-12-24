using System.Text.Json.Nodes;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Workers;

/// <summary>O cenário JSON de uma medida, com os pacotes somados (#162).</summary>
internal static class ScenarioSource
{
    public static string Read(string path, IEnumerable<string> packPaths)
    {
        var packs = packPaths.Select(p => Or(WorldPack.Parse(File.ReadAllText(p), label: p))).ToList();
        return Or(WorldPackMerger.Apply(File.ReadAllText(path), packs)).Json;
    }

    public static (WorldState World, WorldClock Clock) World(string json, ulong seed)
    {
        var root = JsonNode.Parse(json)!;
        root["Seed"] = seed;
        return Or(ScenarioLoaderV2.LoadWorld(root.ToJsonString()));
    }

    private static T Or<T>(LivingWorld.Domain.Shared.Result<T> result) =>
        result.IsSuccess ? result.Value! : throw new InvalidOperationException(result.Error);
}
