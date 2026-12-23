using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>#722: o disparo dentro de um prédio. A laje separa os andares, a parede de dentro e a porta fechada param a linha, e o vão aberto a deixa
/// passar: é a mesma planta em que o corpo anda (<see cref="BuildingRooms"/>) e o mesmo estado das portas (<see cref="Doors"/>).</summary>
internal static class PowerIndoors
{
    private const double Corner = 1e-9;

    /// <summary>A altura (m) do piso em que o corpo está: 0 no térreo e na rua.</summary>
    internal static double StoreyM(Npc npc) => Math.Max(0, PlayerGround.FloorOf(npc)) * WorldScale.FloorMeters;

    /// <summary>A altura (m) do piso em que <paramref name="npc"/> mira ao apontar uma célula: a do andar dele no prédio em que está, senão o chão.</summary>
    internal static double StoreyM(WorldState world, Npc npc, CellCoord cell) =>
        npc.Interior is { } inside && BuildingGroundIndex.Covering(world, cell)?.Id == inside.Building ? StoreyM(npc) : 0;

    /// <summary>Onde o corpo está agora, em células: dentro de casa, a célula do cômodo (o lugar dele no mapa é o do prédio, não o do cômodo).</summary>
    internal static (double X, double Y) Where(WorldState world, Npc npc)
    {
        if (npc.Interior is null || PowerMobility.ArcPoint(world, npc) is not null) return PlayerCombat.Where(world, npc);
        var cell = PlayerGround.PoseOf(world, npc);
        return npc.Fine is { } fine && fine.CellX == cell.X && fine.CellY == cell.Y
            ? (fine.X / (double)FinePose.PerCell, fine.Y / (double)FinePose.PerCell)
            : (cell.X + 0.5, cell.Y + 0.5);
    }

    /// <summary>Distância (m) entre dois corpos: com alguém dentro de casa, pela célula e pelo andar; na rua, a conta de sempre.</summary>
    internal static double MetersBetween(WorldState world, Npc a, Npc b) =>
        a.Interior is null && b.Interior is null ? PlayerCombat.MetersBetween(world, a, b) : PowerShots.Meters(world, PowerShots.Muzzle(world, a), PowerShots.Muzzle(world, b));

    internal static int FloorAt(double heightM) => (int)Math.Floor(heightM / WorldScale.FloorMeters);

    /// <summary>Algo do prédio fica entre dois pontos vizinhos (a menos de uma célula) de dentro dele?</summary>
    internal static bool Stops(WorldState world, Building building, CachedRooms rooms, ShotPoint a, ShotPoint b)
    {
        int floor = FloorAt(a.H);
        if (floor != FloorAt(b.H)) return true;
        if (floor < 0 || floor >= rooms.Blocked.Length || building.Position is not { } origin) return false;
        var from = Local(a, origin);
        var to = Local(b, origin);
        if (from == to) return false;
        if (from.X == to.X || from.Y == to.Y) return Shut(world, building, rooms, floor, from, to);
        // na diagonal passa por uma das duas células do canto: a do lado que a linha cruza primeiro; bem na quina, a parede de qualquer um dos lados a pega
        double tx = (Math.Max(from.X, to.X) + origin.X - a.X) / (b.X - a.X), ty = (Math.Max(from.Y, to.Y) + origin.Y - a.Y) / (b.Y - a.Y);
        var byX = new CellCoord(to.X, from.Y);
        var byY = new CellCoord(from.X, to.Y);
        return tx <= ty + Corner && Through(byX) || ty <= tx + Corner && Through(byY);

        bool Through(CellCoord corner) => Shut(world, building, rooms, floor, from, corner) || Shut(world, building, rooms, floor, corner, to);
    }

    private static CellCoord Local(ShotPoint at, CellCoord origin) => new((int)Math.Floor(at.X) - origin.X, (int)Math.Floor(at.Y) - origin.Y);

    private static bool Shut(WorldState world, Building building, CachedRooms rooms, int floor, CellCoord a, CellCoord b)
    {
        var edge = WallEdge.Between(a, b);
        if (rooms.Blocked[floor].Contains(edge)) return true;
        foreach (var door in rooms.Floors[floor].Doors)
            if (door.Edge == edge) return Doors.InnerIsShut(world, building.Id.Value, floor, edge);
        return false;
    }
}
