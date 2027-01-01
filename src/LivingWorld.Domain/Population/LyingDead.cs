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

    /// <summary>#1461: depois de quantas horas, sem ninguém perto que o leve, a cidade manda alguém, de onde estiver.</summary>
    public int CityAfterHours { get; init; } = 12;

    /// <summary>#1461: quantos túmulos o mundo guarda; passando disso, o mais antigo se perde. 0 = não há túmulos.</summary>
    public int MaxGraves { get; init; } = 200;

    /// <summary>#1461: o costume de cada povo; o primeiro que serve vale. Nulo = o de sempre (vela-se; tábua no campo, pedra na cidade moderna).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<BurialRite>? Rites { get; init; }

    /// <summary>O primeiro campo fora do limite, ou nulo.</summary>
    public string? Validate() =>
        Hours is < 0 or > 720 ? "Players.Dead.Hours: deve ficar entre 0 e 720"
        : TakeAfterMinutes is < 0 or > 43_200 ? "Players.Dead.TakeAfterMinutes: deve ficar entre 0 e 43200"
        : CityAfterHours is < 0 or > 720 ? "Players.Dead.CityAfterHours: deve ficar entre 0 e 720"
        : MaxGraves is < 0 or > 5000 ? "Players.Dead.MaxGraves: deve ficar entre 0 e 5000"
        : Rites?.Any(r => !BurialRite.Markers.Contains(r.Marker)) == true ? $"Players.Dead.Rites.Marker: use {string.Join(", ", BurialRite.Markers)}" : null;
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

    /// <summary>#1461: quem vem buscá-lo vem de longe, a mando da cidade.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Far { get; init; }

    /// <summary>#1461: quem já topou com ele, em ordem de id.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<long>? Seen { get; init; }

    /// <summary>#1461: alguém que topou com ele já chamou os outros.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Called { get; init; }

    /// <summary>Compara a lista pelo que tem: gravar e abrir não muda o corpo.</summary>
    public bool Equals(LyingBody? other) =>
        other is not null && NpcId == other.NpcId && DiedMs == other.DiedMs && UntilMs == other.UntilMs && X == other.X && Y == other.Y
        && WayX == other.WayX && WayY == other.WayY && Inside == other.Inside && Taker == other.Taker && Far == other.Far && Called == other.Called && (Seen ?? []).SequenceEqual(other.Seen ?? []);

    public override int GetHashCode() => HashCode.Combine(NpcId, DiedMs, X, Y, Taker);
}
