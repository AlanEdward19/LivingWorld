using System.Globalization;
using System.Runtime.CompilerServices;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Phones;
using LivingWorld.Simulation.Population.Family;

namespace LivingWorld.Simulation.Players;

/// <summary>#941: alugar um quarto na hospedagem em que se está e sair dela quando se quer. A regra é a do morador (<see cref="LodgingSystem"/>): vaga, carteira de quem chefia, aluguel e carência.</summary>
internal static class LodgingRequests
{
    internal const string RoomVerb = "room", LeaveVerb = "leave-room";

    private sealed class Rents { internal long Hour = -1; internal readonly Dictionary<long, long> Of = []; }

    private static readonly ConditionalWeakTable<WorldState, Rents> Cache = new();

    /// <summary>O aluguel de hoje, o mesmo que o mês cobra; guardado por hora, porque a oferta é refeita a cada olhada.</summary>
    private static long RentOf(WorldState world, Building building)
    {
        var rents = Cache.GetOrCreateValue(world);
        if (rents.Hour != world.CurrentDate.TotalHours) { rents.Hour = world.CurrentDate.TotalHours; rents.Of.Clear(); }
        if (rents.Of.TryGetValue(building.Id.Value, out long known)) return known;
        var recipe = world.CityCatalog.BuildingRecipes[building.BuildingTypeId];
        return rents.Of[building.Id.Value] = world.FindCity(building.City) is { } city ? BuildingValuation.RentOf(new ValuationContext(world, city), building, recipe) : recipe.Lodging!.RentPerMonth;
    }

    private static bool IsLodging(WorldState world, Building building) =>
        world.CityCatalog.BuildingRecipes.TryGetValue(building.BuildingTypeId, out var recipe) && recipe.Lodging is not null && world.Workplaces.Any(w => w.Building == building.Id);

    /// <summary>As hospedagens da cidade com vaga, em ordem de prédio; <paramref name="where"/> escolhe antes de contar os hóspedes. A assombrada ninguém procura (#217), como o morador.</summary>
    private static IEnumerable<Building> WithRoom(WorldState world, Npc npc, Func<Building, bool>? where = null)
    {
        if (!world.EconomyRules.Enabled || !world.CityCatalog.HasLodging) return [];
        return world.Buildings.Where(b => b.City == npc.City && b.Position is not null && b.UnderWork is null && IsLodging(world, b) && where?.Invoke(b) != false
            && !LivingWorld.Simulation.Extraordinary.Afterlife.Haunting.Shunned(world, b.Id) && !Fires.Uninhabitable(world, b.Id.Value)
            && world.Households.Count(h => h.Dwelling == b.Id && !h.IsEmpty) < DwellingCapacity.Of(world, b)).OrderBy(b => b.Id.Value);
    }

    private static bool At(WorldState world, Npc npc, Building building) => PlayerGround.InsideBuilding(world, npc) == building.Id.Value
        || PlayerGround.DoorOf(building) is { } door && Near(npc.CurrentLocation, door.Doorstep);

    private static bool Near(LivingWorld.Domain.Geography.CellCoord a, LivingWorld.Domain.Geography.CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)) <= 1;

    /// <summary>O que cabe pedir agora: o quarto da hospedagem em que se está (sem morar nela), ou sair do quarto em que se mora.</summary>
    internal static void Offer(WorldState world, Npc npc, Household? home, Action<string, string> add)
    {
        if (!world.CityCatalog.HasLodging || home is not null && !RentalWork.Decides(world, npc, home)) return;
        if (PlayerHome.LodgingOf(world, npc) is not null) add(LeaveVerb, "Sair do quarto da pensão");
        foreach (var inn in WithRoom(world, npc, b => home?.Dwelling != b.Id && At(world, npc, b)))
            add($"{RoomVerb}:{inn.Id.Value}", $"Alugar quarto ({RentOf(world, inn)} por mês)");
    }

    /// <summary>Muda a família para o quarto; o motivo, se não dá.</summary>
    internal static string? Take(WorldState world, Npc npc, string building)
    {
        if (world.FindBuilding(new BuildingId(long.Parse(building, CultureInfo.InvariantCulture))) is not { } inn || !IsLodging(world, inn)) return "a pensão já não existe";
        var home = npc.Household is { } h && world.FindHousehold(h) is { } own ? own : null;
        long rent = RentOf(world, inn);
        if (home is not null && LodgingSystem.WhyNot(world, home, inn.Id.Value, rent) is { } why) return why; // antes de entregar as chaves de onde mora
        if (home is not null && world.Careers?.TenancyOf(home.Id.Value) is not null && RentalWork.Leave(world, npc) is { } owes) return owes;
        if (home is null && npc.Wallet.Amount < rent) return $"faltam {rent - npc.Wallet.Amount} moedas para o primeiro mês ({rent})";
        return LodgingSystem.Lodge(world, home ?? SoloHousehold.Found(world, npc), inn.Id.Value, rent);
    }

    /// <summary>Sai do quarto: o aluguel para de correr, e ele está sem teto até achar outro lugar.</summary>
    internal static string? Leave(WorldState world, Npc npc)
    {
        if (PlayerHome.LodgingOf(world, npc) is null || npc.Household is not { } h || world.FindHousehold(h) is not { } home) return "você não mora em pensão";
        home.Evict(world.CurrentDate.TotalHours, onItsOwn: true);
        return null;
    }

    /// <summary>A hospedagem com vaga mais perto do corpo, que a carteira dele paga, e a soleira dela.</summary>
    internal static (LivingWorld.Domain.Geography.CellCoord Door, long Rent)? Nearest(WorldState world, Npc npc) => WithRoom(world, npc)
        .Select(b => (Building: b, Door: PlayerGround.DoorOf(b)?.Doorstep ?? b.Position!.Value)).Where(b => RentOf(world, b.Building) <= npc.Wallet.Amount)
        .OrderBy(b => Math.Max(Math.Abs(b.Door.X - npc.CurrentLocation.X), Math.Abs(b.Door.Y - npc.CurrentLocation.Y))).ThenBy(b => b.Building.Id.Value)
        .Select(b => ((LivingWorld.Domain.Geography.CellCoord, long)?)(b.Door, RentOf(world, b.Building))).FirstOrDefault();
}
