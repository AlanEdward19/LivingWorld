namespace LivingWorld.Domain.Population.Lineages;

/// <summary>#61, dado de cenário (bloco opcional <c>Lineages</c>): quando um povo isolado se separa numa linhagem própria. Nenhuma raça é declarada:
/// há genes neutros que derivam, genes que o clima do lugar escolhe, e a distância entre quem vive aqui e o resto. Sem o bloco ninguém tem esses
/// genes e a fecundidade é a de antes.</summary>
public sealed record LineageRules
{
    public bool Enabled { get; init; } = true;

    /// <summary>Distância genética mínima entre os dois grupos: a diferença média de frequência dos alelos, em milésimos.</summary>
    public int MinDistancePm { get; init; } = 300;

    /// <summary>Anos seguidos quase sem gente de fora para o grupo contar como isolado.</summary>
    public int IsolationYears { get; init; } = 60;

    /// <summary>Quanta gente de fora num ano (milésimos dos moradores) ainda deixa o grupo isolado.</summary>
    public int MaxInflowPm { get; init; } = 5;

    /// <summary>Gente mínima de cada lado, para a distância não ser acaso de meia dúzia.</summary>
    public int MinMembers { get; init; } = 20;

    /// <summary>Fecundidade de um casal de linhagens diferentes, em milésimos da normal. 0 = não têm filhos.</summary>
    public int CrossFertilityPm { get; init; } = 500;

    /// <summary>Quanta fecundidade perde quem tem os genes do clima todos ao contrário do lugar onde mora, em milésimos.</summary>
    public int ClimateLossPm { get; init; } = 300;

    /// <summary>Temperatura média (°C) em que só servem os genes de frio, e a em que só servem os de calor.</summary>
    public int ColdC { get; init; }

    public int HotC { get; init; } = 30;

    /// <summary>Chance de um alelo trocar numa geração, em milionésimos.</summary>
    public int MutationPerMillion { get; init; } = 500;

    /// <summary>O primeiro campo fora do limite (nulo = válido).</summary>
    public string? Validate()
    {
        (string Name, int Value, int Min, int Max)[] fields =
        [
            (nameof(MinDistancePm), MinDistancePm, 1, 1000), (nameof(IsolationYears), IsolationYears, 1, 10000), (nameof(MaxInflowPm), MaxInflowPm, 0, 1000),
            (nameof(MinMembers), MinMembers, 2, 100000), (nameof(CrossFertilityPm), CrossFertilityPm, 0, 1000), (nameof(ClimateLossPm), ClimateLossPm, 0, 1000),
            (nameof(ColdC), ColdC, -60, 59), (nameof(HotC), HotC, ColdC + 1, 60), (nameof(MutationPerMillion), MutationPerMillion, 0, 100000),
        ];
        foreach (var (name, value, min, max) in fields)
            if (value < min || value > max) return $"{name}: de {min} a {max}";
        return null;
    }
}
