using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Labor;
using LivingWorld.Simulation.Economy.Production;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Economy.Circulation;

/// <summary>#168: o ferro das casas (<see cref="HomeWaresRules"/>), <c>Monthly</c>, depois da folha. A faca, a panela e a ferramenta de
/// quintal se gastam; a casa que tem moeda acima da reserva compra o que falta da oficina da cidade que faz ferramenta, e o que não havia
/// pronto fica encomendado (<see cref="CityCommons.WareOrders"/>, que a oficina soma às encomendas da fazenda). O ferro mora no estoque da
/// casa: herança, mudança e furto já o levam. A carteira
/// de quem um jogador conduz não entra: ele compra se quiser. Quem não tem as peças perde mais despensa (<see cref="SpoilageFactor"/>).</summary>
[LivingCapability("HOME_WARES", Events = [WorldEventKind.HomeWaresBought], Consumers = ["economy.production", "household.spoilage", "timeline"])]
[RunsAfter(typeof(WagePaymentSystem))]
public sealed class HomeWaresSystem : ISimulationSystem
{
    public const string SystemName = "economy-home-wares";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Monthly;

    /// <summary>O recurso das peças: a ferramenta que a oficina de ofício faz (a primeira do catálogo); nulo se ninguém faz.</summary>
    internal static ResourceType? WareOf(WorldState world)
    {
        int best = int.MaxValue;
        if (world.EconomyCatalog.Recipes is Dictionary<int, ProductionRecipe> concrete) // a decisão pergunta a toda hora: sem enumerador alocado
        {
            foreach (var recipe in concrete.Values)
                if (recipe.Tool is { } tool && tool.ResourceId < best) best = tool.ResourceId;
        }
        else
            foreach (var recipe in world.EconomyCatalog.Recipes.Values)
                if (recipe.Tool is { } tool && tool.ResourceId < best) best = tool.ResourceId;
        return best == int.MaxValue ? null : new ResourceType(best);
    }

