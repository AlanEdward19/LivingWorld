using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Population;

/// <summary>#1188: o corpo de quem morreu fica onde caiu até alguém o levar ou o prazo acabar. Bloco <c>Players.Dead</c>; ausente, estes números.
/// Só no passo fino (alguém está olhando): de hora em hora ninguém o veria. Sem fonte firme, escolha do modelo.</summary>
public sealed record LyingDeadRules
{
    /// <summary>Quantas horas o corpo fica se ninguém o leva; 0 = some na hora.</summary>
    public int Hours { get; init; } = 24;

    /// <summary>Quantos minutos passam até alguém se dispor a levá-lo: a gente em volta se junta e vela antes.</summary>
    public int TakeAfterMinutes { get; init; } = 60;

    /// <summary>O primeiro campo fora do limite, ou nulo.</summary>
    public string? Validate() =>
        Hours is < 0 or > 720 ? "Players.Dead.Hours: deve ficar entre 0 e 720"
        : TakeAfterMinutes is < 0 or > 43_200 ? "Players.Dead.TakeAfterMinutes: deve ficar entre 0 e 43200" : null;
}

/// <summary>#1188: um corpo no chão: de quem, desde quando, até quando e onde (milésimos de célula).</summary>
public sealed record LyingBody(long NpcId, long DiedMs, long UntilMs, long X, long Y)
{
    /// <summary>O rumo em que caiu, em milésimos (de quem o matou para ele); 0,0 = caiu no lugar.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int WayX { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int WayY { get; init; }

    /// <summary>O prédio, o andar e a célula da planta de quem morreu dentro; nulo = na rua.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public InteriorOccupancy? Inside { get; init; }

    /// <summary>Quem está vindo buscá-lo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? Taker { get; init; }
}
