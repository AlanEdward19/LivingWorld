using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Production;

namespace LivingWorld.Simulation.Economy.Labor;

/// <summary>#170: quanto a oficina paga. A tabela do cenário é a referência; a oficina paga <see cref="Workplace.WagePm"/> milésimos dela e
/// reparte a folha pela habilidade e pelo gosto de cada um. Sem <see cref="ReactiveRules.Wage"/>, a tabela.</summary>
internal static class WageMarket
{
    public static int PmOf(WorldState world, Workplace workplace) => world.EconomyRules.Reactive?.Wage is null ? 1000 : workplace.WagePm;

    /// <summary>O salário do mês que <paramref name="npc"/> ganha onde trabalha (0 sem emprego ou sem salário na tabela).</summary>
    public static long MonthlyOf(WorldState world, Npc npc)
    {
        if (!world.EconomyRules.WageByProfession.TryGetValue(npc.Profession.Id, out long wage)) return 0;
        if (world.EconomyRules.Reactive?.Wage is null || npc.Employer is not { } id || world.FindWorkplace(id) is not { } place) return wage;
        return (long)Math.Round(wage * (place.WagePm / 1000.0) * place.WageShareOf(npc.Id));
    }

    /// <summary>Parte de cada um na folha, em volta de 1 (a média ponderada é 1, então a folha total não muda): o rendimento dele
    /// (habilidade × gosto) sobre o rendimento médio da oficina.</summary>
    public static void Reshare(WorldState world, SkillsRules skills, WageRules rules, Workplace workplace, List<(Npc Npc, double Yield)> buffer)
    {
        buffer.Clear();
        double total = 0;
        foreach (var id in workplace.Employees)
        {
            if (world.FindNpc(id) is not { IsAlive: true } npc || !world.EconomyRules.WageByProfession.ContainsKey(npc.Profession.Id)) continue;
            double yield = YieldOf(skills, npc);
            buffer.Add((npc, yield));
            total += yield;
        }
        workplace.ClearWageShares();
        if (buffer.Count < 2 || total <= 0) return;
        double mean = total / buffer.Count;
        foreach (var (npc, yield) in buffer) workplace.SetWageShare(npc.Id, 1 + rules.SkillSpread * (yield / mean - 1));
    }

    /// <summary>O que a pessoa rende no ofício dela: a mesma conta com que ela pesa o emprego (habilidade × gosto).</summary>
    public static double YieldOf(SkillsRules skills, Npc npc)
    {
        double skill = skills.SkillByProfession.TryGetValue(npc.Profession.Id, out var type) ? 1.0 + npc.Skills.Get(type) / skills.Cap : 1.0;
        return skill * LivingWorld.Simulation.Population.Skills.VocationMechanic.JobValueFit(skills, npc, npc.Profession);
    }

    /// <summary>O salário pretendido no mês que vem, em milésimos da tabela. Falta gente = há vaga que a encomenda ou a terra pede e ninguém
    /// do ofício está sem emprego; aí sobe enquanto a mão a mais render mais do que custa e a venda da oficina pagar a folha (a margem).
    /// Sobra gente, a venda não paga a folha ou o caixa não cobre três meses: cede devagar.</summary>
    public static int Next(WorldState world, WageRules rules, Workplace workplace, long tableWage, int idle, long payroll)
    {
        int pm = workplace.WagePm;
        bool wantsHands = workplace.Employees.Count < workplace.MaxVacancies && !workplace.PayrollFailed
            && ToolMechanic.NeedsHands(world, workplace) && CropSystem.LandNeedsHands(world, workplace);
        int hands = Math.Max(1, workplace.Employees.Count);
        double affordable = MonthlySales(world, workplace) * (1 - rules.OwnerMargin) / Math.Max(1.0, hands * (double)tableWage) * 1000;
        bool canPay = workplace.Treasury.Amount >= payroll * 3 && affordable >= pm;
        var aboveTable = Circulation.CommonFarm.CanRaiseAboveTable(world, workplace); // #168: acima da tabela, a fazenda comum paga do que sobra no caixa
        if (aboveTable == true) (canPay, affordable) = (true, double.MaxValue);
        else if (aboveTable == false && pm > 1000) canPay = false;
        if (wantsHands && idle == 0 && canPay)
        {
            double worth = Math.Min(affordable, MonthlyWorthOfAnotherHand(world, workplace) / Math.Max(1.0, tableWage) * 1000);
            if (worth > pm) pm += (int)Math.Min(rules.RaisePm, Math.Ceiling(worth - pm));
            if (aboveTable == false) pm = Math.Min(pm, 1000);
        }
        else if (idle >= Math.Max(1, Math.Ceiling(hands * rules.IdleShare)) || !canPay) pm -= rules.CutPm;
        return Math.Clamp(pm, rules.FloorPm, rules.CeilingPm);
    }

    /// <summary>Em quantos meses a fila de encomendas se entrega.</summary>
    private const double BacklogMonths = 3;

    /// <summary>A encomenda da cidade que o estoque das oficinas do ramo não cobre.</summary>
    private static double Backlog(WorldState world, Workplace shop, int resourceId)
    {
        long ready = 0;
        foreach (var other in world.Workplaces)
            if (other.City == shop.City && other.LocationType.Id == shop.LocationType.Id) ready += other.Stock.GetValueOrDefault(new ResourceType(resourceId));
        return Math.Max(0, ToolMechanic.OrderBook(world, shop.City, resourceId) - ready);
    }

    /// <summary>O que a oficina vende num mês comum ao preço de hoje: a comida que a cidade come ou o desgaste da ferramenta dos clientes,
    /// mais a fila de encomendas, repartidos entre as oficinas iguais da cidade.</summary>
    internal static double MonthlySales(WorldState world, Workplace shop)
    {
        if (!world.EconomyCatalog.Recipes.TryGetValue(shop.LocationType.Id, out var recipe)) return 0;
        int peers = 0;
        foreach (var other in world.Workplaces)
            if (other.City == shop.City && other.LocationType.Id == shop.LocationType.Id && !other.Closed) peers++;
        double sales = 0;
        foreach (var resourceId in recipe.Outputs.Keys)
        {
            if (!shop.Prices.TryGetValue(new ResourceType(resourceId), out long price)) continue;
            double units = 0;
            if (world.EconomyCatalog.IsTool(resourceId)) units = LivingWorld.Simulation.Economy.Market.CraftPricing.MonthlyOrders(world, shop, resourceId) + Backlog(world, shop, resourceId) / BacklogMonths;
            else if (resourceId == world.EconomyRules.FoodResourceId)
            {
                long residents = 0;
                foreach (var household in world.Households)
                    if (household.City == shop.City) residents += household.Members.Count;
                units = residents * (double)world.AgricultureRules.HandKeepPerYear / world.Calendar.MonthsPerYear;
            }
            sales += units * price / Math.Max(1, peers);
        }
        return sales;
    }

    /// <summary>O que mais uma mão rende por mês ao preço de venda da oficina: na lavoura, o grão a mais do ano (AD-191); no que se faz por
    /// encomenda, a encomenda que o quadro de hoje não cobre.</summary>
    private static double MonthlyWorthOfAnotherHand(WorldState world, Workplace workplace)
    {
        double day = LaborValueIndex.BuildForTick(world).ValueOf(workplace);
        return day * world.Calendar.DaysPerMonth;
    }
}
