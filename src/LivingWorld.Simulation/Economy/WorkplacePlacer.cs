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
    public static Result<Workplace> Place(WorldState world, InitialWorkplace workplace) => Place(world, workplace, raised: null);

    /// <summary><paramref name="raised"/>: o prédio que <see cref="RaiseDrawn"/> já ergueu para este local; sem ele, um local com planta ergue o seu aqui.</summary>
    internal static Result<Workplace> Place(WorldState world, InitialWorkplace workplace, Building? raised)
    {
        if (workplace.Plan is { } drawn)
        {
            if (raised is not null) return OpenIn(world, workplace, raised, drawn);
            var risen = RaiseDrawn(world, workplace, settled: true);
            return risen.IsSuccess ? OpenIn(world, workplace, risen.Value!, drawn) : Result<Workplace>.Fail(risen.Error!);
        }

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
        // #666: "perto daqui" não vale para cima da rua: quem escreveu o ponto não sabia por onde ela passa neste mapa
        if (fits && workplace.Near && authoredFootprint.Exists(c => streets.IndexOf(c) >= 0)) fits = false;
        if (fits && CityOccupancy.IsFree(world, city, bounds, authoredFootprint, candidateId))
        {
            position = workplace.Location;
            orientation = workplace.Orientation; // #258: a porta para onde o cenário pediu
        }
        else
        {
            var candidate = new Building(candidateId, city.Id, buildingTypeId, completedAtTick: 0, shape: shape);
            if (workplace.Near && NearestLot(world, city, bounds, candidate, workplace.Location) is { } close)
                return Result<Workplace>.Ok(Open(close.Position, close.Orientation));
            // AD-173: porta para a rua; #214: sem chão seco para a planta que se quer, a menor do mesmo uso antes de cobrir rua ou água
            if (BuildingPlacementResolver.ResolveSized(candidate, city, world, bounds, chooseOrientation: true) is not { } found)
                return Result<Workplace>.Fail("Workplaces: nenhuma célula livre para posicionar o edifício autorado");
            shape = found.Shape;
            position = found.Lot.Position;
            orientation = found.Lot.Orientation;
        }

        return Result<Workplace>.Ok(Open(position, orientation));

        Workplace Open(CellCoord at, int turned)
        {
            var building = new Building(
                world.NextBuildingIdAndAdvance(), city.Id, buildingTypeId, completedAtTick: 0, at, turned, shape: shape);
            world.AddBuilding(building);
            var placed = new Workplace(
                world.NextWorkplaceIdAndAdvance(), workplace.LocationType, at, workplace.MaxVacancies,
                employees: [], workplace.Stock, workplace.Treasury, workplace.Prices, city.Id, building: building.Id, owner: workplace.Owner);
            world.AddWorkplace(placed);
            return placed;
        }
    }

    /// <summary>#666: o lote de rua mais perto do ponto pedido, com a planta que se quer; nulo se não há (aí vale o de sempre).</summary>
    private static (CellCoord Position, int Orientation)? NearestLot(WorldState world, City city, LivingWorld.Domain.Cities.Spatial.CityBounds bounds, Building candidate, CellCoord wanted)
    {
        (CellCoord Position, int Orientation)? best = null;
        int apart = int.MaxValue;
        foreach (var lot in CityOccupancy.CandidateLots(world, city, bounds, candidate.Id, candidate.BuildingTypeId, 0, Cities.Layout.LotProfile.Workshop, 0,
                     LotsNear, [wanted], candidate.Shape))
        {
            int away = Math.Max(Math.Abs(lot.Origin.X - wanted.X), Math.Abs(lot.Origin.Y - wanted.Y));
            if (away < apart) (best, apart) = ((lot.Origin, lot.Orientation), away); // empate: o primeiro, na ordem da rua
        }
        return best;
    }

    private const int LotsNear = 8;

    /// <summary>#46: ergue o prédio desenhado na célula e no giro pedidos, ou o recusa com o motivo; nulo sem planta. O cenário ergue os desenhados antes de
    /// colocar os outros locais: quem não tem planta pode ir para um lote vizinho, e não pode tomar o lugar do desenho.</summary>
    /// <param name="settled">A gente da cidade já está no mundo: dá para dizer se o limite dela chega ao lugar. Na criação quem confere é o fim da carga.</param>
    internal static Result<Building?> RaiseDrawn(WorldState world, InitialWorkplace workplace, bool settled = false)
    {
        if (workplace.Plan is not { } plan) return Result<Building?>.Ok(null);
        const string At = "Workplaces[].Plan";
        if (DrawnPlanRules.InteriorError(plan, world.ObjectCatalog) is { } interior) return Result<Building?>.Fail($"{At}.{interior}");
        if (VacanciesError(workplace, PostsOf(world, plan)) is { } vacancies) return Result<Building?>.Fail(vacancies);
        if (!world.ActiveCities().Any()) return Result<Building?>.Fail($"{At}: o prédio desenhado precisa de uma cidade");
        var city = NearestCity(world.ActiveCities(), workplace.Location);
        var id = new BuildingId(world.NextBuildingId);
        // #308: a casa da mina, desenhada ou não, vai para junto do veio; sem chão que sirva lá, vale a célula pedida
        var footprint = BuildingFootprintGenerator.Generate(id, workplace.LocationType.Id, workplace.Orientation, plan.Shape).Select(c => c.Cell).ToList();
        if (MineSite.Near(world, world.EconomyCatalog.Recipes.GetValueOrDefault(workplace.LocationType.Id), workplace.Location, footprint) is { } vein
            && Refused(vein) is null)
            workplace = workplace with { Location = vein };
        if (Refused(workplace.Location) is { } site) return Result<Building?>.Fail($"{At}: {site}");
        var building = new Building(
            world.NextBuildingIdAndAdvance(), city.Id, workplace.LocationType.Id, completedAtTick: 0, workplace.Location, workplace.Orientation, shape: plan.Shape);
        world.AddBuilding(building);
        return Result<Building?>.Ok(building);

        string? Refused(CellCoord at) => DrawnPlanRules.SiteError(world, city, plan, at, workplace.Orientation, id)
            ?? (settled ? DrawnPlanRules.ReachError(world, city, plan, at, workplace.Orientation, id) : null);
    }

    private static int PostsOf(WorldState world, DrawnPlan plan) => DrawnPlanRules.CountsOf(plan, world.ObjectCatalog).Posts;

    /// <summary>As vagas saem dos postos de trabalho da planta: o local abre no máximo um emprego por posto.</summary>
    private static string? VacanciesError(InitialWorkplace workplace, int posts) =>
        workplace.MaxVacancies == 0 && posts == 0 ? "Workplaces[].MaxVacancies: a planta não tem móvel de trabalho; diga quantas vagas o local abre"
        : posts > 0 && workplace.MaxVacancies > posts ? $"Workplaces[].MaxVacancies: {workplace.MaxVacancies} vagas, mas a planta só tem {posts} postos de trabalho"
        : null;

    private static Result<Workplace> OpenIn(WorldState world, InitialWorkplace workplace, Building building, DrawnPlan plan)
    {
        int vacancies = workplace.MaxVacancies == 0 ? PostsOf(world, plan) : workplace.MaxVacancies;
        var placed = new Workplace(
            world.NextWorkplaceIdAndAdvance(), workplace.LocationType, building.Position ?? workplace.Location, vacancies,
            employees: [], workplace.Stock, workplace.Treasury, workplace.Prices, building.City, building: building.Id, owner: workplace.Owner);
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
