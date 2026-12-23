using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Extraordinary.Afterlife;

/// <summary>#783: o que uma pessoa percebe de um fantasma agora. Quem o vê sabe quem é e em que célula (do mundo) e andar ele está; quem só
/// ouve não sabe nem uma coisa nem outra: <see cref="Ghost"/> e a célula ficam nulos.</summary>
public sealed record GhostSight(Npc? Ghost, CellCoord? Cell, int Floor, long SinceTick)
{
    public bool Seen => Ghost is not null;
}

/// <summary>#783: a aparição vista por quem está no lugar, pela mesma regra da assombração (<see cref="Haunting"/>). Só lê o mundo: serve a
/// quem mostra a pessoa ao jogador, e quem não percebe não recebe nada.</summary>
public static class GhostSights
{
    /// <summary>O que <paramref name="viewer"/> percebe nesta hora: o fantasma que ele vê (o de menor id), senão o que ele só ouve; nulo sem
    /// nenhum. Com <paramref name="before"/> da mesma aparição, o fantasma continua na célula em que apareceu.</summary>
    public static GhostSight? Of(WorldState world, Npc viewer, GhostSight? before = null)
    {
        if (world.Afterlife is not { Hauntings.Count: > 0 } book || !viewer.IsAlive) return null;
        long now = world.CurrentDate.TotalHours;
        GhostSight? heard = null;
        foreach (var haunting in book.Hauntings.OrderBy(h => h.Ghost))
        {
            if (haunting.AppearedAtTick <= 0 || haunting.AppearedAtTick != now || !Haunting.IsThere(world, haunting, viewer)
                || world.FindNpc(new NpcId(haunting.Ghost)) is not { IsGhost: true } ghost) continue;
            if (!Haunting.Sees(world, viewer, ghost))
            {
                heard ??= new GhostSight(null, null, 0, now);
                continue;
            }
            if (before is { Cell: not null } && before.Ghost == ghost && before.SinceTick == now) return before;
            var (cell, floor) = PlaceOf(world, haunting, viewer);
            return new GhostSight(ghost, cell, floor, now);
        }
        return heard;
    }

    /// <summary>Onde ele aparece: no cômodo de quem o vê, na célula de piso livre (sem móvel e sem gente) mais longe dessa pessoa; sem
    /// nenhuma, ou a céu aberto, no lugar da assombração. Nunca numa parede.</summary>
    private static (CellCoord Cell, int Floor) PlaceOf(WorldState world, HauntingEntry haunting, Npc viewer)
    {
        var place = new CellCoord(haunting.X, haunting.Y);
        var at = PlayerGround.PoseOf(world, viewer);
        int floor = PlayerGround.FloorOf(viewer);
        if (haunting.Building is not { } id || world.FindBuilding(new BuildingId(id)) is not { Position: { } origin } building) return (place, 0);
        var layout = BuildingLayoutCache.Of(building);
        if (floor >= layout.Layout.FloorLayouts.Count || BuildingRooms.Of(building, world.ObjectCatalog).RoomAt(floor, Local(at)) is not { } room)
            return (at, floor);
        var furniture = world.ObjectCatalog is { } catalog ? HomeFurniture.CellsOf(HomeFurniture.Of(building, catalog), catalog, floor) : [];
        var best = at;
        long far = -1;
        foreach (var local in room.Cells.OrderBy(c => c.Y).ThenBy(c => c.X))
        {
            var cell = new CellCoord(origin.X + local.X, origin.Y + local.Y);
            long d = Math.Max(Math.Abs(cell.X - at.X), Math.Abs(cell.Y - at.Y));
            if (d <= far || furniture.Contains(local) || !InteriorWalkability.IsWalkable(layout.MaterialAt(floor, local))
                || PlayerGround.PersonAt(world, viewer, cell) is not null) continue;
            (best, far) = (cell, d);
        }
        return (best, floor);

        CellCoord Local(CellCoord cell) => new(cell.X - origin.X, cell.Y - origin.Y);
    }
}
