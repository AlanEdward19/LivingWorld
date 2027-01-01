using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Labor;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Houses;

/// <summary>#186: a casa que atende gente de fora, <c>Monthly</c>: cobra as camas, vira o mês de cada casa aberta (a que ficou sem gente
/// fecha; a que não dá conta amplia; a que passou a render de outro jeito muda de nome), acomoda quem procura cama e deixa outra casa
/// decidir abrir. Nada aqui declara um tipo de estabelecimento.</summary>
[LivingCapability("OPEN_HOUSES", Events = [WorldEventKind.HouseOpened, WorldEventKind.HouseClosed, WorldEventKind.BedTaken, WorldEventKind.BedLeft],
    Consumers = ["behavior.outing", "economy.wallet", "population.dwelling", "inspector.building"])]
[RunsAfter(typeof(WagePaymentSystem))]
public sealed class OpenHouseSystem : ISimulationSystem
{
    public const string SystemName = "cities-open-houses";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Monthly;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (OpenHouses.RulesOf(world) is not { } rules) return;
        var open = OpenHouses.Of(world).ToList();
        if (open.Count > 0) world.TouchBuildings();
        foreach (var building in open) Settle(world, ctx, rules, building);
        foreach (var city in world.ActiveCities().OrderBy(c => c.Id.Value))
        {
            FillBeds(world, ctx, rules, city);
            OpenHouseDecision.Consider(world, ctx, rules, city);
        }
    }

    private static void Settle(WorldState world, TickContext ctx, OpenHouseRules rules, Building building)
    {
        var house = building.Open!;
        var home = world.FindHousehold(new HouseholdId(house.Household));
        if (home is null || home.IsEmpty || home.Dwelling != building.Id || OpenHouseDecision.KeeperOf(world, home) is not { } heir)
        {
            Close(world, ctx, building, "sem-dono");
            return;
        }
        // passa a outro da casa quem morreu, saiu, foi preso ou passou a depender de cuidado, e quem se aposentou se há quem o substitua
        if (world.FindNpc(new NpcId(house.Keeper)) is not { IsAlive: true } keeper || keeper.Household != home.Id
            || (keeper != heir && (!OpenHouseDecision.CanHost(world, keeper) || HouseholdCare.IsRetired(world, keeper.Id))))
        {
            keeper = heir;
            house.Keeper = keeper.Id.Value;
            house.Name = HouseNaming.NameOf(world, house.NamedFor, keeper);
        }
        CollectRent(world, ctx, rules, building, house, keeper);
        OpenHouses.MayServe(world, home, ask: building);

        int turned = house.TurnedAway, served = house.Served;
        house.CloseMonth();
        if (house.IdleMonths >= rules.CloseMonths)
        {
            Close(world, ctx, building, "sem-gente");
            return;
        }
        if (house.Dominant != house.NamedFor)
        {
            house.NamedFor = house.Dominant;
            house.Name = HouseNaming.NameOf(world, house.NamedFor, keeper);
        }
        if (world.FindActiveCity(building.City) is not { } city) return;
        house.MealPrice = OpenHouseDecision.MealPrice(rules, OpenHouseDecision.FoodPrice(world, city));
        if (!house.Growing && turned > served && served > 0 && HouseConsent.May(world, home, building)) Grow(world, ctx, rules, city, building, house, home, keeper);
    }

    /// <summary>Mais gente voltou sem lugar do que foi atendida: com piso de sobra, mais lugares; sem piso, mais um andar.</summary>
    private static void Grow(WorldState world, TickContext ctx, OpenHouseRules rules, City city, Building building, OpenHouse house, Household home, Npc keeper)
    {
        int spare = OpenHouseDecision.FloorCells(building) - home.Members.Count * rules.CellsPerMember
            - house.Seats * rules.CellsPerSeat - house.Beds * rules.CellsPerBed;
        var fit = new HouseFit { Why = "sem-lugar", MealPrice = house.MealPrice, BedRent = house.BedRent };
        if (spare >= rules.CellsPerSeat * 2) fit.Seats = Math.Min(house.Seats, spare / rules.CellsPerSeat);
        else if (building.Shape is { Floors: < BuildingShape.MaxFloors }) fit.Floors = 1;
        else return;
        house.Growing = OpenHouseWorks.Start(world, ctx, city, building, home, keeper, fit) is not null;
    }

    private static void CollectRent(WorldState world, TickContext ctx, OpenHouseRules rules, Building building, OpenHouse house, Npc keeper)
    {
        foreach (long id in house.Guests.ToList())
        {
            var guest = world.FindHousehold(new HouseholdId(id));
            if (guest is null || guest.IsEmpty || guest.Dwelling != building.Id)
            {
                Leave(world, ctx, building, house, id, "saiu");
                continue;
            }
            if (world.FindNpc(guest.Head) is { IsAlive: true } head && head.TryDebitWallet(new Money(house.BedRent)).IsSuccess)
            {
                keeper.CreditWallet(new Money(house.BedRent));
                house.Earn(HouseAct.Bed, house.BedRent);
                guest.PayRent();
                continue;
            }
            if (guest.RecordUnpaidRent() <= rules.GraceMonths) continue;
            // sem pagar, volta para a casa dos pais, de favor; sem pais na cidade, fica sem teto
            if (ParentsHome(world, guest) is { } parents) world.MoveHousehold(guest, parents.Dwelling!.Value, parents.Location);
            else guest.Evict(ctx.CurrentTick);
            Leave(world, ctx, building, house, id, "atraso");
        }
    }

    private static Household? ParentsHome(WorldState world, Household guest)
    {
        if (world.FindNpc(guest.Head) is not { } head) return null;
        foreach (var parent in new[] { head.MotherId, head.FatherId })
            if (parent is { } id && world.FindNpc(id) is { IsAlive: true, Household: { } h } p && p.City == head.City
                && world.FindHousehold(h) is { IsHomeless: false, Dwelling: not null } home && home != guest) return home;
        return null;
    }

    private static void Leave(WorldState world, TickContext ctx, Building building, OpenHouse house, long household, string why)
    {
        house.Guests.Remove(household);
        if (why == "saiu") world.Ground!.Lodgers.Remove(household);
        ctx.LogEvent(WorldEventKind.BedLeft, $"{household}|{building.Id.Value}|{why}", sourceSystem: SystemName, causeEventId: house.Cause > 0 ? house.Cause : null);
    }

    /// <summary>#1338: o fogo levou a casa: ela fecha na hora, e quem alugava cama nela sai (a família dona a ergue de novo e decide outra vez se a abre).</summary>
    internal static void Burned(WorldState world, TickContext ctx, Building building, string why = "fogo")
    {
        if (building.Open is not { } house) return;
        foreach (long guest in house.Guests.ToList()) Leave(world, ctx, building, house, guest, why);
        Close(world, ctx, building, why);
        world.TouchBuildings();
    }

    private static void Close(WorldState world, TickContext ctx, Building building, string why)
    {
        var house = building.Open!;
        building.Open = null;
        ctx.LogEvent(WorldEventKind.HouseClosed, $"{building.Id.Value}|{house.Household}|{why}|{house.ServedTotal}|{house.Name}",
            sourceSystem: SystemName, causeEventId: house.Cause > 0 ? house.Cause : null);
    }

    /// <summary>Quem procura cama escolhe a casa aberta com cama livre mais perto da dele que pode pagar, e se muda.</summary>
    private static void FillBeds(WorldState world, TickContext ctx, OpenHouseRules rules, City city)
    {
        List<Building>? free = null;
        foreach (var b in OpenHouses.Of(world))
            if (b.City == city.Id && b.Open!.Guests.Count < b.Open.Beds) (free ??= []).Add(b);
        if (free is null) return;
        var want = OpenHouseDecision.Read(world, rules, city, long.MaxValue / 1000, free.Min(b => b.Open!.BedRent));
        foreach (var (npc, from, why) in want.Bed.OrderBy(w => w.Npc.Id.Value))
        {
            Building? best = null;
            int bestCells = int.MaxValue;
            foreach (var b in free)
            {
                if (b.Open!.Guests.Count >= b.Open.Beds || npc.Wallet.Amount < b.Open.BedRent * 2
                    || world.FindHousehold(new HouseholdId(b.Open.Household)) is not { } host || host.Id == npc.Household || !OpenHouses.MayServe(world, host)) continue;
                int cells = OpenHouses.Cells(host.Location, from);
                if (cells < bestCells && cells <= rules.ReachCells * 2) (best, bestCells) = (b, cells);
            }
            if (best is null) continue;
            if (npc.ControllerId is not null) LifeOfferActs.AskBed(world, npc, best); // morar noutra casa, e pagar por ela, é escolha do jogador
            else MoveIn(world, ctx, npc, best, why);
        }
    }

    /// <summary>A cama que o jogador aceitou; o motivo, se já não dá.</summary>
    internal static string? TakeBed(WorldState world, TickContext ctx, Npc npc, long buildingId, long rent)
    {
        if (OpenHouses.RulesOf(world) is not { } rules || world.FindBuilding(new BuildingId(buildingId)) is not { Open: { } house } building || building.City != npc.City
            || world.FindHousehold(new HouseholdId(house.Household)) is not { IsEmpty: false } host || host.Id == npc.Household || !OpenHouses.MayServe(world, host)) return "a casa já não aluga cama";
        if (house.Guests.Count >= house.Beds) return "a cama já foi alugada";
        if (house.BedRent > rent) return "o aluguel subiu";
        if (npc.Household is not { } id || world.FindHousehold(id) is not { } mine || OpenHouseDecision.BedNeed(world, rules, npc, mine) is not { } why) return "você já não procura cama";
        if (npc.Wallet.Amount < house.BedRent) return $"faltam moedas: são {house.BedRent} por mês";
        MoveIn(world, ctx, npc, building, why);
        return null;
    }

    /// <summary>A pessoa sai da casa cheia (ou da rua) para a cama alugada: casa própria de um só, com a parte dela da despensa; divide o
    /// pote e a mesa com quem a hospeda, como quem mora de favor, só que paga.</summary>
    private static void MoveIn(WorldState world, TickContext ctx, Npc npc, Building building, string why)
    {
        var house = building.Open!;
        var host = world.FindHousehold(new HouseholdId(house.Household))!;
        var old = npc.Household is { } id ? world.FindHousehold(id) : null;
        Household home;
        if (old is { Members.Count: 1 }) home = old;
        else
        {
            var stock = new Dictionary<LivingWorld.Domain.Geography.ResourceType, long>();
            if (old is not null)
            {
                foreach (var (resource, amount) in old.Stock.OrderBy(kv => kv.Key.Id).ToList())
                    if (amount / old.Members.Count is > 0 and var share && old.Withdraw(resource, share).IsSuccess) stock[resource] = share;
                HouseholdHead.Leave(world, old, npc);
                npc.LeaveHousehold(world.CurrentDate);
                HouseholdCleanup.DissolveIfEmpty(world, ctx, old);
            }
            home = new Household(world.NextHouseholdIdAndAdvance(), host.Location, npc.Id, [npc.Id], stock, city: npc.City);
            world.AddHousehold(home);
            npc.JoinHousehold(home.Id);
        }
        world.MoveHousehold(home, building.Id, host.Location);
        house.Guests.Add(home.Id.Value);
        if (!world.Ground!.Lodgers.Contains(home.Id.Value)) world.Ground.Lodgers.Add(home.Id.Value);
        ctx.LogEvent(WorldEventKind.BedTaken, $"{npc.Id.Value}|{building.Id.Value}|{home.Id.Value}|{house.BedRent}|{why}",
            sourceSystem: SystemName, causeEventId: house.Cause > 0 ? house.Cause : null);
    }
}
