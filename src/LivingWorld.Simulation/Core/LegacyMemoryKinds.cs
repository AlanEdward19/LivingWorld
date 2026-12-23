using System.Text.Json.Nodes;
using LivingWorld.Domain.Cognition;

namespace LivingWorld.Simulation.Core;

/// <summary>#145: snapshot de antes do tipo. A memória volátil sem <c>Kind</c> ganha o tipo uma vez, na leitura, pelas palavras que a decisão
/// procurava no texto; dali em diante só o tipo conta. É o único lugar do motor que olha o texto de uma memória, e só do formato antigo.
/// A canônica não muda: ela entra no hash com que o mundo foi gravado, e o motor nunca escreveu nela essas palavras.</summary>
internal static class LegacyMemoryKinds
{
    private static readonly (KnowledgeKind Kind, string[] Words)[] Words =
    [
        (KnowledgeKind.Betrayal, ["traído", "traido", "betray"]),
        (KnowledgeKind.Danger, ["threat", "perigo", "danger"]),
        (KnowledgeKind.Scarcity, ["scarcity", "escassez", "fome", "hunger"]),
    ];

    public static JsonNode Upgrade(JsonNode memories)
    {
        foreach (var node in memories.AsArray())
            if (node is JsonObject memory && !memory.ContainsKey("Kind"))
            {
                var kind = Infer(memory["Content"]?.GetValue<string>() ?? "");
                if (kind != KnowledgeKind.None) memory["Kind"] = kind.ToString();
            }
        return memories;
    }

    internal static KnowledgeKind Infer(string text)
    {
        foreach (var (kind, words) in Words)
            foreach (var word in words)
                if (text.Contains(word, StringComparison.OrdinalIgnoreCase)) return kind;
        return KnowledgeKind.None;
    }
}
