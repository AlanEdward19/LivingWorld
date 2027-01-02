using LivingWorld.Domain.Behavior.Needs;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Family;

namespace LivingWorld.Simulation.Behavior.Needs;

// #147: a revisão do dia (os estados que enchem ou gastam, e o humor de quem segue com a necessidade baixa).
public static partial class InnerNeeds
{
    private const int RespectSample = 4;

    private static void Review(WorldState world, NeedTables tables, Npc npc, NeedLevels state, long nowMs)
    {
        long tick = nowMs / WorldMillis.PerHour;
        var affect = PsycheMechanic.AffectOf(world, npc, tick);
        for (int i = 0; i < tables.Count; i++)
        {
            double perHour = 0;
            var sources = tables.Inner[i].SatisfiedBy;
            for (int s = 0; s < sources.Count; s++)
            {
                if (sources[s].State is { } declared) perHour += sources[s].PerHour * StateOf(world, npc, declared, affect, tick);
                else if (sources[s].Object is { } objectId && HomeHas(world, npc, objectId)) perHour += sources[s].PerHour;
            }
            state.StateRates()[i] = NeedTables.Milli(perHour);
        }
        if (state.Low == 0)
        {
            state.MoodMs = nowMs; // nada falta: a conta recomeça na próxima falta
            return;
        }
        long days = state.TakeMoodDays(nowMs, world.Calendar.HoursPerDay * WorldMillis.PerHour, world.NeedsRules.Catalog!.MoodDays);
        if (days > 0) FeelTheLack(world, tables, npc, state, tick, days);
    }

    /// <summary>A necessidade que segue baixa pesa no humor (AD-138), pelas emoções que já existem: os
    /// <paramref name="days"/> dias desde o último acréscimo, somados num só (cada escrita recria a vida interior inteira da pessoa).</summary>
    private static void FeelTheLack(WorldState world, NeedTables tables, Npc npc, NeedLevels state, long tick, long days)
    {
        double fear = 0, anger = 0, shame = 0, grief = 0, lonely = 0;
        for (int i = 0; i < tables.Count; i++)
        {
            if ((state.Low & 1 << i) == 0 || tables.Inner[i].Mood is not { } mood) continue;
            double amount = days * mood.PerDay * Lack(tables, state, i);
            switch (mood.Emotion)
            {
                case Emotion.Fear: fear += amount; break;
                case Emotion.Anger: anger += amount; break;
                case Emotion.Shame: shame += amount; break;
                case Emotion.Grief: grief += amount; break;
                case Emotion.Loneliness: lonely += amount; break;
            }
        }
        if (fear + anger + shame + grief + lonely < Felt) return;
        PsycheMechanic.Feel(world, npc, tick, new LifeEventImpact(0, Grief: grief, Fear: fear, Anger: anger, Shame: shame), loneliness: lonely);
    }

    /// <summary>Menos que isto ninguém sente (e não se grava emoção nova): o limiar abaixo do qual a leitura da emoção já devolve calma.</summary>
    private const double Felt = 0.02;

    /// <summary>O estado (0..1) agora.</summary>
    internal static double StateOf(WorldState world, Npc npc, NeedState state, in Affect affect, long tick)
    {
        switch (state)
        {
            case NeedState.Fear: return affect.Fear;
            case NeedState.Shame: return affect.Shame;
            case NeedState.Grief: return affect.Grief;
            case NeedState.Harm: return PsycheMechanic.Wariness(world, npc, tick);
            case NeedState.Famine: return PsycheMechanic.Strongest(world, npc, LifeEventKind.Famine, tick) / 100.0;
            case NeedState.Pantry: return PantryOf(world, npc);
            case NeedState.Homeless: return HomeOf(world, npc) is null ? 1 : 0;
            case NeedState.Family: return HomeOf(world, npc) is { Members.Count: > 1 } ? 1 : 0;
            case NeedState.Friends: return FriendsOf(world, npc);
            case NeedState.Skill: return npc.Skills.Best() / Math.Max(1, LivingWorld.Simulation.Scenarios.ScenarioRunner.DefaultSkillsRules.Cap);
            case NeedState.Owner: return npc.Employer is { } employer && world.FindWorkplace(employer)?.Owner == npc.Id ? 1 : 0;
            case NeedState.Respect: return RespectFor(world, npc);
            case NeedState.Employed: return world.HasWork(npc) ? 1 : 0;
            case NeedState.Parent: return HasChildAtHome(world, npc) ? 1 : 0;
            case NeedState.Retired: return HouseholdCare.IsRetired(world, npc.Id) ? 1 : 0;
            case NeedState.Grandparent: return HasYoungAtHome(world, npc, grandchild: true) ? 1 : 0;
            case NeedState.Teaching: return HouseholdCare.IsRetired(world, npc.Id) && HasYoungAtHome(world, npc, grandchild: false) ? 1 : 0;
            case NeedState.Caregiver: return world.HouseholdCare is { } care && (care.IsCaregiver(npc.Id.Value) || care.IsHelper(npc.Id.Value)) ? 1 : 0;
            case NeedState.Cold: return ColdAtHome(world, npc);
            case NeedState.Shelter: return npc.Household is { } sheltered && world.FindHousehold(sheltered) is { LostHome: true, ShelterSinceTick: not null } ? 1 : 0;
            default: return 0;
        }
    }

