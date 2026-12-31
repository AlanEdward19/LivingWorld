using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Cognition.Aspirations;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cognition.Aspirations;

// #148 — de onde sai o querer e quando ele se cumpre. Tudo lido do estado de agora, sem acumulado.
internal static partial class Aspirations
{
    /// <summary>Uma meta pesada: o quanto ela a quer, a maior razão (traço, casa, conhecido, vivência) e a pessoa por trás dela (−1 = ninguém).</summary>
    private readonly record struct Choice(AspirationType Type, double Pull, string Cause, long From);

    /// <summary>Um tipo como a conta o usa: os traços e as vivências em ordem fixa, com a causa já escrita (nada é ordenado nem escrito a cada pesagem).</summary>
    private sealed record Weights((string Trait, double Weight, string Cause)[] Traits, (LifeEventKind Kind, double Weight, string Cause)[] Lived);

    [ThreadStatic] private static AspirationCatalog? _weighed; // por thread (cada mundo roda numa); outro catálogo refaz
    [ThreadStatic] private static Weights[]? _weights;

    private static Weights[] WeightsOf(AspirationCatalog catalog)
    {
        if (ReferenceEquals(_weighed, catalog) && _weights is { } ready) return ready;
        var made = new Weights[catalog.Types.Count];
        for (int i = 0; i < made.Length; i++)
            made[i] = new Weights(
                [.. catalog.Types[i].Traits.OrderBy(t => t.Key, StringComparer.Ordinal).Select(t => (t.Key, t.Value, $"trait:{t.Key}"))],
                [.. catalog.Types[i].Lived.OrderBy(l => l.Key).Select(l => (l.Key, l.Value, $"lived:{l.Key}"))]);
        _weighed = catalog;
        return _weights = made;
    }

    /// <summary>A meta mais querida entre as possíveis, se passa de <see cref="AspirationCatalog.MinPull"/>.</summary>
    private static Choice? Best(WorldState world, AspirationCatalog catalog, Npc npc, AspirationState state, SkillsRules? skills, long now)
    {
        int age = npc.AgeYears(world.CurrentDate);
        Choice? best = null;
        for (int i = 0; i < catalog.Types.Count; i++)
        {
            var type = catalog.Types[i];
            if (age < type.MinAgeYears || age > type.MaxAgeYears || type.Id == state.Dropped) continue;
            if (!Possible(world, type, npc, skills) || Reached(world, type, npc, null, skills)) continue;
            var choice = PullOf(world, catalog, type, npc, skills, now);
            if (choice.Pull >= catalog.MinPull && (best is null || choice.Pull > best.Value.Pull)) best = choice;
        }
        return best;
    }

    private static Choice PullOf(WorldState world, AspirationCatalog catalog, AspirationType type, Npc npc, SkillsRules? skills, long now)
    {
        int index = 0;
        while (index < catalog.Types.Count && !ReferenceEquals(catalog.Types[index], type)) index++;
        double pull = type.Base + (world.Rng.DrawFor("aspiration-taste", unchecked(npc.Id.Value * 64 + index)) * 2 - 1) * catalog.ChoiceNoise, top = 0;
        string cause = "chance";
        long from = -1;

        var weights = WeightsOf(catalog)[index];
        foreach (var (trait, weight, why) in weights.Traits)
        {
            double part = weight * (AspirationCatalog.TraitOf(npc.Personality, trait) - 50) / 50.0;
            pull += part;
            if (part > top) (top, cause) = (part, why);
        }
        foreach (var (kind, weight, why) in weights.Lived)
        {
            double part = weight * PsycheMechanic.Strongest(world, npc, kind, now) / 100.0;
            pull += part;
            if (part > top) (top, cause) = (part, why);
        }
        if (type.Home != 0 && catalog.FamilyWeight > 0 && AtHome(world, type, npc, skills) is { } elder)
        {
            double part = type.Home * catalog.FamilyWeight;
            pull += part;
            if (part > top) (top, cause, from) = (part, "home", elder.Id.Value);
        }
        if (type.Envy != 0 && Known(world, type, npc, skills) is { } envied)
        {
            pull += type.Envy;
            if (type.Envy > top) (cause, from) = ("envy", envied.Id.Value);
        }
        return new Choice(type, pull, cause, from);
    }

    /// <summary>O adulto da casa de menor id que já vive a meta: a criação e a pressão de casa.</summary>
    private static Npc? AtHome(WorldState world, AspirationType type, Npc npc, SkillsRules? skills)
    {
        if (npc.Household is not { } id || world.FindHousehold(id) is not { } home) return null;
        Npc? found = null;
        for (int i = 0; i < home.Members.Count; i++)
            if (home.Members[i] != npc.Id && (found is null || home.Members[i].Value < found.Id.Value)
                && world.FindNpc(home.Members[i]) is { IsAlive: true } member && Reached(world, type, member, null, skills)) found = member;
        return found;
    }

