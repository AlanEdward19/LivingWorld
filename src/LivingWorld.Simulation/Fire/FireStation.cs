using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Fire;

/// <summary>#748: o quartel é um lugar de trabalho como os outros (<see cref="FireBrigade.Station"/>), com gente empregada e turno. Avisado do fogo, quem está de serviço nele sai pela
/// porta, vai pela rua e só joga água depois de chegar. Sem quartel, ou com ele vazio, quem apaga são os vizinhos.</summary>
internal static class FireStation
{
    internal static void Dispatch(WorldState world, TickContext ctx, FireRules rules, FireBrigade brigade, ActiveFire fire, FireCrowd crowd, Func<List<CellCoord>> spots, long now)
    {
        int sent = 0;
        foreach (var hand in fire.Crew)
            if (hand.Brigade) sent++;
        if (sent >= brigade.Crew) return;
        var box = Fires.BoxOf(world, fire);
        var town = TownOf(world, fire);
        List<(double Far, Workplace Station)>? stations = null;
        foreach (var place in world.Workplaces)
            if (place.LocationType.Id == brigade.Station && place.City == town && !place.Closed && place.Employees.Count > 0)
                (stations ??= []).Add((Fires.Gap(box, (place.Location.X, place.Location.Y, place.Location.X, place.Location.Y)), place));
        if (stations is null) return;
        stations.Sort(static (a, b) => a.Far != b.Far ? a.Far.CompareTo(b.Far) : a.Station.Id.Value.CompareTo(b.Station.Id.Value)); // o mais perto primeiro
        foreach (var (_, station) in stations)
            foreach (var id in station.Employees.OrderBy(e => e.Value).ToList())
            {
                if (sent >= brigade.Crew) return;
                if (world.FindNpc(id) is not { IsAlive: true, CurrentAction: ActionType.Work } npc || npc.CurrentLocation != station.Location
                    || FireCrew.Bound(world, npc) || !FireCrew.CanFight(world, rules, npc) || world.Fire!.Spent.Contains(id.Value)) continue;
                var at = PlayerGround.PoseOf(world, npc);
                npc.ExitBuilding();
                npc.SetFine(null);
                if (npc.CurrentLocation != at) FireCrew.Shift(world, npc, at, ctx.CurrentTick);
                var around = spots();
                var to = around.Count > 0 ? around[(sent * 3 + 1) % around.Count] : new CellCoord(fire.X, fire.Y);
                long arrives = FireCrew.Send(world, ctx, rules, fire, npc, FireCrew.Fight, at, to, now, brigade.TurnoutSeconds * 1000L);
                crowd.Left(npc);
                fire.Crew.Add(new FireHand { Npc = id.Value, ArrivesMs = arrives, Brigade = true });
                sent++;
            }
    }

    /// <summary>A cidade do foco: a do prédio ou, na lavoura e na mata, a mais perto. O quartel serve só à dele.</summary>
    private static CityId? TownOf(WorldState world, ActiveFire fire)
    {
        if (fire.Kind == FireTarget.Building && world.FindBuilding(new BuildingId(fire.Target)) is { } building) return building.City;
        CityId? town = null;
        long near = long.MaxValue;
        foreach (var city in world.Cities)
            if (Math.Max(Math.Abs((long)city.Location.X - fire.X), Math.Abs((long)city.Location.Y - fire.Y)) is var far && (far < near || far == near && city.Id.Value < town!.Value.Value))
                (near, town) = (far, city.Id);
        return town;
    }

    /// <summary>De serviço num foco: a caminho ou apagando.</summary>
    internal static bool OnCall(WorldState world, Npc npc)
    {
        if (world.Fire is not { Burning: true } ledger || !Fires.Holds(npc)) return false;
        foreach (var fire in ledger.Active)
            foreach (var hand in fire.Crew)
                if (hand.Brigade && hand.Npc == npc.Id.Value) return true;
        return false;
    }
}
