using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Cities.Houses;

/// <summary>#186: a casa aberta no dia a dia. Quem vai atrás de gente tem a mesa dela como um lugar a mais; quem está à mesa come da
/// despensa da casa e paga a quem atende; quem tem a despensa curta leva comida da porta. Nada nasce aqui: a comida sai da despensa de
/// quem serve e a moeda, da carteira de quem come.</summary>
public static class OpenHouses
{
    /// <summary>Quais prédios atendem agora: derivado, guardado no mundo e fora do snapshot.</summary>
    internal sealed class Index
    {
        public long Version = -1, Stamp = -1;
        public Building[] Open = [];
    }

    /// <summary>Os prédios que atendem gente de fora, por id.</summary>
    internal static Building[] Of(WorldState world)
    {
        var index = world.OpenHouseIndex;
        long version = Building.OpenVersion;
        if (index.Version == version && index.Stamp == world.BuildingsStamp) return index.Open;
        List<Building>? open = null;
        var all = world.Buildings;
        for (int i = 0; i < all.Count; i++)
            if (all[i].Open is not null) (open ??= []).Add(all[i]);
        open?.Sort((a, b) => a.Id.Value.CompareTo(b.Id.Value));
        index.Open = open?.ToArray() ?? [];
        index.Version = version;
        index.Stamp = world.BuildingsStamp;
        return index.Open;
    }

    /// <summary>A regra vale neste mundo: rua de verdade (a obra existe) e casa em que se entra sem campainha.</summary>
    internal static OpenHouseRules? RulesOf(WorldState world) =>
        world.StreetsOn && world.EconomyRules.Enabled && world.StreetRules.OpenHouses is { } rules
            && !LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.DoorbellVisits(world) ? rules : null;

    /// <summary>A casa pode receber agora? Não enquanto queima. Onde um jogador conduz um adulto da família, só com o sim dele (<paramref name="ask"/>: pergunta, se ainda não respondeu):
    /// é a despensa e o teto dele. Sem resposta, a porta fica fechada, e a casa sem gente fecha sozinha.</summary>
    internal static bool MayServe(WorldState world, Household home, Building? ask = null)
    {
        if (home.Dwelling is { } roof && LivingWorld.Simulation.Fire.Fires.Uninhabitable(world, roof.Value)) return false; // #1338: em chamas ninguém é recebido
        if (LifeOfferActs.DeciderOf(world, home) is not { } decider || LifeOffers.Agreed(world, decider, LifeOfferActs.Host, null, home.Id.Value) is not null) return true;
        if (ask is not null) LifeOfferActs.AskHost(world, decider, home, ask);
        return false;
    }

    /// <summary>A mesa aberta mais perto de <paramref name="from"/> a que a pessoa pode ir e pagar; nulo se não há.</summary>
    internal static CellCoord? TableNear(WorldState world, Npc npc, CellCoord from)
    {
        var open = Of(world);
        if (open.Length == 0 || RulesOf(world) is not { } rules) return null;
        CellCoord? best = null;
        int bestCells = int.MaxValue;
        foreach (var building in open)
        {
            var house = building.Open!;
            if (house.Seats <= 0 || building.City != npc.City || npc.Household?.Value == house.Household) continue;
            if (npc.Wallet.Amount < house.MealPrice * rules.VisitsPerMonth) continue;
            if (world.FindHousehold(new HouseholdId(house.Household)) is not { } home || !MayServe(world, home)) continue;
            int cells = Cells(home.Location, from);
            if (cells > rules.ReachCells || cells >= bestCells) continue;
            (best, bestCells) = (home.Location, cells);
        }
        return best;
    }

    /// <summary>#147: há uma mesa aberta até <paramref name="cells"/> células de <paramref name="at"/> (quem está ali está num lugar de lazer).</summary>
    internal static bool TableAt(WorldState world, CellCoord at, int cells)
    {
        foreach (var building in Of(world))
            if (building.Open!.Seats > 0 && world.FindHousehold(new HouseholdId(building.Open.Household)) is { } home && Cells(home.Location, at) <= cells && MayServe(world, home)) return true;
        return false;
    }

