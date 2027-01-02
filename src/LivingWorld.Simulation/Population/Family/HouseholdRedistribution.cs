using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Population.Family;

/// <summary>Redistribui filhos vivos quando o household não tem adulto/idoso vivo.</summary>
public static class HouseholdRedistribution
{
    public static void HandleOrphaned(
        WorldState world, TickContext ctx, Household household, LifeStageRules lifeStageRules, WorldDate now)
    {
        var survivors = household.Members
            .OrderBy(id => id.Value)
            .Select(id => world.FindNpc(id))
            .Where(n => n is { IsAlive: true })
            .Cast<Npc>()
            .Where(n => !(world.Crime?.Court?.AwayFromHome(n.Id.Value) ?? false)
                && LivingWorld.Simulation.Crime.CellNursling.CellOf(world, n, now.TotalHours) is null // #165: o preso segue dono da casa; #1258: e o lactente está com ela
                && !StrandedChildren.Holds(world, n)) // #201: a que ficou só na rua espera ser achada
            .ToList();

        foreach (var child in survivors)
        {
            HouseholdHead.Leave(world, household, child);
            if (LeastBurdenedRelativeHousehold(world, child, lifeStageRules, now) is { } targetId)
            {
                var target = world.FindHousehold(targetId)!;
                target.AddMember(child.Id);
                child.JoinHousehold(targetId);
            }
            else if (!OrphanCareSystem.TryTakeIn(world, ctx, child, detach: false))
                CreateUnitaryHousehold(world, child);
            if (world.Crime?.Court is { Custody.Count: > 0 } && child.Household is { } host)
                LivingWorld.Simulation.Crime.CourtCustody.Entrust(world, child, household, host); // #165: volta quando quem está preso sair
        }

        HouseholdCleanup.DissolveIfEmpty(world, ctx, household);
    }

    internal static bool HasLivingAdultOrElder(
        WorldState world, Household household, LifeStageRules lifeStageRules, WorldDate now)
    {
        for (int i = 0; i < household.Members.Count; i++)
            if (world.FindNpc(household.Members[i]) is { IsAlive: true } npc
                && !(world.Crime?.Court?.AwayFromHome(npc.Id.Value) ?? false) // #165: quem está preso ou em asilo não cuida da casa
                && lifeStageRules.LifeStageOf(npc.AgeYears(now)) is LifeStage.Adult or LifeStage.Elder) return true;
        return false;
    }

    /// <summary>Órfãos se repartem entre os parentes (AD-136): cada criança vai para a casa de parente com menos gente
    /// naquele momento (desempate pela ordem de parentesco), então irmãos podem ir para casas diferentes, como acontecia.</summary>
    internal static HouseholdId? LeastBurdenedRelativeHousehold(
        WorldState world, Npc child, LifeStageRules lifeStageRules, WorldDate now)
    {
        Household? best = null;
        foreach (var relativeId in CandidateRelativeIds(child, world, lifeStageRules, now))
        {
            if (world.FindNpc(relativeId) is not { IsAlive: true, Service: null, Household: { } householdId } relative) continue; // #192: a casa em que o irmão serve não é da família
            if (world.Crime?.Court?.AwayFromHome(relativeId.Value) ?? false) continue; // #165: quem está preso não acolhe
            if (relative.ControllerId is not null) // #923, #955: acolher é de quem conduz
            {
                LivingWorld.Simulation.Players.LifeOfferActs.AskOrphan(world, relative, child);
                continue;
            }
            if (world.FindHousehold(householdId) is not { } home) continue;
            if (best is null || home.Members.Count < best.Members.Count) best = home;
        }
        return best?.Id;
    }

    private static IEnumerable<NpcId> CandidateRelativeIds(
        Npc child, WorldState world, LifeStageRules lifeStageRules, WorldDate now) =>
        GrandparentIds(child, world)
            .Concat(AdultSiblingIds(child, world, lifeStageRules, now))
            .Distinct()
            .OrderBy(id => id.Value);

    internal static IEnumerable<NpcId> GrandparentIds(Npc child, WorldState world)
    {
        foreach (var parentId in new[] { child.MotherId, child.FatherId })
        {
            if (parentId is not { } pid) continue;
            var parent = world.FindNpc(pid);
            if (parent is null) continue;
            foreach (var grandparentId in new[] { parent.MotherId, parent.FatherId })
            {
                if (grandparentId is { } gpid)
                    yield return gpid;
            }
        }
    }

    private static IEnumerable<NpcId> AdultSiblingIds(
        Npc child, WorldState world, LifeStageRules lifeStageRules, WorldDate now)
    {
        if (child.MotherId is null || child.FatherId is null) yield break;

        foreach (var npc in world.Npcs.OrderBy(n => n.Id.Value))
        {
            if (npc.Id == child.Id || !npc.IsAlive) continue;
            if (npc.MotherId != child.MotherId || npc.FatherId != child.FatherId) continue;
            if (lifeStageRules.LifeStageOf(npc.AgeYears(now)) is not (LifeStage.Adult or LifeStage.Elder))
                continue;
            yield return npc.Id;
        }
    }

    internal static void CreateUnitaryHousehold(WorldState world, Npc child)
    {
        var householdId = world.NextHouseholdIdAndAdvance();
        var household = new Household(householdId, child.CurrentLocation, child.Id, [child.Id], city: child.City); // #1426: sem a cidade, ninguém dela a acolhia nem lhe dava casa
        world.AddHousehold(household);
        if (LivingWorld.Simulation.Objects.Groceries.NeedsDwelling(world)) household.Evict(world.CurrentDate.TotalHours);
        child.JoinHousehold(householdId);
    }
}
