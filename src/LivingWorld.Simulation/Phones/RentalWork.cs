using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Phones;

/// <summary>#1366: alugar e deixar uma moradia anunciada (<see cref="Rental"/>). A mesma regra para quem joga e para quem ninguém conduz: vaga, o primeiro aluguel na mão, e depois a conta de
/// aluguel do catálogo (vence, multa, aviso e despejo, em <see cref="CareerWork.TickBills"/>). O dinheiro só muda de dono.</summary>
public static class RentalWork
{
    public const string PaidKind = "rent-paid";

    /// <summary>A conta de aluguel do catálogo; nula quando o mundo não tem (aí nada se aluga).</summary>
    private static BillDef? RentBill(WorldState world) => CareerWork.CatalogOf(world)?.Bills.FirstOrDefault(b => b.TenantsOnly);

    internal static int EveryDays(WorldState world) => RentBill(world)?.EveryDays ?? 0;

    /// <summary>O valor fixo da conta desta casa: o aluguel combinado, se ela alugou por anúncio; senão o do catálogo.</summary>
    internal static long FixedOf(CareerLedger ledger, long household, BillDef bill) =>
        bill.TenantsOnly && ledger.TenancyOf(household) is { Rent: > 0 } deal ? deal.Rent : bill.Fixed;

    /// <summary>As moradias anunciadas com vaga na cidade, da mais barata à mais cara, com quantas vagas há.</summary>
    internal static List<(Rental Rental, Building Building, int Free)> Offers(WorldState world, CityId city)
    {
        var list = new List<(Rental, Building, int)>();
        if (world.Careers?.Rentals is not { } rentals || RentBill(world) is null) return list;
        var tenants = DwellingCapacity.TenantsByBuilding(world);
        foreach (var rental in rentals)
            if (world.FindBuilding(new BuildingId(rental.Building)) is { Position: not null, UnderWork: null } building && building.City == city
                && !Fires.Uninhabitable(world, rental.Building) && DwellingCapacity.Of(world, building) - tenants.GetValueOrDefault(building.Id) is > 0 and var free)
                list.Add((rental, building, free));
        return list.OrderBy(o => o.Item1.Rent).ThenBy(o => o.Item1.Building).ToList();
    }

