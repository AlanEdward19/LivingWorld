using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Multiverse;

/// <summary>De onde uma linha derivada saiu (ADR-0068): a seed da mãe, o instante da divergência e a intervenção que a abriu.
/// <see cref="OriginSeed"/> é a do universo raiz: dela saem os traços fixos de cada pessoa (nome, genoma, estatura, gosto), que não
/// mudam porque a história se dividiu. <see cref="Seeds"/> é o caminho da raiz até esta linha, com ela no fim.</summary>
public sealed record UniverseLineage(
    ulong OriginSeed, ulong ParentSeed, long DivergeMs, string InterventionId, IReadOnlyList<LineageStep> Steps)
{
    /// <summary>A linhagem de uma filha aberta desta linha (ou da raiz, com <paramref name="parent"/> nulo).</summary>
    public static UniverseLineage ChildOf(UniverseLineage? parent, ulong parentSeed, long divergeMs, string interventionId, ulong childSeed,
        long? firstMemory = null, long? firstFact = null) =>
        new(parent?.OriginSeed ?? parentSeed, parentSeed, divergeMs, interventionId,
            [.. parent?.Steps ?? [], new LineageStep(childSeed, divergeMs, firstMemory, firstFact)]);

    /// <summary>De que linha é algo numerado que a linha <paramref name="seed"/> guarda (#934, #1282): a do trecho do caminho em que nasceu.
    /// <paramref name="before"/> diz se já existia quando um degrau se separou.</summary>
    public static ulong LineOf(ulong seed, UniverseLineage? lineage, Func<LineageStep, bool> before)
    {
        if (lineage is null) return seed;
        ulong line = lineage.OriginSeed;
        foreach (var step in lineage.Steps)
        {
            if (before(step)) return line;
            line = step.Seed;
        }
        return line;
    }

    /// <summary>Até quando (ms) duas linhas da mesma raiz viveram a mesma história; nulo se não têm raiz comum. Quem nasceu antes
    /// disso é a mesma pessoa nas duas.</summary>
    public static long? SharedUntilMs(ulong seedA, UniverseLineage? a, ulong seedB, UniverseLineage? b)
    {
        if ((a?.OriginSeed ?? seedA) != (b?.OriginSeed ?? seedB)) return null;
        var left = a?.Steps ?? [];
        var right = b?.Steps ?? [];
        int i = 0;
        while (i < left.Count && i < right.Count && left[i].Seed == right[i].Seed) i++;
        long until = long.MaxValue;
        if (i < left.Count) until = Math.Min(until, left[i].DivergeMs);
        if (i < right.Count) until = Math.Min(until, right[i].DivergeMs);
        return until;
    }
}

/// <summary>Um degrau da linhagem: a linha de seed <paramref name="Seed"/> saiu da anterior em <paramref name="DivergeMs"/>.
/// <paramref name="FirstMemory"/> e <paramref name="FirstFact"/>: o primeiro número de lembrança e de fato que já é só dela, e não da mãe (nulo = aberta
/// antes de isto se guardar; vale a data).</summary>
public sealed record LineageStep(
    ulong Seed, long DivergeMs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? FirstMemory = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? FirstFact = null);
