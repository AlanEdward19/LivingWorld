using LivingWorld.Domain.Behavior.Needs;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Behavior.Needs;

// #147: a revisão do dia (os estados que enchem ou gastam, e o humor de quem segue com a necessidade baixa).
public static partial class InnerNeeds
{
    private const double PantryDaysFull = 4;
    private const int FriendsFull = 3;
    private const int RespectSample = 8;

    private static void Review(WorldState world, NeedTables tables, Npc npc, NeedLevels state, long tick)
    {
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
            state.Values[tables.Count + i] = NeedTables.Milli(perHour);
        }
        if (state.Low != 0) FeelTheLack(world, tables, npc, state, tick);
    }

    /// <summary>A necessidade que segue baixa pesa no humor (AD-138), pelas emoções que já existem: um acréscimo por revisão, somado num só.</summary>
    private static void FeelTheLack(WorldState world, NeedTables tables, Npc npc, NeedLevels state, long tick)
    {
        double fear = 0, anger = 0, shame = 0, grief = 0, lonely = 0;
        for (int i = 0; i < tables.Count; i++)
        {
            if ((state.Low & 1 << i) == 0 || tables.Inner[i].Mood is not { } mood) continue;
            double amount = ReviewDays * mood.PerDay * Lack(tables, state, i);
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
            case NeedState.Skill: return BestSkill(npc) / Math.Max(1, LivingWorld.Simulation.Scenarios.ScenarioRunner.DefaultSkillsRules.Cap);
            case NeedState.Owner: return npc.Employer is { } employer && world.FindWorkplace(employer)?.Owner == npc.Id ? 1 : 0;
            case NeedState.Respect: return RespectFor(world, npc);
            case NeedState.Employed: return npc.Employer is null ? 0 : 1;
            case NeedState.Parent: return HasChildAtHome(world, npc) ? 1 : 0;
            default: return 0;
        }
    }

    private static Household? HomeOf(WorldState world, Npc npc) =>
        npc.Household is { } id && world.FindHousehold(id) is { IsHomeless: false } home ? home : null;

    private static double PantryOf(WorldState world, Npc npc)
    {
        if (!world.EconomyRules.Enabled) return 1; // sem economia ninguém guarda comida: a despensa não assusta
        if (npc.Household is not { } id || world.FindHousehold(id) is not { } home) return 0;
        double days = home.Stock.GetValueOrDefault(new ResourceType(world.EconomyRules.FoodResourceId)) / (double)Math.Max(1, home.Members.Count);
        return Math.Clamp(days / PantryDaysFull, 0, 1);
    }

    private static double FriendsOf(WorldState world, Npc npc)
    {
        if (world.RelationshipsFrom(npc.Id) is not { } owned) return 0;
        int friends = 0;
        for (int i = 0; i < owned.Count && friends < FriendsFull; i++)
            if (owned[i].Affection > 0) friends++;
        return friends / (double)FriendsFull;
    }

    private static double BestSkill(Npc npc)
    {
        double best = 0;
        if (npc.Skills.Values is Dictionary<int, double> values) // o enumerador da struct não aloca
        {
            foreach (var pair in values) best = Math.Max(best, pair.Value);
            return best;
        }
        foreach (var pair in npc.Skills.Values) best = Math.Max(best, pair.Value);
        return best;
    }

    /// <summary>O respeito médio de quem a conhece (0..1): até <see cref="RespectSample"/> das pessoas que ela também conhece, espalhadas pela
    /// lista, para não varrer o mundo.</summary>
    private static double RespectFor(WorldState world, Npc npc)
    {
        var targets = world.RelationshipTargetsOf(npc.Id);
        double sum = 0;
        int count = 0;
        for (int i = 0; i < targets.Count; i += 1 + targets.Count / RespectSample)
            if (world.Relationships.TryGetValue(new RelationshipKey(targets[i], npc.Id), out var theirs))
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

    private static bool HomeHas(WorldState world, Npc npc, string objectId)
    {
        if (world.ObjectCatalog is not { } catalog || HomeOf(world, npc) is not { Dwelling: { } dwelling } || world.FindBuilding(dwelling) is not { } building) return false;
        var furnishing = catalog.FurnishingFor(building.BuildingTypeId);
        for (int i = 0; i < furnishing.Count; i++)
            if (furnishing[i] == objectId) return true;
        return false;
    }
}
