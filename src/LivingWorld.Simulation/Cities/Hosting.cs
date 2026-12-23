using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities;

/// <summary>#831: quem acolhe a família que perdeu a casa, seja qual for a causa: a casa da cidade onde um adulto a quer ali, por parentesco,
/// afeto e altruísmo. É o morar de favor de sempre (AD-184): dividem a mesa e o pote de água, que é o que custa a quem acolhe, até a casa
/// nova ficar pronta. Uma família por casa que acolhe, e só quem tem o que comer.</summary>
internal static class Hosting
{
    private const int KinWill = 40;
    private const double AltruismWeight = 0.4;

    internal static bool TryHost(WorldState world, TickContext ctx, Household guest)
    {
        if (world.Ground is not { } ground) return false;
        var members = guest.Members.Select(world.FindNpc).OfType<Npc>().Where(n => n.IsAlive).ToList();
        if (members.Count == 0) return false;
        var kin = members.SelectMany(m => Violence.KinOf(world, m)).Select(k => k.Id).ToHashSet();
        var busy = new HashSet<BuildingId>(); // quem já acolhe alguém
        foreach (var id in ground.Lodgers) if (world.FindHousehold(new HouseholdId(id))?.Dwelling is { } taken) busy.Add(taken);

        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        int needed = world.StreetRules.HostWill ?? StreetRules.DefaultHostWill;
        (Household Home, Npc Host, Npc Guest)? best = null;
        (double Will, long Near) rank = default;
        foreach (var home in world.Households) // em ordem de id: no empate, a primeira
        {
            if (home == guest || home.IsEmpty || home.City != guest.City || home.PendingRelocationCity is not null || home.Dwelling is not { } roof || busy.Contains(roof)
                || home.Stock.GetValueOrDefault(food) <= 0 || world.FindBuilding(roof) is not { UnderWork: null, Position: not null }) continue;
            foreach (var id in home.Members)
            {
                if (world.FindNpc(id) is not { IsAlive: true, ControllerId: null } host || world.LifeStageRules.LifeStageOf(host.AgeYears(world.CurrentDate)) == LifeStage.Child) continue;
                foreach (var member in members)
                {
                    double will = (kin.Contains(host.Id) ? KinWill : 0) + host.Personality.Altruism * AltruismWeight
                        + (world.Relationships.GetValueOrDefault(new RelationshipKey(host.Id, member.Id))?.Affection ?? 0);
                    long near = -Math.Max(Math.Abs(home.Location.X - guest.Location.X), Math.Abs(home.Location.Y - guest.Location.Y));
                    if (will < needed || (best is not null && (will, near).CompareTo(rank) <= 0)) continue;
                    (best, rank) = ((home, host, member), (will, near));
                }
            }
        }

        if (best is not { } found) return false;
        guest.MoveInAsGuest(found.Home.Dwelling!.Value, found.Home.Location, ctx.CurrentTick);
        if (!ground.Lodgers.Contains(guest.Id.Value)) ground.Lodgers.Add(guest.Id.Value);
        ground.PotIndex = null; // a mesa e o pote já são dos dois hoje
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
        var gratitude = world.GetOrCreateRelationship(new RelationshipKey(found.Guest.Id, found.Host.Id), ctx.CurrentTick);
        gratitude.ApplyEvent(RelationshipEventType.Help, world.FamilyRules);
        gratitude.MarkContact(ctx.CurrentTick);
        return true;
    }
}
