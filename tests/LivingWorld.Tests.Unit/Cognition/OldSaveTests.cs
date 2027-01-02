using System.Text.Json.Nodes;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Cognition;

/// <summary>O mundo salvo antes dos vieses (#163), do luto pelo afeto (#146) e da deriva da personalidade (#150) e do plano do dia (#1428) reabre sem eles; o novo nasce com eles e guarda o que o distingue do
/// padrão. Falha se "bloco ausente" voltar a querer dizer "o padrão".</summary>
public class OldSaveTests
{
    private static readonly string[] Blocks = ["Biases", "GriefByAffection", "Personality", "KeepsDayPlan"];

    private static JsonObject Saved(WorldState world) => JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject();

    private static PsycheRules Mind(JsonObject saved) => WorldSnapshot.Deserialize(saved.ToJsonString()).NeedsRules.Psyche;

    [Fact]
    public void A_new_world_is_born_with_the_rules_and_keeps_them_when_reopened()
    {
        var world = ScenarioRunner.Create(7).World;
        var saved = Saved(world);
        foreach (string block in Blocks) Assert.True(saved["NeedsRules"]!["Psyche"]!.AsObject().ContainsKey(block), block);
        Assert.Empty(saved["NeedsRules"]!["Psyche"]!["Biases"]!.AsObject()); // o padrão não ocupa o arquivo
        var mind = Mind(saved);
        Assert.Equal(BiasRules.Default.FutureDiscount, mind.BiasesOrDefault.FutureDiscount);
        Assert.Equal(0.6, mind.GriefByAffectionOrDefault);
        Assert.Equal(PersonalityRules.Default.Maturation.Count, mind.PersonalityOrDefault.Maturation.Count);
        Assert.NotEmpty(mind.PersonalityOrDefault.LifeShifts);
        Assert.True(mind.KeepsDayPlan);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(saved.ToJsonString())));
    }

    [Fact]
    public void A_world_saved_before_the_rules_reopens_with_them_off_and_stays_so()
    {
        var saved = Saved(ScenarioRunner.Create(7).World);
        foreach (string block in Blocks) saved["NeedsRules"]!["Psyche"]!.AsObject().Remove(block);
        Off(Mind(saved));
        Off(Mind(Saved(WorldSnapshot.Deserialize(saved.ToJsonString())))); // salvo de novo, segue sem

        saved["NeedsRules"]!.AsObject().Remove("Psyche"); // e o de antes da própria mente
        Off(Mind(saved));

        static void Off(PsycheRules mind)
        {
            Assert.Equal(0, mind.BiasesOrDefault.FutureDiscount);
            Assert.Equal(0, mind.GriefByAffectionOrDefault);
            Assert.Empty(mind.PersonalityOrDefault.LifeShifts);
            Assert.Empty(mind.PersonalityOrDefault.Maturation);
            Assert.Null(mind.KeepsDayPlan);
        }
    }

    /// <summary>O que o cenário mudou no bloco vai para o arquivo, e só isso.</summary>
    [Fact]
    public void Only_what_differs_from_the_default_is_written()
    {
        var needs = ScenarioRunner.DefaultNeedsRules;
        var world = ScenarioRunner.Create(7, needsRules: needs with { Psyche = needs.Psyche with { Biases = BiasRules.Default with { PeerPoints = 0 } } }).World;
        var saved = Saved(world);
        Assert.Equal(["PeerPoints"], saved["NeedsRules"]!["Psyche"]!["Biases"]!.AsObject().Select(p => p.Key));
        var mind = Mind(saved);
        Assert.Equal(0, mind.BiasesOrDefault.PeerPoints);
        Assert.Equal(BiasRules.Default.HabitPoints, mind.BiasesOrDefault.HabitPoints);
    }
}
