using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Labor;
using LivingWorld.Simulation.Economy.Production;

namespace LivingWorld.Simulation.Economy.Circulation;

/// <summary>#168: a fazenda comum fecha a conta (<see cref="CommonFarmRules"/>). O preço do grão nunca fica abaixo do que paga a folha e a
/// ferramenta do ano, repartido pelo que a cidade come, e sobe com o caixa abaixo da reserva (desce acima dela). Com o caixa curto, parte do
/// salário vai em grão do celeiro. A cidade só a socorre na emergência.</summary>
internal static class CommonFarm
{
    /// <summary>A regra vale para este local: fazenda sem dono, com o ano agrícola ligado.</summary>
    public static CommonFarmRules? RulesFor(WorldState world, Workplace workplace) =>
        world.EconomyRules.Circulation?.CommonFarm is { } rules && workplace.Owner is null && world.AgricultureRules.Enabled
        && workplace.LocationType.Id == CropSystem.DefaultFarmLocationTypeId ? rules : null;

    private static long WageOf(WorldState world, Workplace farm)
    {
        if (world.Trades is not null && MeanWageOf(world, farm) is { } mean) return mean;
        long wage = 0;
        if (world.EconomyCatalog.LocationTypeByProfession is Dictionary<int, int> concrete) // o preço pergunta todo dia: sem enumerador alocado
        {
            foreach (var (profession, type) in concrete) wage = Math.Max(wage, Wage(profession, type));
            return wage;
        }
        foreach (var (profession, type) in world.EconomyCatalog.LocationTypeByProfession) wage = Math.Max(wage, Wage(profession, type));
        return wage;

        long Wage(int profession, int type) =>
            type == farm.LocationType.Id && world.EconomyRules.WageByProfession.TryGetValue(profession, out long w) ? w : 0;
    }

    /// <summary>#96: com ofícios próprios do mundo a mesma fazenda tem salários diferentes: vale a média de quem está nela, senão um só mestre
    /// de ofício nascido encareceria o pão como se todos ganhassem o dele. Nulo sem ninguém com salário.</summary>
    private static long? MeanWageOf(WorldState world, Workplace farm)
    {
        long total = 0, hands = 0;
        var employees = farm.Employees;
        for (int i = 0; i < employees.Count; i++)
            if (world.FindNpc(employees[i]) is { IsAlive: true } npc && world.EconomyRules.WageByProfession.TryGetValue(npc.Profession.Id, out long wage)) (total, hands) = (total + wage, hands + 1);
        return hands == 0 ? null : (total + hands / 2) / hands;
    }

    /// <summary>Folha de um mês com a gente de hoje.</summary>
    public static long MonthPayroll(WorldState world, Workplace farm) => farm.Employees.Count * WageOf(world, farm);

    /// <summary>−1 (caixa no dobro da reserva ou mais) a 1 (caixa vazio); 0 na reserva de giro da folha de hoje.</summary>
    public static double CashGap(WorldState world, Workplace farm)
    {
        double reserve = MonthPayroll(world, farm) * Math.Max(0, world.EconomyRules.WorkingCapitalPayrollMonths);
        return reserve <= 0 ? 0 : Math.Clamp((reserve - farm.Treasury.Amount) / reserve, -1, 1);
    }

    /// <summary>#170: a fazenda comum pode pagar acima da tabela? Só com o caixa na reserva: o que o preço cobra a mais para repor o caixa não
    /// vira salário, senão os dois se empurram. Nulo onde esta regra não vale (a oficina de dono, ou <see cref="CommonFarmRules.PriceRecoversRaises"/>).</summary>
    public static bool? CanRaiseAboveTable(WorldState world, Workplace farm) =>
        RulesFor(world, farm) is { PriceRecoversRaises: false } ? CashGap(world, farm) <= 0 : null;

