using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Fire;

/// <summary>#869: onde, dentro do prédio, o foco começou: andar e célula local da planta.</summary>
public sealed record FireSeat(int Floor, CellCoord Cell)
{
    /// <summary>O lugar sai do que o motor já sabe: a espécie da causa no dado, a mobília e a planta. O fogo de cozinha começa na peça em que se
    /// prepara comida (o uso que produz algo para a despensa), ou no cômodo onde se come; o que aquece a noite, no quarto; o de oficina, no cômodo de trabalho; o criminoso, na
    /// porta da rua; o que vem de fora (raio, fagulha do vizinho, desastre, poder), no andar de cima, debaixo do telhado. Função pura do
    /// estado: não muda nada, e o mesmo mundo dá sempre o mesmo lugar. Nulo na lavoura e na mata.</summary>
    public static FireSeat? Of(WorldState world, ActiveFire fire)
    {
        if (fire.Kind != FireTarget.Building || world.FindBuilding(new BuildingId(fire.Target)) is not { Position: { } at } building) return null;
        var kind = fire.Parent != 0 ? FireCause.External : world.FireRules?.Cause(fire.Cause)?.Kind ?? FireCause.External;
        var layout = BuildingLayoutCache.Of(building).Layout;
        switch (kind)
        {
            case FireCause.Hearth:
                return Stove(world, building) ?? RoomFor(world, building, ActionType.Eat) ?? Middle(layout, 0, fire.Id);
            case FireCause.Heating or FireCause.Lamp: // a candeia que ficou acesa ao lado da cama
                return RoomFor(world, building, ActionType.Sleep) ?? Middle(layout, 0, fire.Id);
            case FireCause.Workshop:
                return RoomFor(world, building, ActionType.Work) ?? Middle(layout, 0, fire.Id);
            case FireCause.Arson when PlayerGround.DoorOf(building) is { } door:
                return new FireSeat(0, new CellCoord(door.Door.X - at.X, door.Door.Y - at.Y));
            case FireCause.Arson:
                return Middle(layout, 0, fire.Id);
            default:
                return Middle(layout, layout.Floors - 1, fire.Id);
        }
    }

    private static FireSeat? Stove(WorldState world, Building building)
    {
        if (world.ObjectCatalog is not { } catalog) return null;
        foreach (var piece in HomeFurniture.Of(building, catalog))
        {
            if (piece.Spot is not { } spot || catalog.Find(piece.Id)?.Uses is not { } uses) continue;
            foreach (var use in uses)
                if (use.Produces is { Count: > 0 }) return new FireSeat(spot.Floor, spot.Cell);
        }

        return null;
    }

    private static FireSeat? RoomFor(WorldState world, Building building, ActionType use)
    {
        if (world.ObjectCatalog is not { Rooms: { } catalog } objects) return null;
        var floors = BuildingRooms.Of(building, objects).Floors;
        for (int floor = 0; floor < floors.Length; floor++)
            foreach (var room in floors[floor].Rooms)
                foreach (var kind in catalog.Kinds)
                    if (kind.Id == room.Kind && kind.Uses.Contains((int)use) && room.Cells.Count > 0) return new FireSeat(floor, room.Cells[room.Cells.Count / 2]);
        return null;
    }

    /// <summary>Uma célula de piso do andar, escolhida pelo id do foco: dois focos não começam sempre no mesmo canto.</summary>
    private static FireSeat? Middle(BuildingLayout layout, int floor, long id)
    {
        if (floor < 0 || floor >= layout.FloorLayouts.Count) return null;
        var cells = layout.FloorLayouts[floor].Cells;
        return cells.Count == 0 ? null : new FireSeat(floor, cells[(int)((id * 7 + cells.Count / 2) % cells.Count)].Cell);
    }
}
