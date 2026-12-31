using System.Globalization;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: as poções, com as substâncias, a força por eixo e o veneno da química do mundo (<see cref="ChemistryRules"/>).</summary>
internal static class StudyBrews
{
    private const int MostVials = 6, LoneMissFloor = 20;

    internal static ChemistryRules? Chemistry(WorldState world) => world.InventionRules is { Enabled: true, Chemistry: { } rules } ? rules : null;

    /// <summary>A receita não cabe na química deste mundo? O motivo.</summary>
    internal static string? Problem(WorldState world)
    {
        if (StudyPeople.Rules(world) is not { Brews.Count: > 0 } rules) return null;
        if (Chemistry(world) is not { } chemistry) return "Extraordinary.Study.Brews: o mundo não tem química (bloco Invention.Chemistry)";
        for (int i = 0; i < rules.Brews.Count; i++)
        {
            var brew = rules.Brews[i];
            string at = $"Extraordinary.Study.Brews[{i}]";
            if (!chemistry.Axes.Contains(brew.Axis)) return $"{at}.Axis: '{brew.Axis}' não é eixo da química ({string.Join(", ", chemistry.Axes)})";
            if (brew.Substances.Count > chemistry.MaxIngredients) return $"{at}.Substances: até {chemistry.MaxIngredients}";
            if (brew.Substances.FirstOrDefault(d => chemistry.Substances.All(s => s.Id != d.Substance)) is { } unknown) return $"{at}.Substances: substância {unknown.Substance} não existe";
            if (brew.Substances.Any(d => d.Doses > chemistry.MaxDoses)) return $"{at}.Substances: até {chemistry.MaxDoses} doses de cada";
            if (Strength(chemistry, brew) <= 0) return $"{at}: a mistura não move o eixo '{brew.Axis}'";
        }
        return null;
    }

    private static int Strength(ChemistryRules chemistry, StudyBrew brew)
    {
        int axis = chemistry.Axes.ToList().IndexOf(brew.Axis);
        long sum = brew.Substances.Sum(d => (long)d.Doses * chemistry.Substances.First(s => s.Id == d.Substance).PotencyPm.ElementAtOrDefault(axis));
        return (int)Math.Clamp(sum * Math.Max(0, 1000 - chemistry.MixLossPm * (brew.Substances.Count - 1)) / 1000, 0, 1000);
    }

    private static int Toxicity(ChemistryRules chemistry, StudyBrew brew) => brew.Substances.Sum(d => d.Doses * chemistry.Substances.First(s => s.Id == d.Substance).ToxicityPm);

    /// <summary>Põe no fogo: colher leva o tempo que a química diz, e cozinhar o da receita. O motivo, se não dá.</summary>
    internal static string? Start(WorldState world, TickContext ctx, Npc npc, StudyBrew brew)
    {
        if (Chemistry(world) is not { } chemistry) return "não há o que colher neste mundo";
        if (StudyPeople.Of(world, npc.Id) is not { } page || !page.Skill.ContainsKey(brew.Id)) return "você ainda não aprendeu esta poção";
        if (page.Brewing is not null) return "o caldeirão já está no fogo";
        if (page.Vials?.Count >= MostVials) return "não há mais frasco vazio";
        page = StudyPeople.Edit(world, npc.Id);
        int minutes = brew.Minutes + brew.Substances.Sum(d => d.Doses * chemistry.Substances.First(s => s.Id == d.Substance).GatherMinutes);
        (page.Brewing, page.BrewedAtMs) = (brew.Id, ctx.CurrentMs + minutes * 60_000L);
        return null;
    }

    /// <summary>De hora em hora: o que ficou pronto vai para o frasco. Quem treinou pouco pode estragar: metade da força e mais veneno.</summary>
    internal static void Finish(WorldState world, TickContext ctx, PowerStudyRules rules)
    {
        if (rules.Brews.Count == 0 || Chemistry(world) is not { } chemistry) return;
        foreach (var page in world.PowerStudy!.People.Values)
        {
            if (page.Brewing is not { } id || page.BrewedAtMs > ctx.CurrentMs) continue;
            page.Brewing = null;
            page.BrewedAtMs = 0;
            world.TouchPowerStudy();
            if (rules.Brew(id) is not { } brew || world.FindNpc(new NpcId(page.Id)) is not { IsAlive: true }) continue;
            int miss = Math.Clamp(brew.Difficulty - page.Skill.GetValueOrDefault(id), LoneMissFloor, 950);
            bool spoiled = ctx.OneShot($"brew-{page.Id}-{id}-{ctx.CurrentTick}").NextDouble() * 1000 < miss;
            int strength = Strength(chemistry, brew), toxicity = Toxicity(chemistry, brew);
            if (spoiled) (strength, toxicity) = (strength / 2, toxicity * 3 / 2 + chemistry.SafeToxicityPm / 3);
            (page.Vials ??= []).Add(new StudyVial(id, strength, toxicity));
            StudyPeople.Train(page, id, spoiled ? brew.PerBrew / 2.0 : brew.PerBrew);
            ctx.LogEvent(WorldEventKind.PotionBrewed, $"{page.Id}|{id}|{strength}|{toxicity}", StudySystem.SystemName);
        }
    }

