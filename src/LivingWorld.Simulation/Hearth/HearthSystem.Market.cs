using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Hearth;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Hearth;

// Parte de HearthSystem — a lenha: comida ou lenha, comprar, catar, queimar; e a encomenda que o lenheiro e a fazenda leem.
public sealed partial class HearthSystem
{
    /// <summary>Quantas vezes o estoque que as casas procuram o lenheiro prepara de antemão (corta antes de o frio chegar).</summary>
    internal const double YardLead = 1.5;

    /// <summary>Quem vende na cidade: os lenheiros e os locais que fazem fibra e luz, em ordem de id.</summary>
    private sealed class CityShops
    {
        public readonly List<Workplace> Yards = [];
        public readonly List<Workplace> Fibre = [];
        public readonly List<Workplace> Lamp = [];
    }

    private static Dictionary<Guid, CityShops> ShopsByCity(WorldState world, HearthRules rules)
    {
        var shops = new Dictionary<Guid, CityShops>();
        var workplaces = world.Workplaces;
        for (int i = 0; i < workplaces.Count; i++)
        {
            var workplace = workplaces[i];
            int type = workplace.LocationType.Id;
            bool yard = type == rules.Yard.LocationTypeId, fibre = type == rules.Fibre.LocationTypeId, lamp = type == rules.Lamp.LocationTypeId;
            if (workplace.Closed || !(yard || fibre || lamp)) continue;
            if (!shops.TryGetValue(workplace.City.Value, out var shop)) shops[workplace.City.Value] = shop = new CityShops();
            if (yard) shop.Yards.Add(workplace);
            if (fibre) shop.Fibre.Add(workplace);
            if (lamp) shop.Lamp.Add(workplace);
        }
        return shops;
    }

    /// <summary>O local que passa a vender o que faz ganha o preço de partida (também o da cidade fundada depois).</summary>
    private static void EnsurePrices(WorldState world, HearthRules rules)
    {
        var workplaces = world.Workplaces;
        for (int i = 0; i < workplaces.Count; i++)
        {
            var workplace = workplaces[i];
            int type = workplace.LocationType.Id;
            if (type == rules.Yard.LocationTypeId) Ensure(workplace, rules.FuelResourceId, rules.FuelPrice);
            if (type == rules.Fibre.LocationTypeId && rules.Fibre.UnitsPerWorkerDay > 0) Ensure(workplace, rules.FibreResourceId, rules.Fibre.Price);
            if (type == rules.Lamp.LocationTypeId && rules.Lamp.UnitsPerWorkerDay > 0) Ensure(workplace, rules.LampResourceId, rules.Lamp.Price);
        }

        static void Ensure(Workplace workplace, int resource, long price)
        {
            if (!workplace.Prices.ContainsKey(new ResourceType(resource))) workplace.SetPrice(new ResourceType(resource), price);
        }
    }

    private void KeepWarm(WorldState world, TickContext ctx, HearthRules rules, HearthLedger ledger, Household household, HouseHearth house,
        CityWoods woods, CityShops? shop, in HouseView view, long day, HouseHearth? host)
    {
        var fuel = new ResourceType(rules.FuelResourceId);
        double outside = TodayC(world, household.Location);
        int need = NeedMilli(world, rules, household, outside);
        // o que a estação deve pedir de hoje até o fim do estoque procurado: o chefe prudente olha mais longe
        double prudence = 0.75 + (view.Keeper?.Personality.Conscientiousness ?? 50) / 200.0;
        int horizon = Math.Max(1, (int)Math.Round(rules.StoreDays * prudence));
        double expected = (Math.Max(need, ExpectedNeedMilli(world, rules, household, day)) + ExpectedNeedMilli(world, rules, household, day + horizon)) / 2.0;
        // #1338: quem mora de favor se senta ao fogo de quem acolhe, e só queima da lenha dele o que esse fogo não dá
        double cold = host is null ? 1 : host.NeedMilli == 0 ? 0 : 1 - Math.Min(1, host.BurnedMilli / (double)host.NeedMilli);
        need = (int)Math.Round(need * cold);
        expected *= cold;
        long stock = household.Stock.GetValueOrDefault(fuel);

        if (expected > 0)
        {
            double target = expected * horizon / 1000;
            if (stock < target * rules.RestockShare && view.Cash > 0 && shop is not null)
                stock += BuyFuel(world, rules, household, shop, view, stock, target, expected);
            double daysLeft = (stock * 1000 + house.EmberMilli) / expected;
            if (need > 0 && daysLeft < rules.GatherBelowDays) stock += Gather(world, ctx, rules, ledger, household, house, view, day);
            woods.OrderUnits += (long)Math.Ceiling(Math.Max(0, expected * rules.StoreDays * YardLead / 1000 - stock));
            woods.DailyNeedMilli += (long)expected;
        }

        Burn(world, ctx, rules, household, house, fuel, need, outside, cold);
    }

