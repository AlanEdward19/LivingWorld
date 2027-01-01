using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Population.Presence;

/// <summary>A água que uma casa leva a outra (#202), no lugar do depósito à distância de AD-185: o pedido (a casa sem quem busque, a criança
/// ou o doente com sede), quem vai (a vontade, a distância, a sobra), o cântaro (da despensa ou da fonte) e a entrega em mãos.</summary>
internal static class WaterErrand
{
    /// <summary>Neste mundo a água entre casas só anda com alguém.</summary>
    internal static bool On(WorldState world) => world.PresenceRules?.Water is not null && WaterFetch.On(world);

    private static long DayHours(WorldState world) => Math.Max(1, world.Calendar.HoursPerDay);

    /// <summary>A casa tem de pedir: pouca água e ninguém que possa ir buscar (só criança pequena, gente de cama, mãe de recém-nascido).</summary>
    internal static bool MustAsk(WorldState world, Household home)
    {
        var rules = world.PresenceRules!.Water!;
        if (home.IsHomeless || home.IsEmpty || WaterFetch.PotWater(world, home) >= home.Members.Count * (long)rules.AskBelowDays) return false;
        foreach (var id in home.Members)
            if (world.FindNpc(id) is { } m && WaterFetch.CanFetch(world, m) && !HasNewborn(world, home, m)) return false;
        return true;
    }

    private static bool HasNewborn(WorldState world, Household home, Npc mother)
    {
        long window = world.PresenceRules!.Water!.RecentMotherDays * DayHours(world);
        foreach (var id in home.Members)
            if (world.FindNpc(id) is { } child && child.MotherId == mother.Id
                && world.CurrentDate.TotalHours - child.BirthDate.TotalHours < window) return true;
        return false;
    }

    /// <summary>A água que falta à casa para a semana, fora a que já vem a caminho.</summary>
    internal static long Missing(WorldState world, Household home)
    {
        long need = home.Members.Count * (long)world.PresenceRules!.Water!.ReliefDays - WaterFetch.PotWater(world, home);
        if (world.Encounters is { } ledger)
            foreach (var e in ledger.For(home.Id.Value)) if (e.Kind == EncounterKind.WaterAid && e.Person < 0) need -= e.Units;
        return need;
    }

    /// <summary>A sobra da despensa de quem ajuda, acima dos dias que guarda para os seus.</summary>
    private static long Spare(WorldState world, Household from) =>
        from.Stock.GetValueOrDefault(WaterFetch.Water(world)) - Math.Max(1, from.Members.Count) * (long)world.PresenceRules!.Water!.ReserveDays;

    /// <summary>Horas a pé entre dois pontos pela rua de verdade.</summary>
    internal static long Hours(WorldState world, CellCoord a, CellCoord b) =>
        a == b ? 0 : world.StreetsOn ? LivingWorld.Simulation.Cities.Streets.StreetRoutes.Ticks(world, a, b)
        : LivingWorld.Simulation.Economy.Market.TravelTicksCache.Between(world.Map, a, b);

    /// <summary>Quanto a distância tira da vontade: 1 na porta ao lado, metade no meio do alcance, 0 além dele.</summary>
    internal static double Nearness(WorldState world, Household from, Household to)
    {
        long reach = world.PresenceRules!.Water!.MaxWalkHours, hours = Hours(world, from.Location, to.Location);
        return hours > reach ? 0 : (double)reach / (reach + hours);
    }

    /// <summary>Quem da casa pode levar: o que quis ajudar, se pode andar com o cântaro; senão um livre da casa, senão um empregado. Fora quem o
    /// jogador está mandando fazer algo, quem está longe de casa e quem já tem uma ida marcada.</summary>
    internal static Npc? BearerOf(WorldState world, Household from, Npc? willing = null, IReadOnlyList<long>? except = null)
    {
        if (willing is not null && CanBear(world, from, willing)) return willing;
        Npc? employed = null;
        foreach (var id in from.Members)
        {
            if (world.FindNpc(id) is not { } m || (except is not null && except.Contains(id.Value)) || !CanBear(world, from, m)) continue;
            if (!WaterFetch.Employed(world, m)) return m;
            employed ??= m;
        }
        return employed;
    }

    /// <summary>Pode andar com o cântaro: crescido, fora da cama e sem ordem do jogador.</summary>
    internal static bool Able(WorldState world, Npc npc) => npc.ControlledAction is null && WaterFetch.CanFetch(world, npc);

