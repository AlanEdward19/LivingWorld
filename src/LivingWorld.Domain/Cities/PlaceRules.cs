namespace LivingWorld.Domain.Cities;

/// <summary>#195: onde nasce a oficina, a lavoura e a casa de quem funda. Nenhum bairro está escrito aqui: cada número é quanto pesa uma
/// coisa que quem constrói já sente (o caminho de quem trabalha, o de quem compra, a queixa de quem mora ao lado, a terra que falta), e o
/// lugar sai da conta de cada obra. Contas e limites em <c>docs/domain/work-places.md</c>.</summary>
public sealed record PlaceRules
{
    public static PlaceRules Default { get; } = new();

    /// <summary>Lotes de rua que quem abre compara, espalhados do largo para fora (e metade disso perto de cada lugar que lhe importa).</summary>
    public int LotChoices { get; init; } = 10;

    /// <summary>Quanto o ofício de cada tipo de local incomoda quem mora perto, de 0 a 1 (fumaça, fogo, martelo, cheiro); o tipo que não
    /// está aqui não incomoda. Vazio no código: o catálogo de ofícios é do cenário, e o mesmo número é ferraria num mundo e museu em outro.</summary>
    public IReadOnlyDictionary<int, double> NuisanceByLocationType { get; init; } = System.Collections.ObjectModel.ReadOnlyDictionary<int, double>.Empty;

    /// <summary>Até onde, em células, o incômodo chega (diminui em linha reta até lá).</summary>
    public int NuisanceRadiusCells { get; init; } = 10;

    /// <summary>O que uma família colada a um ofício de incômodo 1 perde por ano, em dias de jornal.</summary>
    public int NuisanceDaysPerYear { get; init; } = 12;

    /// <summary>Unidades por viagem de quem leva o produto ou busca o insumo.</summary>
    public int UnitsPerTrip { get; init; } = 20;
}

// Parte de StreetRules — o lugar da oficina, da lavoura e da casa de quem funda (#195).
public sealed partial record StreetRules
{
    /// <summary>#195: quem abre escolhe o lugar pela vida de cada dia; nulo (<c>LW_195=off</c>): o lote mais perto do largo, como antes.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PlaceRules? Places { get; init; }
}