    /// <summary>Quem decide onde a família mora: quem a chefia ou o cônjuge, adulto.</summary>
    internal static bool Decides(WorldState world, Npc npc, Household home) => (home.Head == npc.Id || npc.Spouse == home.Head)
        && world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) is LifeStage.Adult or LifeStage.Elder;

    private static List<Npc> Payers(WorldState world, Npc first, Household home) =>
        [first, .. home.Members.OrderBy(m => m.Value).Where(m => m != first.Id).Select(world.FindNpc).OfType<Npc>().Where(n => n.IsAlive)];

    /// <summary>Por que esta família não pode deixar a moradia de agora (nulo = pode): deve aluguel.</summary>
    private static string? Owes(WorldState world, long household)
    {
        if (world.Careers is not { } ledger || RentBill(world) is not { } bill || ledger.BillOf(household, bill.Id) is not { Open: > 0 } open) return null;
        return $"há {bill.Name.ToLowerInvariant()} em aberto ({open.Open + open.Fee}): pague antes de sair";
    }

    /// <summary>Assina o aluguel: confere, cobra o primeiro período e muda a família. O motivo, se não dá; o mundo fica como estava.</summary>
    internal static string? Sign(WorldState world, Npc npc, long building, long nowMs)
    {
        if (RentBill(world) is not { } bill) return "aqui não há aluguel";
        if (npc.Household is not { } hid || world.FindHousehold(hid) is not { } home) return "você não tem família nesta cidade";
        if (!Decides(world, npc, home)) return "quem decide onde a família mora é quem chefia a casa";
        if (home.PendingRelocationCity is not null) return "a família está de mudança para outra cidade";
        if (Offers(world, home.City).Find(o => o.Building.Id.Value == building) is not { Rental: { } rental, Building: { } house }) return "essa moradia já não está vaga";
        if (home.Dwelling == house.Id) return "vocês já moram aí";
        if (Owes(world, hid.Value) is { } owes) return owes;
        if (home.Members.Any(m => m.Value == rental.Landlord)) return "a moradia já é da sua família";
        var payers = Payers(world, npc, home);
        long have = payers.Sum(n => n.Wallet.Amount);
        if (have < rental.Rent) return $"faltam {rental.Rent - have} moedas para o primeiro aluguel ({rental.Rent})";
        Drop(world, hid.Value);
        long left = rental.Rent;
        foreach (var payer in payers)
        {
            long take = Math.Min(left, payer.Wallet.Amount);
            if (take > 0 && payer.TryDebitWallet(new Money(take)).IsSuccess) left -= take;
            if (left == 0) break;
        }

        if (world.FindNpc(new NpcId(rental.Landlord)) is { IsAlive: true } landlord) landlord.CreditWallet(new Money(rental.Rent));
        else if (world.FindCity(home.City) is { } city)
        {
            city.CreditTreasury(new Money(rental.Rent));
            world.RecordTreasury(city.Id, world.CurrentDate.TotalHours, revenue: rental.Rent, spending: 0);
        }

        world.MoveHousehold(home, house.Id, DwellingCapacity.InteriorCellOf(house, house.Position!.Value));
        home.PayRent();
        var ledger = world.CareersLedger();
        ledger.SetTenancy(hid.Value, rental.Landlord);
        var deal = ledger.TenancyOf(hid.Value)!;
        deal.Rent = rental.Rent;
        deal.Building = rental.Building;
        long day = nowMs / ((long)world.Calendar.HoursPerDay * WorldMillis.PerHour);
        ledger.AddBill(new BillState { Household = hid.Value, Bill = bill.Id, NextIssueDay = day + bill.EveryDays });
        CareerWork.Notify(world, ledger, CareerWork.CatalogOf(world)!, nowMs, npc, PaidKind, $"{rental.Name}: primeiro aluguel pago ({rental.Rent}). O próximo sai em {bill.EveryDays} dias.", rental.Rent, null);
        world.CareersChanged();
        return null;
    }

    /// <summary>A família entrega a moradia alugada: sem dívida, o aluguel para e ela fica sem teto até achar outro lugar.</summary>
    internal static string? Leave(WorldState world, Npc npc)
    {
        if (npc.Household is not { } hid || world.FindHousehold(hid) is not { Dwelling: not null } home || world.Careers?.TenancyOf(hid.Value) is null) return "vocês não moram de aluguel";
        if (!Decides(world, npc, home)) return "quem decide onde a família mora é quem chefia a casa";
        if (Owes(world, hid.Value) is { } owes) return owes;
        Drop(world, hid.Value);
        home.Evict(world.CurrentDate.TotalHours, onItsOwn: true);
        world.CareersChanged();
        return null;
    }

    /// <summary>O contrato acaba: a casa sai do livro de inquilinos e a conta de aluguel dela some (quem chama já viu que não há dívida, ou a família já não mora lá).</summary>
    private static void Drop(WorldState world, long household)
    {
        if (world.Careers is not { } ledger || RentBill(world) is not { } bill) return;
        ledger.Bills.RemoveAll(b => b.Household == household && b.Bill == bill.Id);
        ledger.Tenancies?.RemoveAll(t => t.Household == household);
        if (ledger.Tenancies is { Count: 0 }) ledger.Tenancies = null;
    }

    /// <summary>A passada do dia: fecha o contrato de quem já não mora no imóvel e põe quem está na rua, com dinheiro para dois períodos, na moradia vaga mais barata.
    /// Família de quem um jogador conduz não se muda sozinha.</summary>
    internal static void Daily(WorldState world, long nowMs)
    {
        if (world.Careers is not { Rentals.Count: > 0 } ledger) return;
        foreach (var gone in ledger.Tenancies?.Where(t => t.Building is { } b && world.FindHousehold(new HouseholdId(t.Household))?.Dwelling?.Value != b).ToList() ?? [])
        {
            Drop(world, gone.Household);
            world.CareersChanged();
        }

        foreach (var home in world.Households.Where(h => h.Dwelling is null && h.PendingRelocationCity is null && !h.IsEmpty).OrderBy(h => h.Id.Value).ToList())
        {
            if (world.FindNpc(home.Head) is not { IsAlive: true } head || home.Members.Any(m => world.FindNpc(m)?.ControllerId is not null)
                || world.Fire?.Displaced.Exists(d => d.Household == home.Id.Value) == true) continue; // quem perdeu a casa no fogo espera a obra dela
            var offers = Offers(world, home.City);
            if (offers.Count > 0 && Payers(world, head, home).Sum(n => n.Wallet.Amount) >= 2 * offers[0].Rental.Rent) Sign(world, head, offers[0].Rental.Building, nowMs);
        }
    }
}
