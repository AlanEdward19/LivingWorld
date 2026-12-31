using LivingWorld.Domain.Cognition;

namespace LivingWorld.Domain.Extraordinary;

/// <summary>#217: o que passa de uma vida a outra além de traços e habilidades, já com a perda declarada pelo poder.</summary>
public sealed record PastLifeKept(
    IReadOnlyList<KeptBond> Bonds, IReadOnlyList<KeptMemory> Memories, IReadOnlyList<EpisodicMemory> Lived)
{
    public static PastLifeKept Nothing { get; } = new([], [], []);
}

public sealed record KeptBond(long Person, double Trust, double Affection, double Respect);

/// <summary>Uma lembrança que passa: só o tipo, da lista permitida, e o parente de quem é o rosto (nulo = de ninguém). Não carrega texto: a
/// frase é composta pelo motor quando a criança reconhece.</summary>
public sealed record KeptMemory(PastLifeTrace Trace, int Importance,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? Person = null);
