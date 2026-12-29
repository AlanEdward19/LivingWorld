using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Fire;

namespace LivingWorld.Simulation.Cities.Streets;

/// <summary>#674 com #210 e #317: a vida vem antes da cerca. Quem está perto do fogo, ou na rua com um vendaval que fere, pode pular a cerca do quintal: a
/// mesma pergunta para o morador, o corpo do jogador e a máscara que o cliente recebe. Pular custa <see cref="Domain.Cities.StreetRules.FenceHopCells"/>
/// passos, então só vale onde a volta pelo portão é mais longa.</summary>
internal static class Escape
{
    private const double DefaultHopCells = 4;

    internal static double HopCells(WorldState world) => world.StreetRules.FenceHopCells ?? DefaultHopCells;

    /// <summary>Este corpo corre por risco de vida agora?</summary>
    internal static bool Hops(WorldState world, Npc npc)
    {
        if (Fires.Burning(world) && (Fires.Holds(npc) || Fires.Threatens(world, npc) || Fires.IsNear(world, npc))) return true;
        return Gales.Hurts(world, world.CurrentDate.TotalHours) && Gales.InTheOpen(world, npc);
    }

    /// <summary>Quantas cercas o caminho pula.</summary>
    internal static int Fences(WorldState world, IReadOnlyList<CellCoord> path)
    {
        int count = 0;
        for (int i = 1; i < path.Count; i++) if (StreetRoutes.FenceBetween(world, path[i - 1], path[i])) count++;
        return count;
    }

    /// <summary>O caminho em passos: a diagonal vale √2 e cada cerca, o que custa pulá-la.</summary>
    internal static double Steps(WorldState world, IReadOnlyList<CellCoord> path)
    {
        double sum = 0;
        for (int i = 1; i < path.Count; i++)
            sum += path[i].X != path[i - 1].X && path[i].Y != path[i - 1].Y ? Math.Sqrt(2) : Math.Max(Math.Abs(path[i].X - path[i - 1].X), Math.Abs(path[i].Y - path[i - 1].Y));
        return world.StreetsOn ? sum + Fences(world, path) * HopCells(world) : sum;
    }

    /// <summary>A corrida de quem saiu da rua com o vendaval ferindo e poupa caminho por cima de uma cerca; nulo para todos os outros (a ida de sempre).
    /// Só a ida curta, de até uma hora: a pergunta é a mesma na saída, no meio do caminho e no mundo reaberto.</summary>
    internal static (IReadOnlyList<CellCoord> Cells, double Share)? FromTheGale(WorldState world, Npc npc, CellCoord from, CellCoord to)
    {
        if (from == to || from != npc.TravelOrigin || npc.TravelStand == to || !Gales.Hurts(world, npc.ActionStartedAtMs / WorldMillis.PerHour)
            || BuildingGroundIndex.Covered(world, from)) return null;
        var cells = FireExit.Path(world, npc, from, to);
        if (Fences(world, cells) == 0) return null;
        double usual = Steps(world, StreetRoutes.PathOf(world, from, to));
        return (cells, usual <= 0 ? 1 : Math.Min(1, Steps(world, cells) / usual));
    }
}