    public void Tick(WorldState world, TickContext ctx)
    {
        if (world.EconomyRules is not { Enabled: true, Circulation.HomeWares: { } rules } || WareOf(world) is not { } ware) return;
        var calendar = world.Calendar;
        long keepPerHead = PavingDecision.DayWage(world) * rules.KeepDays;
        foreach (var city in world.ActiveCities().OrderBy(c => c.Id.Value))
        {
            var makers = world.Workplaces.Where(w => w.City == city.Id && !w.Closed && w.Prices.ContainsKey(ware) && Makes(world, w, ware))
                .OrderBy(w => w.Prices[ware]).ThenBy(w => w.Id.Value).ToList();
            long orders = 0;
            double wearDue = 0;
            foreach (var home in world.Households)
            {
                if (home.City != city.Id || home.IsEmpty || home.IsHomeless) continue;
                double kit = KitOf(world, home, rules);
                Wear(world, ctx, home, ware, kit * rules.WearPerYear / calendar.MonthsPerYear);
                wearDue += kit * rules.WearPerYear / calendar.MonthsPerYear;
                long missing = (long)Math.Ceiling(kit) - home.Stock.GetValueOrDefault(ware);
                if (missing <= 0) continue;
                long spare = PavingDecision.MeansOf(world, home.Id.Value, PavingDecision.NobodyOrdered) - keepPerHead * home.Members.Count;
                var sellers = Cities.ShopCustom.Arrange(world, home.Location, makers, w => Math.Max(1, w.Prices[ware]), missing); // #900
                missing -= Buy(world, ctx, city, sellers, home, ware, missing, ref spare);
                long price = makers.Count == 0 ? long.MaxValue : Math.Max(1, makers[0].Prices[ware]);
                if (spare >= price) orders += Math.Min(missing, spare / price);
            }
            if (orders == 0 && wearDue == 0 && city.Commons is null) continue;
            // o que já foi pedido mais um mês do desgaste das casas: é o que a oficina deixa pronto para elas
            city.OpenCommons().WareOrders = orders + (long)Math.Ceiling(wearDue);
            world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Cities));
        }
    }

    private static bool Makes(WorldState world, Workplace workplace, ResourceType ware) =>
        world.EconomyCatalog.Recipes.TryGetValue(workplace.LocationType.Id, out var recipe) && recipe.Outputs.ContainsKey(ware.Id);

    /// <summary>O jogo que a casa quer: o da casa mais o de cada adulto.</summary>
    internal static double KitOf(WorldState world, Household home, HomeWaresRules rules)
    {
        int adults = 0;
        var members = home.Members;
        for (int i = 0; i < members.Count; i++) // por índice: sem enumerador alocado
            if (world.FindNpc(members[i]) is { IsAlive: true } npc
                && world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) != LivingWorld.Domain.Population.Body.LifeStage.Child) adults++;
        return rules.KitPerHome + rules.KitPerAdult * adults;
    }

    private static void Wear(WorldState world, TickContext ctx, Household home, ResourceType ware, double expected)
    {
        long have = home.Stock.GetValueOrDefault(ware);
        if (have <= 0) return;
        long worn = Math.Min(have, CropSystem.RoundStochastic(expected, ctx, "home-wares-wear", home.Id.Value, ctx.CurrentTick));
        if (worn > 0 && home.Withdraw(ware, worn).IsSuccess) world.RecordResourceConsumed(ware, worn);
    }

    private static long Buy(WorldState world, TickContext ctx, City city, IReadOnlyList<Workplace> makers, Household home, ResourceType ware, long wanted, ref long spare)
    {
        long bought = 0;
        foreach (var shop in makers)
        {
            if (bought >= wanted) break;
            long price = Math.Max(1, shop.Prices[ware]);
            long units = Math.Min(Math.Min(wanted - bought, shop.Stock.GetValueOrDefault(ware)), spare / price);
            if (units <= 0 || !PavingDecision.PayFrom(world, ctx, city, [home.Id.Value], units * price, PavingDecision.NobodyOrdered)) continue;
            shop.Withdraw(ware, units);
            shop.CreditTreasury(new Money(units * price));
            home.Deposit(ware, units);
            spare -= units * price;
            bought += units;
            world.PurchaseTally.HomeWaresUnits += units;
            world.PurchaseTally.HomeWaresCoin += units * price;
            ctx.LogEvent(WorldEventKind.HomeWaresBought, $"{home.Id.Value}|{shop.Id.Value}|{ware.Id}|{units}|{units * price}", sourceSystem: SystemName);
        }
        return bought;
    }

    /// <summary>Encomendas das casas da cidade para este recurso (a oficina as soma às da fazenda); 0 sem a regra.</summary>
    internal static long OrdersOf(WorldState world, CityId city, int resourceId) =>
        world.EconomyRules.Circulation?.HomeWares is not null && WareOf(world)?.Id == resourceId ? world.FindCity(city)?.Commons?.WareOrders ?? 0 : 0;

    /// <summary>O que a casa tem de <paramref name="resource"/> para usar como matéria: a faca, a panela e a ferramenta em uso não se derretem
    /// para fazer outra coisa, só o que passa do jogo dela.</summary>
    internal static long SpareOf(WorldState world, Household home, ResourceType resource)
    {
        long have = home.Stock.GetValueOrDefault(resource);
        if (have <= 0 || world.EconomyRules.Circulation?.HomeWares is not { } rules || WareOf(world) is not { } ware || ware != resource) return have;
        return Math.Max(0, have - (long)Math.Ceiling(KitOf(world, home, rules)));
    }

    /// <summary>Quanto a despensa desta casa perde em relação à casa com o jogo completo (1 = igual; sem peça nenhuma, 1 +
    /// <see cref="HomeWaresRules.BareSpoilage"/>).</summary>
    internal static double SpoilageFactor(WorldState world, Household home)
    {
        if (world.EconomyRules.Circulation?.HomeWares is not { BareSpoilage: > 0 } rules || WareOf(world) is not { } ware) return 1;
        double kit = KitOf(world, home, rules);
        return kit <= 0 ? 1 : 1 + rules.BareSpoilage * Math.Clamp(1 - home.Stock.GetValueOrDefault(ware) / kit, 0, 1);
    }
}
