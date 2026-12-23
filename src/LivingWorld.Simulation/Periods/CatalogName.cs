namespace LivingWorld.Simulation.Periods;

/// <summary>#732: o nome que um cenário ou pacote dá a um ofício, habilidade, recurso, lugar ou povo vai para o mundo salvo e para as telas: por
/// isso é curto e cabe numa linha.</summary>
public static class CatalogName
{
    public const int MaxLength = 60;

    /// <summary>Por que este nome não serve; nulo = serve (o ausente também).</summary>
    public static string? Problem(string? name) =>
        name is null ? null
        : name.Length > MaxLength ? $"até {MaxLength} caracteres (veio com {name.Length})"
        : name.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029') ? "sem quebra de linha nem caractere de controle"
        : null;
}
