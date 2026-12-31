using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LivingWorld.Api.Periods;
using LivingWorld.Domain.Crime;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Scenarios;

/// <summary>#162: o levantamento de <c>docs/domain/scenario-rules.md</c> diz o que os mundos carregados têm, e o exemplo dele abre.</summary>
public sealed class ScenarioSurveyTests
{
    private static readonly string Root = FindRoot();
    private static readonly string Doc = File.ReadAllText(Path.Combine(Root, "docs", "domain", "scenario-rules.md"));

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "scenarios"))) dir = dir.Parent;
        return dir!.FullName;
    }

    private static string Payload(string scenario)
    {
        if (DefaultPeriodSeeder.PresetIds.Contains(scenario)) return DefaultPeriodSeeder.PayloadFor(scenario);
        string file = Path.Combine(Root, "scenarios", scenario + ".json");
        return File.ReadAllText(File.Exists(file) ? file : Path.Combine(Root, "scenarios", "periods", scenario + ".json"));
    }

    private static WorldState World(string json)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(json);
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value!.World;
    }

    private static string Text(WorldState world, string rule) =>
        typeof(WorldState).GetProperty(rule + ScenarioRules.BlockId)!.GetValue(world) is { } value
            ? JsonSerializer.Serialize(value, value.GetType(), WorldSnapshot.SnapshotJsonOptions) : "null";

    [Fact]
    public void The_survey_table_matches_the_loaded_worlds()
    {
        var table = Doc.Split('\n').Where(l => l.StartsWith('|')).Select(l => l.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray()).ToList();
        var scenarios = table[0][3..];
        var rows = table.Skip(2).ToDictionary(r => r[0].Trim('`'), r => r[3..]);
        Assert.Equal(ScenarioRules.Known.Keys.Order(StringComparer.Ordinal), rows.Keys.Order(StringComparer.Ordinal));

        var code = ScenarioRunner.Create(1).World;
        var wrong = new List<string>();
        for (int i = 0; i < scenarios.Length; i++)
        {
            var world = World(Payload(scenarios[i]));
            foreach (var (rule, cells) in rows)
            {
                string text = Text(world, rule);
                string expected = text == Text(code, rule) ? "=" : text == "null" || text.Contains("\"Enabled\":false", StringComparison.Ordinal) ? "desligado" : "próprio";
                if (cells[i] != expected) wrong.Add($"{rule} em {scenarios[i]}: a página diz '{cells[i]}', o mundo é '{expected}'");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public void The_example_of_the_page_opens()
    {
        var root = JsonNode.Parse(Payload("default"))!.AsObject();
        root["Rules"] = JsonNode.Parse("{" + Regex.Match(Doc, "```json\n(.*?)```", RegexOptions.Singleline).Groups[1].Value + "}")!["Rules"]!.DeepClone();
        var world = World(root.ToJsonString());
        Assert.True(world.DiseaseRules.Enabled);
        Assert.Equal(24, world.EconomyRules.Credit!.WorkingTermMonths);
    }

    [Theory]
    [InlineData("default")]
    [InlineData("test-living-village")]
    [InlineData("vila-pequena")]
    public void The_epoch_pack_gives_the_rules_of_the_code_village(string scenario)
    {
        var pack = WorldPack.Parse(File.ReadAllText(Path.Combine(Root, "scenarios", "packs", "epoca-pre-industrial", "pack.json"))).Value!;
        var joined = WorldPackMerger.Apply(Payload(scenario), [pack]);
        Assert.True(joined.IsSuccess, joined.Error);
        var (world, code) = (World(joined.Value!.Json), ScenarioRunner.Create(1).World);
        Assert.Equal(Text(code, "Disease"), Text(world, "Disease"));
        Assert.Equal(Text(World(Payload(scenario)), "Climate"), Text(world, "Climate")); // o clima é do lugar, não da época
        Assert.Equal(code.EconomyRules.Credit, world.EconomyRules.Credit);
        Assert.Equal(JsonSerializer.Serialize(code.PopulationRules.LifeTable), JsonSerializer.Serialize(world.PopulationRules.LifeTable));
        // #1436: só a época traz o filho que não se podia ter; sem ela, nem a vila de código nem o cenário o têm
        var refused = world.CrimeRules!.RefusedBirthOn!;
        Assert.Equal((RefusedBirthNorm.Shameful, RefusedBirthNorm.Crime), (refused.EndingNorm, refused.InfanticideNorm));
        Assert.Null(code.CrimeRules!.RefusedBirth);
        Assert.Null(World(Payload(scenario)).CrimeRules?.RefusedBirth);
    }
}
