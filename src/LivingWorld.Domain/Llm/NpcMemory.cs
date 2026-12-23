using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Llm;

/// <summary>As cinco categorias de memória do NPC: operacional (estado
/// de curto prazo), episódica (o que viveu), semântica (o que sabe), social (o que pensa de
/// quem) e cultural (o que a comunidade do NPC crê).</summary>
public enum MemoryCategory
{
    Operational,
    Episodic,
    Semantic,
    Social,
    Cultural,
}

/// <summary>Registro de memória de um NPC — todo registro carrega
/// importância (0-100), tick de origem, participantes e local, para <c>Recall</c> pontuar
/// por importância + recência + relevância. Vive em <c>WorldState</c>:
/// acima do limiar do cenário (<see cref="LlmRules.CanonicalMemoryImportanceThreshold"/>) é
/// canônica, abaixo é volátil e compactável livremente (futuro). #145: <see cref="Kind"/>, <see cref="Subject"/>
/// (quem, quando o tipo aponta alguém) e <see cref="Location"/> são o que o motor lê; <see cref="Content"/> é só apresentação.
/// Sem tipo e sem quem, os dois ficam fora do snapshot: a memória canônica gravada antes deles continua com o mesmo hash.</summary>
public sealed record NpcMemory(
    long Id,
    NpcId OwnerId,
    MemoryCategory Category,
    string Content,
    int Importance,
    long OriginTick,
    IReadOnlyList<NpcId> Participants,
    CellCoord Location,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] KnowledgeKind? Kind = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] NpcId? Subject = null)
{
    /// <summary>O que a decisão pode ler desta memória (sem o texto).</summary>
    public Knowledge ToKnowledge() => new(Kind ?? KnowledgeKind.None, Subject?.Value ?? Knowledge.Nobody, Location, Importance, OriginTick);
}
