using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Labor;
using LivingWorld.Simulation.Economy.Production;

namespace LivingWorld.Simulation.Economy.Market;

/// <summary>#170: preço que reage. O que se faz por encomenda (<see cref="CraftPriceRules"/>) segue o custo, a fila e o concorrente, uma vez
/// por semana; e a venda de comida guarda o preço de costume (<see cref="FoodDemandRules"/>), contra o qual a casa mede se está caro.</summary>
internal static class CraftPricing
{
    private const int DaysPerWeek = 7;

    /// <summary>O preço novo do que esta oficina faz por encomenda; nulo se não é dia, não é oficina disso ou a regra está desligada.</summary>
    public static long? PriceOf(WorldState world, Workplace shop, ResourceType resource, long current)
    {
        if (world.EconomyRules.Reactive?.CraftPrice is not { } rules || shop.Closed || !world.EconomyCatalog.IsTool(resource.Id)) return null;
        if (!world.EconomyCatalog.Recipes.TryGetValue(shop.LocationType.Id, out var recipe) || !recipe.Outputs.ContainsKey(resource.Id)) return null;
        long day = world.CurrentDate.TotalHours / world.Calendar.HoursPerDay;
        if ((day + shop.Id.Value) % DaysPerWeek != 0) return null;

        int makers = 0;
        long cheapest = long.MaxValue;
        foreach (var other in world.Workplaces)
        {
            if (other.City != shop.City || other.Closed || other.LocationType.Id != shop.LocationType.Id) continue;
            makers++;
            if (other.Id != shop.Id && other.Stock.GetValueOrDefault(resource) > 0 && other.Prices.TryGetValue(resource, out long p)) cheapest = Math.Min(cheapest, p);
        }
        double monthly = MonthlyOrders(world, shop, resource.Id) / Math.Max(1, makers);
        long payroll = 0;
        foreach (var (_, wage) in Payroll.Due(world, shop)) payroll += wage.Amount;
        if (payroll == 0 || monthly <= 0) return null; // ninguém trabalha ou ninguém compra: o preço fica
        double cost = payroll / monthly;
        long orders = ToolMechanic.OrderBook(world, shop.City, resource.Id);
        double uncovered = orders <= 0 ? 0 : Math.Clamp(1 - shop.Stock.GetValueOrDefault(resource) * (double)makers / orders, 0, 1);
        double target = cost * (1 + rules.Margin) * (1 + (rules.ScarcityMax - 1) * uncovered);
        if (cheapest != long.MaxValue) target = Math.Max(cost, Math.Min(target, cheapest * (1 - rules.Undercut)));

        double next = current + (target - current) * rules.MovePerWeek;
        long price = target > current ? (long)Math.Ceiling(next) : (long)Math.Floor(next); // moeda inteira: sempre anda na direção
        if ((target > current && price > target) || (target < current && price < target)) price = (long)Math.Round(target);
        return Math.Clamp(price, world.EconomyRules.PriceFloor.GetValueOrDefault(resource.Id, 1), world.EconomyRules.PriceCeiling.GetValueOrDefault(resource.Id, long.MaxValue));
    }

    /// <summary>O que os clientes da cidade gastam por mês desta ferramenta (o desgaste das oficinas que a usam).</summary>
    internal static double MonthlyOrders(WorldState world, Workplace shop, int resourceId)
    {
        double wear = 0;
        foreach (var client in world.Workplaces)
            if (client.City == shop.City && world.EconomyCatalog.Recipes.TryGetValue(client.LocationType.Id, out var recipe)
                && recipe.Tool is { } tool && tool.ResourceId == resourceId)
                wear += client.Employees.Count * tool.WearPerWorkerYear / world.Calendar.MonthsPerYear;
        return wear;
    }

    /// <summary>O preço de costume da comida nesta venda anda um pouco por dia na direção do preço de hoje.</summary>
    public static void RememberFoodPrice(WorldState world, Workplace market, long price)
    {
        if (world.EconomyRules.Reactive?.FoodDemand is not { } rules || price <= 0) return;
        double usual = market.UsualFoodPrice <= 0 ? price : market.UsualFoodPrice;
        market.SetUsualFoodPrice(usual + (price - usual) / rules.UsualDays);
    }

    /// <summary>A parte da compra de sempre que a casa leva a este preço (1 no preço de costume ou abaixo dele).</summary>
    public static double DemandShare(WorldState world, Workplace market, long price)
    {
        if (world.EconomyRules.Reactive?.FoodDemand is not { } rules || market.UsualFoodPrice <= 0 || price <= market.UsualFoodPrice) return 1;
        return Math.Max(rules.MinShare, DeterministicMath.Exp(rules.Elasticity * DeterministicMath.Log(market.UsualFoodPrice / price)));
    }
}
