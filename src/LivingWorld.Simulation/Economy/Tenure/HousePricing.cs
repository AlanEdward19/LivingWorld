using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Economy.Tenure;

/// <summary>O preço da casa e da terra (#171), só do estado do mundo. Casa: o que a obra custa (jornais e material) × tamanho × estado ×
/// procura. Parcela: a renda de um ano × anos de renda.</summary>
internal static class HousePricing
{
    /// <summary>Quantas famílias moram em cada prédio, no rascunho do livro: vale para uma passada, até a próxima chamada.</summary>
    public static Dictionary<BuildingId, int> Tenants(WorldState world)
    {
        var tenants = world.TitleBook.TenantCount;
        tenants.Clear();
        foreach (var h in world.Households)
            if (!h.IsEmpty && h.Dwelling is { } d) tenants[d] = tenants.GetValueOrDefault(d) + 1;
        return tenants;
    }

    /// <summary>A procura da cidade: famílias sem casa própria do mundo (sem teto, de favor, além do que a casa abriga) contra casas vazias.</summary>
    public static double Demand(WorldState world, CityId city, Dictionary<BuildingId, int> tenants)
    {
        var rules = world.EconomyRules.Tenure!;
        long seeking = 0, vacant = 0, houses = 0;
        foreach (var h in world.Households)
            if (!h.IsEmpty && h.City == city && h.Dwelling is null) seeking++;
        foreach (var title in world.TitleBook.Homes)
        {
            if (title.City != city.Value || world.FindBuilding(new BuildingId(title.Building)) is not { UnderWork: null } house) continue;
            houses++;
            int count = tenants.GetValueOrDefault(house.Id);
            if (count == 0) vacant += LivingWorld.Simulation.Fire.Fires.Uninhabitable(world, title.Building) ? 0 : 1; // #1338: a casa em chamas ou em ruína não está à disposição de ninguém
            else seeking += Math.Max(0, count - DwellingCapacity.Of(world, house));
        }
        return Math.Clamp(1 + rules.DemandSensitivity * (seeking - vacant) / Math.Max(1.0, houses), rules.MinDemand, rules.MaxDemand);
    }

    public static int Cells(Building house) => house.Shape is { } s ? s.Width * s.Depth * s.Floors : 0;

    /// <summary>De 1 (nova) ao pior estado, pela idade; e só a parte que está de pé, seja qual for o dano (#1434), até o conserto ou o fim da obra.</summary>
    public static double State(WorldState world, Building house)
    {
        var rules = world.EconomyRules.Tenure!;
        double years = Math.Max(0, world.CurrentDate.TotalHours - house.CompletedAtTick) / (double)world.Calendar.HoursPerYear;
        return Math.Max(rules.WorstState, 1 - years / rules.HouseLifeYears * (1 - rules.WorstState)) * LivingWorld.Simulation.Fire.FireHomes.Standing(world, house);
    }

    public static long Of(WorldState world, Building house, double demand)
    {
        var rules = world.EconomyRules.Tenure!;
        if (world.CityCatalog.BuildingRecipes.TryGetValue(house.BuildingTypeId, out var recipe) && recipe.Pricing is not null
            && world.FindCity(house.City) is { } city) // o cenário que dá preço ao imóvel manda (AD-197d); o estado e a procura contam igual
            return Math.Max(1, (long)Math.Round(BuildingValuation.ValueOf(new ValuationContext(world, city), house, recipe) * State(world, house) * demand));
        double days = world.StreetRules.HouseHours / (double)Math.Max(1, world.StreetRules.CrewHoursPerDay);
        double size = Cells(house) is > 0 and var cells ? cells / (double)rules.ReferenceCells : 1;
        return Math.Max(1, (long)Math.Round(days * PavingDecision.DayWage(world) * (1 + rules.MaterialShare) * size * State(world, house) * demand));
    }

    public static long RentOf(WorldState world, long price) =>
        Math.Max(1, (long)Math.Round(price * world.EconomyRules.Tenure!.RentYieldPerMonth));

    /// <summary>A renda de um ano da parcela, em moeda: a parte da última colheita que cabe a ela, ao preço da fazenda.</summary>
    public static long YearRent(WorldState world, Parcel parcel)
    {
        if (world.FindWorkplace(new WorkplaceId(parcel.Farm)) is not { } farm || world.FindCropAt(farm.Location) is not { } field) return 0;
        double all = field.ArableSeed / (double)Math.Max(1, world.AgricultureRules.SeedPerHectare);
        if (all <= 0) return 0;
        long price = Math.Max(1, farm.Prices.GetValueOrDefault(new ResourceType(world.EconomyRules.FoodResourceId), 1));
        return (long)(field.LastHarvest * world.EconomyRules.Tenure!.LandRentShare * Math.Min(1, parcel.Hectares / all) * price);
    }

    public static long OfLand(WorldState world, Parcel parcel) => (long)(YearRent(world, parcel) * world.EconomyRules.Tenure!.LandYears);
}
