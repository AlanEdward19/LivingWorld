namespace LivingWorld.Domain.Cultures;

/// <summary>A opinião de cada pessoa sobre os outros povos (#1226), de −1 (não confia em ninguém de lá) a 1. Números supostos, sem fonte; o sentido
/// segue a literatura do contato: conviver aproxima, sofrer um crime afasta. Taxas são frações por ano.</summary>
public sealed record PeopleOpinionRules
{
    /// <summary>A desconfiança com que o adulto começa, por distância entre os dois povos (0–1): a 15 pontos, −0,3.</summary>
    public double StrangenessWeight { get; init; } = 2;
    /// <summary>Fração da distância à opinião de quem a cria que a criança percorre.</summary>
    public double UpbringingPerYear { get; init; } = 0.25;
    /// <summary>Fração do caminho até 1 que anda quem tem um amigo ou cônjuge daquele povo, e quem vive só entre vizinhos dele.</summary>
    public double FriendPerYear { get; init; } = 0.15;
    public double NeighbourPerYear { get; init; } = 0.05;
    /// <summary>Quanto cai a opinião de quem acusa alguém daquele povo de um crime contra si.</summary>
    public double CrimeDrop { get; init; } = 0.4;
    /// <summary>O quanto a opinião muda a vontade de ajudar e de casar: a escolha vale <c>1 + peso × opinião</c>.</summary>
    public double DecisionWeight { get; init; } = 0.6;

    /// <summary>O primeiro campo errado, com o que se espera; nulo = tudo certo.</summary>
    public string? Problem()
    {
        if (StrangenessWeight is not (>= 0 and <= 10)) return "StrangenessWeight: de 0 a 10";
        foreach (var (name, value) in new[] { (nameof(UpbringingPerYear), UpbringingPerYear), (nameof(FriendPerYear), FriendPerYear),
            (nameof(NeighbourPerYear), NeighbourPerYear), (nameof(CrimeDrop), CrimeDrop), (nameof(DecisionWeight), DecisionWeight) })
            if (value is not (>= 0 and <= 1)) return $"{name}: de 0 a 1";
        return null;
    }
}
