using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Pool;

/// <summary>A casa do agregado que vira gente e volta (#212): quem sai chega com os parentes que moravam com ele, como família de verdade (pais,
/// cônjuge, domicílio, dinheiro), e a conta da cidade não muda: cada pessoa que entra no detalhe sai do agregado. Volta a casa inteira ou ninguém,
/// para que nenhum laço aponte para quem não existe.</summary>
internal static class PoolFamilies
{
    /// <summary>Põe no mundo a casa <paramref name="home"/>, já montada, e a tira do agregado. Cada um aparece à porta de onde mora
    /// (<see cref="PopulationSeeder.HomeOf"/>), como quem chega.</summary>
    public static IReadOnlyList<Npc> Bring(WorldState world, TickContext ctx, City city, IReadOnlyList<(MaterializationProfile Profile, Npc Npc)> home)
    {
        var people = home.Select(m => m.Npc).ToList();
        foreach (var (profile, npc) in home)
        {
            var debited = city.Materialize(npc.Id, profile.Wealth, profile.Health);
            if (!debited.IsSuccess) throw new InvalidOperationException($"casa do agregado: {debited.Error}"); // os ids saíram do próprio pool
        }
        var (house, interior) = PopulationSeeder.HomeOf(world, city, people);
        var household = new Household(world.NextHouseholdIdAndAdvance(), interior, people[0].Id, people.Select(n => n.Id).ToList(), city: city.Id);
        household.LiveIn(house);
        world.AddHousehold(household);

        foreach (var npc in people)
        {
            npc.JoinHousehold(household.Id);
            npc.ConfigureNeedDecay(world.NeedsRules, world.CurrentDate.TotalHours);
            Objects.HomeLife.Seed(world, npc);
            Population.Body.BodyGrowth.InitializeFounder(world, npc);
            if (npc.MotherId is not null && Players.CharacterNursing.IsNursling(world, npc.BirthDate))
                npc.RecordGestation(world.PopulationRules.Fertility.TermMeanDays); // mama como qualquer lactente nascido a termo
            npc.MoveTo(ArrivalSpot.For(world, npc).Cell, ctx.CurrentTick);
            world.AddNpc(npc);
            Ontogeny.OntogenyMechanic.Initialize(world, npc);
            PopulationSeeder.SeedPracticedSkill(world, npc);
        }
        foreach (var npc in people)
        {
            Objects.SocialInteractions.SeedBond(world, npc);
            MortalitySystem.CoverUntilNextSweep(world, ctx, npc);
            NpcWakeScheduler.ScheduleWake(world, ctx, npc.Id.Value, world.CurrentDate.TotalHours + 1);
        }
        return people;
    }

    /// <summary>Devolve ao agregado as casas paradas há <paramref name="idleTicks"/> ou mais, em ordem de id. Um índice só por dia, e só quando há
    /// alguém que veio do agregado.</summary>
    public static void ReturnIdle(WorldState world, IReadOnlyList<Npc> candidates, long now, long idleTicks)
    {
        if (candidates.Count == 0) return;
        var held = Held.Of(world);
        foreach (var npc in candidates)
        {
            if (world.FindNpc(npc.Id) is null) continue; // já voltou com a família
            var group = GroupOf(world, npc);
            if (group.Any(n => n.MaterializedAtTick is not { } since || now - since < idleTicks) || held.Refuses(world, group) is not null) continue;
            GiveBack(world, group);
        }
    }

    /// <summary>Devolve ao agregado <paramref name="npc"/> e a casa dele, ou diz por que não.</summary>
    public static Result<Unit> Return(WorldState world, Npc npc)
    {
        var group = GroupOf(world, npc);
        if (Held.Of(world).Refuses(world, group) is { } reason) return Result<Unit>.Fail(reason);
        GiveBack(world, group);
        return Result<Unit>.Ok(Unit.Value);
    }

