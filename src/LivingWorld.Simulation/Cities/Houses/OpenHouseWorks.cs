using System.Text.Json.Serialization;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Houses;

/// <summary>#186: o que a obra dentro do prédio prepara: lugares à mesa, camas e, na ampliação, andares.</summary>
public sealed class HouseFit
{
    public int Seats { get; set; }
    public int Beds { get; set; }
    /// <summary>A falta que levou à obra e uma das pessoas em que ela foi vista.</summary>
    public string Why { get; set; } = "";
    public long SeenIn { get; set; } = -1;
    public long MealPrice { get; set; }
    public long BedRent { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Floors { get; set; }

    // #218: a reforma de uma parte da casa (nulo = a obra prepara lugares e camas)
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Part { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Level { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string Tech { get; set; } = "";
    /// <summary>A primeira obra com a técnica: cultura e vetor da tecnologia que nasce quando ela fica pronta.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Trial { get; set; }
}

/// <summary>#186: a obra da casa aberta: gente, horas e material como qualquer obra (<see cref="BuildWorks"/>), dentro de um prédio que
/// segue em uso. Pronta, a casa passa a atender; ampliada, ganha andar.</summary>
internal static class OpenHouseWorks
{
    internal static BuildWork? Start(WorldState world, TickContext ctx, City city, Building building, Household home, Npc keeper, HouseFit fit)
    {
        var rules = world.StreetRules.OpenHouses!;
        long hours = fit.Floors > 0 ? world.StreetRules.HouseHours / 2 * fit.Floors : fit.Seats * rules.SeatHours + fit.Beds * rules.BedHours;
        long units = fit.Floors > 0 ? world.StreetRules.HouseMaterialUnits / 2 * fit.Floors : (fit.Seats + fit.Beds) * rules.UnitsPerPlace;
        // a casa só começa o que a moeda dela paga com folga: metade da obra a jornal
        if (PavingDecision.MeansOf(world, home.Id.Value) < hours * PavingDecision.DayWage(world) / Math.Max(1, world.StreetRules.CrewHoursPerDay) / 2) return null;
        return BuildWorks.OpenInside(world, ctx, city, building, home.Location, home.Id.Value, keeper.Id.Value, hours, units, fit,
            $"{building.Id.Value}|{fit.Why}|{fit.SeenIn}|{fit.Seats}|{fit.Beds}|{fit.Floors}");
    }

    /// <summary>A obra acabou: a casa abre (ou cresce). O que ficou pronto fica na casa: se a família que pagou se mudou nesse dia, é de quem mora nela agora e a quer abrir.</summary>
    internal static void Finished(WorldState world, TickContext ctx, BuildWork work, Building building, long done)
    {
        if (work.Fit is not { } fit) return;
        world.TouchBuildings();
        if (fit.Floors > 0 && building.Shape is { } shape)
        {
            var taller = building.Reshaped(shape with { Floors = Math.Min(BuildingShape.MaxFloors, shape.Floors + fit.Floors) });
            world.ReplaceBuilding(building, taller);
            building = taller;
        }
        if (building.Open is { } open)
        {
            open.Growing = false;
            open.Seats += fit.Seats;
            open.Beds += fit.Beds;
            return;
        }
        if (fit.Seats + fit.Beds == 0 || HomeIn(world, building, work.Household) is not { } home) return;
        if (OpenHouseDecision.KeeperOf(world, home) is not { } keeper) return;
        building.Open = open = new OpenHouse
        {
            Household = home.Id.Value,
            Keeper = keeper.Id.Value,
            Seats = fit.Seats,
            Beds = fit.Beds,
            MealPrice = fit.MealPrice,
            BedRent = fit.BedRent,
            SinceTick = ctx.CurrentTick,
            Why = fit.Why,
        };
        open.NamedFor = open.Dominant;
        open.Name = HouseNaming.NameOf(world, open.NamedFor, keeper);
        open.Cause = ctx.LogEvent(WorldEventKind.HouseOpened,
            $"{building.Id.Value}|{home.Id.Value}|{keeper.Id.Value}|{open.Seats}|{open.Beds}|{open.Why}|{open.Name}",
            sourceSystem: OpenHouseSystem.SystemName, causeEventId: done > 0 ? done : null);
    }

    /// <summary>A família que pagou, se ainda mora ali; senão a que mora agora, se a casa é dela para mexer.</summary>
    private static Household? HomeIn(WorldState world, Building building, long payer)
    {
        if (world.FindHousehold(new HouseholdId(payer)) is { IsEmpty: false } paid && paid.Dwelling == building.Id) return paid;
        foreach (var home in world.Households.OrderBy(h => h.Id.Value))
            if (!home.IsEmpty && home.Dwelling == building.Id) return HouseConsent.May(world, home, building) ? home : null;
        return null;
    }
}
