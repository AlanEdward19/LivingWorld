namespace LivingWorld.Domain.Crime;

/// <summary>#1247: quanto o preso com um poder que atravessa, voa ou salta tenta fugir. Números sem fonte firme: precisam de conferência.</summary>
public sealed record JailBreakRules
{
    public static JailBreakRules Default { get; } = new();

    /// <summary>A chance por dia de quem não tem medo de nada, com uma pena de <see cref="LongDays"/> dias ou mais pela frente e ninguém em casa.</summary>
    public double ChancePerDay { get; init; } = 0.2;
    public int LongDays { get; init; } = 40;

    /// <summary>Quanto a família em casa segura o mais leal (0 a 1).</summary>
    public double FamilyHolds { get; init; } = 0.6;

    /// <summary>A chance de ser apanhado na tentativa por guarda a cada 100 moradores, o teto dela e os dias a mais de pena.</summary>
    public double CaughtPerGuard { get; init; } = 0.3;
    public double GuardCeiling { get; init; } = 0.8;
    public int CaughtDays { get; init; } = 10;

    public string? Invalid() =>
        ChancePerDay is not (>= 0 and <= 1) ? $"{nameof(ChancePerDay)}: fora de [0,1]"
        : LongDays < 1 ? $"{nameof(LongDays)}: deve ser pelo menos 1"
        : FamilyHolds is not (>= 0 and <= 1) ? $"{nameof(FamilyHolds)}: fora de [0,1]"
        : CaughtPerGuard is not (>= 0 and <= 1000) ? $"{nameof(CaughtPerGuard)}: fora de [0,1000]"
        : GuardCeiling is not (>= 0 and <= 1) ? $"{nameof(GuardCeiling)}: fora de [0,1]"
        : CaughtDays < 0 ? $"{nameof(CaughtDays)}: não pode ser negativo" : null;
}
