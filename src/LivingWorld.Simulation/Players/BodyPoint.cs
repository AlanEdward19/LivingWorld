using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Players;

/// <summary>#615: o ponto exato (em células, com a fração) de quem está a pé no passo fino: na rota da viagem, que acaba no posto de
/// quem vai ao trabalho (#772). É a conta que a tela faz com a mesma rota e as mesmas horas (fração do tempo ao longo do comprimento, a diagonal mais
/// longa que a reta): o golpe alcança quem se vê ao lado. A célula da pose (<see cref="TravelPose"/>) segue a de sempre.</summary>
internal static class BodyPoint
{
    /// <summary>Onde está quem anda agora, ou nulo para quem está parado (ou fora do passo fino).</summary>
    public static (double X, double Y)? OnTheWay(WorldState world, Npc npc) =>
        npc.Interior is null && world.FineTime && npc.CurrentAction == ActionType.Travel && npc.TravelLegTo is { } to && to != npc.CurrentLocation
            ? Along(TravelPose.TripPath(world, npc, to), npc.ActionStartedAtMs, npc.TravelLegEndMs, world.CurrentDate.TotalMilliseconds) : null;

    /// <summary>O caminho a pé da entrada do lugar até o posto, com a volta nos prédios de pé; vazio se não há.</summary>
    public static IReadOnlyList<CellCoord> PostPath(WorldState world, Npc npc, CellCoord stand) =>
        StreetRoutes.AroundBuildings(world, TravelPose.PathOf(world, npc.CurrentLocation, stand));

    /// <summary>Quem está no posto de trabalho do térreo: durante o turno, ou depois dele no campo, enquanto a pessoa fica por lá (#354).</summary>
    public static bool AtPost(WorldState world, Npc npc) =>
        npc.Interior is { Floor.Value: 0 } && (npc.CurrentAction == ActionType.Work || PlayerGround.InsideBuilding(world, npc) is null);

    /// <summary>A célula em que o corpo de quem está parado aparece: o posto (a entrada, se nenhum caminho a pé leva a ele: #653), a barraca da
    /// feira ou o lugar dele.</summary>
    public static CellCoord StandOf(WorldState world, Npc npc) =>
        AtPost(world, npc) && PostOf(world, npc.Interior!) is { } post
            ? Beside(npc.CurrentLocation, post) || PostPath(world, npc, post).Count > 0 ? post : npc.CurrentLocation
            : LivingWorld.Simulation.Objects.FairGround.StallOf(world, npc)?.Cell ?? npc.CurrentLocation; // #788: na barraca da feira

    /// <summary>A até uma célula e meia: vai-se num passo.</summary>
    public static bool Beside(CellCoord a, CellCoord b)
    {
        int dx = a.X - b.X, dy = a.Y - b.Y;
        return dx * dx + dy * dy <= 2;
    }

    private static CellCoord? PostOf(WorldState world, InteriorOccupancy inside) =>
        world.FindBuilding(inside.Building) is { Position: { } origin } ? new CellCoord(origin.X + inside.LocalCell.X, origin.Y + inside.LocalCell.Y) : null;

    /// <summary>O ponto do caminho na fração do tempo entre as duas horas, medido pelo comprimento.</summary>
    internal static (double X, double Y)? Along(IReadOnlyList<CellCoord> path, long startMs, long endMs, long now)
    {
        if (path.Count == 0) return null;
        double total = 0;
        for (int i = 1; i < path.Count; i++) total += Length(path[i - 1], path[i]);
        double left = endMs <= startMs ? total : total * Math.Clamp((now - startMs) / (double)(endMs - startMs), 0, 1);
        for (int i = 1; i < path.Count; i++)
        {
            double step = Length(path[i - 1], path[i]);
            if (left <= step && step > 0)
                return (path[i - 1].X + 0.5 + (path[i].X - path[i - 1].X) * left / step, path[i - 1].Y + 0.5 + (path[i].Y - path[i - 1].Y) * left / step);
            left -= step;
        }
        return (path[^1].X + 0.5, path[^1].Y + 0.5);
    }

    private static double Length(CellCoord a, CellCoord b)
    {
        int dx = b.X - a.X, dy = b.Y - a.Y;
        return Math.Sqrt(dx * dx + dy * dy); // a raiz é exata (IEEE): vale na regra de determinismo
    }
}
