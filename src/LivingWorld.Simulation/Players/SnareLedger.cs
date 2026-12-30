using System.Text.Json.Serialization;
using LivingWorld.Domain.Geography;

namespace LivingWorld.Simulation.Players;

/// <summary>#1361: o que alguém armou no chão contra quem corre por poder.</summary>
public sealed class SnareLedger
{
    public List<Snare> Snares { get; set; } = [];

    /// <summary>Quem caiu numa sem saber de quem era. Nulo = ninguém.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<SprungSnare>? Sprung { get; set; }
}

/// <summary>Uma queda sem culpado conhecido, mas que alguém viu ser armada: quem se feriu, quem armou (só o mundo sabe), o fato que se conta, quando, quanto e onde.</summary>
public sealed record SprungSnare(long Victim, long By, long News, long Tick, int Harm, CellCoord At);

/// <summary>Uma armadilha à vista: <c>rope</c>, <c>grease</c>, <c>ice</c> ou <c>sand</c>. De quem é, só sabe quem viu armar.</summary>
public sealed record SnareView(int X, int Y, string Kind);

/// <summary>Uma armadilha: a célula do meio (ela pega também as vizinhas), quem a armou e contra quem, e até quando dura.</summary>
/// <param name="Grip">A aderência que ela deixa no chão; nulo = é uma corda, que prende o pé e se solta depois de usada.</param>
public sealed record Snare(int X, int Y, long By, long Against, long UntilTick, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Grip = null)
{
    /// <summary>Aquele contra quem é viu armarem: sabe de quem é, e passa por cima da corda.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Seen { get; init; }

    /// <summary>O fato que quem viu armarem conta por aí; nulo = ninguém viu, e nunca se saberá.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? News { get; init; }
}
