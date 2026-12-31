using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;

namespace LivingWorld.Simulation.Economy.Supply;

/// <summary>O frete entre oficinas (#179, <see cref="LivingWorld.Domain.Invention.HaulRules.Freight"/>): o insumo que uma oficina ou a cidade compra
/// de outra só chega se um empregado o trouxer. Ele sai no horário de trabalho, com o meio que tem em casa, pega e paga na banca de quem
/// vende, e volta; o que não coube pede outra ida. A cidade que compra de uma banca sem empregado chama um morador e paga a ida dele. Sem
/// ninguém que possa ir, nada chega. No caminho a carga está nas mãos dele
/// (<see cref="Hands.Freight"/>): está na conta do mundo a cada tick e cai com ele se ele morre.</summary>
internal static class Freight
{
    /// <summary>O destino que é o depósito da cidade, e não uma oficina (a oficina de id 0 existe).</summary>
    internal const long City = -1;

    internal static bool On(WorldState world) => Transport.On(world) && world.InventionRules!.Haul!.Freight;

    internal static FreightOrder? OrderOf(WorldState world, long npcId)
    {
        if (world.Invention?.FreightOrders is not { Count: > 0 } orders) return null;
        foreach (var o in orders) if (o.CarrierId == npcId) return o;
        return null;
    }

    /// <summary>Aonde o portador vai agora: à banca de quem vende ou, carregado, a quem comprou.</summary>
    internal static CellCoord? TargetOf(WorldState world, Npc npc) =>
        OrderOf(world, npc.Id.Value) is { } o ? o.Loaded ? DestinationOf(world, o) : world.FindWorkplace(new WorkplaceId(o.From))?.Location : null;

    /// <summary>Na estrada com a encomenda, indo buscar ou levando: segue até chegar, como quem busca água (<see cref="WaterFetch.OnTheWay"/>).
    /// O fim do turno não o faz largar oito horas de caminho; só a fome ou a sede à beira da morte (<see cref="Presses"/>).</summary>
    internal static bool OnTheWay(WorldState world, Npc npc) =>
        npc.CurrentAction == ActionType.Travel && npc.TravelPurpose == ActionType.Work && npc.ControllerId is null
        && TargetOf(world, npc) is { } to && to != npc.CurrentLocation;

    internal static bool Presses(WorldState world, Npc npc, long now) =>
        OnTheWay(world, npc) && 100 - Math.Min(npc.HungerAt(now), npc.ThirstAt(now)) < WaterFetch.StarvingDeficit;

    private static CellCoord? DestinationOf(WorldState world, in FreightOrder o) =>
        o.To != City ? world.FindWorkplace(new WorkplaceId(o.To))?.Location : world.FindCity(o.City)?.Location;

    /// <summary>Encomenda até <paramref name="wanted"/> unidades ao vendedor mais barato: a oficina, uma encomenda por recurso de cada vez; a
    /// cidade reparte a dela por até <see cref="LivingWorld.Domain.Invention.HaulRules.FreightCarriers"/> portadores.</summary>
    internal static void Request(WorldState world, LivingWorld.Domain.Cities.City city, Workplace? buyer, ResourceType resource, long wanted, IReadOnlyList<Workplace> sellers, Money funds)
    {
        if (wanted <= 0) return;
        var ledger = world.Invention!;
        long to = buyer?.Id.Value ?? City;
        int most = buyer is null ? world.InventionRules!.Haul!.FreightCarriers : 1, busy = 0;
        long share = (wanted + most - 1) / most;
        if (ledger.FreightOrders is { } open)
            foreach (var o in open)
                if (o.To == to && o.City == city.Id && o.ResourceId == resource.Id) { busy++; wanted -= o.Units; }
        for (; busy < most && wanted > 0; busy++, wanted -= share)
            if (!Order(world, ledger, city, buyer, to, resource, Math.Min(share, wanted), sellers, funds)) return;
    }

