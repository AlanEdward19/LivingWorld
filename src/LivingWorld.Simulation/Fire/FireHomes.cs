using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Tenure;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Fire;

/// <summary>#210: a família que o fogo tirou de casa: para onde vai, o aluguel e as contas que param enquanto a casa não existe, e a volta
/// quando ela fica de pé (a obra no lote ou o conserto do prédio).</summary>
internal static class FireHomes
{
    /// <summary>A família sai do que sobrou e vai para a casa de quem a queira (<see cref="TakingIn"/>, #831), ou fica à porta e levanta um abrigo (<see cref="ShelterSystem"/>). O aluguel e as contas da casa ficam parados até a volta.</summary>
    internal static void Unhouse(WorldState world, TickContext ctx, Household home, Building burnt)
    {
        if (world.Ground?.Lodgers.Contains(home.Id.Value) != true) Suspend(world, ctx, home, burnt); // quem já morava ali de favor não tem casa para onde voltar
        LivingWorld.Simulation.Behavior.Needs.Customs.LostPlace(world, home.Location, home.City); // #149: a festa que seria ali
        home.Evict(ctx.CurrentTick);
        if (PlayerGround.DoorOf(burnt) is { } door) home.CampAt(door.Doorstep); // ninguém dorme dentro da ruína
        TakingIn.TryHost(world, ctx, home);
    }

    private static void Suspend(WorldState world, TickContext ctx, Household home, Building burnt)
    {
        long id = home.Id.Value;
        world.FireBook().Displaced.RemoveAll(d => d.Household == id && d.Released && d.Building != burnt.Id.Value); // #754: aquela o dono não conserta: a que se perde agora é a casa dela
        if (world.FireBook().Displaced.Exists(d => d.Household == id)) return; // ainda esperava a primeira: é para ela que volta
        var gone = new FireDisplaced { Household = id, Building = burnt.Id.Value, SinceMs = ctx.CurrentMs, Landlord = LandlordOf(world, home, burnt) };
        if (world.Careers is { } ledger)
        {
            gone.Leased = ledger.TenancyOf(id) is not null;
            gone.Lease = LivingWorld.Simulation.Phones.LeaseRules.Of(world, id); // #1366
            gone.Bills = ledger.Bills.Where(b => b.Household == id).ToList();
            ledger.Bills.RemoveAll(b => b.Household == id);
            EndTenancy(ledger, id);
            world.CareersChanged();
        }

        world.FireBook().Displaced.Add(gone);
        world.TouchFire();
    }

    private static void EndTenancy(CareerLedger ledger, long household)
    {
        ledger.Tenancies?.RemoveAll(t => t.Household == household);
        if (ledger.Tenancies is { Count: 0 }) ledger.Tenancies = null;
    }

    /// <summary>De quem é a casa em que a família mora, se não é dela: o senhorio do contrato (carreiras) ou o dono no registro das posses (#171), que pode ser
    /// a comuna. Nulo se a casa é de alguém da família ou de parente dela, ou se o mundo não diz.</summary>
    private static long? LandlordOf(WorldState world, Household home, Building house) =>
        world.Careers?.TenancyOf(home.Id.Value)?.Landlord ?? TitledTo(world, home, house.Id.Value);

    private static long? TitledTo(WorldState world, Household home, long house) =>
        world.TenureOn && world.Titles?.HomeOf(house) is { } title && Deeds.TieOf(world, title.Owner, home).Length == 0 ? title.Owner : null;

    /// <summary>Quem paga e responde pela obra da casa perdida: o dono do imóvel, ou a cidade se ele é da comuna; a própria família, se a casa é dela.</summary>
    internal static (long Household, long Owner) Payer(WorldState world, Household home, Building house)
    {
        var gone = world.Fire?.Displaced.Find(d => d.Household == home.Id.Value && d.Building == house.Id.Value);
        return PayerOf(world, home, gone is null ? LandlordOf(world, home, house) : gone.Landlord);
    }

    private static (long Household, long Owner) PayerOf(WorldState world, Household home, long? landlord) =>
        landlord == HomeTitle.Commune ? (BuildWork.CityPays, BuildWork.CityPays)
        : landlord is { } id && world.FindNpc(new NpcId(id)) is { IsAlive: true, Household: { } theirs } ? (theirs.Value, id)
        : (home.Id.Value, home.Head.Value);