    /// <summary>Há casa aberta com cama (o caminho rápido de quem procura onde dormir).</summary>
    internal static bool AnyBed(WorldState world)
    {
        foreach (var building in Of(world))
            if (building.Open!.Beds > 0) return true;
        return false;
    }

    /// <summary>A cama livre de casa aberta para quem está a mais de <see cref="OpenHouseRules.LodgeCells"/> de casa, mais perto que a
    /// casa dele e que <paramref name="nearest"/> (a hospedagem achada antes); a noite é a parte do mês do aluguel, com folga de um terço.</summary>
    internal static GuestLodging.Room? BedFor(WorldState world, Npc npc, long homeDistance, long nearest)
    {
        if (world.StreetRules.OpenHouses is not { } rules || homeDistance <= rules.LodgeCells) return null;
        Building? best = null;
        long bestDistance = Math.Min(homeDistance, nearest);
        long nightly = 0;
        foreach (var building in Of(world))
        {
            var house = building.Open!;
            if (house.Beds <= 0 || building.Position is not { } position || house.Household == npc.Household?.Value) continue;
            long distance = Cells(npc.CurrentLocation, position);
            var asked = npc.ControllerId is null ? null : LifeOffers.Agreed(world, npc, LifeOfferActs.Night, null, building.Id.Value);
            if (npc.ControllerId is not null && asked is null) continue; // quem um jogador conduz só paga a noite que pediu, pelo preço que lhe disseram
            long price = asked is { Amount: > 0 } ? asked.Amount : NightPrice(world, house);
            if (distance >= bestDistance || npc.Wallet.Amount < price || house.Guests.Count + Sleeping(world, building, npc) >= house.Beds) continue;
            if (world.FindHousehold(new HouseholdId(house.Household)) is not { } host || !MayServe(world, host)) continue;
            (best, bestDistance, nightly) = (building, distance, price);
        }
        return best is null ? null : new GuestLodging.Room(best, null, nightly, DwellingCapacity.InteriorCellOf(best, best.Position!.Value));
    }

    private static long NightPrice(WorldState world, OpenHouse house) => Math.Max(1, house.BedRent * 4 / (3 * Math.Max(1, world.Calendar.DaysPerMonth)));

    /// <summary>A noite que <paramref name="npc"/>, longe de casa, pode pedir nesta casa; nulo sem cama livre, perto de casa ou sem moeda.</summary>
    internal static long? NightAt(WorldState world, Npc npc, Household mine, Building building) =>
        building.Open is { Beds: > 0 } house && Cells(npc.CurrentLocation, mine.Location) > world.StreetRules.OpenHouses!.LodgeCells
            && house.Guests.Count + Sleeping(world, building, npc) < house.Beds && NightPrice(world, house) is var price && npc.Wallet.Amount >= price ? price : null;

    private static int Sleeping(WorldState world, Building building, Npc asking)
    {
        int count = 0;
        foreach (var other in world.AliveNpcIndex.Alive)
            if (other.Id != asking.Id && (other.Interior is { } interior && interior.Building == building.Id && other.CurrentAction == ActionType.Sleep || GuestLodging.Kept(world, other, building))
                && (other.Household is not { } id || world.FindHousehold(id)?.Dwelling != building.Id)) count++;
        return count;
    }

    /// <summary>A pessoa mantém uma casa aberta com mesa (à noite ela fica em casa, para atender).</summary>
    internal static bool Keeps(WorldState world, Npc npc)
    {
        foreach (var building in Of(world))
            if (building.Open is { Seats: > 0 } house && house.Keeper == npc.Id.Value) return true;
        return false;
    }

    /// <summary>Quem sai a passeio e chega a uma casa aberta é freguês dela: com fome, come; sem fome, toma um copo; com a despensa de casa
    /// curta, leva comida. Sem lugar à mesa, sem ninguém da casa ali ou sem comida, não é atendido (e a casa sabe disso).</summary>
    internal static void Serve(WorldState world, Npc npc, long tick)
    {
        var open = Of(world);
        if (open.Length == 0) return;
        foreach (var building in open)
        {
            var house = building.Open!;
            if (house.Seats <= 0 || npc.Household?.Value == house.Household) continue;
            if (world.FindHousehold(new HouseholdId(house.Household)) is not { } home || home.Location != npc.CurrentLocation) continue;
            if (!MayServe(world, home, ask: building)) return;
            if (npc.ControllerId is null) ServeAt(world, npc, tick, house, home);
            else if (Host(world, home) is { } host) LifeOfferActs.AskMeal(world, npc, host, building, Order(world, npc, tick, house));
            return;
        }
    }

