using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cities.Houses;

/// <summary>#186: o piso que sobra nos prédios que já existem. Quem abre um ofício olha primeiro para ele: a frente da própria casa, um
/// prédio que ninguém usa, ou a oficina de outro com lugar; só levanta prédio novo quando nada disso serve. É daí que saem a casa com
/// oficina embaixo, o prédio reocupado e o prédio de vários ofícios.</summary>
internal static class SpareRoom
{
    /// <summary>Onde cabe o ofício e a quem se paga a entrada (o foro): −1 = a ninguém (a casa é dele), 0 = à cidade, outro = o dono.</summary>
    internal readonly record struct Room(Building Building, long PayTo);

    /// <summary>As células de piso que ninguém usa: tira quem mora, os lugares e camas da casa aberta e as vagas das oficinas abertas.</summary>
    internal static int Cells(WorldState world, OpenHouseRules rules, Building building)
    {
        int spare = OpenHouseDecision.FloorCells(building);
        foreach (var home in world.Households)
            if (home.Dwelling == building.Id) spare -= home.Members.Count * rules.CellsPerMember;
        if (building.Open is { } open) spare -= open.Seats * rules.CellsPerSeat + open.Beds * rules.CellsPerBed;
        foreach (var shop in world.Workplaces)
            if (shop.Building == building.Id && !shop.Closed) spare -= Math.Max(1, shop.Employees.Count) * rules.CellsPerWorker;
        return spare;
    }

    internal static Room? For(WorldState world, Npc founder, int workers)
    {
        if (!world.StreetsOn || !world.StreetRules.VentureIsWork || OpenHouses.RulesOf(world) is not { WorkshopInside: true } rules) return null;
        int need = Math.Max(1, workers) * rules.CellsPerWorker;
        var busy = new HashSet<long>();
        foreach (var work in world.Ground!.Builds) if (!work.IsWater) busy.Add(work.Building); // o poço do quintal (#194) não ocupa a casa

        var home = founder.Household is { } h ? world.FindHousehold(h) : null;
        if (home?.Dwelling is { } own && world.FindBuilding(own) is { UnderWork: null, Position: not null } house && !busy.Contains(own.Value)
            && OpenHouseDecision.IsHost(world, home, own) && HouseConsent.May(world, home, house) && Cells(world, rules, house) >= need) return new Room(house, -1);

        var lived = new HashSet<BuildingId>();
        foreach (var other in world.Households)
            if (!other.IsEmpty && other.Dwelling is { } d) lived.Add(d);
        var shops = new Dictionary<BuildingId, (int Open, long Owner)>();
        foreach (var shop in world.Workplaces.OrderBy(w => w.Id.Value))
            if (shop.Building is { } b)
            {
                var had = shops.GetValueOrDefault(b);
                shops[b] = (had.Open + (shop.Closed ? 0 : 1), had.Owner != 0 ? had.Owner : shop.Owner?.Value ?? 0);
            }

        Building? best = null;
        int bestRank = int.MaxValue, bestCells = int.MaxValue;
        var from = home?.Location ?? founder.CurrentLocation;
        foreach (var building in world.Buildings)
        {
            if (building.City != founder.City || building.UnderWork is not null || building.Position is not { } at || lived.Contains(building.Id)
                || busy.Contains(building.Id.Value)) continue;
            bool isShop = shops.TryGetValue(building.Id, out var use);
            if (!isShop && !CityOccupancy.IsDwelling(world, building.BuildingTypeId)) continue; // o salão e o celeiro são de todos
            if (OwnerOf(world, building) is { } deed and > 0 && !HouseConsent.Answers(world, deed)) continue; // #171: a casa vazia espera o dono poder tratar dela
            int rank = isShop && use.Open > 0 ? 1 : 0; // o prédio parado primeiro
            int cells = OpenHouses.Cells(at, from);
            if (rank > bestRank || (rank == bestRank && cells >= bestCells) || Cells(world, rules, building) < need) continue;
            (best, bestRank, bestCells) = (building, rank, cells);
        }
        return best is null ? null : new Room(best, OwnerOf(world, best) ?? (shops.TryGetValue(best.Id, out var owned) ? owned.Owner : 0));
    }

    /// <summary>O dono escrito da casa (#171): 0 = a comuna, que recebe pela cidade; nulo = prédio sem título.</summary>
    private static long? OwnerOf(WorldState world, Building building) =>
        world.TenureOn && world.Titles?.HomeOf(building.Id.Value) is { } title ? Math.Max(0, title.Owner) : null;

    /// <summary>O foro de entrada vai a quem é dono do prédio; sem dono vivo, à cidade. Devolve se foi pago a uma pessoa.</summary>
    internal static bool PayOwner(WorldState world, Room room, long fee)
    {
        if (room.PayTo <= 0 || fee <= 0 || world.FindNpc(new NpcId(room.PayTo)) is not { IsAlive: true } owner) return false;
        owner.CreditWallet(new Money(fee));
        return true;
    }
}
