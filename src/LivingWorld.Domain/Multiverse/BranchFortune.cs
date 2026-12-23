using System.Collections.Frozen;

namespace LivingWorld.Domain.Multiverse;

/// <summary>O que uma linha derivada sorteia de novo (ADR-0068). A <b>sorte</b> (morrer hoje, conceber, adoecer, brigar, achar emprego,
/// o tempo de amanhã) sai da seed da linha; o que já era da <b>pessoa</b> (nome, genoma, estatura, gosto, hábito) sai da seed de
/// origem, porque ela é a mesma nas duas histórias. A lista é a das famílias de sorteio com instante na chave; finalidade fora
/// dela fica na origem: esquecer uma só faz a linha divergir um pouco menos, nunca troca o corpo de ninguém.</summary>
public static class BranchFortune
{
    private static readonly FrozenSet<string> Families = new[]
    {
        "mortality", "conception", "disease", "outbreak", "ill", "heat", "faint", "vomit", "spoil", "natality", "postpartum",
        "paternity", "union", "courtship", "estate", "mutual", "neighbour", "water", "work", "social", "visit", "job", "outside",
        "venture", "emigration", "paving", "crime", "justice", "kidnap", "theft", "leaving", "combat", "possession", "player",
        "invent", "prototype", "build", "teach", "fish", "emergence", "extraordinary", "weather", "fauna", "flora", "repair", "goal",
        "craving", "return", "multiverse",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Dentro das famílias acima, o que é da pessoa ou do ano já em curso.</summary>
    private static readonly FrozenSet<string> Fixed = new[]
    {
        "disease-founder-immunity", "weather-regime", "weather-regime-shared",
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> ByFamily = Families.GetAlternateLookup<ReadOnlySpan<char>>();

    public static bool Covers(string purposeOrKey)
    {
        int cut = purposeOrKey.IndexOf('-');
        var family = cut < 0 ? purposeOrKey.AsSpan() : purposeOrKey.AsSpan(0, cut);
        return ByFamily.Contains(family) && !Fixed.Contains(purposeOrKey);
    }
}