    /// <summary>O conhecido de fora da casa de menor id que já chegou lá.</summary>
    private static Npc? Known(WorldState world, AspirationType type, Npc npc, SkillsRules? skills)
    {
        var targets = world.RelationshipTargetsOf(npc.Id);
        if (type.Goal == AspirationGoal.Move) return null; // só se vê na própria vida
        if (type.Goal == AspirationGoal.Workshop && !AnyOwner(world)) return null;
        for (int i = 0; i < targets.Count; i++)
            if (world.FindNpc(targets[i]) is { IsAlive: true } other && (other.Household is null || other.Household != npc.Household)
                && Reached(world, type, other, null, skills)) return other;
        return null;
    }

    /// <summary>O mundo tem a regra de que a meta depende.</summary>
    private static bool Possible(WorldState world, AspirationType type, Npc npc, SkillsRules? skills) => type.Goal switch
    {
        AspirationGoal.Mastery => skills is not null && skills.SkillByProfession.ContainsKey(npc.Profession.Id) && type.Target <= skills.Cap,
        AspirationGoal.Workshop => world.EconomyRules is { Enabled: true, Venture.LocationTypeIds.Count: > 0 },
        AspirationGoal.Family => npc.Union is null || npc.Spouse is null || world.FindNpc(npc.Spouse.Value) is { IsAlive: true },
        AspirationGoal.Savings => world.EconomyRules.Enabled && WageOf(world, npc) > 0,
        AspirationGoal.Move => world.FamilyRules.Pressure?.Emigration is { Enabled: true },
        AspirationGoal.Invention => world.InventionOn,
        _ => false,
    };

    /// <summary>A pessoa vive a meta agora (<paramref name="own"/>: a aspiração dela, quando é a própria que se mede).</summary>
    internal static bool Reached(WorldState world, AspirationType type, Npc npc, AspirationState? own, SkillsRules? skills) => type.Goal switch
    {
        AspirationGoal.Mastery => skills is not null && skills.SkillByProfession.TryGetValue(npc.Profession.Id, out var skill) && npc.Skills.Get(skill) >= type.Target,
        AspirationGoal.Workshop => OwnsWorkplace(world, npc),
        AspirationGoal.Family => npc.Spouse is { } spouse && world.FindNpc(spouse) is { IsAlive: true } && ChildrenAtHome(world, npc) >= type.Target,
        AspirationGoal.Savings => WageOf(world, npc) is > 0 and var wage && npc.Wallet.Amount >= type.Target * wage,
        AspirationGoal.Move => own is not null && npc.City.Value != own.City,
        AspirationGoal.Invention => world.Invention is { } ledger && ledger.InventedAny(npc.Id.Value),
        _ => false,
    };

    /// <summary>Por que não dá mais: o prazo dela, a idade, o ofício que mudou. Nulo: ainda dá.</summary>
    private static string? Lost(WorldState world, AspirationType type, Npc npc, AspirationState state, long now)
    {
        if (type.Goal == AspirationGoal.Mastery && !LivingWorld.Simulation.Population.Trades.TradeWork.Practises(world, npc, state.Craft)
            && !JoinsTheCraft(world, npc, state.Craft)) return "profession"; // #96: a junção que nasceu do ofício dela é o mesmo ofício, maior
        if (npc.AgeYears(world.CurrentDate) > type.MaxAgeYears) return "age";
        return now - state.SinceTick >= type.GiveUpYears * world.Calendar.HoursPerYear ? "time" : null;
    }

    /// <summary>#96: a pessoa exerce um ofício nascido que junta a habilidade de <paramref name="wanted"/> a outra, mesmo que tenha nascido entre gente de outro ofício.</summary>
    private static bool JoinsTheCraft(WorldState world, Npc npc, int wanted) => world.TradeBook?.Find(npc.Profession.Id) is { Skills.Count: > 0 } trade
        && world.SkillsFor(LivingWorld.Simulation.Scenarios.ScenarioRunner.DefaultSkillsRules).SkillByProfession.TryGetValue(wanted, out var skill) && trade.Skills.Contains(skill.Id);

    private static bool OwnsWorkplace(WorldState world, Npc npc)
    {
        var workplaces = world.Workplaces;
        for (int i = 0; i < workplaces.Count; i++)
            if (workplaces[i].Owner == npc.Id && !workplaces[i].Closed) return true;
        return false;
    }

    private static bool AnyOwner(WorldState world)
    {
        var workplaces = world.Workplaces;
        for (int i = 0; i < workplaces.Count; i++)
            if (workplaces[i].Owner is not null && !workplaces[i].Closed) return true;
        return false;
    }

    private static int ChildrenAtHome(WorldState world, Npc npc)
    {
        if (npc.Household is not { } id || world.FindHousehold(id) is not { } home) return 0;
        int children = 0;
        for (int i = 0; i < home.Members.Count; i++)
            if (world.FindNpc(home.Members[i]) is { IsAlive: true } member && (member.MotherId == npc.Id || member.FatherId == npc.Id)) children++;
        return children;
    }

    /// <summary>O salário do mês do ofício dela; sem ofício pago, o menor da tabela (0 = ninguém recebe).</summary>
    private static long WageOf(WorldState world, Npc npc)
    {
        var wages = world.EconomyRules.WageByProfession;
        if (wages.TryGetValue(npc.Profession.Id, out long own) && own > 0) return own;
        long least = 0;
        foreach (long wage in wages.Values) if (wage > 0 && (least == 0 || wage < least)) least = wage;
        return least;
    }
}
