using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Population;

/// <summary>#1461: onde está o corpo que alguém já levou do chão: nos braços de quem o leva, sendo velado, debaixo da terra, ou, numa terra sem ninguém, só os restos.</summary>
public enum BurialStage { Carried = 0, Wake = 1, Grave = 2, Remains = 3 }

/// <summary>#1461: o corpo de quem morreu depois que saiu do chão, até virar túmulo. <see cref="X"/> e <see cref="Y"/> em milésimos de célula; tempos em ms de mundo.
/// Um registro parado: só os eventos dele o mexem. O nome fica aqui porque o túmulo dura mais do que a ficha de quem morreu.</summary>
public sealed record Burial(long NpcId, string Name, Guid City, long DiedMs, long X, long Y, BurialStage Stage)
{
    /// <summary>O prédio em que o velam; nulo ao ar livre.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public InteriorOccupancy? Inside { get; init; }

    /// <summary>Quem o leva agora.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? Bearer { get; init; }

    /// <summary>Para onde o levam (células).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int ToX { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int ToY { get; init; }

    /// <summary>Até quando o velam; 0 = não há velório, ou já acabou.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long WakeUntilMs { get; init; }

    /// <summary>Quantas vezes já o pousaram por não haver caminho.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Tries { get; init; }

    /// <summary>O que marca o túmulo: <c>mound</c> (só a terra), <c>wood</c>, <c>stone</c> ou <c>cairn</c>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Marker { get; init; }

    /// <summary>Desde quando está na terra, ou são só restos.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long RestedMs { get; init; }
}

/// <summary>#1461: o costume de um povo com os seus mortos: que marca põe no túmulo e se vela antes. <c>CultureIds</c> ausente = todos.</summary>
public sealed record BurialRite(string Marker)
{
    public static readonly IReadOnlyList<string> Markers = ["mound", "wood", "stone", "cairn"];

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<int>? CultureIds { get; init; }
    public bool Wake { get; init; } = true;
}
