using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Mining;

namespace LivingWorld.Simulation.Economy;

/// <summary>Põe um local de trabalho autorado no mundo: edifício na cidade mais próxima, na célula pedida se livre, senão onde
/// <see cref="BuildingPlacementResolver"/> achar espaço. Usado pelo cenário (criar mundo) e pela rota ao vivo (#46 fatia 4).</summary>
public static class WorkplacePlacer
{
    public static Result<Workplace> Place(WorldState world, InitialWorkplace workplace)
    {
        if (!world.ActiveCities().Any())
        {
            // SPEC_DEVIATION: um cenário autorado sem nenhuma cidade não oferece a entidade
            // proprietária exigida pelo placement. Mantém o workplace legado sem Building,
            // em vez de inventar uma cidade que o JSON não declarou.
            var legacy = new Workplace(
                world.NextWorkplaceIdAndAdvance(), workplace.LocationType, workplace.Location,
                workplace.MaxVacancies, employees: [], workplace.Stock, workplace.Treasury, workplace.Prices, owner: workplace.Owner);
            world.AddWorkplace(legacy);
            return Result<Workplace>.Ok(legacy);
        }

        var city = NearestCity(world.ActiveCities(), workplace.Location);
        if (workplace.NoBuilding) // #349: a feira, a loja fora do recorte: só o ponto por onde se vai a ela
        {
            var open = new Workplace(
                world.NextWorkplaceIdAndAdvance(), workplace.LocationType, workplace.Location, workplace.MaxVacancies,
                employees: [], workplace.Stock, workplace.Treasury, workplace.Prices, city.Id, owner: workplace.Owner);
            world.AddWorkplace(open);
            return Result<Workplace>.Ok(open);
        }

        int buildingTypeId = workplace.LocationType.Id;
        var candidateId = new BuildingId(world.NextBuildingId);
        var shape = BuildingSizes.For(world, candidateId, buildingTypeId, workplace.MaxVacancies); // #214: pelo que é e pela turma
        var candidateShape = BuildingFootprintGenerator.Generate(candidateId, buildingTypeId, orientation: workplace.Orientation, shape)
            .Select(cell => cell.Cell)
            .ToList();
        // #308: a casa da mina vai para junto do veio (a geologia do mapa manda, não a coordenada do cenário)
        if (MineSite.Near(world, world.EconomyCatalog.Recipes.GetValueOrDefault(buildingTypeId), workplace.Location, candidateShape) is { } site)
            workplace = workplace with { Location = site };
        long cityPopulation = CityPopulationQuery.Population(world, city.Id);
        var bounds = CityOccupancy.ResolveGrownBounds(world, city, cityPopulation).Bounds;
        var authoredFootprint = candidateShape
            .Select(cell => new CellCoord(workplace.Location.X + cell.X, workplace.Location.Y + cell.Y))
            .ToList();

        CellCoord position;
        int orientation;
        // #214: a autoria marcou o ponto para a planta de antes; a planta em metros só fica lá se todo o chão a mais for seco e do mapa
        bool fits = shape is null || authoredFootprint.All(c => world.Map.TryGetCell(c, out var ground) && world.Map.IsBuildable(ground));
        // #659 (AD-421): o largo não recebe prédio, nem o autorado (a forja do miolo do menu cobria a praça): aí o lote de rua de sempre
        var streets = CityStreets.Of(world, city);
        if (fits && streets.Count > 0 && authoredFootprint.Exists(c => streets.IndexOf(c) is int i and >= 0 && streets.InSquare(i))) fits = false;
        if (fits && CityOccupancy.IsFree(world, city, bounds, authoredFootprint, candidateId))
        {
            position = workplace.Location;
            orientation = workplace.Orientation; // #258: a porta para onde o cenário pediu
        }
        else
        {
            var candidate = new Building(candidateId, city.Id, buildingTypeId, completedAtTick: 0, shape: shape);
            // AD-173: porta para a rua; #214: sem chão seco para a planta que se quer, a menor do mesmo uso antes de cobrir rua ou água
            if (BuildingPlacementResolver.ResolveSized(candidate, city, world, bounds, chooseOrientation: true) is not { } found)
                return Result<Workplace>.Fail("Workplaces: nenhuma célula livre para posicionar o edifício autorado");
            shape = found.Shape;
            position = found.Lot.Position;
            orientation = found.Lot.Orientation;
        }

        var building = new Building(
            world.NextBuildingIdAndAdvance(), city.Id, buildingTypeId, completedAtTick: 0, position, orientation, shape: shape);
        world.AddBuilding(building);
        var placed = new Workplace(
            world.NextWorkplaceIdAndAdvance(), workplace.LocationType, position, workplace.MaxVacancies,
            employees: [], workplace.Stock, workplace.Treasury, workplace.Prices, city.Id, building: building.Id, owner: workplace.Owner);
        world.AddWorkplace(placed);
        return Result<Workplace>.Ok(placed);
    }

    private static City NearestCity(IEnumerable<City> cities, CellCoord location) =>
        cities
            .OrderBy(city => Math.Max(
                Math.Abs(city.Location.X - location.X),
                Math.Abs(city.Location.Y - location.Y)))
            .ThenBy(city => city.Id.Value)
            .First();
}
