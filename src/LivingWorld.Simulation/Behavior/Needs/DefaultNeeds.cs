using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Behavior.Needs;

/// <summary>#147: o catálogo de necessidades dos mundos do menu, como dado (<c>scenarios/catalog/default-needs.json</c>, embutido): as quatro do corpo e
/// as de dentro (segurança, pertencer, estima, propósito, descanso, lazer).</summary>
public static class DefaultNeeds
{
    public const string CatalogName = "default-needs";
    public const string Block = "NeedCatalog";

    /// <summary>Acrescenta o bloco ao JSON do período que não tem o seu.</summary>
    public static void AddTo(JsonObject root)
    {
        if (!root.ContainsKey(Block)) root[Block] = Embedded().DeepClone();
    }

    /// <summary>As mesmas regras com o catálogo padrão ligado (o mundo de código não tem JSON onde declará-lo).</summary>
    public static NeedsRules ApplyTo(NeedsRules rules)
    {
        var parsed = BehaviorScenarioLoader.ParseNeedCatalog(Embedded());
        return parsed.IsSuccess ? BehaviorScenarioLoader.WithCatalog(rules, parsed.Value!) : throw new InvalidOperationException(parsed.Error);
    }

    private static JsonNode Embedded() => HomeLifeLoader.Embedded(CatalogName)?[Block]
        ?? throw new InvalidOperationException($"catálogo padrão '{CatalogName}' não está embutido");
}
