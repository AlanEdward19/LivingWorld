using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Fire;

/// <summary>#210: o que o fogo leva e o que vem depois: despensa, estoque, celeiro, safra e mata na proporção do que queimou; a casa perdida
/// vira obra no mesmo lote (o mutirão de sempre a ergue de novo) e a família vai para a casa de um parente; o estrago menor se conserta
/// com as horas de quem mora ou trabalha ali; quem acudiu ganha a gratidão da casa.</summary>
internal static class FireLosses
{
    internal static void Consume(WorldState world, TickContext ctx, ActiveFire fire, Building? building, CropBatch? crop, int before)
    {
        long part = fire.BurntPm - before, of = 1000 - before;
        long Share(long units) => units * part / of; // o que sobra some inteiro quando tudo queima

        if (crop is not null)
        {
            Add(fire, FarmOf(world, crop)?.Id.Value ?? 0, crop.CropResourceId, crop.LoseStanding(Share(crop.Standing)));
            return;
        }

        if (building is null)
        {
            var trees = Fires.TreesOf(world, new CellCoord(fire.X, fire.Y), ctx.CurrentMs);
            for (int i = (int)Share(trees.Count) - 1; i >= 0; i--)
                PlayerNature.Take(world, trees[i], ctx.CurrentMs, long.MaxValue);
            return;
        }

        foreach (var household in world.Households)
            if (household.Dwelling == building.Id && household.Stock.Count > 0)
                foreach (var (resource, units) in household.Stock.OrderBy(s => s.Key.Id).ToArray())
                    if (Share(units) is var lost and > 0 && household.Withdraw(resource, lost).IsSuccess) Add(fire, household.Id.Value, resource.Id, lost);
        foreach (var workplace in world.Workplaces)
        {
            if (workplace.Building != building.Id) continue;
            foreach (var (resource, units) in workplace.Stock.OrderBy(s => s.Key.Id).ToArray())
                if (Share(units) is var lost and > 0 && workplace.Withdraw(resource, lost).IsSuccess) Add(fire, workplace.Id.Value, resource.Id, lost);
            if (world.FindCropAt(workplace.Location) is { } field) // o celeiro e a semente guardada são da fazenda
                Add(fire, workplace.Id.Value, field.CropResourceId, field.TakeBarn(Share(field.Barn)) + field.TakeSeed(Share(field.SeedReserve)));
        }
    }

    private static Workplace? FarmOf(WorldState world, CropBatch crop)
    {
        foreach (var workplace in world.Workplaces)
            if (workplace.Location == crop.Plot) return workplace;
        return null;
    }

    private static void Add(ActiveFire fire, long owner, int resource, long units)
    {
        if (units <= 0) return;
        foreach (var loss in fire.Lost)
            if (loss.Owner == owner && loss.Resource == resource) { loss.Units += units; return; }
        fire.Lost.Add(new FireLoss { Owner = owner, Resource = resource, Units = units });
    }

    /// <summary>O foco acabou: as contas dele.</summary>
    internal static void Settle(WorldState world, TickContext ctx, ActiveFire fire, long outEvent, long now)
    {
        foreach (var loss in fire.Lost)
            ctx.LogEvent(WorldEventKind.ResourceLost, $"{loss.Owner}|{loss.Resource}|{loss.Units}", FireSystem.SystemName);
        if (fire.Kind != FireTarget.Building || world.FindBuilding(new BuildingId(fire.Target)) is not { } building) return;

        var homes = world.Households.Where(h => h.Dwelling == building.Id && !h.IsEmpty)
            .OrderBy(h => world.Ground?.Lodgers.Contains(h.Id.Value) == true).ThenBy(h => h.Id.Value).ToList(); // a dona da casa antes de quem mora de favor
        foreach (var home in homes) Thank(world, ctx, fire, home, now);
        world.Fire!.SetDamage(building.Id.Value, fire.BurntPm);
        bool ruined = fire.BurntPm >= world.FireRules!.RuinPm;
        if (!ruined)
        {
            foreach (var home in homes) Tell(world, ctx, home, "house-fire", fire.BurntPm <= 20 ? "O fogo em casa foi apagado antes de se espalhar." : "O fogo estragou parte da casa: vai levar tempo para consertar.");
            return;
        }

        world.Fire.Ruined++;
        long work = -1;
        bool shop = world.Workplaces.Any(w => w.Building == building.Id);
        if (!shop && world.Ground is not null && world.FindActiveCity(building.City) is { } city) // sem o chão de verdade não há obra: a família conserta o que sobrou
        {
            foreach (var home in homes) Unhouse(world, ctx, home, building);
            if (homes.Count > 0) work = BuildWorks.Rebuild(world, ctx, city, building, homes[0], fire.BurntPm, outEvent).Id;
            else world.RemoveBuilding(building);
            world.Fire.SetDamage(building.Id.Value, 0);
        }

        foreach (var home in homes)
        {
            Tell(world, ctx, home, "house-burned", "A casa queimou. " + (work >= 0 ? "Ela vai ser erguida de novo no mesmo lote." : "Vai levar muito tempo para consertar."));
            if (!world.NeedsRules.Psyche.Enabled) continue;
            foreach (var id in home.Members)
                if (world.FindNpc(id) is { IsAlive: true } npc && npc.AgeYears(world.CurrentDate) >= 3)
                    PsycheMechanic.Experience(world, npc, LivingWorld.Domain.Cognition.LifeEventKind.HouseFire, 0, ctx.CurrentTick, 1.0, world.FireRules.HomeLost);
        }

        ctx.LogEvent(WorldEventKind.BuildingBurned, $"{building.Id.Value}|{fire.X}|{fire.Y}|{fire.Id}|{(homes.Count > 0 ? homes[0].Id.Value : -1)}|{work}|{fire.Cause}",
            FireSystem.SystemName, outEvent);
    }

