using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Behavior.Needs;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Behavior.Needs;

/// <summary>#147: o catálogo de necessidades dos mundos do menu, como dado (<c>scenarios/catalog/default-needs.json</c>, embutido): as quatro do corpo e
/// as de dentro (segurança, pertencer, estima, propósito, descanso, lazer).</summary>
public static class DefaultNeeds
{
    public const string CatalogName = "default-needs";
    public const string Block = "NeedCatalog";

    /// <summary>Acrescenta o bloco ao JSON do período que não tem o seu. A queda que ele já declarava nos campos soltos continua a dele.</summary>
    public static void AddTo(JsonObject root)
    {
        if (root.ContainsKey(Block)) return;
        var block = Embedded().DeepClone();
        foreach (var need in block["Needs"]!.AsArray())
            if (LooseFieldOf(need!["Id"]!.ToString()) is { } field && root[field] is { } declared) need["DecayPerHour"] = declared.DeepClone();
        root[Block] = block;
    }

    /// <summary>#1338: o catálogo gravado antes da casa aquecida (#189) e do abrigo (#831) passa a sentir os dois na segurança, com as taxas do padrão. O resto dele não muda.</summary>
    public static void FeelTheCold(JsonObject root)
    {
        static JsonArray? Safety(JsonNode? block) => (block?["Needs"] as JsonArray)?.FirstOrDefault(n => n?["Id"]?.ToString() == "safety")?["SatisfiedBy"] as JsonArray;
        if (Safety(root[Block]) is not { } mine || Safety(Embedded()) is not { } code) return;
        foreach (var source in code)
            if (source!["State"]?.ToString() is nameof(NeedState.Cold) or nameof(NeedState.Shelter) && !mine.Any(s => s?["State"]?.ToString() == source["State"]!.ToString()))
                mine.Add(source.DeepClone());
    }

    private static string? LooseFieldOf(string id) => id switch
    {
        "hunger" => "HungerDecayPerHour",
        "thirst" => "ThirstDecayPerHour",
        "sleep" => "SleepDecayPerHour",
        "social" => "SocialDecayPerHour",
        _ => null,
    };

    /// <summary>As mesmas regras com o catálogo padrão ligado (o mundo de código não tem JSON onde declará-lo).</summary>
    public static NeedsRules ApplyTo(NeedsRules rules)
    {
        var parsed = BehaviorScenarioLoader.ParseNeedCatalog(Embedded());
        return parsed.IsSuccess ? BehaviorScenarioLoader.WithCatalog(rules, parsed.Value!) : throw new InvalidOperationException(parsed.Error);
    }

    private static JsonNode Embedded() => HomeLifeLoader.Embedded(CatalogName)?[Block]
        ?? throw new InvalidOperationException($"catálogo padrão '{CatalogName}' não está embutido");
}