    private static bool Order(WorldState world, InventionLedger ledger, LivingWorld.Domain.Cities.City city, Workplace? buyer, long to, ResourceType resource,
        long wanted, IReadOnlyList<Workplace> sellers, Money funds)
    {
        Workplace? seller = null;
        long price = 0;
        if (sellers.Count > 1 && Cities.ShopCustom.RulesOf(world) is not null) // #900: escolhe o lugar e, nele, o mais barato
            sellers = [.. Cities.ShopCustom.Arrange(world, buyer?.Location ?? city.Location,
                [.. sellers.Where(w => w != buyer && !w.Closed && w.Stock.GetValueOrDefault(resource) > 0)],
                w => InputSupplySystem.PriceOf(world.EconomyRules, w, resource), wanted).Take(1)];
        foreach (var w in sellers)
        {
            if (w == buyer || w.Closed || w.Stock.GetValueOrDefault(resource) <= 0) continue;
            long p = InputSupplySystem.PriceOf(world.EconomyRules, w, resource);
            if (seller is null || p < price || (p == price && w.Id.Value < seller.Id.Value)) (seller, price) = (w, p);
        }
        if (seller is null) return false;
        long units = Math.Min(Math.Min(wanted, seller.Stock.GetValueOrDefault(resource)), funds.Amount / price);
        if (units <= 0) return false;
        var carrier = CarrierOf(world, buyer) ?? CarrierOf(world, seller) ?? (buyer is null ? Hired(world, city) : null);
        if (carrier is null) { world.InventionTally.FreightNoCarrier++; return false; }
        (ledger.FreightOrders ??= []).Add(new FreightOrder(++ledger.LastFreightId, resource.Id, units, seller.Id.Value, to, city.Id, carrier.Id.Value, false, world.CurrentDate.TotalHours));
        world.InventionTally.FreightOrdered++;
        return true;
    }

    /// <summary>O empregado que pode ir: em pé, de mãos livres, sem outra encomenda nem viagem de obra; antes quem tem veículo ou animal em casa.</summary>
    private static Npc? CarrierOf(WorldState world, Workplace? shop)
    {
        if (shop is null) return null;
        Npc? best = null;
        bool bestMeans = false;
        foreach (var id in shop.Employees)
        {
            if (world.FindNpc(id) is not { } npc || !CanCarry(world, npc)) continue;
            bool means = npc.Household is { } h && (world.Invention!.BestHauler(h.Value, world.InventionRules!).Exists || world.Invention.HerdOf(h.Value) is not null);
            if (best is null || (means && !bestMeans) || (means == bestMeans && id.Value < best.Id.Value)) (best, bestMeans) = (npc, means);
        }
        return best;
    }

    private static bool CanCarry(WorldState world, Npc npc) => npc is { IsAlive: true, ControllerId: null } && !Health.SickBehavior.IsBedridden(world, npc.Id) && !world.IsHeld(npc.Id)
        && !Population.Family.HouseholdCare.IsRetired(world, npc.Id) && !Population.Family.HouseholdCare.IsLyingIn(world, npc) // #151: não iriam, e a encomenda ficaria parada neles
        && !Hands.Busy(world, npc) && OrderOf(world, npc.Id.Value) is null && !Cities.Streets.SiteWork.Hauls(world, npc);