    /// <summary>#1338: o senhorio morreu (ou vendeu) com a casa no chão: a obra e a espera passam a quem ficou com o imóvel. Sem registro das posses, ao primeiro
    /// herdeiro da norma; sem herdeiro nenhum, a casa é de quem mora nela.</summary>
    private static void Succeed(WorldState world, FireDisplaced gone, Household home)
    {
        if (gone.Landlord is not { } old) return;
        bool titled = world.TenureOn && world.Titles?.HomeOf(gone.Building) is not null;
        if (titled && !gone.Leased) gone.Landlord = TitledTo(world, home, gone.Building);
        else if (old != HomeTitle.Commune && world.FindNpc(new NpcId(old)) is not { IsAlive: true })
            gone.Landlord = titled ? TitledTo(world, home, gone.Building) : FirstHeir(world, old);
        if (gone.Landlord == old || world.Ground?.Builds.Find(w => w.Building == gone.Building && w.Kind == BuildKind.House) is not { } work) return;
        (work.Household, work.Owner) = PayerOf(world, home, gone.Landlord);
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
    }

    private static long? FirstHeir(WorldState world, long dead) =>
        world.FindNpc(new NpcId(dead)) is { } gone
        && (world.CrimeOn ? EstateSystem.NormHeirs(world, gone) : EstateSystem.HeirsOf(world, gone)).Find(h => h.IsAlive && h.Id != gone.Id) is { } heir ? heir.Id.Value : null;

    /// <summary>#1434: a parte da casa que está de pé (1 = inteira). Falta o que o fogo levou (ou, na que se ergue, o que a obra ainda não fez) mais o outro dano
    /// da estrutura (vento, batida, poder), somados como na reconstrução (<see cref="BuildWorks.Rebuild"/>).</summary>
    internal static double Standing(WorldState world, Building house)
    {
        double missing = house.DamagePm / 1000.0;
        if (house.UnderWork is { } id && world.Ground?.Builds.Find(w => w.Id == id && w.Kind == BuildKind.House) is { } work)
            missing += work.HoursLeft / (double)Math.Max(1, world.StreetRules.HouseHours);
        else if (world.Fire is { Damage.Count: > 0 } fire) missing += fire.DamageOf(house.Id.Value) / 1000.0;
        return Math.Clamp(1 - missing, 0, 1);
    }

    /// <summary>A casa dela está sendo erguida de novo: não procura nem começa outra.</summary>
    internal static bool IsAwaiting(WorldState world, long household) =>
        world.Fire is { Displaced.Count: > 0 } ledger && IsAwaiting(world, ledger, household);

    // separado (custo): a captura nasce na entrada do método, e quase sempre não há desabrigado
    private static bool IsAwaiting(WorldState world, FireLedger ledger, long household) =>
        ledger.Displaced.Exists(d => d.Household == household && !d.Released && world.FindBuilding(new BuildingId(d.Building)) is { } b && (b.UnderWork is not null || UnsafeBuildings.Closed(world, b.Id.Value)));

    /// <summary>#754: a primeira família que saiu deste prédio e espera voltar.</summary>
    internal static Household? AwaitingOf(WorldState world, Building building)
    {
        foreach (var gone in world.Fire?.Displaced ?? [])
            if (gone.Building == building.Id.Value && world.FindHousehold(new HouseholdId(gone.Household)) is { IsEmpty: false } home) return home;
        return null;
    }

    /// <summary>#754: esta família saiu deste prédio e espera voltar (a primeira que saiu pode ser outra: a do inquilino, no andar de baixo do dono).</summary>
    internal static bool Awaits(WorldState world, Building building, HouseholdId? home) =>
        home is { } id && world.Fire?.Displaced.Exists(d => d.Building == building.Id.Value && d.Household == id.Value && !d.Released) == true;

    /// <summary>#754: todas as famílias que saíram deste prédio e esperam voltar, na ordem em que saíram.</summary>
    internal static List<Household> AllAwaiting(WorldState world, Building building) =>
        [.. (world.Fire?.Displaced ?? []).Where(d => d.Building == building.Id.Value).Select(d => world.FindHousehold(new HouseholdId(d.Household))).OfType<Household>().Where(h => !h.IsEmpty && !Settled(world, h))];

