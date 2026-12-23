using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Fire;

/// <summary>#210: a família que o fogo tirou de casa: para onde vai, o aluguel e as contas que param enquanto a casa não existe, e a volta
/// quando ela fica de pé (a obra no lote ou o conserto do prédio).</summary>
internal static class FireHomes
{
    /// <summary>A família sai do que sobrou e vai de favor para outra casa até a dela subir (<see cref="Shelter"/>). O aluguel e as contas da casa ficam parados até a volta.</summary>
    internal static void Unhouse(WorldState world, TickContext ctx, Household home, Building burnt)
    {
        if (world.Ground?.Lodgers.Contains(home.Id.Value) != true) Suspend(world, ctx, home, burnt); // quem já morava ali de favor não tem casa para onde voltar
        home.Evict(ctx.CurrentTick);
        if (PlayerGround.DoorOf(burnt) is { } door) home.CampAt(door.Doorstep); // ninguém dorme dentro da ruína
        Shelter(world, home);
    }

    /// <summary>De favor: na casa do parente que tem casa; sem parente, na do vizinho da cidade que acolhe menos famílias (a mais perto no
    /// empate). Sem nenhuma casa de pé, fica à porta e tenta de novo no dia seguinte.</summary>
    private static void Shelter(WorldState world, Household home)
    {
        if ((KinHost(world, home) ?? NeighbourHost(world, home)) is not { Dwelling: { } dwelling } || world.FindBuilding(dwelling) is not { Position: { } at } building) return;
        world.MoveHousehold(home, dwelling, DwellingCapacity.InteriorCellOf(building, at));
        if (world.Fire!.Displaced.Find(d => d.Household == home.Id.Value) is { } gone) gone.Refuge = dwelling.Value;
        if (world.Ground is { } ground && !ground.Lodgers.Contains(home.Id.Value))
        {
            ground.Lodgers.Add(home.Id.Value);
            world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
        }
    }

    private static Household? KinHost(WorldState world, Household home)
    {
        Household? host = null;
        foreach (var id in home.Members.OrderBy(m => m.Value))
        {
            if (world.FindNpc(id) is not { IsAlive: true } member) continue;
            foreach (var kin in Violence.KinOf(world, member))
                if (kin.IsAlive && kin.City == member.City && kin.Household is { } h && h != home.Id && world.FindHousehold(h) is { Dwelling: { } roof } other
                    && !Fires.Uninhabitable(world, roof.Value) && (host is null || other.Id.Value < host.Id.Value)) host = other;
        }

        return host;
    }

    private static Household? NeighbourHost(WorldState world, Household home)
    {
        var families = new Dictionary<BuildingId, int>();
        foreach (var other in world.Households)
            if (other.Dwelling is { } d && !other.IsEmpty) families[d] = families.GetValueOrDefault(d) + 1;
        Household? host = null;
        (int, int, long) best = default;
        foreach (var other in world.Households)
        {
            if (other.IsEmpty || other.City != home.City || other.Dwelling is not { } roof || world.Ground?.Lodgers.Contains(other.Id.Value) == true || Fires.Uninhabitable(world, roof.Value)) continue;
            var rank = (families[roof], Math.Max(Math.Abs(other.Location.X - home.Location.X), Math.Abs(other.Location.Y - home.Location.Y)), other.Id.Value);
            if (host is null || rank.CompareTo(best) < 0) (host, best) = (other, rank);
        }

        return host;
    }

    private static void Suspend(WorldState world, TickContext ctx, Household home, Building burnt)
    {
        long id = home.Id.Value;
        if (world.Fire!.Displaced.Exists(d => d.Household == id)) return; // ainda esperava a primeira: é para ela que volta
        var gone = new FireDisplaced { Household = id, Building = burnt.Id.Value, SinceMs = ctx.CurrentMs };
        if (world.Careers is { } ledger)
        {
            gone.Landlord = ledger.TenancyOf(id)?.Landlord ?? 0;
            gone.Bills = ledger.Bills.Where(b => b.Household == id).ToList();
            ledger.Bills.RemoveAll(b => b.Household == id);
            EndTenancy(ledger, id);
            world.CareersChanged();
        }

        world.Fire!.Displaced.Add(gone);
    }

