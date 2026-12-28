using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Labor;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Economy.Production;

namespace LivingWorld.Simulation.Scenarios;

// Parte de ScenarioRunner — mapa inicial e semeadura de locais de trabalho e estoque. Os padrões estáticos ficam em ScenarioRunner.cs (ordem de inicialização).
public static partial class ScenarioRunner
{
    public static WorldMap DefaultMap(ulong seed, CostWeights? cost = null) =>
        MapGenerator.Generate(seed, width: 10, height: 10, regionSize: 5, DefaultCatalog, cost ?? DefaultCostWeights, [], dryAnchors: [DefaultVillageLocation])
            .Value ?? throw new InvalidOperationException("gerador default falhou — bug no gerador, não no cenário");

    internal const int MinMapSideCells = 30;

    internal static int InitialMapSideForPopulation(int initialPopulation)
    {
        const int regionSize = 5;
        // #214: área por pessoa em metros — a casa de 6 × 9–12 m com quintal, a rua de 4,5 m e a parte do celeiro e da oficina
        // (~70 células de 2,25 m²); a vila ocupa ~70% do lado e sobra mata em volta (antes: 30, a casa 3×3 abstrata)
        const int maxBuildingFootprintCells = 70;
        long buildingSlots = Math.Max(0, (long)initialPopulation) + 2;
        int requiredSide = (int)Math.Ceiling(Math.Sqrt(buildingSlots * maxBuildingFootprintCells));
        int roundedSide = ((requiredSide + regionSize - 1) / regionSize) * regionSize;
        // #214: com prédios em metros, o menor lugarejo ainda tem o celeiro de 9 × 12 m com rua de 4,5 m e quintal: 30 células (45 m)
        return Math.Max(MinMapSideCells, roundedSide);
    }

    internal static WorldMap InitialMap(ulong seed, int initialPopulation, CostWeights? cost = null)
    {
        int side = InitialMapSideForPopulation(initialPopulation);
        // #637 (AD-411): a vila de código nasce em DefaultVillageLocation (o canto): o riacho e as nascentes ficam longe dela
        return MapGenerator.Generate(seed, side, side, regionSize: LivingWorld.Domain.Geography.WorldScale.RegionCells, DefaultCatalog, cost ?? DefaultCostWeights, [],
            dryAnchors: [DefaultVillageLocation])
            .Value ?? throw new InvalidOperationException("gerador de mapa inicial falhou — bug no gerador, não no cenário");
    }

    /// <summary>Fazenda e ferraria iniciais, sem empregado (contratados pelo <see
    /// cref="EmploymentSystem"/> no primeiro Daily), sem estoque (produzido pelo <see
    /// cref="ProductionSystem"/>). Preço inicial 5 (não 1, o piso): <see
    /// cref="MarketPricingSystem"/> é multiplicativo — arredondado pra inteiro, preço 1 nunca sai
    /// do lugar de verdade (fator 0.8 ou 1.2 sobre 1 arredonda de volta pra 1), escondendo
    /// qualquer sinal de escassez/fartura (achado escrevendo o teste causal).</summary>
    /// <summary>Preço de encomenda do ferro de ferramenta (AD-144): ~20× o piso do trigo, a ordem da razão entre ferramenta
    /// pronta e grão por quilo na Inglaterra do séc. XIV (estimativa sem fonte firme). Fixo: o ferro não tem consumo-base, e
    /// preço que reage a custo e demanda é a fatia 8. A 5 (o valor antigo) o desgaste da vila não pagava nem um ferreiro.</summary>
    public const long ForgeToolPrice = 20;