    /// <summary>Bebe um frasco: os efeitos na força dele, e o que passar do veneno seguro tira saúde.</summary>
    internal static string? Drink(WorldState world, TickContext ctx, Npc npc, string brewId)
    {
        if (StudyPeople.Of(world, npc.Id)?.Vials is not { } vials || vials.FindIndex(f => f.Brew == brewId) is not (>= 0 and var at) || StudyPeople.Rules(world)?.Brew(brewId) is not { } brew) return "você não tem essa poção";
        var vial = vials[at];
        var page = StudyPeople.Edit(world, npc.Id);
        page.Vials!.RemoveAt(at);
        if (page.Vials.Count == 0) page.Vials = null;
        var invocation = new ExtraordinaryInvocation(1, npc.Id, brewId, npc.Id, Origin: ExtraordinaryInvocationOrigin.Authored);
        var context = new ExtraordinaryMechanicContext(world, ctx, invocation, npc, npc, ExtraordinaryMechanicKind.Effect);
        foreach (string effect in brew.Effects)
        {
            var (key, amount) = ExtraordinaryMechanicSupport.ParseAmount(effect, "Effects", allowSigned: true).Value;
            int scaled = (int)Math.Round(amount * vial.StrengthPm / 1000.0);
            if (scaled == 0) continue;
            string token = string.Create(CultureInfo.InvariantCulture, $"{key}:{(scaled > 0 && effect.Contains('+') ? "+" : "")}{scaled}");
            if (ExtraordinaryMechanicRegistry.Default.Resolve(token)?.PrepareEffect(context, token) is { IsSuccess: true, Value: { } change }) change.Apply(ResolutionResult.Success);
        }
        if (Chemistry(world) is { } chemistry && vial.ToxicityPm > chemistry.SafeToxicityPm)
            npc.SetHealth(Math.Max(1, npc.Health - (int)((vial.ToxicityPm - chemistry.SafeToxicityPm) * (long)chemistry.HealthLossMilliPerPm / 1000)));
        if (StudySocietyLife.Rules(world)?.Curse(page.Curse) is { } curse && curse.Remedy == brewId) page.RemedyUntilMs = ctx.CurrentMs + curse.RemedyHours * 3_600_000L * vial.StrengthPm / 1000;
        ctx.LogEvent(WorldEventKind.PotionDrunk, $"{npc.Id.Value}|{brewId}|{vial.StrengthPm}|{vial.ToxicityPm}", StudySystem.SystemName);
        return null;
    }

    private const int IllHealth = 60;

    private static readonly string Healing = $"{NpcStatMechanic.KeyPrefix}{NpcStatAccessors.Health.Key}:+";

    private static bool Heals(StudyBrew brew)
    {
        foreach (string effect in brew.Effects) if (effect.StartsWith(Healing, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>Uma vez por dia, quem ninguém conduz: bebe se está mal e tem; guarda um frasco para quando precisar.</summary>
    internal static void Daily(WorldState world, TickContext ctx, PowerStudyRules rules, List<Npc> folk)
    {
        if (rules.Brews.Count == 0 || Chemistry(world) is null) return;
        foreach (var npc in folk)
        {
            if (npc.ControllerId is not null || StudyPeople.Of(world, npc.Id) is not { } page) continue;
            foreach (var brew in rules.Brews)
            {
                if (!page.Skill.ContainsKey(brew.Id) || !Heals(brew) && rules.Society?.Curse(page.Curse)?.Remedy != brew.Id) continue;
                bool has = page.Vials?.Exists(f => f.Brew == brew.Id) == true;
                if (has && npc.Health < IllHealth && Heals(brew) && rules.Society?.Curse(page.Curse)?.Remedy != brew.Id) Drink(world, ctx, npc, brew.Id);
                else if (!has && page.Brewing is null) Start(world, ctx, npc, brew);
            }
        }
    }
}