    /// <summary>O preço do grão que paga a folha; nulo fora da regra ou sem gente.</summary>
    public static long? CostPrice(WorldState world, Workplace farm)
    {
        if (RulesFor(world, farm) is not { } rules || farm.Employees.Count == 0) return null;
        long residents = 0, hands = 0;
        var households = world.Households;
        for (int i = 0; i < households.Count; i++) // por índice: a conta é de todo dia, sem enumerador alocado
            if (households[i].City == farm.City) residents += households[i].Members.Count;
        var places = world.Workplaces;
        for (int i = 0; i < places.Count; i++)
            if (places[i].City == farm.City && places[i].LocationType.Id == farm.LocationType.Id) hands += places[i].Employees.Count;
        if (residents <= 0 || hands <= 0) return null;
        double cost = hands * (double)WageOf(world, farm) * world.Calendar.MonthsPerYear;
        if (world.EconomyCatalog.Recipes.TryGetValue(farm.LocationType.Id, out var recipe) && recipe.Tool is { } tool)
            cost += hands * tool.WearPerWorkerYear * ToolPrice(world, farm, new ResourceType(tool.ResourceId));
        double gap = CashGap(world, farm);
        double price = cost / (residents * (double)Math.Max(1, world.AgricultureRules.HandKeepPerYear));
        // o que a fazenda paga acima da tabela sai do caixa dela, não do pão: aí o preço cobre a folha da tabela e não repõe o caixa
        if (gap > 0 && !rules.PriceRecoversRaises && WageMarket.PmOf(world, farm) > 1000) return (long)Math.Ceiling(price);
        price *= 1 + rules.PriceRecovery * gap;
        return (long)(gap > 0 ? Math.Ceiling(price) : Math.Floor(price)); // moeda inteira: a falta arredonda para cima, a sobra para baixo
    }

    private static long ToolPrice(WorldState world, Workplace farm, ResourceType tool)
    {
        long best = 0;
        var places = world.Workplaces;
        for (int i = 0; i < places.Count; i++)
            if (places[i].City == farm.City && places[i].Prices.TryGetValue(tool, out long p) && (best == 0 || p < best)) best = p;
        return best;
    }

    /// <summary>Quanto do salário líquido de cada um vai em grão neste mês (moeda ao preço da venda), sem mexer em nada ainda. A despensa da
    /// casa limita (não se paga grão que apodrece) e o celeiro também: só sai o que passa do que a cidade come até a colheita
    /// (<see cref="CropSystem.BarnSurplus"/>), então na carestia ninguém recebe em grão o que falta à ração dos outros.</summary>
    public static long[]? PlanKind(WorldState world, Workplace farm, List<(Npc Npc, Domain.Shared.Money Wage)> due)
    {
        if (RulesFor(world, farm) is not { KindShareMax: > 0 } rules || due.Count == 0) return null;
        double share = rules.KindShareMax * Math.Max(0, CashGap(world, farm));
        if (share <= 0 || world.FindCropAt(farm.Location) is not { Barn: > 0 } field) return null;
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        long price = Math.Max(1, farm.Prices.GetValueOrDefault(food, 1));
        long perMember = rules.KindPantryPerMember;
        long barn = Math.Min(field.Barn, CropSystem.BarnSurplus(world, farm, field));
        if (barn <= 0) return null;
        var room = new Dictionary<Domain.Shared.HouseholdId, long>();
        var kind = new long[due.Count];
        for (int i = 0; i < due.Count; i++)
        {
            if (due[i].Npc.Household is not { } id || world.FindHousehold(id) is not { } home) continue;
            long free = room.TryGetValue(id, out long r) ? r : Math.Max(0, home.Members.Count * perMember - home.Stock.GetValueOrDefault(food));
            double keep = 1 - Math.Clamp(world.EconomyRules.WageTaxRate, 0, 1);
            long units = Math.Min(Math.Min(free, barn), (long)Math.Floor(due[i].Wage.Amount * keep * share / price));
            room[id] = free - Math.Max(0, units);
            if (units <= 0) continue;
            barn -= units;
            kind[i] = units * price;
        }
        return kind;
    }

    /// <summary>Entrega o grão combinado: sai do celeiro, entra na despensa. Devolve a moeda que ele vale.</summary>
    public static long PayKind(WorldState world, Workplace farm, Npc npc, long coin)
    {
        if (coin <= 0 || world.FindCropAt(farm.Location) is not { } field || npc.Household is not { } id || world.FindHousehold(id) is not { } home) return 0;
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        long price = Math.Max(1, farm.Prices.GetValueOrDefault(food, 1));
        long units = field.TakeBarn(coin / price);
        home.Deposit(food, units);
        world.PurchaseTally.WageKindUnits += units;
        return units * price;
    }
}
