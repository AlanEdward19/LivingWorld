using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Fire;

namespace LivingWorld.Api.Visual.Observable;

/// <summary>#210: os focos acesos lidos do livro do incêndio, sem mexer nele. Sem fogo devolve a lista vazia sem alocar.</summary>
public static class FireProjector
{
    /// <summary>Degrau (milésimos) da força e do queimado que saem para o cliente: o delta não repete o foco que quase não mudou.</summary>
    public const int Step = 50;

    public static IReadOnlyList<FireVisual> InScope(WorldState world, Func<CellCoord, bool> inScope)
    {
        if (world.Fire is not { Burning: true } ledger) return [];
        long now = world.CurrentDate.TotalMilliseconds;
        var fires = new List<FireVisual>();
        foreach (var fire in ledger.Active)
        {
            if (!inScope(new CellCoord(fire.X, fire.Y))) continue;
            var (x0, y0, x1, y1) = Fires.BoxOf(world, fire);
            int crew = 0;
            foreach (var hand in fire.Crew)
                if (hand.ArrivesMs <= now) crew++;
            fires.Add(new FireVisual(fire.Id, Fires.NameOf(fire.Kind), new CellCoord(x0, y0), x1 - x0 + 1, y1 - y0 + 1,
                Math.Max(Step, fire.HeatPm / Step * Step), fire.BurntPm / Step * Step, fire.Cause, crew)
            { BuildingId = fire.Kind == FireTarget.Building ? fire.Target : null, Seat = FireSeat.Of(world, fire) });
        }

        fires.Sort(static (a, b) => a.Id.CompareTo(b.Id));
        return fires;
    }
}
