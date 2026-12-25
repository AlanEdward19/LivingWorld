using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Production;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Hearth;

/// <summary>Quem faz a lenha, a fibra e a luz das casas (#189), por encomenda da cidade: o lenheiro corta o que falta às casas até onde a
/// mata dá; a fazenda separa a fibra e o sebo que elas pedem.</summary>
public static class HearthWorkshop
{
    /// <summary>A lenha é feita por encomenda (como a ferramenta do ferreiro).</summary>
    public static bool IsFuel(WorldState world, int resourceId) => world.HearthRules is { } rules && rules.FuelResourceId == resourceId;

    /// <summary>O pátio de lenha: serviço de inverno de quem vive da terra, não um ofício que sustenta casa nova.</summary>
    public static bool IsYard(WorldState world, Workplace workplace) => world.HearthRules is { } rules && workplace.LocationType.Id == rules.Yard.LocationTypeId;

    /// <summary>A encomenda de lenha com que a cidade conta nesta estação: a que decide quantos lenheiros há (o corte segue a de hoje).</summary>
    public static long OrderBook(WorldState world, CityId city) => (world.Hearth?.City(city.Value)?.SeasonOrderMilli ?? 0) / 1000;

    /// <summary>Corta até a encomenda e até o que a mata tem em pé; devolve as unidades cortadas.</summary>
    internal static long Cut(WorldState world, CityId city, long capable)
    {
        if (world.HearthRules is not { } rules || world.Hearth is not { } ledger || ledger.City(city.Value) is not { } woods) return 0;
        long cut = HearthSetup.TakeFromWoods(world, rules, ledger, city, Math.Min(capable, woods.OrderUnits));
        woods.OrderUnits -= cut;
        return cut;
    }

    /// <summary>A procura de lenha da região do lenheiro para o preço: o que as casas da cidade queimam no tempo do estoque que procuram ter.</summary>
    internal static double DemandAt(WorldState world, Workplace yard) =>
        world.Hearth!.City(yard.City.Value) is { } woods ? woods.DailyNeedMilli / 1000.0 * world.HearthRules!.StoreDays / 2 : 0;

    /// <summary>As casas da cidade encomendaram algo que este local separa. Sem encomenda nem se conta quem está lá.</summary>
    internal static bool HasByproductOrder(WorldState world, Workplace workplace) =>
        world.HearthRules is { } rules && world.Hearth!.City(workplace.City.Value) is { } woods
        && ((workplace.LocationType.Id == rules.Fibre.LocationTypeId && woods.FibreOrderUnits > 0)
            || (workplace.LocationType.Id == rules.Lamp.LocationTypeId && woods.LampOrderUnits > 0));

    /// <summary>O subproduto do dia na fazenda (fibra, sebo): só o que as casas encomendaram, até o que a gente presente separa.</summary>
    internal static void Byproducts(WorldState world, TickContext ctx, Workplace workplace, int workers)
    {
        if (workers <= 0 || world.HearthRules is not { } rules || world.Hearth!.City(workplace.City.Value) is not { } woods) return;
        if (workplace.LocationType.Id == rules.Fibre.LocationTypeId && woods.FibreOrderUnits > 0)
            woods.FibreOrderUnits -= Make(world, ctx, workplace, rules.FibreResourceId, workers * rules.Fibre.UnitsPerWorkerDay, woods.FibreOrderUnits);
        if (workplace.LocationType.Id == rules.Lamp.LocationTypeId && woods.LampOrderUnits > 0)
            woods.LampOrderUnits -= Make(world, ctx, workplace, rules.LampResourceId, workers * rules.Lamp.UnitsPerWorkerDay, woods.LampOrderUnits);
    }

    private static long Make(WorldState world, TickContext ctx, Workplace workplace, int resourceId, double capable, long ordered)
    {
        long made = Math.Min(ordered, CropSystem.RoundStochastic(capable, ctx, "hearth-byproduct", workplace.Id.Value * 64 + resourceId, ctx.CurrentTick));
        if (made <= 0) return 0;
        var resource = new ResourceType(resourceId);
        world.RecordResourceProduced(resource, made);
        workplace.Deposit(resource, made, world.EconomyRules);
        return made;
    }

    /// <summary>A sobra do pátio sem dono, já fora do caixa e paga a cota dos sócios, dividida por igual entre a turma do mês (o resto da conta volta ao caixa): a mata é de todos e quem corta
    /// vende por conta própria. Se fosse para o tesouro, como na oficina da cidade, a lenha virava um imposto: tirava ~9.000 moedas por ano das casas, e a
    /// cidade chegou a guardar um terço da moeda da vila. Falso quando não é um pátio ou não há turma: aí segue o caminho das outras.</summary>
    internal static bool PayCrew(WorldState world, Workplace workplace, long surplus)
    {
        if (workplace.Owner is not null || !IsYard(world, workplace)) return false;
        var crew = new List<LivingWorld.Domain.Population.Npc>();
        foreach (var id in workplace.Employees)
            if (world.FindNpc(id) is { IsAlive: true } npc) crew.Add(npc);
        if (crew.Count == 0) return false;
        long share = surplus / crew.Count;
        if (surplus > share * crew.Count) workplace.CreditTreasury(new Money(surplus - share * crew.Count));
        if (share > 0) foreach (var npc in crew) npc.CreditWallet(new Money(share));
        return true;
    }
}
