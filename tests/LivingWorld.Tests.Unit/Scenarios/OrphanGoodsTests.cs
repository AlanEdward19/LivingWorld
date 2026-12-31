using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Scenarios;

/// <summary>#162: nenhum cenário produz bem que ninguém usa. O teste reprova com o nome do órfão.</summary>
public sealed class OrphanGoodsTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "scenarios"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "scenarios");
    }

    public static TheoryData<string> Files()
    {
        var data = new TheoryData<string>();
        foreach (var file in Directory.GetFiles(Root(), "*.json").Concat(Directory.GetFiles(Path.Combine(Root(), "periods"), "*.json")).Order(StringComparer.Ordinal))
            data.Add(Path.GetRelativePath(Root(), file));
        return data;
    }

    public static TheoryData<string> MenuPeriods() => [.. DefaultPeriodSeeder.PresetIds];

    private static WorldState World(string json)
    {
        var asked = PeriodPacks.Split(json); // o período que já liga pacotes (#812): somados como na criação do mundo
        Assert.True(asked.IsSuccess, asked.Error);
        var packs = asked.Value.Ids.Select(id => WorldPack.Parse(File.ReadAllText(Path.Combine(Root(), "packs", id, "pack.json")), label: id).Value!).ToList();
        var merged = WorldPackMerger.Apply(asked.Value.Json, packs);
        Assert.True(merged.IsSuccess, merged.Error);
        var loaded = ScenarioLoaderV2.LoadWorld(merged.Value!.Json);
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value!.World;
    }

    /// <summary>O que o mundo faz (receita de local e processo) e nada gasta: nem boca, receita, ferramenta, obra, lareira, oficina nova ou móvel.</summary>
    private static List<string> Orphans(WorldState world)
    {
        var economy = world.EconomyRules;
        if (!economy.Enabled) return [];
        var made = new SortedDictionary<int, string>();
        foreach (var (place, recipe) in world.EconomyCatalog.Recipes.OrderBy(r => r.Key))
            foreach (int good in recipe.Outputs.Keys) made.TryAdd(good, $"receita do local {place}");
        foreach (var process in world.ProcessRecipes) made.TryAdd(process.OutputResourceId, $"processo {process.Kind}");

        var used = new HashSet<int> { economy.FoodResourceId, economy.WaterResourceId };
        foreach (var recipe in world.EconomyCatalog.Recipes.Values)
        {
            used.UnionWith(recipe.Inputs.Keys);
            if (recipe.Tool is { } tool) used.Add(tool.ResourceId);
        }
        foreach (var process in world.ProcessRecipes) used.UnionWith(process.Inputs.Keys);
        foreach (var building in world.CityCatalog.BuildingRecipes.Values) used.UnionWith(building.Inputs.Keys.Select(r => r.Id));
        if (world.HearthRules is { } hearth) used.UnionWith([hearth.FuelResourceId, hearth.FibreResourceId, hearth.LampResourceId]); // #189: a casa queima, costura e acende
        if (economy.Venture is { } venture) used.Add(venture.EquipmentResourceId);
        foreach (var item in world.ObjectCatalog?.Home?.Items ?? [])
            foreach (string material in item.Craft?.Materials.Keys ?? []) used.Add(int.Parse(material, System.Globalization.CultureInfo.InvariantCulture));
        return [.. made.Where(m => !used.Contains(m.Key)).Select(m => $"recurso {m.Key} ({m.Value})")];
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Every_good_a_scenario_file_makes_has_a_use(string file) =>
        Assert.Equal([], Orphans(World(File.ReadAllText(Path.Combine(Root(), file)))));

    [Theory]
    [MemberData(nameof(MenuPeriods))]
    public void Every_good_a_menu_period_makes_has_a_use(string period) =>
        Assert.Equal([], Orphans(World(DefaultPeriodSeeder.PayloadFor(period))));

    [Fact]
    public void Every_good_the_code_village_makes_has_a_use() => Assert.Equal([], Orphans(ScenarioRunner.Create(1).World));

    [Fact]
    public void A_good_nobody_uses_is_named()
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(Root(), "test-living-village.json")))!.AsObject();
        root["Recipes"]!["2"]!["Outputs"]!["9"] = 1;
        root["ResourceIds"] = new JsonArray(9);
        Assert.Equal(["recurso 9 (receita do local 2)"], Orphans(World(root.ToJsonString())));
    }
}
