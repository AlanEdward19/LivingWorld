using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Production;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Economy.Market;

/// <summary>Recalcula <see cref="Workplace.Prices"/> por oferta/demanda,
/// <c>Daily</c>. Respeita <see cref="EconomyRules.Enabled"/>.</summary>
[LivingCapability("MARKET", Consumers = ["inspector.market"])]
[RunsAfter(typeof(ProductionSystem))]
public sealed class MarketPricingSystem : ISimulationSystem
{
    public const string SystemName = "economy-market-pricing";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Daily;

    private readonly List<KeyValuePair<LivingWorld.Domain.Geography.ResourceType, long>> _prices = [];

    public void Tick(WorldState world, TickContext ctx)
    {
        if (!world.EconomyRules.Enabled) return;

        var rules = world.EconomyRules;
        var catalog = world.EconomyCatalog;
        var populationIndex = RegionPopulationIndex.BuildForTick(world);

        var workplaces = world.Workplaces;
        for (int i = 0; i < workplaces.Count; i++) // em ordem de id (a lista do mundo cresce por id), sem ordenar nem alocar por dia
        {
            var workplace = workplaces[i];
            if (!catalog.MarketLocationTypeIds.Contains(workplace.LocationType.Id)) continue;

            var region = world.Map.RegionOf(workplace.Location);
            long populationInRegion = populationIndex.AliveInRegion(region);

            _prices.Clear();
            _prices.AddRange(workplace.Prices);
            foreach (var (resource, currentPrice) in _prices)
            {
                if (CraftPricing.PriceOf(world, workplace, resource, currentPrice) is { } craft) { workplace.SetPrice(resource, craft); continue; } // #170
                // #189: a procura de lenha é a das casas da cidade nesta estação, não uma por pessoa e fixa
                bool fuel = LivingWorld.Simulation.Hearth.HearthWorkshop.IsFuel(world, resource.Id);
                double demandBaseline = 0;
                if (!fuel && !rules.DemandBaselinePerNpc.TryGetValue(resource.Id, out demandBaseline)) continue;

                long supplyOffered = workplace.Stock.GetValueOrDefault(resource);
                double demand = Math.Max(fuel ? LivingWorld.Simulation.Hearth.HearthWorkshop.DemandAt(world, workplace) : demandBaseline * populationInRegion, 0.0001);
                double ratio = supplyOffered / demand;
                double factor = 1 + rules.PriceSensitivity * (1 - ratio);

                long floor = rules.PriceFloor.TryGetValue(resource.Id, out long least) ? world.LocalPrice(workplace.Location, least) : currentPrice;
                long ceiling = rules.PriceCeiling.TryGetValue(resource.Id, out long most) ? world.LocalPrice(workplace.Location, most) : currentPrice;
                // Escassez sobe pelo menos 1: com preço inteiro, round(1 x 1,2) = 1 prendia o preço no piso para sempre.
                long scaled = factor > 1 ? (long)Math.Ceiling(currentPrice * factor) : (long)Math.Round(currentPrice * factor);
                long newPrice = Math.Clamp(scaled, floor, ceiling);
                if (resource.Id == rules.FoodResourceId)
                {
                    // #168: a fazenda comum não vende abaixo do que paga a folha. AD-191: o celeiro que não cobre até a colheita mais a reserva
                    // encarece o grão, em cima do piso ou do custo, o que for maior (a falta se vê também na fazenda que cobra o custo)
                    double? cost = Circulation.CommonFarm.CostPrice(world, workplace);
                    if (cost is { } c) newPrice = Math.Max(newPrice, (long)c);
                    if (BarnScarcityPrice(world, workplace, Math.Max(floor, cost ?? 0)) is { } barnPrice) newPrice = Math.Max(newPrice, barnPrice);
                    newPrice = Math.Clamp(newPrice, floor, ceiling);
                }

                workplace.SetPrice(resource, newPrice);
                if (resource.Id == rules.FoodResourceId) CraftPricing.RememberFoodPrice(world, workplace, newPrice);
            }
        }
    }

    /// <summary>AD-191 (<see cref="AgricultureRules.BarnReserveYears"/>): o preço que o celeiro curto pede na venda da fazenda — o piso
    /// (ou o custo da fazenda comum, #168) vezes a cobertura (celeiro e banca das fazendas da cidade ÷ o que os moradores comem até a próxima colheita, mais a margem)
    /// elevada a −<see cref="AgricultureRules.BarnPriceExponent"/>; nulo com o celeiro cobrindo, fora da fazenda ou com a regra desligada.</summary>
    internal static long? BarnScarcityPrice(WorldState world, Workplace farm, double floor)
    {
        if (BarnCover(world, farm) is not { } cover || cover >= 1) return null;
        double factor = DeterministicMath.Exp(world.AgricultureRules.BarnPriceExponent * DeterministicMath.Log(1.0 / Math.Max(0.05, cover)));
        double price = Math.Max(1, floor) * factor;
        // #167: o dono conta com um grão um pouco mais caro no fim do ano; em moeda inteira, o teto fazia desse pouco o dobro do preço
        return (long)(world.AgricultureRules.Granary is null ? Math.Ceiling(price) : Math.Round(price, MidpointRounding.AwayFromZero));
    }

    /// <summary>Quanto o celeiro e a banca das fazendas da cidade cobrem do que os moradores comem até a próxima colheita mais a reserva
    /// (1 = tudo); nulo fora da fazenda ou com a regra desligada. Lido pelo preço do grão e pela vontade de casar (#192).</summary>
    internal static double? BarnCover(WorldState world, Workplace farm)
    {
        var ag = world.AgricultureRules;
        if (!ag.Enabled || ag.BarnReserveYears <= 0 || farm.LocationType.Id != CropSystem.DefaultFarmLocationTypeId) return null;
        if (world.FindCropAt(farm.Location) is not { } field) return null;
        var food = new LivingWorld.Domain.Geography.ResourceType(world.EconomyRules.FoodResourceId);
        long stores = 0, residents = 0;
        var places = world.Workplaces;
        for (int i = 0; i < places.Count; i++)
            if (places[i].City == farm.City && places[i].LocationType.Id == CropSystem.DefaultFarmLocationTypeId)
                stores += places[i].Stock.GetValueOrDefault(food) + (world.FindCropAt(places[i].Location)?.Barn ?? 0);
        var households = world.Households;
        for (int i = 0; i < households.Count; i++)
            if (households[i].City == farm.City) residents += households[i].Members.Count;
        if (residents <= 0) return null;
        var cal = world.CurrentDate.Calendar;
        double perDay = ag.HandKeepPerYear / (double)(cal.DaysPerMonth * cal.MonthsPerYear);
        double days = CropSystem.DaysToNextHarvest(world, ag, field);
        // #167: a reserva segura contra a safra que ainda não veio; com quem guarda decidindo, ela encolhe conforme a ceifa chega
        double reserve = ag.BarnReserveYears * (ag.Granary is null ? cal.DaysPerMonth * cal.MonthsPerYear : days);
        double need = residents * perDay * (days * (1 + ag.BarnPriceMargin) + reserve);
        return stores / need;
    }
}