    /// <summary>Comida ou lenha: a casa gasta moeda a moeda no que mais lhe falta. O peso de mais um dia de cada coisa cai com os dias que
    /// ela já tem dela, a lenha pesa pelo frio esperado e por quem mora ali (a criança de colo e o velho contam mais), e o preço diz quanto
    /// de um dia uma moeda compra. A casa pobre com a despensa curta deixa a lenha; com bebê e frio forte, tira da comida.</summary>
    private static long BuyFuel(WorldState world, HearthRules rules, Household household, CityShops shop, in HouseView view, long stock, double target, double expected)
    {
        var fuel = new ResourceType(rules.FuelResourceId);
        long bought = 0, cash = view.Cash;
        double foodPrice = Math.Max(1, FoodPrice(world, shop));
        double foodPerDay = view.FoodPerDay;
        double foodWeight = rules.FoodWeight * view.Alive / (foodPrice * foodPerDay);
        double degrees = expected / Math.Max(1, NeedMilli(world, rules, household, rules.ComfortC - rules.PassiveC - 1)); // os graus que o fogo repõe
        for (int i = 0; i < shop.Yards.Count; i++)
        {
            var yard = shop.Yards[i];
            if (!yard.Prices.TryGetValue(fuel, out long price) || price <= 0) continue;
            long here = yard.Stock.GetValueOrDefault(fuel), take = 0;
            double warmth = rules.WarmthWeight * view.Frailty * degrees / rules.WarmthReferenceC / (price * expected / 1000);
            while (take < here && stock + bought + take < target && cash >= price)
            {
                double foodDays = (view.Pantry + (cash - price) / foodPrice) / foodPerDay;
                double woodDays = (stock + bought + take) * 1000 / expected;
                if (warmth / (1 + woodDays / rules.WarmthHalfDays) < foodWeight / (1 + foodDays / rules.FoodHalfDays)) break;
                take++;
                cash -= price;
            }
            if (take > 0) bought += Pay(world, household, yard, fuel, take, price);
        }
        return bought;
    }

    private static long FoodPrice(WorldState world, CityShops shop)
    {
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        for (int i = 0; i < shop.Fibre.Count; i++)
            if (shop.Fibre[i].Prices.TryGetValue(food, out long price) && price > 0) return price;
        return Math.Max(1, world.EconomyRules.PriceFloor.GetValueOrDefault(food.Id, 1));
    }

    /// <summary>A compra da casa: sai do bolso de quem tem mais até fechar a conta, entra no caixa de quem vende, a mercadoria muda de
    /// lugar. Devolve o que veio (0 se a moeda não chega).</summary>
    private static long Pay(WorldState world, Household household, Workplace seller, ResourceType resource, long quantity, long price)
    {
        long due = quantity * price;
        if (Richest(world, household, out long total) is not { } buyer || total < due || !seller.Withdraw(resource, quantity).IsSuccess) return 0;
        long left = due;
        for (var payer = buyer; payer is not null && left > 0; payer = Richest(world, household, out _)) // quem já pagou ficou sem moeda
        {
            long part = Math.Min(left, payer.Wallet.Amount);
            payer.TryDebitWallet(new Money(part));
            left -= part;
        }
        seller.CreditTreasury(new Money(due));
        household.Deposit(resource, quantity);
        world.RecordTrade(seller.Id, resource, world.CurrentDate.TotalHours / world.Calendar.HoursPerDay, quantity, due); // a encomenda da casa só entra no livro, como o conserto
        return quantity;
    }

