using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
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

    public static Result<Unit> Seed(WorldState world, JsonObject root)
    {
        if (root["Rentals"] is not { } node) return Result<Unit>.Ok(Unit.Value);
        if (node is not JsonArray list) return No("Rentals: precisa ser uma lista");
        if (CareerWork.CatalogOf(world) is not { } careers) return Result<Unit>.Ok(Unit.Value); // sem carreiras não há conta de aluguel: as moradias não entram, como as profissões do começo
        if (!careers.Bills.Any(b => b.TenantsOnly)) return No("Rentals: o cenário não tem conta de aluguel (Careers.bills com tenantsOnly)");
        for (int i = 0; i < list.Count; i++)
        {
            string at = $"Rentals[{i}]";
            if (list[i] is not JsonObject o || o["Name"]?.ToString() is not { Length: > 0 } name) return No($"{at}: {{Name, X, Y, Rent}}");
            if (!Whole(o["X"], out int x) || !Whole(o["Y"], out int y)) return No($"{at}: X e Y inteiros");
            if (!Whole(o["Rent"], out int rent) || rent <= 0) return No($"{at}.Rent: 1 ou mais");
            int type = HouseTypeId, turn = 0;
            if (o["BuildingTypeId"] is { } t && !Whole(t, out type) || o["Orientation"] is { } r && (!Whole(r, out turn) || turn is not (0 or 90 or 180 or 270))) return No($"{at}: BuildingTypeId inteiro e Orientation 0, 90, 180 ou 270");
            if (!CityOccupancy.IsDwelling(world, type)) return No($"{at}.BuildingTypeId: o tipo {type} não é de moradia");
            if (world.ActiveCities().OrderBy(c => Far(c.Location, x, y)).ThenBy(c => c.Id.Value).FirstOrDefault() is not { } city) return No($"{at}: o cenário não tem cidade");
            long landlord = -1;
            if (o["Landlord"]?.ToString() is { Length: > 0 } owner)
            {
                if (world.Npcs.FirstOrDefault(n => n.Name == owner) is not { } person) return No($"{at}.Landlord: '{owner}' não existe nas famílias autoradas");
                landlord = person.Id.Value;
            }

            var id = new BuildingId(world.NextBuildingId);
            var shape = world.ObjectCatalog?.Rooms?.ShapeFor(type) ?? BuildingSizes.For(world, id, type, 0); // o tamanho de casa que o cenário mobília, como o das famílias
            if (o["Width"] is not null || o["Depth"] is not null || o["Floors"] is not null)
            {
                int width = shape?.Width ?? 6, depth = shape?.Depth ?? 6, floors = 1;
                if (o["Width"] is { } w && !Whole(w, out width) || o["Depth"] is { } d && !Whole(d, out depth) || o["Floors"] is { } f && !Whole(f, out floors) || !new BuildingShape(width, depth, floors).IsValid || floors > BuildingShape.MaxFloors)
                    return No($"{at}: Width e Depth de 3 a {BuildingShape.MaxSide}, Floors de 1 a {BuildingShape.MaxFloors}");
                shape = new BuildingShape(width, depth, floors);
            }

            var bounds = CityOccupancy.ResolveGrownBounds(world, city, CityPopulationQuery.Population(world, city.Id)).Bounds;
            var position = new CellCoord(x, y);
            var cells = BuildingFootprintGenerator.Generate(id, type, turn, shape).Select(c => new CellCoord(x + c.Cell.X, y + c.Cell.Y)).ToList();
            if (cells.Exists(c => !world.Map.TryGetCell(c, out var ground) || !world.Map.IsBuildable(ground)) || !CityOccupancy.IsFree(world, city, bounds, cells, id))
            {
                var candidate = new Building(id, city.Id, type, completedAtTick: 0, shape: shape);
                if (BuildingPlacementResolver.ResolveSized(candidate, city, world, bounds, chooseOrientation: true) is not { } found) return No($"{at}: nenhum lote livre para a moradia");
                (shape, position, turn) = (found.Shape, found.Lot.Position, found.Lot.Orientation);
            }

            var building = new Building(world.NextBuildingIdAndAdvance(), city.Id, type, completedAtTick: 0, position, turn, shape: shape);
            world.AddBuilding(building);
            (world.CareersLedger().Rentals ??= []).Add(new Rental { Building = building.Id.Value, Name = name, Rent = rent, Landlord = landlord });
        }

        world.CareersChanged();
        return Result<Unit>.Ok(Unit.Value);
    }

    private static int Far(CellCoord a, int x, int y) => Math.Max(Math.Abs(a.X - x), Math.Abs(a.Y - y));

    private static Result<Unit> No(string why) => Result<Unit>.Fail(why);

    private static bool Whole(JsonNode? node, out int value)
    {
        value = 0;
        return node is JsonValue v && v.TryGetValue(out value);
    }
}
