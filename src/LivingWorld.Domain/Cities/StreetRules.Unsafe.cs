using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Cities;

/// <summary>#754: até onde se usa um prédio danificado, seja qual for a causa. A partir de <see cref="ClosedPm"/> milésimos ele fica interditado: quem mora e quem trabalha
/// ali sai e volta quando o reparo pago acaba. Com 1000 ele desaba. Ver <c>docs/domain/fire.md</c>.</summary>
public sealed record UnsafeBuildingRules
{
    /// <summary>Dano (milésimos da estrutura) a partir do qual ninguém usa o prédio.</summary>
    public int ClosedPm { get; init; } = 500;

    /// <summary>Quanto do que havia dentro se perde quando ele desaba (milésimos); o resto se tira do entulho.</summary>
    public int LostPm { get; init; } = 600;

    /// <summary>Saúde que o desabamento tira por andar: dos que caem sobre a pessoa mais os que ela cai. Só no mundo sem as regras de impacto no corpo, que fazem essa conta pela
    /// física. Metade a mais ou a menos, por sorteio.</summary>
    public int HurtPerFloor { get; init; } = 20;

    /// <summary>O campo fora da faixa, ou nulo.</summary>
    public string? Problem() =>
        ClosedPm is < 1 or > 1000 ? "ClosedPm: inteiro em [1,1000]"
        : LostPm is < 0 or > 1000 ? "LostPm: inteiro em [0,1000]"
        : HurtPerFloor is < 0 or > 100 ? "HurtPerFloor: inteiro em [0,100]" : null;
}

public sealed partial record StreetRules
{
    /// <summary>#754: a interdição e o desabamento; nulo = o prédio danificado segue em uso até a obra (o mundo de antes). Fora do padrão de propósito: o cenário declara.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public UnsafeBuildingRules? Unsafe { get; init; }
}
