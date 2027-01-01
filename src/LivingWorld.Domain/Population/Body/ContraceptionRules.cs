namespace LivingWorld.Domain.Population.Body;

/// <summary>Contracepção só se inventada (AD-139): nenhum método existe por padrão. Uma tecnologia da categoria
/// <see cref="Category"/> que a cidade da mulher adotou (o motor de emergência decide se e quando alguém a inventa) protege
/// quem a usa: eficácia = média dos eixos do vetor / teto do eixo × <see cref="MaxEfficacy"/> (a taxa de falha é o resto).
/// Quem usa é sorteio fixo por mulher contra <see cref="UseShare"/> (norma e custo do lugar) e só depois de ter
/// <see cref="DesiredChildren"/> filhos. Até lá valem amamentação e abstinência, que já emergem.</summary>
public sealed record ContraceptionRules
{
    public const string FertilityControlCategory = "fertility-control";

    public string Category { get; init; } = FertilityControlCategory;
    public double MaxEfficacy { get; init; } = 0.95;
    /// <summary>Teto de cada eixo do vetor da técnica (a eficácia é a média dos eixos sobre ele).</summary>
    public int AxisMax { get; init; } = 7;
    public double UseShare { get; init; } = 0.5;
    public int DesiredChildren { get; init; } = 2;

    /// <summary>#183: idade até a qual a usuária adia o primeiro filho (protegida mesmo sem os <see cref="DesiredChildren"/>). Nulo = não adia: só
    /// se protege depois de ter os filhos que quer (o de antes, e o do mundo gravado sem o campo).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? PostponeUntilAgeYears { get; init; }

    /// <summary>#992: idade a partir da qual alguém usa: só adultos (nunca menos de <see cref="LegalAdultYears"/>). Nulo = esse mínimo, também no mundo gravado sem o campo.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? AdultAgeYears { get; init; }

    public const int LegalAdultYears = 18;

    /// <summary>Nulo = coerente; senão o campo e o motivo.</summary>
    public string? Validate() =>
        AdultAgeYears is < LegalAdultYears ? $"Contraception.AdultAgeYears: deve ser >= {LegalAdultYears}" : null;

    public static ContraceptionRules Default { get; } = new();
}
