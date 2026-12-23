using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Hearth;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Hearth;

/// <summary>O que a casa aquecida (#189) acrescenta aos catálogos do mundo — o lenheiro, a receita, o salário, o preço e o turno — e o
/// estado de partida: lenha no galpão, roupa de inverno com idades diferentes, a mata em pé. O que o cenário já declara fica como está.</summary>
public static class HearthSetup
{
    /// <summary>A regra vale neste mundo: ligada e com economia (sem mercado nem salário ninguém corta para vender).</summary>
    public static bool Applies(HearthRules? rules, EconomyRules economy) => rules is { Enabled: true } && economy.Enabled;

    public static EconomyCatalog Extend(EconomyCatalog catalog, HearthRules rules)
    {
        var recipes = new Dictionary<int, ProductionRecipe>(catalog.Recipes);
        if (!recipes.ContainsKey(rules.Yard.LocationTypeId))
            recipes[rules.Yard.LocationTypeId] = new ProductionRecipe(new Dictionary<int, long>(),
                new Dictionary<int, long> { [rules.FuelResourceId] = rules.Yard.UnitsPerWorkerDay }, null, rules.Yard.MaxVacancies);
        var trades = new Dictionary<int, int>(catalog.LocationTypeByProfession);
        trades.TryAdd(rules.Yard.ProfessionId, rules.Yard.LocationTypeId);
        return catalog with { Recipes = recipes, MarketLocationTypeIds = [.. catalog.MarketLocationTypeIds, rules.Yard.LocationTypeId], LocationTypeByProfession = trades };
    }

    public static EconomyRules Extend(EconomyRules economy, HearthRules rules)
    {
        var wages = new Dictionary<int, long>(economy.WageByProfession);
        wages.TryAdd(rules.Yard.ProfessionId, rules.Yard.WagePerMonth);
        var floor = new Dictionary<int, long>(economy.PriceFloor);
        var ceiling = new Dictionary<int, long>(economy.PriceCeiling);
        floor.TryAdd(rules.FuelResourceId, rules.FuelPriceFloor);
        ceiling.TryAdd(rules.FuelResourceId, rules.FuelPriceCeiling);
        return economy with { WageByProfession = wages, PriceFloor = floor, PriceCeiling = ceiling };
    }

    public static PopulationCatalog Extend(PopulationCatalog catalog, HearthRules rules)
    {
        if (catalog.ProfessionIds.Count == 0 || catalog.ProfessionIds.Contains(rules.Yard.ProfessionId)) return catalog;
        var weights = new Dictionary<int, double>(catalog.ProfessionWeights ?? new Dictionary<int, double>()) { [rules.Yard.ProfessionId] = rules.Yard.InitialWeight };
        return catalog with { ProfessionIds = [.. catalog.ProfessionIds, rules.Yard.ProfessionId], ProfessionWeights = weights };
    }

    /// <summary>O turno do lenheiro: o da lavoura (começa com o sol), se o ritmo do cenário tem turno por lugar e não declara este.</summary>
    public static ActionCatalog Extend(ActionCatalog actions, HearthRules rules)
    {
        if (actions.Rhythm is not { } rhythm || rhythm.Shifts.Count == 0 || rhythm.Shifts.Any(s => s.LocationTypeId == rules.Yard.LocationTypeId)) return actions;
        var model = rhythm.Shifts.FirstOrDefault(s => s.FromSunrise) ?? rhythm.Shifts[0];
        return actions with { Rhythm = rhythm with { Shifts = [.. rhythm.Shifts, model with { LocationTypeId = rules.Yard.LocationTypeId, ProfessionId = rules.Yard.ProfessionId }] } };
    }

    /// <summary>O começo do mundo: cada casa com a lenha de quem se preparou para a estação, cada pessoa com a roupa de inverno em algum
    /// ponto da vida dela (sorteio do mundo), a mata em pé. Chamado depois de semear a gente; sem a regra, não faz nada.</summary>
    public static void SeedStart(WorldState world)
    {
        if (world.HearthRules is not { } rules || world.Hearth is not { } ledger) return;
        long day = world.CurrentDate.TotalHours / world.Calendar.HoursPerDay;
        foreach (var city in world.Cities) HearthSystem.WoodsOf(world, rules, ledger, city.Id);
        foreach (var household in world.Households.OrderBy(h => h.Id.Value))
        {
            if (household.IsHomeless) continue;
            int need = HearthSystem.ExpectedNeedMilli(world, rules, household, day + rules.StoreDays / 2);
            long units = (long)Math.Ceiling(need / 1000.0 * rules.StoreDays);
            if (units > 0 && TakeFromWoods(world, rules, ledger, household.City, units) is > 0 and var got)
                household.Deposit(new ResourceType(rules.FuelResourceId), got);
            long lamp = (long)Math.Ceiling(HearthSystem.LampMilliPerNight(world, rules) * rules.LampStoreDays / 1000.0);
            if (lamp > 0 && rules.Lamp.UnitsPerWorkerDay > 0) household.Deposit(new ResourceType(rules.LampResourceId), lamp);
        }
        HearthSystem.OpenDuringTheDay(world, rules, ledger); // quem abre o jogo de manhã no inverno já vê a chaminé fumando
        if (rules.Fibre.UnitsPerWorkerDay <= 0) return; // mundo sem fibra: ninguém nunca teve com que fazer a roupa
        foreach (var npc in world.Npcs.OrderBy(n => n.Id.Value))
        {
            if (!npc.IsAlive || npc.AgeYears(world.CurrentDate) < rules.GarmentMinAgeYears) continue;
            double left = world.Rng.DrawFor("hearth-garment-start", npc.Id.Value);
            ledger.Dress(new WinterGarment
            {
                Npc = npc.Id.Value,
                Material = rules.FibreResourceId,
                Maker = 0, // feita antes do começo do mundo: ninguém sabe por quem
                MadeDay = day,
                Condition = (int)(rules.GarmentWornOutPm * 10 + left * (10_000 - rules.GarmentWornOutPm * 10)),
            });
        }
    }

    /// <summary>Tira lenha em pé da mata da cidade, até onde ela tem; devolve as unidades cortadas.</summary>
    internal static long TakeFromWoods(WorldState world, HearthRules rules, HearthLedger ledger, LivingWorld.Domain.Shared.CityId city, long units)
    {
        var woods = HearthSystem.WoodsOf(world, rules, ledger, city);
        long got = Math.Clamp(woods.StandingMilli / 1000, 0, Math.Max(0, units));
        woods.StandingMilli -= got * 1000;
        return got;
    }
}
