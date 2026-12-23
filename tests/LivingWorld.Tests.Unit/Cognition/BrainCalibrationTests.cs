using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Cognition;

/// <summary>#185: os números escolhidos do cérebro são dado do cenário (<c>Rules.Brain</c>), com o valor de sempre quando ele não diz nada, e o doc
/// <c>docs/domain/neural-brain-numbers.md</c> traz cada um com a fonte ou "escolha" e a faixa medida.</summary>
public class BrainCalibrationTests
{
    /// <summary>Número → valor diferente do padrão.</summary>
    public static TheoryData<string, double> Numbers => new()
    {
        { nameof(BrainRules.CriticalNeed), 20 }, { nameof(BrainRules.LeisureNeedFloor), 70 }, { nameof(BrainRules.PantryDayValue), 40 },
        { nameof(BrainRules.MoneyDayValue), 5 }, { nameof(BrainRules.ValueHorizonDays), 10 }, { nameof(BrainRules.WageHoursPerMonth), 170 },
        { nameof(BrainRules.GainStep), 1 }, { nameof(BrainRules.MeanStep), 1 }, { nameof(BrainRules.LearningPerPoint), 0.1 },
    };

    private static JsonObject Scenario() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "default.json")))!.AsObject();

    private static WorldState World(JsonObject? brain)
    {
        var root = Scenario();
        if (brain is not null) root["Rules"] = new JsonObject { ["Brain"] = brain };
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value.World;
    }

    [Theory]
    [MemberData(nameof(Numbers))]
    public void The_scenario_changes_one_number_of_the_brain_and_leaves_the_others(string field, double value)
    {
        var rules = World(new JsonObject { [field] = value }).BrainRules!;

        var property = typeof(BrainRules).GetProperty(field)!;
        Assert.Equal(value, Convert.ToDouble(property.GetValue(rules)));
        foreach (var other in typeof(BrainRules).GetProperties().Where(p => p.Name != field && p.GetMethod!.IsStatic == false && p.CanWrite))
            Assert.Equal(other.GetValue(BrainRules.Default), other.GetValue(rules));
    }

    [Fact]
    public void Writing_the_default_numbers_gives_the_world_of_always()
    {
        var written = new JsonObject();
        foreach (var row in Numbers)
        {
            string field = (string)row[0];
            written[field] = JsonNode.Parse(Convert.ToString(typeof(BrainRules).GetProperty(field)!.GetValue(BrainRules.Default), System.Globalization.CultureInfo.InvariantCulture)!);
        }

        Assert.Equal(WorldSnapshot.CanonicalHash(World(null)), WorldSnapshot.CanonicalHash(World(written)));
    }

    [Theory]
    [InlineData("CriticalNeed", 101)]
    [InlineData("LeisureNeedFloor", 101)]
    [InlineData("MeanStep", 0)]
    [InlineData("GainStep", 0)]
    [InlineData("LearningPerPoint", -0.1)]
    [InlineData("ExactShares", 1)] // só do experimento: o cenário não o liga
    public void A_number_out_of_range_is_refused_by_name(string field, double value)
    {
        var root = Scenario();
        root["Rules"] = new JsonObject { ["Brain"] = new JsonObject { [field] = value } };

        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());

        Assert.False(loaded.IsSuccess);
        Assert.Contains(field, loaded.Error);
    }

    [Fact]
    public void The_document_names_every_number_with_its_default_and_the_range_measured()
    {
        string doc = File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "docs", "domain", "neural-brain-numbers.md"));
        foreach (var row in Numbers)
        {
            string field = (string)row[0];
            string line = doc.Split('\n').SingleOrDefault(l => l.StartsWith($"| `{field}` |", StringComparison.Ordinal)) ?? "";
            string standard = Convert.ToString(typeof(BrainRules).GetProperty(field)!.GetValue(BrainRules.Default), System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))!;
            Assert.True(line.Split('|').Select(c => c.Trim()).ElementAtOrDefault(2) == standard, $"{field}: a tabela deve dizer {standard}: '{line}'");
        }
    }

    /// <summary>A participação guardada num número só tem 1/31 de resolução; o experimento a mantém em milésimos sem mudar o que é salvo.</summary>
    [Fact]
    public void The_exact_share_lives_only_in_memory_and_ends_with_the_action()
    {
        short[] shares = [500, -317, 183, 0, 0, 0, 0, 0];
        var (rounded, exact) = (BrainState.Neutral(), BrainState.Neutral());
        rounded.Remember(ActionType.Work, shares);
        exact.Remember(ActionType.Work, shares);
        exact.RememberExact(shares);

        Assert.Equal(-323, rounded.ShareOf(1)); // 10/31
        Assert.Equal(-317, exact.ShareOf(1));
        Assert.Equal(rounded.Pending, exact.Pending);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(rounded), System.Text.Json.JsonSerializer.Serialize(exact));
        exact.Forget();
        Assert.Equal(0, exact.ShareOf(1));
    }
}
