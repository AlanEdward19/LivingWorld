using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Railways;

/// <summary>#1505: uma pessoa e o trem. <see cref="Phase"/>: <c>go</c> (a caminho da parada), <c>wait</c> (na beira), <c>ride</c> (a bordo, desde <see cref="LeftMs"/>), <c>call</c> (a pé até quem ou
/// aonde foi) e <c>stay</c>. Quem joga só tem <c>wait</c> e <c>ride</c>.</summary>
public sealed record RailSeat(long Who, string Line, int From, int To, string Phase, long DueMs)
{
    public const string Go = "go", Wait = "wait", Ride = "ride", Call = "call", Stay = "stay";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long LeftMs { get; init; }

    /// <summary>Do passeio de um morador: já está na volta, o parente que foi ver e a loja a que foi (0 = nenhum; guardados como id + 1).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Back { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long KinPlus { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long ShopPlus { get; init; }

    [JsonIgnore] public bool Outing => KinPlus > 0 || ShopPlus > 0;
}

/// <summary>#1505: quem está esperando o trem, a bordo dele ou passeando por causa dele. Uma pessoa, um lugar.</summary>
public sealed record RailLedger
{
    public IReadOnlyList<RailSeat> Seats { get; init; } = [];

    public RailSeat? Of(long who)
    {
        foreach (var seat in Seats) if (seat.Who == who) return seat;
        return null;
    }

    internal RailLedger Put(RailSeat seat) => this with { Seats = [.. Seats.Where(s => s.Who != seat.Who).Append(seat).OrderBy(s => s.Who)] };

    internal RailLedger Drop(long who) => this with { Seats = [.. Seats.Where(s => s.Who != who)] };
}
