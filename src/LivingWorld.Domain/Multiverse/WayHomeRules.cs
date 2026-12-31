namespace LivingWorld.Domain.Multiverse;

/// <summary>#1463: o lugar onde alguém chegou de outro universo guarda a marca dele. Passado um tempo, se ele a pisa e não tem mais com que voltar, ela se abre para a casa dele. Os
/// números são escolha do modelo.</summary>
public sealed record WayHomeRules
{
    public static WayHomeRules Default { get; } = new();

    /// <summary>Quantos dias, desde a chegada, até a marca poder se abrir.</summary>
    public int AfterDays { get; init; } = 3;

    /// <summary>Por quanto tempo fica aberta.</summary>
    public int StaysMs { get; init; } = 60_000;

    /// <summary>A que distância dela já conta como pisar, em metros.</summary>
    public double NearM { get; init; } = 3;

    public string? Validate() =>
        AfterDays is < 0 or > 36_000 ? "Multiverse.WayHome.AfterDays: de 0 a 36000"
        : StaysMs is < 1000 or > PassageStage.MaxMs ? $"Multiverse.WayHome.StaysMs: de 1000 a {PassageStage.MaxMs}"
        : !(NearM is > 0 and <= 100) ? "Multiverse.WayHome.NearM: acima de 0 até 100" : null;
}