    /// <summary>O que quem chega pede: comida, se tem fome, senão um copo; e quanto custa.</summary>
    internal static (bool Hungry, long Price) Order(WorldState world, Npc npc, long tick, OpenHouse house) =>
        100 - npc.HungerAt(tick) >= world.NeedsRules.UrgencyThreshold / 2.0 ? (true, house.MealPrice) : (false, Math.Max(1, house.MealPrice / 3));

    /// <summary>As casas abertas em cuja porta <paramref name="npc"/> está, com alguém que o receba.</summary>
    internal static IEnumerable<(Building Building, Household Home)> AtDoor(WorldState world, Npc npc)
    {
        if (Extraordinary.Realtime.PowerMobility.Aloft(world, npc)) yield break; // #1368: por cima da porta não se bate nela
        foreach (var building in Of(world))
            if (building.Open!.Household != npc.Household?.Value && world.FindHousehold(new HouseholdId(building.Open.Household)) is { } home
                && home.Location == npc.CurrentLocation && MayServe(world, home) && Host(world, home) is not null) yield return (building, home);
    }

    /// <summary>O jogador pediu a refeição (ou, com <paramref name="goods"/>, a comida para levar) por até <paramref name="most"/>; o motivo, se já não dá.</summary>
    internal static string? Buy(WorldState world, Npc npc, long buildingId, bool goods, long most, long tick)
    {
        var (building, home) = AtDoor(world, npc).FirstOrDefault(d => d.Building.Id.Value == buildingId);
        if (building?.Open is not { Seats: > 0 } house || Host(world, home) is not { } host) return "não há quem atenda você aqui";
        long price = goods ? ToTake(world, npc, house, home).Cost : Order(world, npc, tick, house).Price;
        if (price > most) return "o preço mudou";
        if (goods) return TakeHome(world, npc, house, home, host) ? null : "a casa não tem comida de sobra";
        int served = house.Served;
        ServeAt(world, npc, tick, house, home);
        if (house.Served == served) return npc.Wallet.Amount < price ? $"faltam moedas: são {price}" : "não há lugar ou comida à mesa agora";
        LifeOfferActs.AskGoods(world, npc, host, building, ToTake(world, npc, house, home));
        return null;
    }

    private static void ServeAt(WorldState world, Npc npc, long tick, OpenHouse house, Household home)
    {
        if (Host(world, home) is not { } host) return;
        world.TouchBuildings(); // o hash guarda os prédios enquanto ninguém diz que mudaram
        if (house.SeatHour != tick) (house.SeatHour, house.Seated) = (tick, 0);
        if (++house.Seated > house.Seats) { house.TurnedAway++; return; }

        var econ = world.EconomyRules;
        var food = new ResourceType(econ.FoodResourceId);
        var (hungry, price) = Order(world, npc, tick, house);
        var what = hungry ? food : new ResourceType(econ.WaterResourceId);
        // a casa não serve a comida do próprio dia seguinte (na carestia, a da semana)
        if (home.Stock.GetValueOrDefault(what) <= (hungry ? Kept(world, home, 1) : home.Members.Count) || npc.Wallet.Amount < price) { house.TurnedAway++; return; }
        if (!home.Withdraw(what, 1).IsSuccess || !npc.TryDebitWallet(new Money(price)).IsSuccess) return;
        host.CreditWallet(new Money(price));
        world.RecordResourceConsumed(what, 1);
        if (hungry)
        {
            npc.SetHunger(Math.Max(npc.HungerAt(tick), ObjectUse.ConsumeLevel(world, food, ObjectEffectTargets.Hunger)), tick);
            house.Portions++;
        }
        npc.SetThirst(100, tick);
        house.Earn(HouseAct.Meal, price);
        house.Served++;
        house.ServedTotal++;
        if (npc.ControllerId is null) TakeHome(world, npc, house, home, host);
    }