    /// <summary>Quem da casa tem mais moeda (empate: o menor id) e a soma de todos; nulo se ninguém tem. Quem um jogador conduz só gasta por ordem dele, e o preso não gasta na vila: é a
    /// conta de toda compra da casa (a lenha, a candeia, o grão do celeiro).</summary>
    internal static Npc? Richest(WorldState world, Household household, out long total)
    {
        total = 0;
        Npc? richest = null;
        var members = household.Members;
        for (int i = 0; i < members.Count; i++)
        {
            if (world.FindNpc(members[i]) is not { IsAlive: true, ControllerId: null } npc || npc.Wallet.Amount <= 0 || world.IsHeld(npc.Id)
                || world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LivingWorld.Domain.Population.Body.LifeStage.Child) continue;
            total += npc.Wallet.Amount;
            if (richest is null || npc.Wallet.Amount > richest.Wallet.Amount
                || (npc.Wallet.Amount == richest.Wallet.Amount && npc.Id.Value < richest.Id.Value)) richest = npc;
        }
        return richest;
    }

    /// <summary>Dá para ir à mata hoje: sem temporal nem neve funda.</summary>
    internal static bool WoodsOpen(WorldState world, CellCoord cell) =>
        WeatherNow.RowAt(world, cell) is not { } row || !row.Storm && row.SnowMm < world.ClimateRules.Weather!.CartStopSnowCm;

    /// <summary>Sem lenha nem com que comprar: alguém da casa passa o dia na mata comum. Quem não tem emprego vai primeiro; sem ele, quem
    /// trabalha perde o dia quando a lenha acabou de todo. Custa o dia e fome; com a mata vazia, neve funda ou temporal, não há o que catar.</summary>
    private static long Gather(WorldState world, TickContext ctx, HearthRules rules, HearthLedger ledger, Household household, HouseHearth house, in HouseView view, long day)
    {
        if (rules.GatherUnitsPerDay <= 0) return 0;
        var who = view.Idle ?? (household.Stock.GetValueOrDefault(new ResourceType(rules.FuelResourceId)) == 0 ? view.Worker : null);
        if (who is null || who.HungerAt(ctx.CurrentTick) <= rules.GatherHunger) return 0;
        if (!WoodsOpen(world, household.Location)) return 0;
        long got = HearthSetup.TakeFromWoods(world, rules, ledger, household.City, rules.GatherUnitsPerDay);
        if (got <= 0) return 0;
        var fuel = new ResourceType(rules.FuelResourceId);
        household.Deposit(fuel, got);
        world.RecordResourceProduced(fuel, got);
        house.Gatherer = who.Id.Value;
        house.GatherDay = day;
        if (rules.GatherHunger > 0) who.SetHunger(Math.Max(0, who.HungerAt(ctx.CurrentTick) - rules.GatherHunger), ctx.CurrentTick);
        return got;
    }