    private static bool CanBear(WorldState world, Household from, Npc npc) =>
        Able(world, npc) && WaterFetch.NearHome(world, npc, from)
        && Encounters.Current(world, npc.Id.Value) is null && world.Invention!.WaterTripIndex(npc.Id.Value) < 0;

    /// <summary>De onde sai a água de quem ajuda: a sobra de casa, ou a fonte ao alcance.</summary>
    private static bool HasWaterToGive(WorldState world, Household from) => Spare(world, from) > 0 || WaterFetch.SourceFor(world, from.Location) is not null;

    /// <summary>Marca a ida (nada muda de mãos ainda). Devolve as unidades prometidas.</summary>
    internal static long Promise(WorldState world, Npc bearer, Household from, Household to, long units, long now, bool urgent, Npc? person = null,
        List<long>? passed = null)
    {
        long spare = Spare(world, from);
        long can = Math.Min(units, WaterFetch.RoomForWater(world, bearer, from));
        if (spare > 0) can = Math.Min(can, spare);
        if (can <= 0) return 0;
        var e = new Encounter
        {
            Kind = EncounterKind.WaterAid,
            Actor = bearer.Id.Value,
            House = to.Id.Value,
            Person = person?.Id.Value ?? -1,
            Units = can,
            Urgent = urgent,
            CreatedTick = now,
            Passed = passed,
        };
        e.DueTick = WaitsUntil(world, e);
        world.EncounterBook.Add(e);
        return can;
    }

    /// <summary>Até quando a ida que não começou espera por quem prometeu.</summary>
    internal static long WaitsUntil(WorldState world, Encounter e) => e.CreatedTick + world.PresenceRules!.Water!.ExpireDays * DayHours(world);

    /// <summary>A ida começou (ou pegou a água e segue): vale o tempo do caminho até <paramref name="to"/>, no mínimo o alcance da regra, mais a
    /// paciência. Quem não chegou até lá não segura mais ninguém: a casa chama outro.</summary>
    private static void SetOut(WorldState world, Npc npc, Encounter e, EncounterStage stage, CellCoord? to, long now)
    {
        var rules = world.PresenceRules!.Water!;
        e.Stage = stage;
        e.DueTick = now + Math.Max(rules.MaxWalkHours, to is { } place ? Hours(world, npc.CurrentLocation, place) : 0) + rules.UrgentPatienceHours;
    }

    /// <summary>Casa a que um parente (ou gente de afeto) que quis ajudar pode mandar alguém: a despensa ou a fonte, e quem leve.</summary>
    internal static long PromiseFrom(WorldState world, Household from, Npc willing, Household to, long units, long now) =>
        HasWaterToGive(world, from) && BearerOf(world, from, willing) is { } bearer ? Promise(world, bearer, from, to, units, now, urgent: false) : 0;

    /// <summary>A sede que aperta: a criança pequena com a casa seca, ou o doente de cama sem água. Chama o vizinho mais perto que possa vir
    /// (primeiro quem tem água sobrando em casa), e o acorda; se quem foi chamado não
    /// saiu na paciência da regra, ou saiu e não pode mais chegar, chama o seguinte, sem repetir quem já não veio.</summary>
    internal static void Cry(WorldState world, TickContext ctx, Npc npc, long now)
    {
        if (!WaterFetch.On(world) || 100 - npc.ThirstAt(now) <= world.NeedsRules.UrgencyThreshold) return;
        bool sick = SickBehavior.IsBedridden(world, npc.Id);
        if (!sick && WaterFetch.GoesForWater(world, npc)) return;
        if (npc.Household is not { } h || world.FindHousehold(h) is not { } home) return;
        if (world.Invention!.CarriedQuantity(npc.Id.Value, WaterFetch.Water(world).Id) > 0) return;
        bool atHome = !home.IsHomeless && npc.CurrentLocation == home.Location;
        if (atHome ? WaterFetch.PotWater(world, home) > 0 : !sick) return; // a criança fora de casa volta com quem cuida dela
        var rules = world.PresenceRules!.Water!;
        List<long>? passed = null;
        foreach (var e in world.EncounterBook.For(home.Id.Value).ToList())
        {
            if (e.Kind != EncounterKind.WaterAid || (e.Person >= 0 && e.Person != npc.Id.Value)) continue;
            if (!Encounters.Lapsed(world, e, now))
            {
                if (e.Stage != EncounterStage.Waiting) return; // já vem alguém
                if (!e.Urgent) { e.Urgent = true; e.CreatedTick = now; e.NotBeforeTick = now; Wake(world, ctx, e.Actor, now); return; }
                if (now - e.CreatedTick < rules.UrgentPatienceHours) { Wake(world, ctx, e.Actor, now); return; }
            }
            (passed ??= []).AddRange(e.Passed ?? []);
            passed.Add(e.Actor);
            world.EncounterBook.Remove(e);
        }
        if (atHome && WaterFetch.FetcherOut(world, h.Value, npc.Id.Value)) return; // alguém da casa já foi à fonte
        if (Nearest(world, home, npc.CurrentLocation, passed, outside: !atHome) is not { } found) return;
        long units = atHome ? Math.Max(1, home.Members.Count) * (long)rules.AskBelowDays : 2;
        if (Promise(world, found.Bearer, found.From, home, units, now, urgent: true, atHome ? null : npc, passed) > 0) Wake(world, ctx, found.Bearer.Id.Value, now);
    }

