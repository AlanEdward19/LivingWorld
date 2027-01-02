using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Economy.Production;

/// <summary>Ferramenta de ofício (AD-144): o rendimento do trabalho cai sem ela, cada dia trabalhado a gasta, e quem a faz
/// trabalha por encomenda. Ofício sem <see cref="ProductionRecipe.Tool"/> não passa por aqui (fator 1, nada se gasta).</summary>
internal static class ToolMechanic
{
    public static double OutputFactor(Workplace workplace, ProductionRecipe recipe, int workers) =>
        recipe.Tool is { } tool ? tool.OutputFactor(workplace.Stock.GetValueOrDefault(new ResourceType(tool.ResourceId)), workers) : 1.0;

    /// <summary>Fator do local pelo catálogo (a lavoura usa a ferramenta da receita da fazenda).</summary>
    public static double OutputFactor(WorldState world, Workplace workplace, int workers) =>
        world.EconomyCatalog.Recipes.TryGetValue(workplace.LocationType.Id, out var recipe) ? OutputFactor(workplace, recipe, workers) : 1.0;

    /// <summary>Desgaste de um dia de trabalho: <see cref="ToolUse.WearPerWorkerYear"/> ÷ dias do ano por trabalhador presente,
    /// arredondado sem viés por sorteio próprio. A ferramenta gasta sai do mundo (consumida), como a comida comida.</summary>
    public static void Wear(WorldState world, TickContext ctx, Workplace workplace, ProductionRecipe recipe, int workers)
    {
        if (recipe.Tool is not { } tool || workers <= 0 || tool.WearPerWorkerYear <= 0) return;
        var resource = new ResourceType(tool.ResourceId);
        long stock = workplace.Stock.GetValueOrDefault(resource);
        if (stock <= 0) return;

        var calendar = world.CurrentDate.Calendar;
        double expected = workers * tool.WearPerWorkerYear / (calendar.DaysPerMonth * calendar.MonthsPerYear);
        long worn = Math.Min(stock, CropSystem.RoundStochastic(expected, ctx, "tool-wear", workplace.Id.Value, ctx.CurrentTick));
        if (worn <= 0 || !workplace.Withdraw(resource, worn).IsSuccess) return;
        world.RecordResourceConsumed(resource, worn);
    }

    /// <summary>Encomendas da cidade para uma ferramenta: o que falta no jogo de cada cliente mais um mês do desgaste dele. É o
    /// estoque que o artesão mantém pronto; além disso ele não faz (não há comprador).</summary>
    public static long OrderBook(WorldState world, CityId city, int resourceId)
    {
        if (LivingWorld.Simulation.Hearth.HearthWorkshop.IsFuel(world, resourceId)) return LivingWorld.Simulation.Hearth.HearthWorkshop.OrderBook(world, city); // #189
        long book = 0;
        var workplaces = world.Workplaces;
        for (int i = 0; i < workplaces.Count; i++) // por índice: sem enumerador alocado (chamado em cada avaliação de emprego)
        {
            var workplace = workplaces[i];
            if (workplace.City != city || !world.EconomyCatalog.Recipes.TryGetValue(workplace.LocationType.Id, out var recipe)) continue;
            if (recipe.Tool is not { } tool || tool.ResourceId != resourceId) continue;
            int workers = workplace.Employees.Count;
            book += Math.Max(0, tool.KitFor(workers) - workplace.Stock.GetValueOrDefault(new ResourceType(resourceId)))
                + (long)Math.Ceiling(workers * tool.WearPerWorkerYear / world.CurrentDate.Calendar.MonthsPerYear);
        }

        return book + LivingWorld.Simulation.Economy.Circulation.HomeWaresSystem.OrdersOf(world, city, resourceId) // #168: as casas também encomendam
            + LivingWorld.Simulation.Cities.Works.Felling.Orders(world, city, resourceId); // #205: e quem corta na mata sem ela
    }

    /// <summary>O artesão por encomenda só toma mais uma mão se a encomenda do dia passa do que a lotação atual faz (AD-144). O
    /// mestre não contrata quarenta ferreiros para o desgaste de semanas que um faz num dia; local que não faz ferramenta: sim.</summary>
    public static bool NeedsHands(WorldState world, Workplace workplace)
    {
        if (!world.EconomyCatalog.Recipes.TryGetValue(workplace.LocationType.Id, out var recipe)) return true;
        if (recipe.Mine is not null && LivingWorld.Simulation.Economy.Mining.MineWorks.IsSpent(world, workplace)) return false; // #308: mina esgotada
        bool makesTools = false;
        foreach (var (resourceId, perWorker) in recipe.Outputs)
        {
            if (!IsMadeToOrder(world, resourceId) || perWorker <= 0) continue;
            makesTools = true;
            double dailyOrders = (double)OrderBook(world, workplace.City, resourceId) / world.CurrentDate.Calendar.DaysPerMonth;
            if (dailyOrders > WorkingHands(world, workplace) * perWorker) return true;
        }

        return !makesTools;
    }

    /// <summary>Quem da folha ainda trabalha (o adulto e, com #151, o idoso cujo corpo dá): o velho continua empregado mas não vai à oficina pela rotina. Contá-lo
    /// como mão fazia a forja de um ferreiro idoso não produzir nem contratar por décadas, e a fazenda ficava sem ferramenta.</summary>
    public static int WorkingHands(WorldState world, Workplace workplace)
    {
        int hands = 0;
        var employees = workplace.Employees;
        for (int i = 0; i < employees.Count; i++)
            if (world.FindNpc(employees[i]) is { IsAlive: true } npc
                && LivingWorld.Simulation.Population.Family.HouseholdCare.HasShift(world, npc, world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate))))
                hands++;
        return hands;
    }

    /// <summary>A receita faz alguma ferramenta (trabalho por encomenda).</summary>
    public static bool MakesToOrder(WorldState world, ProductionRecipe recipe)
    {
        foreach (var resourceId in recipe.Outputs.Keys)
            if (IsMadeToOrder(world, resourceId)) return true;
        return false;
    }

    /// <summary>Feito por encomenda da cidade: a ferramenta de um ofício (AD-144) e a lenha das casas (#189).</summary>
    public static bool IsMadeToOrder(WorldState world, int resourceId) =>
        world.EconomyCatalog.IsTool(resourceId) || LivingWorld.Simulation.Hearth.HearthWorkshop.IsFuel(world, resourceId);

    /// <summary>Os adultos vivos da folha, em ordem de id.</summary>
    public static IReadOnlyList<LivingWorld.Domain.Population.Npc> Hands(WorldState world, Workplace workplace)
    {
        var employees = workplace.Employees;
        var hands = new List<LivingWorld.Domain.Population.Npc>(employees.Count);
        for (int i = 0; i < employees.Count; i++)
            if (world.FindNpc(employees[i]) is { IsAlive: true } npc
                && LivingWorld.Simulation.Population.Family.HouseholdCare.HasShift(world, npc, world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate))))
                hands.Add(npc);
        hands.Sort(static (a, b) => a.Id.Value.CompareTo(b.Id.Value));
        return hands;
    }
}
