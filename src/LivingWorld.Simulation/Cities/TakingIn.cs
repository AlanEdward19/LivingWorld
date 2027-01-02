using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities;

/// <summary>#831: quem acolhe a família que perdeu a casa, seja qual for a causa: a casa da cidade onde um adulto a quer ali, por parentesco,
/// afeto e altruísmo. É o morar de favor de sempre (AD-184): dividem a mesa e o pote de água, que é o que custa a quem acolhe, até a casa
/// nova ficar pronta. Uma família por casa que acolhe, e só quem tem o que comer. Ninguém quer? Ninguém acolhe. O jogador responde por si
/// (<see cref="LifeOfferActs"/>): se recebe, e se vai.</summary>
internal static class TakingIn
{
    /// <summary>A família sem casa e quem é parente dela: quanto cada um de fora a quer por perto.</summary>
    internal sealed class Plea
    {
        private readonly HashSet<NpcId> _kin;
        public List<Npc> Members { get; }

        public Plea(WorldState world, Household guest)
        {
            Members = guest.Members.Select(world.FindNpc).OfType<Npc>().Where(n => n.IsAlive).ToList();
            _kin = Members.SelectMany(m => Violence.KinOf(world, m)).Select(k => k.Id).ToHashSet();
        }

        /// <summary>A vontade de <paramref name="other"/> e por quem ela é maior; nulo se não chega.</summary>
        public (double Will, Npc For)? Wants(WorldState world, Npc other)
        {
            var rules = world.StreetRules.ShelterOf;
            (double, Npc)? best = null;
            double top = rules.HostWill;
            foreach (var member in Members)
            {
                double will = (_kin.Contains(other.Id) ? rules.KinWill : 0) + other.Personality.Altruism * rules.AltruismWeight
                    + (world.Relationships.GetValueOrDefault(new RelationshipKey(other.Id, member.Id))?.Affection ?? 0);
                if (best is null ? will < top : will <= top) continue;
                (best, top) = ((will, member), will);
            }

            return best;
        }
    }

    /// <summary>Alguém a recebe agora? Onde quem decide é o jogador, ele é perguntado e nada muda ainda.</summary>
    /// <remarks>#1068: com <paramref name="elder"/>, o idoso que ficou sem teto por qualquer motivo pede do mesmo jeito.</remarks>
    internal static bool TryHost(WorldState world, TickContext ctx, Household guest, bool elder = false)
    {
        if (!world.StreetRules.ShelterOf.Enabled || !(guest.LostHome || elder && guest is { Dwelling: null, HostedSinceTick: null }) || guest is not { OnItsOwn: null, IsEmpty: false, PendingRelocationCity: null }) return false;
        var plea = new Plea(world, guest);
        if (plea.Members.Count == 0) return false;
        var busy = Taken(world);
        (Household Home, Npc Host, Npc Guest)? best = null, player = null;
        (double, long) rank = default, asked = default;
        foreach (var home in world.Households) // em ordem de id: no empate, a primeira
        {
            if (home == guest || home.City != guest.City || !HasRoom(world, home, busy) || LeftThere(world, plea, home)) continue;
            bool waits = LifeOfferActs.Waiting(world, home);
            long near = -Math.Max(Math.Abs(home.Location.X - guest.Location.X), Math.Abs(home.Location.Y - guest.Location.Y));
            foreach (var id in home.Members)
            {
                if (world.FindNpc(id) is not { IsAlive: true } host || world.LifeStageRules.LifeStageOf(host.AgeYears(world.CurrentDate)) == LifeStage.Child) continue;
                if (waits)
                {
                    if (host.ControllerId is null) continue;
                    // o que o jogador quer ninguém sabe: pedem a quem é da família ou a quem eles gostam
                    foreach (var member in plea.Members)
                        if (member.ControllerId is null && new Plea(world, home).Wants(world, member) is { } liked && (player is null || (liked.Will, near).CompareTo(asked) > 0))
                            (player, asked) = ((home, host, member), (liked.Will, near));
                    continue;
                }

                if (host.ControllerId is null && plea.Wants(world, host) is { } wants && (best is null || (wants.Will, near).CompareTo(rank) > 0))
                    (best, rank) = ((home, host, wants.For), (wants.Will, near));
            }
        }

        if (best is not { } found)
        {
            if (player is { } p) LifeOfferActs.AskTakeIn(world, p.Home, p.Guest);
            return false;
        }

        if (!LifeOfferActs.Waiting(world, guest)) return MoveIn(world, ctx, guest, found.Home, found.Host, found.Guest);
        LifeOfferActs.AskHosted(world, guest, found.Host);
        return false;
    }

    /// <summary>#1426: a casa de que um deles saiu ao se separar: não volta a ela de favor.</summary>
    private static bool LeftThere(WorldState world, Plea plea, Household home)
    {
        foreach (var member in plea.Members)
            if (member.Union?.FormerSpouse is { } former && home.Members.Contains(new NpcId(former))) return true;
        return false;
    }

    /// <summary>A resposta de quem o jogador conduz foi sim: ainda cabe?</summary>
    internal static bool Welcome(WorldState world, TickContext ctx, Household guest, Npc host)
    {
        if (host.Household is not { } h || world.FindHousehold(h) is not { } home || home == guest || home.City != guest.City || !HasRoom(world, home, Taken(world))) return false;
        return world.FindNpc(guest.Head) is { } head && MoveIn(world, ctx, guest, home, host, head);
    }

    private static bool HasRoom(WorldState world, Household home, HashSet<BuildingId> busy) =>
        home is { IsEmpty: false, PendingRelocationCity: null, HostedSinceTick: null, Dwelling: { } roof } && !busy.Contains(roof)
        && home.Stock.GetValueOrDefault(new ResourceType(world.EconomyRules.FoodResourceId)) > 0
        && world.FindBuilding(roof) is { UnderWork: null, Position: not null } && !Fires.Uninhabitable(world, roof.Value);

    /// <summary>As casas que já acolhem alguém.</summary>
    private static HashSet<BuildingId> Taken(WorldState world)
    {
        var busy = new HashSet<BuildingId>();
        if (world.Ground is { } ground)
            foreach (long id in ground.Lodgers) if (world.FindHousehold(new HouseholdId(id))?.Dwelling is { } taken) busy.Add(taken);
        foreach (var home in world.Households) if (home is { HostedSinceTick: not null, Dwelling: { } roof }) busy.Add(roof);
        return busy;
    }

    private static bool MoveIn(WorldState world, TickContext ctx, Household guest, Household home, Npc host, Npc member)
    {
        world.MoveHousehold(guest, home.Dwelling!.Value, home.Location);
        guest.MarkHosted(ctx.CurrentTick);
        if (world.Ground is { } ground)
        {
            if (!ground.Lodgers.Contains(guest.Id.Value)) ground.Lodgers.Add(guest.Id.Value);
            ground.PotIndex = null; // a mesa e o pote já são dos dois hoje
            world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
        }

        if (host.Id == member.Id) return true;
        var gratitude = world.GetOrCreateRelationship(new RelationshipKey(member.Id, host.Id), ctx.CurrentTick);
        gratitude.ApplyEvent(RelationshipEventType.Help, world.FamilyRules);
        gratitude.MarkContact(ctx.CurrentTick);
        return true;
    }
}