    private static void Wake(WorldState world, TickContext ctx, long npcId, long now) =>
        LivingWorld.Simulation.Behavior.Needs.NpcWakeScheduler.ScheduleWake(world, ctx, npcId, now + 1);

    /// <summary>Quem vem: da casa mais perto com água sobrando; sem nenhuma, da mais perto que possa encher na fonte. No empate, a de menor id.
    /// #842: procura em volta de <paramref name="at"/> e para na primeira que serve, sem ordenar a cidade.</summary>
    internal static (Household From, Npc Bearer)? Nearest(WorldState world, Household home, CellCoord at, List<long>? passed, bool outside)
    {
        var near = world.HomesNear(home.City);
        long reach = world.PresenceRules!.Water!.MaxWalkHours;
        return Among(dry: false) ?? Among(dry: true);

        (Household, Npc)? Among(bool dry) => near.First(at,
            other => !other.IsEmpty && !other.IsHomeless && (other.Id != home.Id || outside) && Spare(world, other) <= 0 == dry
                && LivingWorld.Simulation.Invention.Messages.Notices(world, at, other.Location), // #187: quem mora longe demais não nota a criança ou o doente com sede
            from => HasWaterToGive(world, from) && BearerOf(world, from, except: passed) is { } bearer && Hours(world, from.Location, at) <= reach
                ? (from, bearer) : ((Household, Npc)?)null);
    }

    /// <summary>O pedido ainda faz sentido: a casa segue com menos água que a semana, a pessoa segue de cama.</summary>
    internal static bool StillNeeded(WorldState world, Encounter e)
    {
        if (!On(world)) return false;
        if (e.Stage == EncounterStage.Carrying) return true;
        if (e.Person >= 0) return SickBehavior.IsBedridden(world, new NpcId(e.Person));
        return world.FindHousehold(new HouseholdId(e.House)) is { } home
            && WaterFetch.PotWater(world, home) < home.Members.Count * (long)world.PresenceRules!.Water!.ReliefDays;
    }

    /// <summary>Pega a água: em casa, da sobra da despensa; na fonte, enche. Sem nenhuma das duas aqui, a ida começa pela fonte. Falso = não
    /// há como (a ida acaba).</summary>
    internal static bool TakeLoad(WorldState world, Npc npc, Encounter e, long now)
    {
        var (way, units, source) = PlanLoad(world, npc, e);
        var water = WaterFetch.Water(world);
        if (way == LoadWay.FromSource)
        {
            WaterFetch.DrinkHere(world, npc, now);
            if (units <= 0) { world.EncounterBook.Remove(e); return false; }
            world.Invention!.Carry(npc.Id.Value, water.Id, (int)units);
            world.RecordResourceProduced(water, units);
            SetOut(world, npc, e, EncounterStage.Carrying, Encounters.PlaceOf(world, e), now);
            return true;
        }
        if (way == LoadWay.FromPantry)
        {
            world.FindHousehold(npc.Household!.Value)!.Withdraw(water, units);
            world.Invention!.Carry(npc.Id.Value, water.Id, (int)units);
            SetOut(world, npc, e, EncounterStage.Carrying, Encounters.PlaceOf(world, e), now);
            return true;
        }
        if (way == LoadWay.OnTheWay) return true;
        if (way == LoadWay.None) { world.EncounterBook.Remove(e); return false; }
        (e.SourceX, e.SourceY) = (source.X, source.Y);
        SetOut(world, npc, e, EncounterStage.Fetching, source, now);
        return true;
    }

