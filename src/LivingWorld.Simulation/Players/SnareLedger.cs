using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Players;

/// <summary>#1361: o que alguém armou no chão contra quem corre por poder.</summary>
public sealed class SnareLedger
{
    public List<Snare> Snares { get; set; } = [];
}

/// <summary>Uma armadilha à vista: <c>rope</c>, <c>grease</c>, <c>ice</c> ou <c>sand</c>. De quem é, só sabe quem viu armar.</summary>
public sealed record SnareView(int X, int Y, string Kind);

/// <summary>Uma armadilha: a célula do meio (ela pega também as vizinhas), quem a armou e contra quem, e até quando dura.</summary>
/// <param name="Grip">A aderência que ela deixa no chão; nulo = é uma corda, que prende o pé e se solta depois de usada.</param>
public sealed record Snare(int X, int Y, long By, long Against, long UntilTick, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Grip = null)
{
    /// <summary>Aquele contra quem é viu armarem: sabe de quem é, e passa por cima da corda.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Seen { get; init; }
}