    /// <summary>O morador que a cidade chama quando a banca não tem empregado: adulto, antes quem não tem emprego, depois o de menor id. Sem ele a
    /// serraria sem gente nunca vendia, e sem vender nunca chamava gente.</summary>
    private static Npc? Hired(WorldState world, LivingWorld.Domain.Cities.City city)
    {
        Npc? best = null;
        foreach (var npc in world.Npcs)
        {
            if (npc.City != city.Id || world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) != LivingWorld.Domain.Population.Body.LifeStage.Adult || !CanCarry(world, npc)) continue;
            if (best is null || (npc.Employer is null && best.Employer is not null) || ((npc.Employer is null) == (best.Employer is null) && npc.Id.Value < best.Id.Value)) best = npc;
        }
        return best;
    }

    /// <summary>A ida de quem não é da banca é paga pela cidade: o jornal pelas horas de ida e volta.</summary>
    private static void PayTrip(WorldState world, Npc npc, FreightOrder o, CellCoord to)
    {
        if (o.To != City || npc.Employer?.Value == o.From || world.FindWorkplace(new WorkplaceId(o.From)) is not { } seller || world.FindCity(o.City) is not { } city) return;
        double hours = 2 * Cities.Streets.StreetRoutes.CostOf(world, seller.Location, to).Cost;
        var pay = new Money(Math.Min(city.Treasury.Amount, Math.Max(1, (long)(hours * Cities.Streets.PavingDecision.DayWage(world) / Math.Max(1, world.StreetRules.CrewHoursPerDay)))));
        if (pay.Amount <= 0 || !city.TryDebitTreasury(pay).IsSuccess) return;
        npc.CreditWallet(pay);
        world.RecordTreasury(city.Id, world.CurrentDate.TotalHours, revenue: 0, spending: pay.Amount);
    }

    /// <summary>Uma vez por dia: quem já está no lugar pega ou entrega; a encomenda sem portador, sem andar há dias ou sem carga acaba.</summary>
    internal static void Day(WorldState world)
    {
        if (world.Invention!.FreightOrders is not { Count: > 0 } orders) return;
        long patience = (long)world.InventionRules!.Haul!.FreightPatienceDays * world.Calendar.HoursPerDay;
        foreach (var o in orders.ToList())
        {
            var npc = world.FindNpc(new NpcId(o.CarrierId));
            bool employed = npc is { IsAlive: true } && (o.To == City ? npc.City == o.City : npc.Employer is { } e && (e.Value == o.From || e.Value == o.To));
            bool holds = npc is { IsAlive: true } && Hands.Of(world, npc) is var (held, units) && units > 0 && held == o.ResourceId
                || npc is { IsAlive: true } && Hands.LeftAtHome(world, npc, o.ResourceId, Hands.Freight); // #1228: a que ficou em casa segue sendo a do frete
            if (employed && !o.Loaded && world.IsHeld(npc!.Id)) employed = false; // #165: preso antes de pegar a carga: outro vai
            if (employed && TargetOf(world, npc!) is { } target && (!o.Loaded || holds) && world.CurrentDate.TotalHours - o.Tick <= patience * (o.Loaded ? 3 : 1))
            {
                if (npc!.CurrentLocation == target) Arrived(world, npc, target);
                continue;
            }
            if (o.Loaded && holds && npc!.Household is { } h && world.FindHousehold(h) is { } home) home.Deposit(new ResourceType(o.ResourceId), Hands.TakeBack(world, npc, o.ResourceId, Hands.Freight)); // largou o posto com a carga na mão: ficou com ela
            orders.RemoveAll(x => x.Id == o.Id);
            world.InventionTally.FreightDropped++;
        }
        if (orders.Count == 0) world.Invention.FreightOrders = null;
    }

    internal static void OnArrived(WorldState world, Npc npc, CellCoord at)
    {
        if (world.Invention?.FreightOrders is { Count: > 0 }) Arrived(world, npc, at);
    }

    private static void Arrived(WorldState world, Npc npc, CellCoord at)
    {
        for (int guard = 0; guard < 64 && OrderOf(world, npc.Id.Value) is { } o && TargetOf(world, npc) == at; guard++)
            if (!(o.Loaded ? Deliver(world, npc, o) : Load(world, npc, o))) return;
    }

    private static bool Load(WorldState world, Npc npc, FreightOrder o)
    {
        var rules = world.InventionRules!;
        var resource = new ResourceType(o.ResourceId);
        if (world.FindWorkplace(new WorkplaceId(o.From)) is not { Closed: false } seller || DestinationOf(world, o) is not { } to || Hands.Busy(world, npc)) return false;
        long price = InputSupplySystem.PriceOf(world.EconomyRules, seller, resource);
        var buyer = o.To != City ? world.FindWorkplace(new WorkplaceId(o.To)) : null;
        var city = world.FindCity(o.City);
        long funds = o.To != City ? buyer?.Treasury.Amount ?? 0 : city?.Treasury.Amount ?? 0;
        long fits = Math.Max(1, Transport.CapacityG(world, npc, seller.Location, to, rules.FootCarryKg * 1000L) / rules.UnitGramsOf(o.ResourceId));
        long units = Math.Min(Math.Min(o.Units, fits), Math.Min(seller.Stock.GetValueOrDefault(resource), funds / price));
        if (units <= 0) { Replace(world, o, null); return false; } // a banca secou ou não há com que pagar
        var paid = new Money(units * price);
        if (!(buyer is not null ? buyer.TryDebitTreasury(paid) : city!.TryDebitTreasury(paid)).IsSuccess) return false;
        seller.Withdraw(resource, units);
        seller.CreditTreasury(paid);
        if (buyer is null) world.RecordTreasury(city!.Id, world.CurrentDate.TotalHours, revenue: 0, spending: paid.Amount);
        Hands.PickUp(world, npc, resource, units, units, Hands.Freight);
        Replace(world, o, o with { Loaded = true, Tick = world.CurrentDate.TotalHours });
        world.InventionTally.FreightTrips++;
        FeltShort(world, npc, seller.Location, to, Math.Min(o.Units, seller.Stock.GetValueOrDefault(resource) + units) - units, units, rules.UnitGramsOf(o.ResourceId));
        return true;
    }

    /// <summary>O que ficou na banca por não caber custa outras idas e voltas: é o problema de carregar (AD-153) de quem faz o frete, e dele nasce
    /// o recipiente, o carro ou a compra de um animal.</summary>
    private static void FeltShort(WorldState world, Npc npc, CellCoord from, CellCoord to, long leftUnits, long units, long unitGrams)
    {
        var rules = world.InventionRules!;
        if (leftUnits <= 0 || from == to || npc.AgeYears(world.CurrentDate) < rules.MinInventorAgeYears) return;
        double minutes = 2 * 60 * Cities.Streets.StreetRoutes.CostOf(world, from, to).Cost * ((leftUnits + units - 1) / units);
        if (minutes < 1) return;
        PersonalCarry.Frustrate(world, npc, (int)Math.Min(int.MaxValue / 4, minutes), (int)Math.Min(int.MaxValue / 4, leftUnits * unitGrams * 1000 / rules.WaterDensityKgM3), false);
        world.InventionTally.CargoFrustrations++;
    }

    private static bool Deliver(WorldState world, Npc npc, FreightOrder o)
    {
        var resource = new ResourceType(o.ResourceId);
        if (Hands.LeftAtHome(world, npc, o.ResourceId, Hands.Freight)) return false; // #1228: vem na próxima saída
        var (held, units) = Hands.Of(world, npc);
        if (held != o.ResourceId || units <= 0) { Replace(world, o, null); return false; }
        long room = units;
        var buyer = o.To != City ? world.FindWorkplace(new WorkplaceId(o.To)) : null;
        if (buyer is not null) room = Math.Min(units, world.EconomyRules.CapacityOf(resource, buyer.LocationType) - buyer.Stock.GetValueOrDefault(resource));
        if (room <= 0) return false; // não cabe: espera com a carga
        Hands.Take(world, npc);
        if (buyer is not null) buyer.Deposit(resource, room, world.EconomyRules); else world.FindCity(o.City)!.DepositStock(resource, room);
        if (room < units) Hands.PickUp(world, npc, resource, units - room, units, Hands.Freight);
        world.InventionTally.FreightUnits += room;
        if (buyer is null) PayTrip(world, npc, o, npc.CurrentLocation);
        long left = o.Units - room;
        Replace(world, o, left <= 0 ? null : o with { Units = left, Loaded = room < units, Tick = world.CurrentDate.TotalHours });
        return left > 0 && room == units;
    }

    private static void Replace(WorldState world, FreightOrder old, FreightOrder? now)
    {
        var orders = world.Invention!.FreightOrders!;
        int i = orders.FindIndex(x => x.Id == old.Id);
        if (i < 0) return;
        if (now is { } n) orders[i] = n; else orders.RemoveAt(i);
        if (orders.Count == 0) world.Invention.FreightOrders = null;
    }
}