    /// <summary>#841: para onde a ida levaria a pessoa se começasse agora; nulo = não há como. Só leitura.</summary>
    internal static CellCoord? WouldHeadTo(WorldState world, Npc npc, Encounter e) => PlanLoad(world, npc, e) switch
    {
        (LoadWay.FromSource, > 0, _) or (LoadWay.FromPantry, _, _) => Encounters.PlaceOf(world, e),
        (LoadWay.OnTheWay, _, _) => new CellCoord(e.SourceX, e.SourceY),
        (LoadWay.ToSource, _, var source) => source,
        _ => null,
    };

    private enum LoadWay : byte { None, FromSource, FromPantry, OnTheWay, ToSource }

    /// <summary>De onde sai a água desta ida. Só leitura: quem pega é <see cref="TakeLoad"/>.</summary>
    private static (LoadWay Way, long Units, CellCoord Source) PlanLoad(WorldState world, Npc npc, Encounter e)
    {
        if (npc.Household is not { } h || world.FindHousehold(h) is not { IsHomeless: false } own) return default;
        long units = Math.Min(e.Units, WaterFetch.RoomForWater(world, npc, own));
        if (world.Map.TryGetCell(npc.CurrentLocation, out var here) && world.Map.IsFresh(here)) return (LoadWay.FromSource, units, default);
        if (WaterFetch.NearHome(world, npc, own) && Math.Min(units, Spare(world, own)) is > 0 and var fromPantry) return (LoadWay.FromPantry, fromPantry, default);
        if (e.Stage == EncounterStage.Fetching) return (LoadWay.OnTheWay, 0, default); // a caminho da fonte
        return WaterFetch.SourceFor(world, own.Location) is { } source ? (LoadWay.ToSource, 0, source.Cell) : default;
    }

    /// <summary>O encontro: a água passa das mãos de quem trouxe para a casa (com alguém dela ali para receber) ou para quem está de cama; quem
    /// depende dos outros bebe na hora. Falso = não havia quem recebesse.</summary>
    internal static bool Deliver(WorldState world, TickContext ctx, Npc bearer, Encounter e)
    {
        var water = WaterFetch.Water(world);
        long units = Math.Min(e.Units, world.Invention!.CarriedQuantity(bearer.Id.Value, water.Id));
        if (units <= 0) return true; // bebeu no caminho: não sobrou o que entregar
        Npc? receiver = null;
        if (e.Person >= 0)
        {
            receiver = world.FindNpc(new NpcId(e.Person))!;
            world.Invention.Carry(bearer.Id.Value, water.Id, -(int)units);
            world.Invention.Carry(receiver.Id.Value, water.Id, (int)units);
            LivingWorld.Simulation.Invention.PersonalCarry.ConsumeFromPack(world, receiver, ctx.CurrentTick, world.NeedsRules.MealTimeDeficit);
        }
        else
        {
            var home = world.FindHousehold(new HouseholdId(e.House))!;
            foreach (var id in home.Members)
                if (world.FindNpc(id) is { IsAlive: true } m && m.CurrentLocation == home.Location
                    && (receiver is null || (id == home.Head && receiver.Id != home.Head))) receiver = m;
            if (receiver is null) return false;
            world.Invention.Carry(bearer.Id.Value, water.Id, -(int)units);
            home.Deposit(water, units);
            foreach (var id in home.Members)
                if (world.FindNpc(id) is { IsAlive: true } m && m.CurrentLocation == home.Location && !WaterFetch.CanFetch(world, m)
                    && 100 - m.ThirstAt(ctx.CurrentTick) >= world.NeedsRules.MealTimeDeficit) WaterFetch.DrinkFromPantry(world, m, ctx.CurrentTick);
        }
        world.InventionTally.WaterAidGiven++;
        world.InventionTally.WaterAidUnits += units;
        MutualAidSystem.Thank(world, ctx, receiver, bearer);
        ctx.LogEvent(WorldEventKind.AidGiven, $"{bearer.Id.Value}|{receiver.Id.Value}|{units}|water", MutualAidSystem.SystemName);
        return true;
    }
}