    internal static void SeedDefaultWorkplaces(WorldState world, City city, int vacancyMultiplier = 1)
    {
        int mult = Math.Max(1, vacancyMultiplier);
        // Treasury inicial grande (capital de giro do dono, estado inicial declarado — não
        // cunhagem): folha de ~36 empregados a 90-110/mês esgotaria
        // um treasury pequeno bem antes da receita de venda (compras em lote esporádicas)
        // acompanhar, gerando WageUnpaid em cascata e, por tabela, fome real generalizada.
        var (farmLocation, farmBuilding) = PlaceDefaultWorkplaceBuilding(world, city, buildingTypeId: 1, workers: 160 * mult);
        world.AddWorkplace(new Workplace(
            world.NextWorkplaceIdAndAdvance(), new LocationType(1), farmLocation, maxVacancies: 160 * mult, // AD-140: todo adulto lavra; 80 deixava dezenas sem trabalho
            employees: [], stock: new Dictionary<ResourceType, long>(), treasury: new Money(500_000),
            prices: new Dictionary<ResourceType, long> { [new ResourceType(1)] = 5, [new ResourceType(2)] = 5 },
            city: city.Id, building: farmBuilding));
        var (forgeLocation, forgeBuilding) = PlaceDefaultWorkplaceBuilding(world, city, buildingTypeId: 2, workers: 40 * mult);
        world.AddWorkplace(new Workplace(
            world.NextWorkplaceIdAndAdvance(), new LocationType(2), forgeLocation, maxVacancies: 40 * mult,
            employees: [], stock: new Dictionary<ResourceType, long>(), treasury: new Money(500_000),
            prices: new Dictionary<ResourceType, long> { [new ResourceType(4)] = ForgeToolPrice }, city: city.Id,
            building: forgeBuilding));
        if (world.HearthRules is { } hearth) // #189: o lenheiro (a mata fica à volta; aqui se racha, empilha e vende)
        {
            var (yardLocation, yardBuilding) = PlaceDefaultWorkplaceBuilding(world, city, hearth.Yard.LocationTypeId, workers: hearth.Yard.MaxVacancies * mult);
            world.AddWorkplace(new Workplace(
                world.NextWorkplaceIdAndAdvance(), new LocationType(hearth.Yard.LocationTypeId), yardLocation, maxVacancies: hearth.Yard.MaxVacancies * mult,
                employees: [], stock: new Dictionary<ResourceType, long>(), treasury: new Money(hearth.Yard.Treasury * mult),
                prices: new Dictionary<ResourceType, long> { [new ResourceType(hearth.FuelResourceId)] = hearth.FuelPrice }, city: city.Id,
                building: yardBuilding));
        }
    }

    private static (CellCoord Position, BuildingId Building) PlaceDefaultWorkplaceBuilding(WorldState world, City city, int buildingTypeId, int workers)
    {
        // #214: o celeiro e a oficina no tamanho do que são, pela turma
        var shape = BuildingSizes.For(world, new BuildingId(world.NextBuildingId), buildingTypeId, workers);
        var candidate = new Building(
            new BuildingId(world.NextBuildingId), city.Id, buildingTypeId, world.CurrentDate.TotalHours, shape: shape);
        long population = CityPopulationQuery.Population(world, city.Id);
        var bounds = CityOccupancy.ResolveGrownBounds(world, city, population).Bounds;
        // AD-173: porta para a rua; #214: sem chão seco para o celeiro grande, o menor antes de cobrir rua ou água
        var (resolved, sized) = BuildingPlacementResolver.ResolveSized(candidate, city, world, bounds, chooseOrientation: true)
            ?? throw new InvalidOperationException("No free cell is available for a default workplace building.");

        var building = new Building(
            world.NextBuildingIdAndAdvance(), city.Id, buildingTypeId, world.CurrentDate.TotalHours,
            resolved.Position, resolved.Orientation, shape: sized);
        world.AddBuilding(building);
        return (resolved.Position, building.Id);
    }

    /// <summary>Trigo/água de despensa + moeda no bolso pra cada NPC/Household inicial —
    /// ponte pro primeiro salário (<see cref="WagePaymentSystem"/> é Monthly): sem isso, todo
    /// mundo bate fome/sede zero e morre de fome bem antes do primeiro emprego
    /// (<see cref="EmploymentSystem"/>, Daily) gerar produção e renda de verdade — o cenário
    /// default se extinguiria em semanas, não sobreviveria os 100 anos do objetivo #1.
    /// Quantidade cobre só o mês de bootstrap; da­í em diante o ciclo emprego→produção→salário→
    /// compra é quem sustenta.</summary>
    internal static void SeedInitialEconomyBuffer(WorldState world)
    {
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        var water = new ResourceType(world.EconomyRules.WaterResourceId);
        foreach (var household in world.Households)
        {
            long bootstrapUnits = (world.EconomyRules.InitialPantryPerMember ?? 50L) * household.Members.Count;
            household.Deposit(food, bootstrapUnits);
            household.Deposit(water, bootstrapUnits);
        }

        foreach (var npc in world.Npcs)
            npc.CreditWallet(new Money(world.EconomyRules.InitialWalletPerNpc ?? 50L)); // #274: dado do cenário (50 se ausente)
        LivingWorld.Simulation.Economy.Circulation.InitialCoin.Spread(world); // #168: só com EconomyRules.InitialCoin
        CropSystem.SeedFirstAgriculturalYear(world); // AD-135: trigo semeado no outono anterior e celeiro até a safra
    }
}
