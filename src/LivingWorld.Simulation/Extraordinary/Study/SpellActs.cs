using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: o que cada feitiço faz no mundo, pelas regras que já existem (luz, porta, empurrão, coisa caída, obra). Os que procuram só leem.</summary>
internal static class SpellActs
{
    // --- acender ---

    internal static void Light(WorldState world, Npc npc, long lastsMs)
    {
        long until = world.CurrentDate.TotalMilliseconds + lastsMs;
        StudyPeople.Edit(world, npc.Id).LitUntilMs = until;
        if (PlayerGround.InsideBuilding(world, npc) is not { } id || world.FindBuilding(new BuildingId(id)) is not { Position: { } origin } building || world.ObjectCatalog is not { } catalog) return;
        var here = PlayerGround.PoseOf(world, npc);
        string? room = HomeFurniture.RoomOf(building, catalog, new FurnitureSpot(PlayerGround.FloorOf(npc), new CellCoord(here.X - origin.X, here.Y - origin.Y), 0));
        var pieces = HomeFurniture.Of(building, catalog);
        for (int i = 0; i < pieces.Count; i++)
        {
            if (pieces[i].Spot is not { } spot || catalog.Find(pieces[i].Id) is not { } lamp || HomeTending.LightUse(lamp, true) is null || HomeFurniture.RoomOf(building, catalog, spot) != room) continue;
            world.SetLight(id, i, true);
            world.HoldLight(id, i, until);
        }
    }

    /// <summary>Leva luz consigo agora: o escuro da rua não a segura em casa, e ela vê a corda esticada como de dia.</summary>
    internal static bool Lit(WorldState world, Npc npc) => world.PowerStudy is not null && StudyPeople.Of(world, npc.Id)?.LitUntilMs > world.CurrentDate.TotalMilliseconds;

    // --- mover ---

    internal static string? ReachRefusal(WorldState world, Npc npc, Npc target, double meters) =>
        PlayerCombat.MetersBetween(world, npc, target) > meters ? $"{PlayerCommands.Conflict} npcId: {target.Name} está longe demais"
        : SpellDark.Veiled(world, target) ? $"{PlayerCommands.Conflict} npcId: não há ninguém ali"
        : !PowerShots.InSight(world, npc, target) ? $"{PlayerCommands.Conflict} npcId: há uma parede no caminho" : null;

    internal static void Push(WorldState world, TickContext ctx, Npc npc, Npc target, double newtonSeconds)
    {
        Attack(world, npc, target);
        var a = PlayerGround.PoseOf(world, npc);
        var b = PlayerGround.PoseOf(world, target);
        Impacts.Push(world, ctx, target, b.X - a.X, b.Y - a.Y, newtonSeconds, PowerCombat.Motive, npc, defended: false);
    }

    /// <summary>A coisa solta (caída, sem dono ou da casa dela: a dos outros seria furto) mais perto da mira, ao alcance; nula se nenhuma. No empate, a mais antiga.</summary>
    internal static long? ThingNear(WorldState world, Npc npc, CellCoord? aim, double meters)
    {
        if (world.Invention?.Leavings is not { Count: > 0 } leavings) return null;
        var here = PlayerGround.PoseOf(world, npc);
        var at = aim ?? here;
        long? best = null;
        long nearest = long.MaxValue;
        foreach (var thing in leavings)
        {
            var cell = new CellCoord(thing.X, thing.Y);
            long gap = Squared(cell, at);
            if (thing.CarrierId >= 0 || gap >= nearest || Leavings.ClaimKind(world, thing, npc) is null || Meters(world, here, cell) > meters) continue;
            (best, nearest) = (thing.Id, gap);
        }
        return best;
    }

    internal static void Fetch(WorldState world, TickContext ctx, Npc npc, long thing)
    {
        foreach (var leaving in world.Invention?.Leavings ?? [])
            if (leaving.Id == thing && Leavings.ClaimKind(world, leaving, npc) is { } how) { Leavings.Collect(world, ctx, npc, thing, how); return; }
    }

    // --- abrir ---

    internal static Building? ShutDoor(WorldState world, Npc npc, CellCoord? aim, double meters) =>
        Nearest(world, npc, aim, meters, b => Doors.FrontOf(b) is not null && Doors.FrontIsShut(world, b), b => PlayerGround.DoorOf(b)!.Value.Doorstep);