    private static double ColdAtHome(WorldState world, Npc npc) =>
        LivingWorld.Simulation.Hearth.HearthNow.FeltHouse(world, npc) is { ChillCenti: > 0 } house
            ? Math.Clamp(LivingWorld.Simulation.Hearth.HearthNow.FeltTodayC(world, npc, house) / (world.NeedsRules.Catalog!.ColdDegreesFull ?? NeedCatalog.DefaultColdDegrees), 0, 1)
            : 0;

    private static Household? HomeOf(WorldState world, Npc npc) =>
        npc.Household is { } id && world.FindHousehold(id) is { IsHomeless: false } home ? home : null;

    private static double PantryOf(WorldState world, Npc npc)
    {
        if (!world.EconomyRules.Enabled) return 1; // sem economia ninguém guarda comida: a despensa não assusta
        if (npc.Household is not { } id || world.FindHousehold(id) is not { } home) return 0;
        double days = home.Stock.GetValueOrDefault(new ResourceType(world.EconomyRules.FoodResourceId)) / (double)Math.Max(1, home.Members.Count);
        return Math.Clamp(days / world.NeedsRules.Catalog!.PantryDaysFull, 0, 1);
    }

    private static double FriendsOf(WorldState world, Npc npc)
    {
        if (world.RelationshipsFrom(npc.Id) is not { } owned) return 0;
        int friends = 0, full = world.NeedsRules.Catalog!.FriendsFull;
        for (int i = 0; i < owned.Count && friends < full; i++)
            if (owned[i].Affection > 0) friends++;
        return friends / (double)full;
    }

    /// <summary>O respeito médio de quem a conhece (0..1): até <see cref="RespectSample"/> das pessoas que ela também conhece, espalhadas pela
    /// lista, para não varrer o mundo.</summary>
    private static double RespectFor(WorldState world, Npc npc)
    {
        var targets = world.RelationshipTargetsOf(npc.Id);
        double sum = 0;
        int count = 0;
        for (int i = 0; i < targets.Count; i += 1 + targets.Count / RespectSample)
            if (world.FindRelationship(targets[i], npc.Id) is { } theirs)
            {
                sum += Math.Max(0, theirs.Respect);
                count++;
            }
        return count == 0 ? 0 : Math.Clamp(sum / count / 100.0, 0, 1);
    }

    private static bool HasChildAtHome(WorldState world, Npc npc)
    {
        if (npc.Household is not { } id || world.FindHousehold(id) is not { } home) return false;
        var members = home.Members;
        for (int i = 0; i < members.Count; i++)
            if (members[i] != npc.Id && world.FindNpc(members[i]) is { IsAlive: true } member && (member.MotherId == npc.Id || member.FatherId == npc.Id))
                return true;
        return false;
    }

    /// <summary>Mora com uma criança; com <paramref name="grandchild"/>, só conta o neto.</summary>
    private static bool HasYoungAtHome(WorldState world, Npc npc, bool grandchild)
    {
        if (npc.Household is not { } id || world.FindHousehold(id) is not { } home) return false;
        var members = home.Members;
        for (int i = 0; i < members.Count; i++)
            if (members[i] != npc.Id && world.FindNpc(members[i]) is { IsAlive: true } member
                && (!grandchild || IsChildOf(world, member.MotherId, npc.Id) || IsChildOf(world, member.FatherId, npc.Id))
                && world.LifeStageRules.LifeStageOf(member.AgeYears(world.CurrentDate)) == LifeStage.Child)
                return true;
        return false;
    }

    private static bool IsChildOf(WorldState world, NpcId? child, NpcId parent) =>
        child is { } id && world.FindNpc(id) is { } who && (who.MotherId == parent || who.FatherId == parent);

    private static bool HomeHas(WorldState world, Npc npc, string objectId)
    {
        if (world.ObjectCatalog is not { } catalog || HomeOf(world, npc) is not { Dwelling: { } dwelling } || world.FindBuilding(dwelling) is not { } building) return false;
        var furnishing = catalog.Swaps is null && catalog.Rooms?.Growth is null ? catalog.FurnishingFor(building.BuildingTypeId) : catalog.FurnishingFor(building);
        for (int i = 0; i < furnishing.Count; i++)
            if (furnishing[i] == objectId) return true;
        return false;
    }
}