    /// <summary>A comida que a casa guarda para si: a de <paramref name="days"/> dias ou, com a cozinha do celeiro da cidade aberta (#191), a de
    /// <see cref="OpenHouseRules.DearthKeepDays"/>. Quem vê a fila da panela não vende o pão dos filhos.</summary>
    private static long Kept(WorldState world, Household home, int days)
    {
        if (world.Dearth is { } dearth)
            foreach (var kitchen in dearth.Kitchens)
                if (world.FindWorkplace(new WorkplaceId(kitchen.Workplace))?.City == home.City)
                {
                    days = Math.Max(days, world.StreetRules.OpenHouses!.DearthKeepDays);
                    break;
                }
        return (long)home.Members.Count * days;
    }

    /// <summary>A comida levada da porta: quem tem menos de dois dias na despensa leva o que a casa tem de sobra e ele pode pagar.</summary>
    internal static (long Units, long Cost) ToTake(WorldState world, Npc npc, OpenHouse house, Household home)
    {
        if (npc.Household is not { } id || world.FindHousehold(id) is not { } mine) return default;
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        long people = Math.Max(1, mine.Members.Count);
        long wanted = people * 2 - mine.Stock.GetValueOrDefault(food);
        long spare = home.Stock.GetValueOrDefault(food) - Kept(world, home, 2);
        long price = GoodsPrice(world, house);
        long units = Math.Min(Math.Min(wanted, spare), npc.Wallet.Amount / price);
        return units <= 0 ? default : (units, units * price);
    }

    private static bool TakeHome(WorldState world, Npc npc, OpenHouse house, Household home, Npc host)
    {
        var (units, cost) = ToTake(world, npc, house, home);
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        if (units <= 0 || !home.Withdraw(food, units).IsSuccess) return false;
        npc.TryDebitWallet(new Money(cost));
        host.CreditWallet(new Money(cost));
        world.FindHousehold(npc.Household!.Value)!.Deposit(food, units);
        house.Portions += (int)units;
        house.Earn(HouseAct.Goods, cost);
        world.TouchBuildings();
        return true;
    }

    internal static long GoodsPrice(WorldState world, OpenHouse house) =>
        Math.Max(1, house.MealPrice * world.StreetRules.OpenHouses!.GoodsPricePm / Math.Max(1, world.StreetRules.OpenHouses.MealPricePm));

    /// <summary>Quem recebe: quem atende, se está em casa e acordado; senão outro adulto da casa.</summary>
    private static Npc? Host(WorldState world, Household home)
    {
        Npc? any = null;
        long keeper = -1;
        foreach (var building in Of(world))
            if (building.Open!.Household == home.Id.Value) keeper = building.Open.Keeper;
        foreach (var id in home.Members)
        {
            if (world.FindNpc(id) is not { IsAlive: true } npc || Cells(npc.CurrentLocation, home.Location) > world.StreetRules.OpenHouses!.HostCells || npc.CurrentAction == ActionType.Sleep
                || !OpenHouseDecision.CanHost(world, npc)) continue;
            if (npc.Id.Value == keeper) return npc;
            if (any is null || npc.Id.Value < any.Id.Value) any = npc;
        }
        return any;
    }

    /// <summary>A comida a mais que a casa que atende compra: o que sai por mês, na parte dos dias que a compra cobre.</summary>
    internal static long Larder(WorldState world, Household household, int purchaseDays)
    {
        foreach (var building in Of(world))
            if (building.Open is { Seats: > 0 } house && house.Household == household.Id.Value && MayServe(world, household))
                return house.Seats + (long)Math.Max(house.Portions, house.PortionsBefore) * purchaseDays / Math.Max(1, world.Calendar.DaysPerMonth);
        return 0;
    }

    /// <summary>A casa mora de aluguel numa cama de outra casa.</summary>
    internal static Building? GuestOf(WorldState world, Household household)
    {
        foreach (var building in Of(world))
            if (building.Open!.Guests.Contains(household.Id.Value) && household.Dwelling == building.Id) return building;
        return null;
    }

    internal static int Cells(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
}