    internal static void Open(WorldState world, TickContext ctx, Npc npc, Building building)
    {
        var edge = Doors.FrontOf(building)!.Value;
        int start = Doors.Rules(world)?.FrontStart switch { "closed" => Doors.Closed, "locked" => Doors.Locked, _ => Doors.Open };
        world.SetDoor(new DoorMark { Building = building.Id.Value, Ax = edge.A.X, Ay = edge.A.Y, Bx = edge.B.X, By = edge.B.Y, State = Doors.Open, Who = npc.Id.Value, Why = Doors.WhyPass, SinceMs = ctx.CurrentMs }, start);
    }

    // --- desarmar e proteger ---

    /// <summary>Tem na mão a peça que conduz algum feitiço dela.</summary>
    internal static bool Armed(WorldState world, Npc npc)
    {
        if (StudyPeople.Rules(world) is not { } rules || StudyPeople.Of(world, npc.Id)?.DisarmedUntilMs > world.CurrentDate.TotalMilliseconds) return false;
        foreach (var kit in rules.Kits)
            if (!kit.Ride && rules.Spells.Any(s => s.Conduit == kit.Artifact) && StudyLegends.Conducts(world, npc.Id, kit.Artifact)) return true;
        return false;
    }

    internal static void Disarm(WorldState world, TickContext ctx, Npc npc, Npc target, long lastsMs)
    {
        Attack(world, npc, target);
        var page = StudyPeople.Edit(world, target.Id);
        page.DisarmedUntilMs = world.CurrentDate.TotalMilliseconds + lastsMs;
        (page.WardUntilMs, page.WardPercent) = (0, 0);
        StudyWands.Lost(world, target);
        StudyLegends.Won(world, ctx, npc, target, StudyLegends.AtStake(world, target));
    }

    internal static void Ward(WorldState world, Npc npc, long lastsMs, int percent)
    {
        var page = StudyPeople.Edit(world, npc.Id);
        (page.WardUntilMs, page.WardPercent) = (world.CurrentDate.TotalMilliseconds + lastsMs, percent);
    }

    /// <summary>A parte do dano que passa pela proteção em pé (1 = todo).</summary>
    internal static double WardPasses(WorldState world, Npc npc) =>
        world.PowerStudy is not null && StudyPeople.Of(world, npc.Id) is { WardPercent: > 0 } page && page.WardUntilMs > world.CurrentDate.TotalMilliseconds ? 1 - page.WardPercent / 100.0 : 1;

    // --- consertar ---

    internal static Building? Broken(WorldState world, Npc npc, CellCoord? aim, double meters)
    {
        if (aim is null && PlayerGround.InsideBuilding(world, npc) is { } inside && world.FindBuilding(new BuildingId(inside)) is { DamagePm: > 0, UnderWork: null } here) return here;
        return Nearest(world, npc, aim, meters, static b => b.DamagePm > 0, static b => PlayerGround.DoorOf(b)?.Door ?? b.Position!.Value);
    }

    internal static void Mend(WorldState world, TickContext ctx, Building building, int pm)
    {
        building.Mend(pm);
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Buildings));
        Cities.Works.UnsafeBuildings.Repaired(world, ctx, building); // #754: sem perigo, reabre e quem saiu volta
    }

    // --- em comum ---

    private static void Attack(WorldState world, Npc npc, Npc target) => PowerCombat.NoteAttack(world, npc, target, world.CurrentDate.TotalMilliseconds);

    private static Building? Nearest(WorldState world, Npc npc, CellCoord? aim, double meters, Func<Building, bool> fits, Func<Building, CellCoord> place)
    {
        var here = PlayerGround.PoseOf(world, npc);
        var at = aim ?? here;
        Building? best = null;
        long nearest = long.MaxValue;
        foreach (var building in world.Buildings)
        {
            if (building.Position is null || building.UnderWork is not null || !fits(building)) continue;
            var cell = place(building);
            long gap = Squared(cell, at);
            if (gap > nearest || gap == nearest && building.Id.Value > best!.Id.Value || Meters(world, here, cell) > meters) continue;
            (best, nearest) = (building, gap);
        }
        return best;
    }

    private static long Squared(CellCoord a, CellCoord b) => (long)(a.X - b.X) * (a.X - b.X) + (long)(a.Y - b.Y) * (a.Y - b.Y);

    private static double Meters(WorldState world, CellCoord a, CellCoord b) => Math.Sqrt(Squared(a, b)) * world.Players.CellM;
}
