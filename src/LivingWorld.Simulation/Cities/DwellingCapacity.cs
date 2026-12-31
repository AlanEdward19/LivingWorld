using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cities;

/// <summary>Vagas de moradia de um prédio e o jeito de ocupá-las (lodging-and-rent): uma receita com
/// <c>HousingCapacityProvided</c> abriga esse número de domicílios (quartos, andares de cortiço, estalagem); sem
/// receita de habitação, o prédio abriga um domicílio por andar (a casa semeada). Nada por época no código.</summary>
public static class DwellingCapacity
{
    public static int Of(WorldState world, Building building)
    {
        if (world.CityCatalog.BuildingRecipes.TryGetValue(building.BuildingTypeId, out var recipe) && recipe.HousingCapacityProvided > 0)
            return (int)Math.Min(recipe.HousingCapacityProvided, int.MaxValue);
        // #251 (AD-368): com a regra do cenário, a casa de família é de uma família só, com todos os andares
        return IsFamilyHouse(world, building) ? FamiliesPerHouse(world) : building.Edit is null ? FloorsOf(building) : BuildingLayoutCache.BaseOf(building).Layout.Floors; // #1365: o andar que a família levantou é dela, não abre vaga para outra
    }

    /// <summary>Por quantas partes a gente do prédio se divide no aperto (<c>Quarter.HomeSqualor</c>, gente por andar): as vagas de domicílio
    /// (um por andar, na regra de antes), salvo na casa de uma família só (#251, AD-368), em que são os andares dela.</summary>
    public static int CrowdUnits(WorldState world, Building building) =>
        IsFamilyHouse(world, building) ? FloorsOf(building) : Of(world, building);

    /// <summary>#251: a casa segue a regra de famílias por casa do cenário (casa de família, sem vagas declaradas na receita).</summary>
    private static bool IsFamilyHouse(WorldState world, Building building) =>
        FamiliesPerHouse(world) > 0 && CityOccupancy.IsDwelling(world, building.BuildingTypeId)
        && !(world.CityCatalog.BuildingRecipes.TryGetValue(building.BuildingTypeId, out var recipe) && recipe.HousingCapacityProvided > 0);

    /// <summary>#251: famílias por casa do cenário (<see cref="BuildingSizeRules.HouseholdsPerHouse"/>); 0 = uma por andar, a regra de antes.</summary>
    public static int FamiliesPerHouse(WorldState world) => world.CityRules.EffectiveLayout().Sizes?.HouseholdsPerHouse ?? 0;

    /// <summary>Os andares do prédio. #469: da planta guardada por prédio (a mesma planta, com a obra do morador): gerar a planta inteira a
    /// cada pergunta (paredes, conjunto de células) custava mais que o resto da conta, e a casa em metros tem muito mais arestas.</summary>
    public static int FloorsOf(Building building) => BuildingLayoutCache.Of(building).Layout.Floors;

    /// <summary>Domicílios por prédio em que moram agora, de uma só passada (O(domicílios)). #186: quem aluga uma cama não ocupa vaga de
    /// família (a cama é do piso que sobrava, não um andar).</summary>
    public static Dictionary<BuildingId, int> TenantsByBuilding(WorldState world)
    {
        var tenants = new Dictionary<BuildingId, int>();
        TenantsByBuilding(world, tenants);
        return tenants;
    }

    /// <summary>#147 (custo): a mesma conta numa tabela que quem chama reaproveita (vem vazia).</summary>
    internal static void TenantsByBuilding(WorldState world, Dictionary<BuildingId, int> tenants)
    {
        foreach (var household in world.Households)
            if (household.Dwelling is { } dwelling && Houses.OpenHouses.GuestOf(world, household) is null)
                tenants[dwelling] = tenants.GetValueOrDefault(dwelling) + 1;
    }

    /// <summary>Célula de casa do domicílio no prédio (#226): a de piso logo à frente da porta, por dentro (em linha reta com a abertura), onde
    /// a pessoa entra; sem ela (planta atípica), a primeira de piso por linha e coluna. A parede é aresta, então toda célula é caminhável.</summary>
    public static CellCoord InteriorCellOf(Building building, CellCoord position)
    {
        var footprint = BuildingFootprintGenerator.Generate(building);
        var (door, facing) = BuildingFootprintGenerator.DoorOf(footprint);
        var straight = new CellCoord(door.X - facing.X, door.Y - facing.Y);
        var cell = footprint.Any(c => c.Cell == straight && c.Material == BuildingMaterial.Floor)
            ? straight
            : footprint.Where(c => c.Material == BuildingMaterial.Floor).OrderBy(c => c.Cell.Y).ThenBy(c => c.Cell.X).Select(c => c.Cell).First();
        return new CellCoord(position.X + cell.X, position.Y + cell.Y);
    }
}