    /// <summary>#754: o senhorio não vai consertar a casa interditada: quem morava nela de aluguel deixa de esperar e procura outra. A família do próprio dono fica.</summary>
    internal static void Release(WorldState world, TickContext ctx, Building building, LivingWorld.Domain.Population.Npc owner)
    {
        foreach (var gone in world.Fire?.Displaced ?? [])
        {
            if (gone.Released || gone.Building != building.Id.Value || gone.Household == owner.Household?.Value) continue;
            gone.Released = true;
            world.TouchFire();
            if (world.FindHousehold(new HouseholdId(gone.Household)) is { IsEmpty: false } home && !Settled(world, home))
                FireLosses.Tell(world, ctx, home, "house-given-up", "O dono não vai consertar a casa interditada. Vocês vão procurar outra.");
        }
    }

    /// <summary>A família já tem outra casa: não mora de favor nem na rua.</summary>
    private static bool Settled(WorldState world, Household home) =>
        home.Dwelling is not null && world.Ground?.Lodgers.Contains(home.Id.Value) != true && home.HostedSinceTick is null;

    /// <summary>#754: a casa interditada para onde esta família espera voltar.</summary>
    internal static BuildingId? ClosedHomeOf(WorldState world, Household? home) =>
        home is not null && world.Fire?.Displaced.Find(d => d.Household == home.Id.Value && !d.Released) is { } gone && UnsafeBuildings.Closed(world, gone.Building) ? new BuildingId(gone.Building) : null;

    /// <summary>O prédio ficou de pé: quem o fogo tirou dali e ainda mora de favor (ou na rua) volta, com o aluguel e as contas de onde
    /// pararam. Devolve verdadeiro se a casa era de outro: a obra foi do dono, que não se muda para ela.</summary>
    internal static bool Rehouse(WorldState world, TickContext ctx, Building building)
    {
        if (world.Fire is not { Displaced.Count: > 0 } fire || building.Position is not { } at || UnsafeBuildings.Closed(world, building.Id.Value)) return false;
        bool rented = false;
        foreach (var gone in fire.Displaced.Where(d => d.Building == building.Id.Value).ToList())
        {
            fire.Displaced.Remove(gone);
            var home = world.FindHousehold(new HouseholdId(gone.Household));
            if (home is not null) Succeed(world, gone, home);
            rented |= gone.Landlord is not null;
            if (home is not { IsEmpty: false } || home.City != building.City) continue;
            if (Settled(world, home) || gone.Released && world.Ground?.Builds.Exists(w => w.Kind == BuildKind.House && w.Household == gone.Household) == true) continue; // #754: liberada, já ergue a dela // já arrumou outra casa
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
        if (gone.Bills.Count == 0 && !gone.Leased) return;
        var ledger = world.CareersLedger();
        long away = ctx.CurrentMs - gone.SinceMs, days = away / (world.Calendar.HoursPerDay * (long)WorldMillis.PerHour);
        if (gone.Lease is { } deal) LivingWorld.Simulation.Phones.LeaseRules.Restore(ledger, deal, gone.Landlord ?? deal.Landlord); // #1366: o da cidade também volta
        else if (gone.Leased && gone.Landlord is { } landlord && Deeds.Alive(world, landlord)) ledger.SetTenancy(gone.Household, landlord);
        ledger.Bills.RemoveAll(b => b.Household == gone.Household); // as da casa do parente ficam com o parente
        foreach (var bill in gone.Bills)
        {
            bill.NextIssueDay += days;
            if (bill.Open > 0) bill.DueMs += away;
            ledger.AddBill(bill);
        }

        world.CareersChanged();
    }

    /// <summary>Uma vez por dia: a espera acaba quando o prédio não existe mais (a obra foi
    /// abandonada) ou a família se desfez; a obra de um senhorio que morreu passa a quem herdou.</summary>
    internal static void Daily(WorldState world)
    {
        world.Fire!.Displaced.RemoveAll(d => world.FindBuilding(new BuildingId(d.Building)) is null || world.FindHousehold(new HouseholdId(d.Household)) is not { IsEmpty: false });
        foreach (var gone in world.Fire.Displaced) Succeed(world, gone, world.FindHousehold(new HouseholdId(gone.Household))!);
        world.TouchFire();
    }
}
