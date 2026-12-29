using System.Globalization;
using LivingWorld.Domain.Emergence;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Wells;

/// <summary>#194: saber cavar um poço entra pelo mesmo sistema da técnica de calçar (<see cref="LivingWorld.Simulation.Cities.Streets.PavingTechniqueSystem"/>, #175): a cidade cujas casas gastam
/// com água mais do que um poço custa e que tem alguém hábil tenta o primeiro (obra da cidade, com horas a mais de tentativa e erro);
/// pronto, nasce a tecnologia de categoria <see cref="Category"/>, que se espalha às cidades da mesma cultura por vínculo. Com o eixo de
/// habilidade alto, a cidade sabe também levar a água por cano (o chafariz). Sem o bloco <c>Paving</c> ligado, ninguém descobre: não há poço.</summary>
public static class WellTechnique
{
    public const string Category = "well";

    /// <summary>A cidade tem a técnica e alguém vivo nela com mão para o serviço.</summary>
    internal static bool Knows(WorldState world, CityId city) => SkillAxis(world, city) >= 0 && Master(world, city);

    internal static bool KnowsPipes(WorldState world, CityId city) => SkillAxis(world, city) >= world.StreetRules.Wells!.FountainSkillAxis;

    private static int SkillAxis(WorldState world, CityId city)
    {
        int best = -1;
        foreach (var tech in world.Technologies)
            if (tech.Category == Category && tech.AdoptedBy.Contains(city))
                best = Math.Max(best, tech.Vector.Axes.Length > 1 ? tech.Vector.Axes[1] : 0);
        return best;
    }

    private static bool Master(WorldState world, CityId city)
    {
        double min = world.PavingRules.MinSkill;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.City != city) continue;
            foreach (var value in npc.Skills.Values.Values)
                if (value >= min) return true;
        }
        return false;
    }

    /// <summary>Anual: a cidade sem a técnica, com casas que perdem na água mais do que um poço custa e alguém hábil, abre o primeiro.</summary>
    internal static void Tick(WorldState world, TickContext ctx, Dictionary<CityId, List<Npc>> residents)
    {
        if (!WellSystem.On(world)) return;
        var rules = world.PavingRules;
        long year = ctx.CurrentTick / world.Calendar.HoursPerYear;
        foreach (var city in world.ActiveCities().OrderBy(c => c.Id.Value))
        {
            if (SkillAxis(world, city.Id) >= 0 || WellDecision.Busy(world, city) || !residents.TryGetValue(city.Id, out var people)) continue;
            double skill = 0;
            foreach (var npc in people)
                foreach (var value in npc.Skills.Values.Values) skill = Math.Max(skill, value);
            if (skill < rules.MinSkill) continue;
            // a tentativa custa mais que o poço de quem sabe: só tenta quem ganha mesmo assim
            if (WellDecision.Public(world, city, WellDecision.UsesOf(world, city.Id)) is not { } plan) continue;
            long extra = WellDecision.CostOf(world, plan.Hours * world.StreetRules.Wells!.TrialExtraPm / 1000, 0);
            if (plan.Net <= extra || city.Treasury.Amount < plan.Cost + extra) continue;
            var rng = ctx.OneShot($"well-{city.Id.Value}-{year}");
            int max = rules.AxisMax;
            int[] levels = [(int)Math.Min(max, plan.Net / Math.Max(1, plan.Cost)), (int)Math.Min(max, skill * max / 100.0), Math.Min(max, plan.DepthM * max / 12)];
            var axes = new int[levels.Length];
            for (int i = 0; i < axes.Length; i++)
                axes[i] = Math.Clamp(levels[i % levels.Length] + (int)Math.Floor(rng.NextDouble() * 5) - 2, 0, max);
            WellWorks.Open(world, ctx, city, plan, prototype: $"{people[0].Culture.Id.ToString(CultureInfo.InvariantCulture)}|{string.Join('.', axes)}");
        }
    }

    internal static void Learned(WorldState world, TickContext ctx, CityId city, string trial)
    {
        var parts = trial.Split('|');
        var culture = new CultureId(int.Parse(parts[0], CultureInfo.InvariantCulture));
        var vector = new TechnologyVector(parts[1].Split('.').Select(a => int.Parse(a, CultureInfo.InvariantCulture)).ToArray());
        var adopter = world.FindActiveCity(city)?.Id ?? city;
        if (SkillAxis(world, adopter) >= 0) return; // aprendeu de outra cidade enquanto cavava
        var born = new Technology(culture, Category, vector, ctx.CurrentTick, city, null, [adopter]);
        world.AddTechnology(born);
        ctx.LogEvent(WorldEventKind.TechnologyDiscovered, $"{city.Value}|{culture.Id}|{vector.Key}|", sourceSystem: LivingWorld.Simulation.Cities.Streets.PavingTechniqueSystem.SystemName);
        LivingWorld.Simulation.Naming.Denominating.AtBirth(world, ctx, born); // #61
    }
}