    private static void EndTenancy(CareerLedger ledger, long household)
    {
        ledger.Tenancies?.RemoveAll(t => t.Household == household);
        if (ledger.Tenancies is { Count: 0 }) ledger.Tenancies = null;
    }

    /// <summary>Quem paga e responde pela obra da casa perdida: o dono do imóvel, se a família morava de aluguel; senão ela mesma.</summary>
    internal static Household Owner(WorldState world, Household home) =>
        world.Fire!.Displaced.Find(d => d.Household == home.Id.Value) is { Landlord: > 0 } gone
        && world.FindNpc(new NpcId(gone.Landlord)) is { IsAlive: true, Household: { } h } && world.FindHousehold(h) is { IsEmpty: false } owner ? owner : home;

    /// <summary>A casa dela está sendo erguida de novo: não procura nem começa outra.</summary>
    internal static bool IsAwaiting(WorldState world, long household) =>
        world.Fire is { Displaced.Count: > 0 } ledger
        && ledger.Displaced.Exists(d => d.Household == household && world.FindBuilding(new BuildingId(d.Building)) is { UnderWork: not null });

    /// <summary>O prédio ficou de pé: quem o fogo tirou dali e ainda mora de favor (ou na rua) volta, com o aluguel e as contas de onde
    /// pararam. Devolve verdadeiro se a casa era alugada: a obra foi do dono, que não se muda para ela.</summary>
    internal static bool Rehouse(WorldState world, TickContext ctx, Building building)
    {
        if (world.Fire is not { Displaced.Count: > 0 } fire || building.Position is not { } at) return false;
        bool rented = false;
        foreach (var gone in fire.Displaced.Where(d => d.Building == building.Id.Value).ToList())
        {
            fire.Displaced.Remove(gone);
            rented |= gone.Landlord > 0;
            if (world.FindHousehold(new HouseholdId(gone.Household)) is not { IsEmpty: false } home || home.City != building.City) continue;
            if (home.Dwelling is not null && world.Ground?.Lodgers.Contains(gone.Household) != true && home.Dwelling != new BuildingId(gone.Refuge)) continue; // já arrumou outra casa
            world.MoveHousehold(home, building.Id, DwellingCapacity.InteriorCellOf(building, at));
            world.Ground?.Lodgers.Remove(gone.Household);
            world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
            Resume(world, ctx, gone);
        }

        world.TouchFire();
        return rented;
    }

    private static void Resume(WorldState world, TickContext ctx, FireDisplaced gone)
    {
        if (gone.Bills.Count == 0 && gone.Landlord == 0) return;
        var ledger = world.CareersLedger();
        long away = ctx.CurrentMs - gone.SinceMs, days = away / (world.Calendar.HoursPerDay * (long)WorldMillis.PerHour);
        bool rents = gone.Landlord > 0 && world.FindNpc(new NpcId(gone.Landlord)) is { IsAlive: true };
        if (rents) ledger.SetTenancy(gone.Household, gone.Landlord);
        ledger.Bills.RemoveAll(b => b.Household == gone.Household); // as da casa do parente ficam com o parente
        foreach (var bill in gone.Bills)
        {
            bill.NextIssueDay += days;
            if (bill.Open > 0) bill.DueMs += away;
            ledger.AddBill(bill);
        }

        world.CareersChanged();
    }

    /// <summary>Uma vez por dia: quem ainda está na rua procura abrigo de novo; a espera acaba quando o prédio não existe mais (a obra foi
    /// abandonada) ou a família se desfez.</summary>
    internal static void Daily(WorldState world)
    {
        foreach (var gone in world.Fire!.Displaced)
            if (world.FindHousehold(new HouseholdId(gone.Household)) is { IsEmpty: false, Dwelling: null, PendingRelocationCity: null } home) Shelter(world, home);
        world.Fire.Displaced.RemoveAll(d => world.FindBuilding(new BuildingId(d.Building)) is null || world.FindHousehold(new HouseholdId(d.Household)) is not { IsEmpty: false });
        world.TouchFire();
    }
}
