using System.Text.Json.Nodes;
using LivingWorld.Domain.Economy;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Mining;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Economy.Mining;

/// <summary>#308: a vila de serra do menu (<c>scenarios/periods/vale-da-serra.json</c>), para os testes de mina, rota, lavoura e gruta.</summary>
internal static class MountainVillage
{
    internal const int Ore = 6, Stone = 5, MineType = 3, ForgeType = 2;

    internal static JsonObject Scenario()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LivingWorld.slnx")) && !Directory.Exists(Path.Combine(dir.FullName, "scenarios"))) dir = dir.Parent;
        return JsonNode.Parse(File.ReadAllText(Path.Combine(dir!.FullName, "scenarios", "periods", "vale-da-serra.json")))!.AsObject();
    }

    internal static (WorldState World, WorldClock Clock) Load(Action<JsonObject>? edit = null)
    {
        var root = Scenario();
        edit?.Invoke(root);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value;
    }

    internal static Workplace MineOf(WorldState world) => world.Workplaces.Single(w => w.LocationType.Id == MineType);
    internal static ProductionRecipe RecipeOf(WorldState world) => world.EconomyCatalog.Recipes[MineType];

    /// <summary>Um turno de mina direto, com o que sai indo ao depósito (sem o resto do mundo).</summary>
    internal static SortedDictionary<int, long> Shift(WorldState world, double workerDays)
    {
        var mine = MineOf(world);
        var got = MineWorks.Work(world, mine, RecipeOf(world), world.EconomyRules, workerDays);
        return got;
    }
}
