using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Multiverse;

/// <summary>Seed por linhagem (ADR-0008, ADR-0068): a da linha filha sai da seed da mãe, do instante da divergência e do id da
/// intervenção. Mesma linhagem = mesma linha, em qualquer processo; intervenção diferente no mesmo instante = outra linha.</summary>
public static class UniverseSeed
{
    public static ulong Branch(ulong parentSeed, long divergeMs, string interventionId)
    {
        ulong state = parentSeed;
        state = Mix(state ^ unchecked((ulong)divergeMs));
        return Mix(state ^ unchecked((ulong)WorldRngRegistry.StableHash(interventionId)));
    }

    /// <summary>Splitmix64: um bit de diferença na entrada muda a seed inteira.</summary>
    private static ulong Mix(ulong z)
    {
        unchecked
        {
            z += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }
}
