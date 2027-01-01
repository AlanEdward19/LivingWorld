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
        if (world.Fire is not { Burning: true } ledger) return world.GroundMarks is null ? [] : Marks(world, inScope, []);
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
        return world.GroundMarks is null ? fires : Marks(world, inScope, fires);
    }

    /// <summary>#1369: o gelo e a queimadura que um poder deixou no chão (<c>ice</c>, <c>scorch</c>), com ids abaixo de zero: o retângulo que os cobre, sem calor nem gente.</summary>
    private static List<FireVisual> Marks(WorldState world, Func<CellCoord, bool> inScope, List<FireVisual> fires)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        foreach (var mark in world.GroundMarks!)
        {
            if (mark.UntilMs <= now || !inScope(new CellCoord((int)(mark.X / 1000), (int)(mark.Y / 1000)))) continue;
            double reach = mark.RadiusCm / 100.0 / world.Players.CellM;
            int x0 = (int)Math.Floor(mark.X / 1000.0 - reach), y0 = (int)Math.Floor(mark.Y / 1000.0 - reach);
            int x1 = (int)Math.Floor(mark.X / 1000.0 + reach), y1 = (int)Math.Floor(mark.Y / 1000.0 + reach);
            fires.Add(new FireVisual(-mark.Id, mark.Kind, new CellCoord(x0, y0), x1 - x0 + 1, y1 - y0 + 1, 0, 0, "poder", 0));
        }

        fires.Sort(static (a, b) => a.Id.CompareTo(b.Id));
        return fires;
    }
}
