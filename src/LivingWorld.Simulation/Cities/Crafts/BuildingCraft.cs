using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cities.Crafts;

/// <summary>#218: o que a técnica com que a casa foi feita dá a quem mora nela, e o que a cidade sabe fazer. Leitura pura.</summary>
internal static class BuildingCraft
{
    internal static BuildingCraftRules? RulesOf(WorldState world) =>
        world.StreetsOn && world.PavingRules.Enabled && world.StreetRules is { HouseIsWork: true, Crafts: { } rules } ? rules : null;

    /// <summary>A categoria da tecnologia de uma parte (uma tecnologia por parte e nível).</summary>
    internal static string CategoryOf(BuildingPart part) => CategoryPrefix + part.Key;

    internal const string CategoryPrefix = "building:";

    /// <summary>O nível que um vetor de tecnologia dá: o eixo da habilidade de quem a achou, em faixas iguais.</summary>
    internal static int LevelOf(BuildingCraftRules rules, int skillAxis, int axisMax) =>
        Math.Clamp(1 + skillAxis * rules.Levels / (axisMax + 1), 1, rules.Levels);

    /// <summary>A habilidade (0–100) que o nível pede de quem o inventa e de quem o faz.</summary>
    internal static double SkillFor(WorldState world, BuildingCraftRules rules, int level) => world.PavingRules.MinSkill + rules.SkillPerLevel * (level - 1);

    /// <summary>Pode pôr a mão numa obra da cidade: mora nela, está livre (#165) e não depende de cuidado (#151).</summary>
    internal static bool Able(WorldState world, Npc npc, CityId city) =>
        npc is { IsAlive: true, IsAway: false } && npc.City == city && !world.IsHeld(npc.Id) && !LivingWorld.Simulation.Population.Family.HouseholdCare.IsDependent(world, npc.Id);

    /// <summary>A mão mais hábil da cidade agora, entre quem pode usá-la; −1 = ninguém.</summary>
    internal static double HandOf(WorldState world, CityId city)
    {
        double best = -1;
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (Able(world, npc, city))
                best = Math.Max(best, npc.Skills.Best());
        return best;
    }

    /// <summary>O melhor nível da parte que a cidade adotou e que alguém dela ainda tem mão para fazer (<paramref name="hand"/>, de
    /// <see cref="HandOf"/>), e a tecnologia (chave do vetor); 0 = nada. Morto ou mudado o último hábil, as casas prontas ficam e nenhuma nova
    /// é feita assim, como no poço (#194).</summary>
    internal static (int Level, string Tech) Known(WorldState world, BuildingCraftRules rules, CityId city, BuildingPart part, double hand)
    {
        string category = CategoryOf(part);
        (int Level, string Tech) best = (0, "");
        foreach (var tech in world.Technologies)
        {
            if (tech.Category != category || !tech.AdoptedBy.Contains(city)) continue;
            int level = LevelOf(rules, tech.Vector.Axes.Length > 1 ? tech.Vector.Axes[1] : 0, world.PavingRules.AxisMax);
            if (level > best.Level && hand >= SkillFor(world, rules, level)) best = (level, tech.Vector.Key);
        }
        return best;
    }

    /// <summary>Quanto a parte ainda rende: cheia quando nova, caindo até <c>WornPm</c> no fim da vida dela.</summary>
    internal static double Soundness(WorldState world, BuildingCraftRules rules, FabricPart made)
    {
        double life = Math.Max(1, rules.LifeYears * made.Level) * (double)world.Calendar.HoursPerYear;
        double used = Math.Clamp((world.CurrentDate.TotalHours - made.DoneTick) / life, 0, 1);
        return 1 - used * (1 - rules.WornPm / 1000.0);
    }

    /// <summary>A fração do frio e do calor que a casa tira de quem mora (0 sem técnica).</summary>
    internal static double Shelter(WorldState world, Building? building) => Sum(world, building, p => p.ShelterPm, r => r.MaxShelterPm);

    /// <summary>A fração da sujeira que a casa tira (fumaça que sai, chão seco, despejo que escoa).</summary>
    internal static double Air(WorldState world, Building? building) => Sum(world, building, p => p.AirPm, r => r.MaxAirPm);

    private static double Sum(WorldState world, Building? building, Func<BuildingPart, int> gives, Func<BuildingCraftRules, int> cap)
    {
        if (building?.Fabric is not { } fabric || world.StreetRules.Crafts is not { } rules) return 0;
        double total = 0;
        foreach (var part in rules.Parts)
            if (fabric.Of(part.Key) is { } made) total += gives(part) * made.Level * Soundness(world, rules, made);
        return Math.Min(cap(rules), total) / 1000.0;
    }

    internal static Building? HomeOf(WorldState world, Household? home) =>
        home?.Dwelling is { } id ? world.FindBuilding(id) : null;

    /// <summary>Quão duro é o ano no lugar (0–1): os graus que cada mês normal passa do conforto. Sem o tempo ligado, 0.</summary>
    internal static double Harshness(WorldState world, BuildingCraftRules rules, CellCoord at)
    {
        if (world.ClimateRules.Weather is not { } weather || world.Weather is not { } ledger) return 0;
        double offset = world.Map.TryGetBaseClimate(at, out float baseC, out _) ? baseC - ledger.ReferenceCenti / 100.0 : 0;
        var cal = world.Calendar;
        double sum = 0;
        for (int m = 0; m < cal.MonthsPerYear; m++)
        {
            double mean = weather.MeanTempAt((m + 0.5) * cal.DaysPerMonth, cal.DaysPerMonth, cal.MonthsPerYear) + offset;
            sum += Math.Max(0, Math.Max(rules.ComfortLowC - mean, mean - rules.ComfortHighC));
        }
        return Math.Clamp(sum / cal.MonthsPerYear / Math.Max(1, rules.HarshC), 0, 1);
    }

    /// <summary>O que passar a parte de <paramref name="from"/> (nível que rende agora, já gasto) a <paramref name="to"/> vale por ano para
    /// <paramref name="people"/> moradores, em moeda.</summary>
    internal static double YearlyValue(WorldState world, BuildingCraftRules rules, BuildingPart part, double from, int to, int people, int floors,
        double harshness, double squalor)
    {
        double gained = Math.Max(0, to - from);
        double days = people * gained / 1000.0 * (part.ShelterPm * rules.ShelterDaysPerYear * harshness + part.AirPm * rules.AirDaysPerYear * (0.5 + squalor));
        if (part.Floors > 0 && floors < BuildingShape.MaxFloors) days += Math.Max(0, people - rules.CrowdPerFloor * floors) * rules.RoomDaysPerYear;
        return days * PavingDecision.DayWage(world);
    }

    /// <summary>O custo da parte no nível: as horas a jornal e o material buscado (as horas de buscar o da casa, por unidade).</summary>
    internal static (long Hours, long Units, double Cost) CostOf(WorldState world, BuildingPart part, int level)
    {
        long hours = (long)part.Hours * level, units = (long)part.Units * level;
        var rules = world.StreetRules;
        double gather = rules.HouseMaterialUnits <= 0 ? 0 : units * (double)rules.HouseGatherHours / rules.HouseMaterialUnits;
        return (hours, units, (hours + gather) * PavingDecision.DayWage(world) / Math.Max(1, rules.CrewHoursPerDay));
    }
}