    /// <summary>A família sai do que sobrou e vai para a casa do parente que tem casa (de favor, até a dela subir); sem parente, fica sem teto.</summary>
    private static void Unhouse(WorldState world, TickContext ctx, Household home, Building burnt)
    {
        home.Evict(ctx.CurrentTick);
        Household? host = null;
        foreach (var id in home.Members.OrderBy(m => m.Value))
        {
            if (world.FindNpc(id) is not { IsAlive: true } member) continue;
            foreach (var kin in Violence.KinOf(world, member))
                if (kin.IsAlive && kin.City == member.City && kin.Household is { } h && h != home.Id && world.FindHousehold(h) is { Dwelling: { } roof } other && roof != burnt.Id
                    && world.Fire!.OfBuilding(roof.Value) is null && (host is null || other.Id.Value < host.Id.Value)) host = other;
        }

        if (host?.Dwelling is not { } dwelling || world.FindBuilding(dwelling) is not { Position: { } at } building) return;
        home.MoveIn(dwelling, DwellingCapacity.InteriorCellOf(building, at));
        if (world.Ground is { } ground && !ground.Lodgers.Contains(home.Id.Value))
        {
            ground.Lodgers.Add(home.Id.Value);
            world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
        }
    }

    private static void Thank(WorldState world, TickContext ctx, ActiveFire fire, Household home, long now)
    {
        if (world.FindNpc(home.Head) is not { IsAlive: true } head) return;
        foreach (var hand in fire.Crew)
        {
            if (hand.ArrivesMs > now || world.FindNpc(new NpcId(hand.Npc)) is not { IsAlive: true } helper || helper.Household == home.Id) continue;
            var bond = world.GetOrCreateRelationship(new RelationshipKey(head.Id, helper.Id), ctx.CurrentTick);
            bond.ApplyEvent(RelationshipEventType.Help, world.FamilyRules);
            bond.MarkContact(ctx.CurrentTick);
        }
    }

    private static void Tell(WorldState world, TickContext ctx, Household home, string kind, string text)
    {
        if (CareerWork.CatalogOf(world) is null) return;
        world.CareersLedger().Notify(ctx.CurrentMs, home.Head.Value, home.Id.Value, kind, text, 0, null, 60);
        world.CareersChanged();
    }

    /// <summary>Uma vez por dia, só com estrago: quem mora ou trabalha no prédio põe suas horas no conserto.</summary>
    internal static void Repair(WorldState world, FireRules rules)
    {
        foreach (var damage in world.Fire!.Damage.ToArray())
        {
            if (world.Fire.OfBuilding(damage.Building) is not null) continue;
            var id = new BuildingId(damage.Building);
            if (world.FindBuilding(id) is not { UnderWork: null }) { world.Fire.SetDamage(damage.Building, 0); continue; }
            var hands = new HashSet<long>();
            foreach (var household in world.Households)
                if (household.Dwelling == id) hands.UnionWith(household.Members.Select(m => m.Value));
            foreach (var workplace in world.Workplaces)
                if (workplace.Building == id) hands.UnionWith(workplace.Employees.Select(e => e.Value));
            int able = hands.Count(h => world.FindNpc(new NpcId(h)) is { IsAlive: true } npc && FireCrew.CanFight(world, rules, npc));
            if (able > 0) world.Fire.SetDamage(damage.Building, damage.Pm - Math.Max(1, (int)(able * rules.RepairHoursPerDay * 1000 / rules.RepairHours)));
        }

        world.TouchFire();
    }
}
