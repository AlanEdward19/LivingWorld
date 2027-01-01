using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Crafts;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Crime;

/// <summary>#1123: o lugar do cativeiro é um cômodo da casa de quem sequestrou: no térreo, longe da porta da rua, num piso livre de móvel. A vítima fica
/// dentro do prédio, na mesma célula em que se vê o corpo. Função pura da planta: nada novo é gravado, e o cativeiro gravado antes, com a célula da
/// casa sem cômodo ou do lado de fora, ganha o cômodo na hora seguinte. Casa sem prédio no mapa: a célula dela, como antes.</summary>
internal static class CaptiveRoom
{
    /// <summary>A célula (do mundo) em que a vítima fica na casa <paramref name="home"/>.</summary>
    internal static CellCoord CellIn(WorldState world, Household home) => RoomCell(world, BuildingCraft.HomeOf(world, home)) ?? home.Location;

    private static CellCoord? RoomCell(WorldState world, Building? building)
    {
        if (building is not { Position: { } origin } || PlayerGround.DoorOf(building) is not { } way) return null;
        var layout = BuildingLayoutCache.Of(building);
        var rooms = BuildingRooms.Of(building, world.ObjectCatalog);
        var door = new CellCoord(way.Door.X - origin.X, way.Door.Y - origin.Y);
        var entry = rooms.RoomAt(0, door);
        IReadOnlyList<HomePiece> pieces = world.ObjectCatalog is { } catalog ? HomeFurniture.Of(building, catalog) : [];
        var taken = pieces.Count > 0 ? HomeFurniture.CellsOf(pieces, world.ObjectCatalog!, 0) : [];
        (int Room, int Clear, int Far, int Y, int X)? best = null;
        foreach (var room in rooms.Floors[0].Rooms)
        {
            int kind = IsPrivate(world, pieces, room) ? 0 : ReferenceEquals(room, entry) ? 1 : 2; // o banheiro, que a casa usa de porta fechada, por último
            foreach (var cell in room.Cells)
            {
                if (cell == door || !layout.IsWalkable(0, cell)) continue;
                int dx = cell.X - door.X, dy = cell.Y - door.Y;
                var score = (kind, taken.Contains(cell) ? 0 : 1, dx * dx + dy * dy, -cell.Y, -cell.X);
                if (best is null || score.CompareTo(best.Value) > 0) best = score;
            }
        }

        return best is { } b ? new CellCoord(origin.X - b.X, origin.Y - b.Y) : null;
    }

    /// <summary>O cômodo tem uma peça de uso privado (o vaso, o banho).</summary>
    private static bool IsPrivate(WorldState world, IReadOnlyList<HomePiece> pieces, Room room)
    {
        if (Doors.Rules(world) is not { } doors) return false;
        foreach (var piece in pieces)
            if (piece.Spot is { Floor: 0 } spot && room.Cells.Contains(spot.Cell) && world.ObjectCatalog!.Find(piece.Id) is { } def)
                foreach (var use in def.Uses ?? [])
                    if (use is not null && doors.PrivateUses.Contains(use.Id)) return true;
        return false;
    }

    /// <summary>A cada hora do cativeiro: o corpo no piso do cômodo, dentro do prédio que cobre a célula. Sem piso ali (o cativeiro gravado do lado de fora), o cômodo é escolhido agora.</summary>
    internal static void Keep(WorldState world, Npc victim, Captivity held, long now)
    {
        var cell = new CellCoord(held.HoldX, held.HoldY);
        if (IndoorsAt(world, cell) is null && world.FindNpc(new NpcId(held.Offender)) is { Household: { } h } && world.FindHousehold(h) is { } home
            && CellIn(world, home) is var room && room != cell && IndoorsAt(world, room) is not null)
        {
            (held.HoldX, held.HoldY) = (room.X, room.Y);
            world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Crime));
            cell = room;
        }

        CourtCustody.StayPut(world, victim, cell, now, indoors: true); // o Interior de outro prédio: o save de antes do #1050
        if (victim.Interior is null && victim.ControllerId is null) Enter(world, victim, cell);
    }

    /// <summary>Põe o corpo dentro do prédio que cobre <paramref name="cell"/>, no térreo; sem piso ali, não muda nada.</summary>
    internal static void Enter(WorldState world, Npc victim, CellCoord cell)
    {
        if (IndoorsAt(world, cell) is { Position: { } origin } building)
            InteriorEntry.TryEnter(world, victim, building.Id, new LivingWorld.Domain.Geography.Spatial.FloorLevel(0), new CellCoord(cell.X - origin.X, cell.Y - origin.Y));
    }

    /// <summary>O prédio em cujo piso a célula está, ou nulo.</summary>
    private static Building? IndoorsAt(WorldState world, CellCoord cell) =>
        BuildingGroundIndex.Covering(world, cell) is { Position: { } origin } building
            && BuildingLayoutCache.Of(building).IsWalkable(0, new CellCoord(cell.X - origin.X, cell.Y - origin.Y)) ? building : null;

    /// <summary>#164: a vítima está na casa <paramref name="home"/>: na célula dela ou em qualquer cômodo do prédio. É o que acha quem bate à porta.</summary>
    internal static bool IsIn(WorldState world, Captivity held, Household home)
    {
        var cell = new CellCoord(held.HoldX, held.HoldY);
        return cell == home.Location || (BuildingCraft.HomeOf(world, home) is { } building && BuildingGroundIndex.Covering(world, cell)?.Id == building.Id);
    }

    /// <summary>A vítima no cômodo do cativeiro: a lotação dos prédios (que só põe para dentro quem dorme em casa ou trabalha) não a leva para a rua.</summary>
    internal static bool Keeps(WorldState world, Npc npc) =>
        npc.ControllerId is null && world.Crime?.Captives is { Count: > 0 } && world.Crime.CaptivityOf(npc.Id.Value) is not null;
}
