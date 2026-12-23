using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Population.Presence;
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
    private static long Hours(WorldState world, CellCoord a, CellCoord b) =>
        a == b ? 0 : world.StreetsOn ? LivingWorld.Simulation.Cities.Streets.StreetRoutes.Ticks(world, a, b)
        : LivingWorld.Simulation.Economy.Market.TravelTicksCache.Between(world.Map, a, b);

    /// <summary>Quanto a distância tira da vontade: 1 na porta ao lado, metade no meio do alcance, 0 além dele.</summary>
    internal static double Nearness(WorldState world, Household from, Household to)
    {
        long reach = world.PresenceRules!.Water!.MaxWalkHours, hours = Hours(world, from.Location, to.Location);
        return hours > reach ? 0 : (double)reach / (reach + hours);
    }

    /// <summary>Quem da casa pode levar: o que quis ajudar, se pode andar com o cântaro; senão um livre da casa, senão um empregado. Fora quem o
    /// jogador conduz, quem está longe de casa e quem já tem uma ida marcada.</summary>
    internal static Npc? BearerOf(WorldState world, Household from, Npc? willing = null)
    {
        if (willing is not null && CanBear(world, from, willing)) return willing;
        Npc? employed = null;
        foreach (var id in from.Members)
        {
            if (world.FindNpc(id) is not { } m || !CanBear(world, from, m)) continue;
            if (!WaterFetch.Employed(world, m)) return m;
            employed ??= m;
        }
        return employed;
    }

    private static bool CanBear(WorldState world, Household from, Npc npc) =>
        npc.ControllerId is null && WaterFetch.CanFetch(world, npc) && WaterFetch.NearHome(world, npc, from)
        && Encounters.Current(world, npc.Id.Value) is null && world.Invention!.WaterTripIndex(npc.Id.Value) < 0;

    /// <summary>De onde sai a água de quem ajuda: a sobra de casa, ou a fonte ao alcance.</summary>
    private static bool HasWaterToGive(WorldState world, Household from) => Spare(world, from) > 0 || WaterFetch.SourceFor(world, from.Location) is not null;

    /// <summary>Marca a ida (nada muda de mãos ainda). Devolve as unidades prometidas.</summary>
    internal static long Promise(WorldState world, Npc bearer, Household from, Household to, long units, long now, bool urgent, Npc? person = null)
    {
        long spare = Spare(world, from);
        long can = Math.Min(units, WaterFetch.RoomForWater(world, bearer, from));
        if (spare > 0) can = Math.Min(can, spare);
        if (can <= 0) return 0;
        world.EncounterBook.Add(new Encounter
        {
            Kind = EncounterKind.WaterAid,
            Actor = bearer.Id.Value,
            House = to.Id.Value,
            Person = person?.Id.Value ?? -1,
            Units = can,
            Urgent = urgent,
            CreatedTick = now,
            DueTick = now + world.PresenceRules!.Water!.ExpireDays * DayHours(world),
        });
        return can;
    }

    /// <summary>Casa a que um parente (ou gente de afeto) que quis ajudar pode mandar alguém: a despensa ou a fonte, e quem leve.</summary>
    internal static long PromiseFrom(WorldState world, Household from, Npc willing, Household to, long units, long now) =>
        HasWaterToGive(world, from) && BearerOf(world, from, willing) is { } bearer ? Promise(world, bearer, from, to, units, now, urgent: false) : 0;

    /// <summary>A sede que aperta: a criança pequena com a casa seca, ou o doente de cama sem água. Chama o vizinho mais perto que possa vir
    /// (primeiro quem tem água sobrando em casa), e o acorda; se já há alguém chamado que não saiu na paciência da regra, chama o seguinte.</summary>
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
        long skip = -1;
        foreach (var e in world.EncounterBook.For(home.Id.Value).ToList())
        {
            if (e.Kind != EncounterKind.WaterAid || (e.Person >= 0 && e.Person != npc.Id.Value)) continue;
            if (e.Stage != EncounterStage.Waiting) return; // já vem alguém
            if (!e.Urgent) { e.Urgent = true; e.CreatedTick = now; e.NotBeforeTick = now; Wake(world, ctx, e.Actor, now); return; }
            if (now - e.CreatedTick < rules.UrgentPatienceHours) { Wake(world, ctx, e.Actor, now); return; }
            skip = e.Actor;
            world.EncounterBook.Remove(e);
        }
        if (atHome && WaterFetch.FetcherOut(world, h.Value, npc.Id.Value)) return; // alguém da casa já foi à fonte
        if (Nearest(world, home, npc.CurrentLocation, skip, outside: !atHome) is not { } found) return;
        long units = atHome ? Math.Max(1, home.Members.Count) * (long)rules.AskBelowDays : 2;
        if (Promise(world, found.Bearer, found.From, home, units, now, urgent: true, atHome ? null : npc) > 0) Wake(world, ctx, found.Bearer.Id.Value, now);
    }

    private static void Wake(WorldState world, TickContext ctx, long npcId, long now) =>
        LivingWorld.Simulation.Behavior.Needs.NpcWakeScheduler.ScheduleWake(world, ctx, npcId, now + 1);

    private static (Household From, Npc Bearer)? Nearest(WorldState world, Household home, CellCoord at, long skip, bool outside)
    {
        var near = new List<(bool Dry, long Distance, long Id, Household From)>();
        foreach (var other in world.Households)
        {
            if (other.IsEmpty || other.IsHomeless || (other.Id == home.Id && !outside) || other.City != home.City) continue;
            long d = Math.Abs((long)other.Location.X - at.X) + Math.Abs((long)other.Location.Y - at.Y);
            near.Add((Spare(world, other) <= 0, d, other.Id.Value, other));
        }
        near.Sort((a, b) => a.Dry != b.Dry ? a.Dry.CompareTo(b.Dry) : a.Distance != b.Distance ? a.Distance.CompareTo(b.Distance) : a.Id.CompareTo(b.Id));
        long reach = world.PresenceRules!.Water!.MaxWalkHours;
        foreach (var (_, _, _, from) in near)
            if (HasWaterToGive(world, from) && BearerOf(world, from) is { } bearer && bearer.Id.Value != skip && Hours(world, from.Location, at) <= reach)
                return (from, bearer);
        return null;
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
        if (npc.Household is not { } h || world.FindHousehold(h) is not { IsHomeless: false } own) { world.EncounterBook.Remove(e); return false; }
        var water = WaterFetch.Water(world);
        long units = Math.Min(e.Units, WaterFetch.RoomForWater(world, npc, own));
        if (world.Map.TryGetCell(npc.CurrentLocation, out var here) && here.HasWater)
        {
            WaterFetch.DrinkHere(world, npc, now);
            if (units <= 0) { world.EncounterBook.Remove(e); return false; }
            world.Invention!.Carry(npc.Id.Value, water.Id, (int)units);
            world.RecordResourceProduced(water, units);
            e.Stage = EncounterStage.Carrying;
            return true;
        }
        if (WaterFetch.NearHome(world, npc, own) && Math.Min(units, Spare(world, own)) is > 0 and var fromPantry && own.Withdraw(water, fromPantry).IsSuccess)
        {
            world.Invention!.Carry(npc.Id.Value, water.Id, (int)fromPantry);
            e.Stage = EncounterStage.Carrying;
            return true;
        }
        if (e.Stage == EncounterStage.Fetching) return true; // a caminho da fonte
        if (WaterFetch.SourceFor(world, own.Location) is not { } source) { world.EncounterBook.Remove(e); return false; }
        (e.SourceX, e.SourceY, e.Stage) = (source.Cell.X, source.Cell.Y, EncounterStage.Fetching);
        return true;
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
