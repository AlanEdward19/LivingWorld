namespace LivingWorld.Simulation.Players;

/// <summary>#1361: os pedidos de colo à espera do sim de quem joga o corpo.</summary>
public sealed class LiftLedger
{
    public List<LiftAsk> Asks { get; set; } = [];
}

/// <summary>Quem pediu, a quem, e até que instante (ms do mundo) a resposta vale.</summary>
public sealed record LiftAsk(long By, long Of, long UntilMs);