    /// <summary>O fogo do dia: queima o que o frio pede; com pouca lenha, faz render. Os graus que faltam ficam dentro de casa.</summary>
    private static void Burn(WorldState world, TickContext ctx, HearthRules rules, Household household, HouseHearth house, ResourceType fuel, int need, double outside, double cold)
    {
        bool wasWarm = house.NeedMilli == 0 || house.BurnedMilli > 0;
        house.NeedMilli = need;
        house.BurnedMilli = 0;
        house.ChillCenti = 0;
        if (need <= 0) return;

        long have = household.Stock.GetValueOrDefault(fuel) * 1000 + house.EmberMilli;
        double days = have / (double)need;
        double share = days >= rules.RationBelowDays || rules.RationBelowDays <= 0 ? 1 : Math.Max(rules.RationFloor, days / rules.RationBelowDays);
        int burn = (int)Math.Min(have, Math.Round(need * share));
        long open = house.EmberMilli >= burn ? 0 : (burn - house.EmberMilli + 999) / 1000;
        if (open > 0 && household.Withdraw(fuel, open).IsSuccess)
        {
            house.EmberMilli += (int)(open * 1000);
            world.RecordResourceConsumed(fuel, open);
        }
        house.EmberMilli -= burn;
        house.BurnedMilli = burn;
        house.ChillCenti = (int)Math.Round((rules.ComfortC - rules.PassiveC - outside) * Leaks(world, household) * 100 * cold * (1 - burn / (double)need));
        if (burn != 0 || !wasWarm) return;
        ctx.LogEvent(WorldEventKind.HouseWentCold, $"{household.Id.Value}|{house.ChillCenti}", sourceSystem: SystemName);
        for (int i = 0; i < household.Members.Count; i++) // #147: a segurança de quem mora ali é relida ao acordar
            if (world.FindNpc(household.Members[i]) is { } npc) LivingWorld.Simulation.Behavior.Needs.InnerNeeds.Lived(npc);
    }

    /// <summary>O mundo que começa no meio do dia (<c>StartHour</c>) só vê o passe da casa à meia-noite: as casas abrem com o fogo e a candeia
    /// acesos, e queimam a lenha das horas que faltam para o dia acabar.</summary>
    internal static void OpenDuringTheDay(WorldState world, HearthRules rules, HearthLedger ledger)
    {
        long hour = world.CurrentDate.TotalHours % world.Calendar.HoursPerDay;
        if (hour == 0) return;
        var fuel = new ResourceType(rules.FuelResourceId);
        int lampPerNight = LampMilliPerNight(world, rules);
        foreach (var household in world.Households)
        {
            if (household.LostHome || household.Members.Count == 0) continue;
            var house = ledger.HouseOrNew(household.Id.Value);
            house.LampOn = lampPerNight <= 0 || household.Stock.GetValueOrDefault(new ResourceType(rules.LampResourceId)) * 1000 >= lampPerNight;
            int need = ExpectedNeedMilli(world, rules, household, world.CurrentDate.TotalHours / world.Calendar.HoursPerDay); // o tempo do 1º dia ainda não existe: vale o de costume
            int left = (int)Math.Round(need * (1 - hour / (double)world.Calendar.HoursPerDay));
            long open = (left + 999) / 1000;
            if (left <= 0 || !household.Withdraw(fuel, open).IsSuccess) continue; // sai da lenha com que a casa nasce: não é consumo do mundo, que ainda não andou
            house.NeedMilli = need;
            house.BurnedMilli = left;
            house.EmberMilli = (int)(open * 1000) - left;
        }
    }

    /// <summary>A encomenda da cidade é o que falta às casas menos o que já está pronto para vender.</summary>
    private static void CloseOrders(WorldState world, HearthRules rules, HearthLedger ledger, Dictionary<Guid, CityShops> shops)
    {
        foreach (var woods in ledger.Cities)
        {
            if (!shops.TryGetValue(woods.City, out var shop)) continue;
            woods.OrderUnits = Math.Max(0, woods.OrderUnits - Ready(shop.Yards, rules.FuelResourceId));
            woods.SeasonOrderMilli += (woods.OrderUnits * 1000 - woods.SeasonOrderMilli) / world.Calendar.DaysPerMonth;
            woods.FibreOrderUnits = Math.Max(0, woods.FibreOrderUnits - Ready(shop.Fibre, rules.FibreResourceId));
            woods.LampOrderUnits = Math.Max(0, woods.LampOrderUnits - Ready(shop.Lamp, rules.LampResourceId));
        }

        static long Ready(List<Workplace> places, int resource)
        {
            long ready = 0;
            for (int i = 0; i < places.Count; i++) ready += places[i].Stock.GetValueOrDefault(new ResourceType(resource));
            return ready;
        }
    }
}
