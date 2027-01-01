using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Phones;

/// <summary>#1366: o bloco opcional <c>Rentals</c> do cenário: <c>[{Name, X, Y, Rent, Orientation?, BuildingTypeId?, Width?, Depth?, Floors?, Landlord?}]</c>. Cada item ergue um prédio vazio e o
/// anuncia para alugar; <c>Landlord</c> é o nome de uma pessoa autorada (sem ele, o aluguel vai para a cidade). Lugar ocupado vira o lote livre mais próximo.</summary>
public static class RentalSeeding
{
    /// <summary>O tipo da casa de família, a mesma em que o povoamento põe as famílias.</summary>
    private const int HouseTypeId = -1;

    /// <summary>#1367: as moradias em que alguma família autorada já começa morando (<c>AuthoredHouseholds[].Rental</c>) sobem antes das famílias; o nome leva ao prédio. As outras sobem depois
    /// (<see cref="Seed"/>), no chão que as casas deixaram.</summary>
    public static Result<IReadOnlyDictionary<string, Building>> RaiseLived(WorldState world, JsonObject root, IReadOnlyList<AuthoredHousehold> families)
    {
        var raised = new Dictionary<string, Building>(StringComparer.Ordinal);
        var lived = families.Where(f => f.Rental is not null).Select(f => f.Rental!).ToHashSet(StringComparer.Ordinal);
        if (lived.Count == 0 || CareerWork.CatalogOf(world) is null || root["Rentals"] is not JsonArray list) return Result<IReadOnlyDictionary<string, Building>>.Ok(raised);
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] is not JsonObject o || o["Name"]?.ToString() is not { } name || !lived.Contains(name)) continue;
            var building = Raise(world, o, $"Rentals[{i}]");
            if (!building.IsSuccess) return Result<IReadOnlyDictionary<string, Building>>.Fail(building.Error!);
            if (!raised.TryAdd(name, building.Value!)) return Result<IReadOnlyDictionary<string, Building>>.Fail($"Rentals[{i}].Name: '{name}' repetido, e uma família mora nele");
        }

        return Result<IReadOnlyDictionary<string, Building>>.Ok(raised);
    }

    /// <summary>#1367: o prédio em que a família começa morando de aluguel; nulo = ela tem casa própria (ou o mundo não tem carreiras, e aí não há aluguel).</summary>
    public static Result<Building?> HomeOf(WorldState world, IReadOnlyDictionary<string, Building> raised, AuthoredHousehold family, City city)
    {
        if (family.Rental is not { } name || CareerWork.CatalogOf(world) is null) return Result<Building?>.Ok(null);
        if (!raised.TryGetValue(name, out var building)) return Result<Building?>.Fail($"'{name}' não existe em Rentals[]");
        if (building.City != city.Id) return Result<Building?>.Fail($"'{name}' fica em outra cidade");
        return world.Households.Count(h => h.Dwelling == building.Id) < DwellingCapacity.Of(world, building) ? Result<Building?>.Ok(building) : Result<Building?>.Fail($"'{name}' já está cheia");
    }

    /// <summary>#1367: a família de <paramref name="member"/> mora de aluguel ali desde antes: a conta de aluguel segue o anúncio, com o vencimento de quem não acabou de assinar.</summary>
    public static void Let(WorldState world, Building building, NpcId member)
    {
        if (world.FindNpc(member)?.Household is not { } household || CareerWork.CatalogOf(world)?.Bills.FirstOrDefault(b => b.TenantsOnly) is not { } bill) return;
        var ledger = world.CareersLedger();
        var rental = ledger.Rentals!.First(r => r.Building == building.Id.Value);
        ledger.SetTenancy(household.Value, rental.Landlord);
        var deal = ledger.TenancyOf(household.Value)!;
        deal.Rent = rental.Rent;
        deal.Building = rental.Building;
        world.CareersChanged();
    }

    public static Result<Unit> Seed(WorldState world, JsonObject root)
    {
        if (root["Rentals"] is not { } node) return Result<Unit>.Ok(Unit.Value);
        if (node is not JsonArray list) return No("Rentals: precisa ser uma lista");
        if (CareerWork.CatalogOf(world) is not { } careers) return Result<Unit>.Ok(Unit.Value); // sem carreiras não há conta de aluguel: as moradias não entram, como as profissões do começo
        if (careers.Bills.FirstOrDefault(b => b.TenantsOnly) is not { } bill) return No("Rentals: o cenário não tem conta de aluguel (Careers.bills com tenantsOnly)");
        var ledger = world.CareersLedger();
        for (int i = 0; i < list.Count; i++)
        {
            string at = $"Rentals[{i}]";
            if (list[i] is not JsonObject o || o["Name"]?.ToString() is not { Length: > 0 } name) return No($"{at}: {{Name, X, Y, Rent}}");
            var rental = ledger.Rentals?.Find(r => r.Name == name && ledger.Tenancies?.Exists(t => t.Building == r.Building) == true); // a que já tem família subiu antes dela
            if (rental is null)
            {
                var building = Raise(world, o, at);
                if (!building.IsSuccess) return No(building.Error!);
                rental = ledger.Rentals![^1];
            }

            if (o["Landlord"]?.ToString() is { Length: > 0 } owner)
            {
                if (world.Npcs.FirstOrDefault(n => n.Name == owner) is not { } person) return No($"{at}.Landlord: '{owner}' não existe nas famílias autoradas");
                rental.Landlord = person.Id.Value;
            }

            foreach (var deal in ledger.Tenancies?.Where(t => t.Building == rental.Building).ToList() ?? [])
            {
                if (world.FindNpc(new NpcId(rental.Landlord))?.Household?.Value == deal.Household) return No($"{at}.Landlord: '{o["Landlord"]}' mora de aluguel no próprio prédio");
                deal.Landlord = rental.Landlord;
                long day = world.CurrentDate.TotalMilliseconds / ((long)world.Calendar.HoursPerDay * WorldMillis.PerHour);
                // os vencimentos se espalham pelo período: os contratos não começaram todos no mesmo dia
                if (ledger.BillOf(deal.Household, bill.Id) is null) ledger.AddBill(new BillState { Household = deal.Household, Bill = bill.Id, NextIssueDay = day + bill.FirstIssueDay + deal.Household % bill.EveryDays });
            }
        }

        world.CareersChanged();
        return Result<Unit>.Ok(Unit.Value);
    }

    /// <summary>Ergue o prédio de um item de <c>Rentals</c> e o anuncia (o locador entra depois: ele pode ser de uma família que ainda não chegou).</summary>
    private static Result<Building> Raise(WorldState world, JsonObject o, string at)
    {
        static Result<Building> Bad(string why) => Result<Building>.Fail(why);
        if (o["Name"]?.ToString() is not { Length: > 0 } name) return Bad($"{at}: {{Name, X, Y, Rent}}");
        if (!Whole(o["X"], out int x) || !Whole(o["Y"], out int y)) return Bad($"{at}: X e Y inteiros");
        if (!Whole(o["Rent"], out int rent) || rent <= 0) return Bad($"{at}.Rent: 1 ou mais");
        int type = HouseTypeId, turn = 0;
        if (o["BuildingTypeId"] is { } t && !Whole(t, out type) || o["Orientation"] is { } r && (!Whole(r, out turn) || turn is not (0 or 90 or 180 or 270)))
            return Bad($"{at}: BuildingTypeId inteiro e Orientation 0, 90, 180 ou 270");
        if (!CityOccupancy.IsDwelling(world, type)) return Bad($"{at}.BuildingTypeId: o tipo {type} não é de moradia");
        if (world.ActiveCities().OrderBy(c => Far(c.Location, x, y)).ThenBy(c => c.Id.Value).FirstOrDefault() is not { } city) return Bad($"{at}: o cenário não tem cidade");
        var id = new BuildingId(world.NextBuildingId);
        var shape = world.ObjectCatalog?.Rooms?.ShapeFor(type) ?? BuildingSizes.For(world, id, type, 0); // o tamanho de casa que o cenário mobília, como o das famílias
        if (o["Width"] is not null || o["Depth"] is not null || o["Floors"] is not null)
        {
            int width = shape?.Width ?? 6, depth = shape?.Depth ?? 6, floors = 1;
            if (o["Width"] is { } w && !Whole(w, out width) || o["Depth"] is { } d && !Whole(d, out depth) || o["Floors"] is { } f && !Whole(f, out floors) || !new BuildingShape(width, depth, floors).IsValid || floors > BuildingShape.MaxFloors)
                return Bad($"{at}: Width e Depth de 3 a {BuildingShape.MaxSide}, Floors de 1 a {BuildingShape.MaxFloors}");
            shape = new BuildingShape(width, depth, floors);
        }

        var bounds = CityOccupancy.ResolveGrownBounds(world, city, CityPopulationQuery.Population(world, city.Id)).Bounds;
        var position = new CellCoord(x, y);
        var cells = BuildingFootprintGenerator.Generate(id, type, turn, shape).Select(c => new CellCoord(x + c.Cell.X, y + c.Cell.Y)).ToList();
        if (cells.Exists(c => !world.Map.TryGetCell(c, out var ground) || !world.Map.IsBuildable(ground)) || !CityOccupancy.IsFree(world, city, bounds, cells, id))
        {
            var candidate = new Building(id, city.Id, type, completedAtTick: 0, shape: shape);
            if (BuildingPlacementResolver.ResolveSized(candidate, city, world, bounds, chooseOrientation: true) is not { } found) return Bad($"{at}: nenhum lote livre para a moradia");
            (shape, position, turn) = (found.Shape, found.Lot.Position, found.Lot.Orientation);
        }

        var building = new Building(world.NextBuildingIdAndAdvance(), city.Id, type, completedAtTick: 0, position, turn, shape: shape);
        world.AddBuilding(building);
        (world.CareersLedger().Rentals ??= []).Add(new Rental { Building = building.Id.Value, Name = name, Rent = rent, Landlord = -1 });
        return Result<Building>.Ok(building);
    }

    private static int Far(CellCoord a, int x, int y) => Math.Max(Math.Abs(a.X - x), Math.Abs(a.Y - y));

    private static Result<Unit> No(string why) => Result<Unit>.Fail(why);

    private static bool Whole(JsonNode? node, out int value)
    {
        value = 0;
        return node is JsonValue v && v.TryGetValue(out value);
    }
}
