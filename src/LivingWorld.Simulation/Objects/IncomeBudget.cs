using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Objects;

/// <summary>#350 (AD-309): o orçamento da casa até a próxima renda, a mesma conta para o NPC e para o jogador. Antes, a aposentada que mora só (Dona Lúcia) guardava para os desejos só as contas
/// da semana e uma folga, e no balcão, sem dinheiro para a lista inteira do fresco, trazia só arroz e feijão. Agora: (1) a reserva dos desejos conta a comida que a casa ainda vai comprar até a próxima
/// renda (<see cref="SpendingReserve"/>, a mesma da roupa nova; dado <c>DayPlan.goals.income</c>) e, para quem vive de renda fixa, as contas até o próximo pagamento e a poupança pesada pelos traços e pela idade; (2) no balcão,
/// o dinheiro que precisa durar até a renda decide a sacola (<see cref="Shortfall.AtCounter"/>, dado <c>Shopping.shortfall.untilIncome</c>).</summary>
public static class IncomeBudget
{
    private static long DayMs(WorldState world) => world.Calendar.HoursPerDay * (long)WorldMillis.PerHour;

    /// <summary>A renda fixa da casa em cada pagamento: a soma das aposentadorias de quem tem a idade, se ninguém da casa trabalha (o livro de carreiras ou o vínculo do mundo). 0: não vive de renda fixa.</summary>
    public static long FixedIncome(WorldState world, Household household)
    {
        if (CareerWork.CatalogOf(world) is not { Pension: { } p }) return 0;
        long sum = 0;
        foreach (var id in household.Members)
        {
            if (world.FindNpc(id) is not { IsAlive: true } m) continue;
            if (world.Careers?.JobOf(m.Id.Value) is not null || m.Employer is not null) return 0;
            if (m.AgeYears(world.CurrentDate) >= p.MinAgeYears) sum += p.Amount;
        }

        return sum;
    }

    /// <summary>As unidades de comida que a casa ainda compra antes da renda que chega em <paramref name="incomeDays"/> dias: o que come até lá mais a linha da compra grande (abaixo dela a casa vai ao
    /// mercado) e <paramref name="extraDays"/>, menos o que tem em casa. Sem <paramref name="line"/> (#297, <c>untilIncome.lean</c>): só o que come até lá e <paramref name="extraDays"/>.</summary>
    public static double FoodUntil(WorldState world, GroceryRules g, Household household, double incomeDays, double extraDays, long nowMs, bool line = true)
    {
        double perDay = Groceries.PerDay(g, household);
        return Math.Max(0, (incomeDays + (line ? g.Big.BelowDays : 0) + extraDays) * perDay - Groceries.DaysOf(world, g, household, nowMs) * perDay);
    }

    /// <summary>As contas da casa que vencem antes da renda (a aberta, com a multa, e a que o livro ainda emite, pelo valor fixo mais o uso medido): a renda não chega a tempo de pagá-las. Sem renda à
    /// vista, todas as abertas e as próximas.</summary>
    public static long BillsBefore(WorldState world, Household household, double? incomeDays, long nowMs)
    {
        if (world.Careers is not { Bills.Count: > 0 } books || CareerWork.CatalogOf(world) is not { } catalog) return 0;
        long dayMs = DayMs(world);
        long until = incomeDays is { } d ? nowMs + (long)(d * dayMs) : long.MaxValue;
        double sum = 0;
        foreach (var state in books.Bills)
        {
            if (state.Household != household.Id.Value || catalog.FindBill(state.Bill) is not { } def) continue;
            if (state.Open > 0) { if (state.DueMs <= until) sum += state.Open + state.Fee; }
            else if ((state.NextIssueDay + def.DueDays) * dayMs + catalog.Rules.BillHour * (long)WorldMillis.PerHour <= until) sum += def.Fixed + state.Usage * def.PerHour;
        }

        return (long)Math.Ceiling(sum);
    }

    /// <summary>A reserva dos desejos (<see cref="HomePlan.Goals"/>) e da roupa nova (<c>Wardrobe.Shop</c>): a da casa (<see cref="HomePlan.ReserveOf"/>), mais, com <c>goals.income</c>, a comida que a casa ainda compra até a próxima renda
    /// (ao preço do fresco do mercado) e, para quem vive de renda fixa, as contas até o próximo pagamento e a poupança de <c>fixedKeep</c> da renda, pesada pelos traços e pela idade de quem decide.</summary>
    public static long SpendingReserve(WorldState world, Npc npc, PlanGoals goals, long nowMs)
    {
        if (goals.Income is not { } income || npc.Household is not { } hid || world.FindHousehold(hid) is not { } household) return HomePlan.ReserveOf(world, npc, goals, nowMs);
        double? days = Shortfall.IncomeInDays(world, household, nowMs);
        long fixedIncome = FixedIncome(world, household);
        int ahead = fixedIncome > 0 && days is { } d ? Math.Max(goals.BillsAheadDays, (int)Math.Ceiling(d)) : goals.BillsAheadDays;
        double reserve = HomePlan.ReserveOf(world, npc, goals, nowMs, ahead);
        if (income.FoodShare > 0 && days is { } until && Groceries.RulesOf(world)?.Groceries is { } g)
            reserve += income.FoodShare * FoodUntil(world, g, household, until, 0, nowMs) * Groceries.FreshPrice(world, g);
        if (fixedIncome > 0 && income.FixedKeep > 0)
        {
            double weight = 1;
            if (income.FixedTraits is { } traits)
                foreach (var (trait, w) in traits) weight += w * (SocialInteractions.Trait(npc.Personality, trait) - 50) / 50.0;
            if (CareerWork.CatalogOf(world)?.Pension is { } p) weight += income.FixedPerYear * Math.Max(0, npc.AgeYears(world.CurrentDate) - p.MinAgeYears);
            reserve += income.FixedKeep * fixedIncome * Math.Max(0, weight);
        }

        return (long)Math.Ceiling(reserve);
    }
}
