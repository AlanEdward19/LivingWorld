using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Cities;

/// <summary>#1077: o reparo do mundo gravado enquanto olhar a cidade estragava posições: a célula da planta de um prédio (0 a 7, ou negativa no posto
/// da lavoura) foi gravada como célula do mapa. Corre uma vez, ao abrir, e só mexe em quem o próprio mundo prova estar no lugar errado: fora do mapa;
/// dentro de um prédio com a célula do mapa longe dele; ou na rua, fora de toda cidade, parado numa célula que é de planta. Sem sorteio: o mesmo
/// arquivo abre igual, e mundo sadio abre com o mesmo hash. Quem não dá para provar fica como está, e a próxima ida o põe no lugar.</summary>
public static class MisplacedPeople
{
    /// <summary>Põe cada pessoa comprovadamente fora do lugar no lugar dela; devolve quantas eram.</summary>
    public static int Repair(WorldState world)
    {
        var found = Find(world);
        foreach (var (npc, cell) in found) npc.MoveTo(cell, world.CurrentDate.TotalHours);
        return found.Count;
    }

    /// <summary>Quem está comprovadamente no lugar errado e a célula certa de cada um.</summary>
    public static IReadOnlyList<(Npc Npc, CellCoord Cell)> Find(WorldState world)
    {
        List<(Npc, CellCoord)> found = [];
        HashSet<CellCoord>? plans = null;
        List<CityBounds>? cities = null;
        foreach (var npc in world.Npcs)
        {
            if (!npc.IsAlive) continue;
            bool misplaced;
            if (!world.Map.TryGetCell(npc.CurrentLocation, out _)) misplaced = true;
            else if (npc.IsAway) misplaced = false;
            else if (npc.Interior is { } inside) misplaced = world.FindBuilding(inside.Building) is { Position: not null } building && !BelongsTo(world, npc, building);
            else misplaced = npc.CurrentAction != Domain.Behavior.ActionType.Travel && npc.CurrentLocation != HomeOf(world, npc) && npc.CurrentLocation != WorkOf(world, npc)
                && (plans ??= PlanCells(world)).Contains(npc.CurrentLocation)
                && !(cities ??= Bounds(world)).Any(bounds => bounds.Contains(npc.CurrentLocation));
            if (misplaced) found.Add((npc, PlaceOf(world, npc)));
        }
        return found;
    }

    /// <summary>A célula do mapa combina com o prédio em que o corpo está: a da casa ou a do trabalho nele, uma da planta, a soleira ou a do posto.</summary>
    private static bool BelongsTo(WorldState world, Npc npc, Building building)
    {
        var here = npc.CurrentLocation;
        var origin = building.Position!.Value;
        return here == AnchorIn(world, npc, building) || here == PlayerGround.PoseOf(world, npc)
            || BuildingLayoutCache.Of(building).CoversGround(new CellCoord(here.X - origin.X, here.Y - origin.Y))
            || PlayerGround.DoorOf(building) is { } door && here == door.Doorstep;
    }

    /// <summary>A célula em que o motor deixa quem está neste prédio: a de sono da casa ou a do lugar de trabalho (é por ela que ele segue na cama ou no posto); senão a soleira.</summary>
    private static CellCoord? AnchorIn(WorldState world, Npc npc, Building building)
    {
        if (npc.Household is { } h && world.FindHousehold(h) is { } home && home.Dwelling == building.Id) return home.Location;
        if (npc.Employer is { } e && world.FindWorkplace(e) is { } work && work.Building == building.Id) return work.Location;
        return PlayerGround.DoorOf(building)?.Doorstep;
    }

    private static CellCoord PlaceOf(WorldState world, Npc npc)
    {
        CellCoord?[] places =
        [
            npc.Interior is { } inside && world.FindBuilding(inside.Building) is { Position: not null } building ? AnchorIn(world, npc, building) : null,
            npc.Interior is null && npc.Fine is { } pose ? new CellCoord(pose.CellX, pose.CellY) : null,
            npc.Household is { } h && world.FindHousehold(h) is { IsHomeless: true } camp ? camp.Location : null, // sem casa: onde a família dorme
            ArrivalSpot.For(world, npc).Cell, // na rua: a porta de casa (sem ela, a pensão ou o largo)
        ];
        foreach (var place in places)
            if (place is { } cell && world.Map.TryGetCell(cell, out _)) return cell;
        var from = npc.CurrentLocation;
        return world.Map.Cells.Select(c => c.Coord)
            .MinBy(c => ((long)(c.X - from.X) * (c.X - from.X) + (long)(c.Y - from.Y) * (c.Y - from.Y), c.Y, c.X));
    }

    private static CellCoord? HomeOf(WorldState world, Npc npc) => npc.Household is { } h ? world.FindHousehold(h)?.Location : null;

    private static CellCoord? WorkOf(WorldState world, Npc npc) => npc.Employer is { } e ? world.FindWorkplace(e)?.Location : null;

    private static HashSet<CellCoord> PlanCells(WorldState world)
    {
        HashSet<CellCoord> cells = [];
        foreach (var building in world.Buildings)
            foreach (var floor in BuildingLayoutCache.Of(building).Layout.FloorLayouts)
                foreach (var cell in floor.Cells) cells.Add(cell.Cell);
        return cells;
    }

    private static List<CityBounds> Bounds(WorldState world) =>
        [.. world.ActiveCities().Select(city => CityOccupancy.ResolveGrownBounds(world, city, CityPopulationQuery.Population(world, city.Id)).Bounds)];
}
