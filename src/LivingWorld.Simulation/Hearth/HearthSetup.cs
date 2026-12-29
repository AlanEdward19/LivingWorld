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
            if (household.LostHome) continue;
            int need = HearthSystem.ExpectedNeedMilli(world, rules, household, day + rules.StoreDays / 2);
            long units = (long)Math.Ceiling(need / 1000.0 * rules.StoreDays);
            if (units > 0 && TakeFromWoods(world, rules, ledger, household.City, units) is > 0 and var got)
                household.Deposit(new ResourceType(rules.FuelResourceId), got);
            // a encomenda já aberta: é por ela que o pátio contrata
            var woods = HearthSystem.WoodsOf(world, rules, ledger, household.City);
            woods.OrderUnits += (long)Math.Ceiling(Math.Max(0, need * rules.StoreDays * HearthSystem.YardLead / 1000 - household.Stock.GetValueOrDefault(new ResourceType(rules.FuelResourceId))));
            woods.DailyNeedMilli += need;
            long lamp = (long)Math.Ceiling(HearthSystem.LampMilliPerNight(world, rules) * rules.LampStoreDays / 1000.0);
            if (lamp > 0 && rules.Lamp.UnitsPerWorkerDay > 0) household.Deposit(new ResourceType(rules.LampResourceId), lamp);
        }
        foreach (var woods in ledger.Cities) woods.SeasonOrderMilli = woods.OrderUnits * 1000;
        ManYards(world, rules, ledger);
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
                Condition = (int)(rules.GarmentWornOutPm * 10 + left * (10_000 - rules.GarmentWornOutPm * 10)),
            });
        }
    }

    /// <summary>A vila que se preparou para a estação já abre com os lenheiros que a lenha do dia pede, como as oficinas abrem com mestre: primeiro
    /// quem é do ofício, depois os adultos sem emprego, do último número para o primeiro (qualquer ordem serve, desde que seja sempre a mesma). Sem isto todos iam para o campo na primeira hora (a primeira mão numa terra vazia
    /// vale muito) e a carência de trocar de emprego deixava o pátio vazio o primeiro mês inteiro. Com carreiras, o emprego é o delas.</summary>
    private static void ManYards(WorldState world, HearthRules rules, HearthLedger ledger)
    {
        if (LivingWorld.Simulation.Careers.CareerWork.CatalogOf(world) is not null || rules.Yard.UnitsPerWorkerDay <= 0) return;
        var trade = new ProfessionType(rules.Yard.ProfessionId);
        foreach (var yard in world.Workplaces.Where(w => w.LocationType.Id == rules.Yard.LocationTypeId && !w.Closed).OrderBy(w => w.Id.Value))
        {
            if (ledger.City(yard.City.Value) is not { } woods) continue;
            int wanted = (int)Math.Ceiling(woods.DailyNeedMilli / 1000.0 / rules.Yard.UnitsPerWorkerDay) - yard.Employees.Count;
            if (wanted <= 0) continue;
            var hands = world.Npcs
                .Where(n => n.IsAlive && n.City == yard.City && !world.HasWork(n) && n.ControlMode is null && world.PopulationRules.IsTradeAge(n.AgeYears(world.CurrentDate))
                    && world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) == LivingWorld.Domain.Population.Body.LifeStage.Adult)
                .OrderBy(n => !LivingWorld.Simulation.Population.Trades.TradeWork.Practises(world, n, trade.Id)).ThenByDescending(n => n.Id.Value).Take(wanted).ToList();
            foreach (var npc in hands)
            {
                if (!yard.Hire(npc.Id).IsSuccess) break; // sem vaga
                npc.Hire(yard.Id);
                if (!LivingWorld.Simulation.Population.Trades.TradeWork.Practises(world, npc, trade.Id)) npc.ChangeTrade(trade, world.CurrentDate.TotalHours);
                npc.MarkJobChange(world.CurrentDate.TotalHours);
            }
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