    private static List<Npc> GroupOf(WorldState world, Npc npc)
    {
        if (npc.Household is not { } id || world.FindHousehold(id) is not { } home) return [npc];
        var group = new List<Npc>();
        foreach (var member in home.Members.OrderBy(m => m.Value)) if (world.FindNpc(member) is { IsAlive: true } someone) group.Add(someone);
        return group.Contains(npc) ? group : [npc];
    }

    private static void GiveBack(WorldState world, List<Npc> group)
    {
        var city = world.FindCity(group[0].City)!;
        if (group[0].Household is { } id && world.FindHousehold(id) is { } home)
        {
            foreach (var (resource, amount) in home.Stock.OrderBy(s => s.Key.Id).ToList())
                if (amount > 0) city.DepositStock(resource, home.Withdraw(resource, amount).Value); // a despensa fica com a cidade
            world.RemoveHousehold(home.Id);
        }
        foreach (var npc in group)
        {
            city.Dematerialize(npc.Id, npc.Wallet.Amount, npc.Health);
            world.ForgetHealthOf(npc.Id);
            world.RemoveRelationshipsOf(npc.Id);
            world.RemoveNpc(npc.Id);
        }
    }

    /// <summary>Quem segura alguém no detalhe: aprendiz, parente, oficina ou dom. Uma volta pelo mundo, reaproveitada pelas casas do dia.</summary>
    private sealed class Held
    {
        private readonly Dictionary<NpcId, List<NpcId>> _kin = [];
        private readonly HashSet<NpcId> _roles = [];

        public static Held Of(WorldState world)
        {
            var held = new Held();
            foreach (var npc in world.Npcs)
            {
                if (npc.Mentor is { } mentor) held._roles.Add(mentor);
                foreach (var kin in new[] { npc.MotherId, npc.FatherId, npc.Spouse })
                    if (kin is { } id)
                    {
                        if (!held._kin.TryGetValue(id, out var list)) held._kin[id] = list = [];
                        list.Add(npc.Id);
                    }
            }
            foreach (var home in world.Households) held._roles.Add(home.Head);
            foreach (var carrier in world.ExtraordinaryCarriers) held._roles.Add(carrier.CarrierId);
            foreach (var shop in world.Workplaces) if (shop.Owner is { } owner) held._roles.Add(owner);
            return held;
        }

        /// <summary>Por que a casa não pode voltar ao agregado agora; nulo = pode.</summary>
        public string? Refuses(WorldState world, List<Npc> group)
        {
            var own = group[0].Household is { } id ? world.FindHousehold(id) : null;
            if (group.Any(npc => npc.Service is not null)) return "Npc: serve na casa de outra família, não elegível"; // #192: nem ele nem a casa que o tem
            foreach (var npc in group)
            {
                if (npc.MaterializedAtTick is null) return "Npc: não veio do pool agregado, não elegível";
                if (npc.Development is not null) return "Npc: criança em desenvolvimento não vai ao pool agregado (Fase 21)";
                if (npc.ControllerId is not null) return "Npc: tem jogador, não elegível";
                if (npc.PregnantUntil is not null) return "Npc: espera um filho, não elegível";
                if (npc.City != group[0].City || world.FindCity(npc.City) is null) return "City: não existe";
                if (_roles.Contains(npc.Id) && !(own?.Head == npc.Id && !HasOtherRole(world, npc.Id))) return "Npc: ocupa papel formal, não elegível";
                foreach (var kin in new[] { npc.MotherId, npc.FatherId, npc.Spouse })
                    if (kin is { } to && !group.Any(n => n.Id == to)) return "Npc: tem parente fora da casa, não elegível";
                if (_kin.TryGetValue(npc.Id, out var from) && from.Any(f => !group.Any(n => n.Id == f))) return "Npc: tem parente fora da casa, não elegível";
            }
            return null;
        }

        private static bool HasOtherRole(WorldState world, NpcId id) =>
            world.Npcs.Any(n => n.Mentor == id) || world.ExtraordinaryCarriers.Any(c => c.CarrierId == id)
            || world.Workplaces.Any(w => w.Owner == id);
    }
}
