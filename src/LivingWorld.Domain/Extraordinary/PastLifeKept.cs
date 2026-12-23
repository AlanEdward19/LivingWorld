using LivingWorld.Domain.Cognition;

namespace LivingWorld.Domain.Extraordinary;

/// <summary>#217: o que passa de uma vida a outra além de traços e habilidades, já com a perda declarada pelo poder.</summary>
public sealed record PastLifeKept(
    IReadOnlyList<KeptBond> Bonds, IReadOnlyList<KeptMemory> Memories, IReadOnlyList<EpisodicMemory> Lived)
{
    public static PastLifeKept Nothing { get; } = new([], [], []);
}

public sealed record KeptBond(long Person, double Trust, double Affection, double Respect);
public sealed record KeptMemory(string Content, int Importance);
