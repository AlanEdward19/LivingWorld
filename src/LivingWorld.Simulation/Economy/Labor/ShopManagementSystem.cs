using LivingWorld.Domain.Economy;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Economy.Production;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Economy.Labor;

/// <summary>#170: a decisão do mês de quem toca a oficina, antes do giro e da folha: solta a mão que a encomenda não paga há
/// <see cref="LayoffRules.SlackMonths"/> meses e acerta o salário. Consumidores: a folha (<see cref="WagePaymentSystem"/>), a escolha de
/// emprego e o jornal da obra, que comparam o que se paga (<see cref="WageMarket"/>), e quem ficou sem emprego.</summary>
[LivingCapability("SHOP_MANAGEMENT", Events = [WorldEventKind.WageChanged], Consumers = ["timeline.wages", "inspector.employment", "economy.labor-allocation"])]
[RunsAfter(typeof(MarketPricingSystem))]
public sealed class ShopManagementSystem(SkillsRules skills) : ISimulationSystem
{
    public const string SystemName = "economy-shop-management";

    /// <summary>O motivo no evento de demissão (terceiro campo).</summary>
    public const string ShrunkMotive = "encomenda-caiu";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Monthly;

    private readonly List<(Npc Npc, double Yield)> _yields = [];

    public void Tick(WorldState world, TickContext ctx)
    {
        if (!world.EconomyRules.Enabled || world.EconomyRules.Reactive is not { } rules || (rules.Wage is null && rules.Layoff is null)) return;
        var idle = rules.Wage is null ? null : IdleByCityAndType(world);
        foreach (var shop in world.Workplaces.OrderBy(w => w.Id.Value))
        {
            if (shop.Closed || (shop.Owner is { } boss && world.FindNpc(boss) is { IsAlive: true, ControllerId: not null })) continue; // a oficina de quem um jogador conduz: ele decide
            if (rules.Layoff is { } layoff) LetGoIdleHands(world, ctx, layoff, shop);
            if (rules.Wage is not { } wage || LaborValueIndex.BuildForTick(world).ProfessionAt(shop.LocationType.Id) is not { } profession
                || !world.EconomyRules.WageByProfession.TryGetValue(profession, out long table) || table <= 0) continue;
            long payroll = Payroll.Total(world, shop);
            int before = shop.WagePm;
            int after = WageMarket.Next(world, wage, shop, table, idle!.GetValueOrDefault((shop.City, shop.LocationType.Id)), payroll);
            shop.SetWagePm(after);
            // só a passagem por um décimo da tabela vira notícia: o acerto de cada mês é rotina
            if (after / 100 != before / 100)
                ctx.LogEvent(WorldEventKind.WageChanged, $"{shop.Id.Value}|{profession}|{before}|{after}", sourceSystem: SystemName);
            WageMarket.Reshare(world, world.SkillsFor(skills), wage, shop, _yields);
        }
    }

    /// <summary>Gente em idade de ofício sem emprego, por cidade e pelo tipo de oficina em que o ofício dela trabalha.</summary>
    internal static Dictionary<(CityId, int), int> IdleByCityAndType(WorldState world)
    {
        var idle = new Dictionary<(CityId, int), int>();
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.Employer is not null) continue;
            var trade = Population.Trades.TradeWork.Sustains(world, npc) ? npc.Profession : Population.Trades.TradeWork.PlacedTradeOf(world, npc); // #96: o pedreiro sem obra procura pelo ofício que tinha
            if (!world.EconomyCatalog.LocationTypeByProfession.TryGetValue(trade.Id, out int type)) continue;
            int age = npc.AgeYears(world.CurrentDate);
            if (world.LifeStageRules.LifeStageOf(age) != LifeStage.Adult || !world.PopulationRules.IsTradeAge(age)) continue;
            idle[(npc.City, type)] = idle.GetValueOrDefault((npc.City, type)) + 1;
        }
        return idle;
    }

    /// <summary>Quantas mãos a encomenda da cidade ocupa nesta oficina, no mínimo uma: a parte dela do livro de encomendas do mês sobre o que
    /// uma mão faz. Nulo na oficina que não trabalha por encomenda (a terra tem a regra dela, AD-149).</summary>
    internal static int? HandsTheOrdersPay(WorldState world, Workplace shop)
    {
        if (!world.EconomyCatalog.Recipes.TryGetValue(shop.LocationType.Id, out var recipe) || !ToolMechanic.MakesToOrder(world, recipe)) return null;
        int makers = 0;
        foreach (var other in world.Workplaces)
            if (other.City == shop.City && other.LocationType.Id == shop.LocationType.Id && !other.Closed) makers++;
        double hands = 0;
        foreach (var (resourceId, perWorker) in recipe.Outputs)
            if (world.EconomyCatalog.IsTool(resourceId) && perWorker > 0)
                hands += ToolMechanic.OrderBook(world, shop.City, resourceId) / (double)Math.Max(1, makers) / (perWorker * (double)world.Calendar.DaysPerMonth);
        return Math.Max(1, (int)Math.Ceiling(hands));
    }

    private static void LetGoIdleHands(WorldState world, TickContext ctx, LayoffRules rules, Workplace shop)
    {
        if (HandsTheOrdersPay(world, shop) is not { } needed) return;
        int hands = ToolMechanic.WorkingHands(world, shop);
        if (hands <= needed)
        {
            shop.SetSlackMonths(0);
            return;
        }
        shop.SetSlackMonths(shop.SlackMonths + 1);
        if (shop.SlackMonths < rules.SlackMonths) return;
        for (int i = shop.Employees.Count - 1; i >= 0 && hands > needed; i--)
        {
            var id = shop.Employees[i];
            if (id == shop.Owner || world.FindNpc(id) is not { IsAlive: true } npc
                || world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) != LifeStage.Adult) continue;
            shop.Fire(id);
            if (npc.Employer == shop.Id) npc.Fire();
            hands--;
            ctx.LogEvent(WorldEventKind.Fired, $"{id.Value}|{shop.Id.Value}|{ShrunkMotive}", sourceSystem: SystemName);
        }
        shop.SetSlackMonths(0);
    }
}
