using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Visits;

/// <summary>#204: a visita de lazer ao bairro denso de outra cidade. A pessoa decide no tempo livre (<see cref="VisitChoice"/>), anda pela rota
/// de verdade, vê o bairro, come no mercado de lá, paga a cama (estalagem com diária, senão um quarto na casa de uma família) e volta. Quem
/// recebe o dinheiro é quem mora lá. Tudo por despertar da pessoa: nenhuma varredura por pessoa nem por hora.</summary>
public static class CityVisits
{
    private const string Source = "cities-visits";

    public static bool On(WorldState world) => world.StreetRules.CityVisits is not null && world.StreetsOn && world.Ground is not null;

    /// <summary>Há alguém de visita agora: a pergunta curta de quem passa por aqui a cada decisão de cada pessoa.</summary>
    internal static bool Any(WorldState world) => world.Ground?.Visits is { Now.Count: > 0 };

    /// <summary>A visita em curso da pessoa, ou nulo.</summary>
    public static CityVisit? Of(WorldState world, long npc) =>
        world.Ground?.Visits is { Now.Count: > 0 } ledger && ledger.IndexOf(npc) is >= 0 and var i ? ledger.Now[i] : null;

    /// <summary>Para onde anda quem está numa visita; nulo fora dela ou já no lugar.</summary>
    internal static CellCoord? Destination(WorldState world, Npc npc) =>
        Of(world, npc.Id.Value) is { } v && new CellCoord(v.X, v.Y) is var cell && cell != npc.CurrentLocation ? cell : null;

    /// <summary>Quem está de visita na outra cidade: não vai para a cama de casa nem sai aos lugares da cidade dela.</summary>
    internal static bool There(WorldState world, Npc npc) => Of(world, npc.Id.Value) is { Phase: VisitPhase.There };

    /// <summary>Onde o visitante dorme: na célula em que a cama foi paga; fora dela, no chão onde está.</summary>
    internal static RestPlaceRef? Bed(WorldState world, Npc npc) =>
        Of(world, npc.Id.Value) is not { Phase: VisitPhase.There } v ? null
        : v.InBed(npc.CurrentLocation) ? new RestPlaceRef(RestPlaceKind.Dwelling, npc.Household?.Value ?? 0, npc.CurrentLocation, world.RestPlaceCatalog.DwellingEfficiency)
        : new RestPlaceRef(RestPlaceKind.Ground, 0, npc.CurrentLocation, world.RestPlaceCatalog.GroundEfficiency);

    /// <summary>No tempo livre, no dia em que pensa nisso: vai? Marca a ida; a viagem começa nesta hora.</summary>
    internal static bool WantsToGo(WorldState world, Npc npc, long now)
    {
        if (world.Cities.Count < 2 || !On(world)) return false; // sem outra cidade não há aonde ir
        var rules = world.StreetRules.CityVisits!;
        long day = now / world.Calendar.HoursPerDay;
        if ((npc.Id.Value + day) % Math.Max(1, rules.ThinkEveryDays) != 0) return false; // o caso comum: uma conta
        if (LivingWorld.Simulation.Hearth.HearthNow.Afield(world, npc) || LivingWorld.Simulation.Hearth.HearthNow.TooColdToGoOut(world, npc)) return false; // #1338: na mata, ou frio demais para a roupa: a viagem fica para outro dia
        if (Of(world, npc.Id.Value) is not null || VisitChoice.Decide(world, npc, now) is not { Goes: true } choice) return false;
        var ledger = world.Ground!.Visits ??= new VisitLedger();
        Prune(world, ledger, now);
        ledger.Put(new CityVisit(npc.Id.Value, npc.City.Value, choice.City.Value, VisitPhase.Going, choice.Sight.X, choice.Sight.Y, now, -1,
            now + choice.WalkHours + choice.HoursThere, choice.Purse));
        return true;
    }

    /// <summary>A escolha de quem está numa visita, por cima da escolha do momento: seguir, comer, dormir, passear ou voltar.</summary>
    internal static ActionType Steer(WorldState world, TickContext ctx, Npc npc, ActionType candidate, long now)
    {
        if (Of(world, npc.Id.Value) is not { } v) return candidate;
        var home = npc.Household is { } h ? world.FindHousehold(h) : null;
        // o corpo do jogador, a mudança de cidade, a casa perdida e a ida à água têm a sua própria viagem: a visita acaba aqui
        if (npc.ControllerId is not null || home is null || home.IsHomeless || home.PendingRelocationCity is not null
            || WaterFetch.HeadingHome(world, npc) || WaterFetch.OnTheWay(world, npc))
            return End(world, ctx, npc, v, now, "interrompida", candidate);
        var here = npc.CurrentLocation;
        var target = new CellCoord(v.X, v.Y);
        bool ill = LivingWorld.Simulation.Health.SickBehavior.IsBedridden(world, npc.Id);
        switch (v.Phase)
        {
            case VisitPhase.Going:
                if (here == target) { v = Arrive(world, ctx, npc, v, now); break; }
                if (ill && here == home.Location) return End(world, ctx, npc, v, now, "doente", candidate); // adoeceu antes de sair: fica na cama
                if (here == home.Location && candidate == ActionType.Eat) return candidate; // come em casa antes de sair
                if (ill || Critical(world, npc, now) || VisitChoice.Needed(world, npc, home, now) is not null) return TurnBack(world, v, home, now);
                return ActionType.Travel;
            case VisitPhase.Returning:
                return here == home.Location ? End(world, ctx, npc, v, now, "", candidate) : ActionType.Travel;
        }
        return Stay(world, ctx, npc, v, home, candidate, now, ill);
    }

    /// <summary>Preso, sequestrado ou escondido (#165): a visita acaba; ao sair, ele volta para casa e não ao passeio de antes.</summary>
    internal static void Held(WorldState world, TickContext ctx, Npc npc, long now)
    {
        if (Of(world, npc.Id.Value) is { } v) End(world, ctx, npc, v, now, "preso", ActionType.Sleep);
    }

    private static bool Critical(WorldState world, Npc npc, long now) =>
        world.StreetRules.CityVisits!.GiveUpDeficit is var limit && (100 - npc.ThirstAt(now) > limit || 100 - npc.HungerAt(now) > limit);

    private static CityVisit Arrive(WorldState world, TickContext ctx, Npc npc, CityVisit v, long now)
    {
        var ledger = world.Ground!.Visits!;
        ledger.Earn(v.To, YearOf(world), visitors: 1);
        long evt = ctx.LogEvent(WorldEventKind.VisitorArrived, string.Create(CultureInfo.InvariantCulture, $"{v.Npc}|{v.From}|{v.To}|{v.X}|{v.Y}|{now - v.StartTick}"), Source);
        ledger.Put(v = v with { Phase = VisitPhase.There, ArrivedTick = now, ArrivedEvent = evt });
        return v;
    }

    private static ActionType Stay(WorldState world, TickContext ctx, Npc npc, CityVisit v, Household home, ActionType candidate, long now, bool ill)
    {
        var city = world.FindActiveCity(new CityId(v.To));
        if (city is null) return Leave(world, ctx, npc, v, home, now, "cidade");
        if (candidate == ActionType.Work && VisitChoice.HoursUntilWork(world, npc, now, 1) == 0) return Leave(world, ctx, npc, v, home, now, "trabalho");
        if (now >= v.LeaveTick && !ill) return Leave(world, ctx, npc, v, home, now, "tempo");
        if (VisitChoice.Fear(world, npc, city) > 0) return Leave(world, ctx, npc, v, home, now, "medo"); // soube de crime lá: encurta
        if (!ill && VisitChoice.Needed(world, npc, home, now) is { } duty) return Leave(world, ctx, npc, v, home, now, duty); // #151: precisam dele em casa: encurta
        int meal = world.NeedsRules.MealTimeDeficit;
        if (100 - npc.HungerAt(now) >= meal || 100 - npc.ThirstAt(now) >= meal)
        {
            if (VisitSpending.MarketFor(world, npc, city, v) is not { } market) return Leave(world, ctx, npc, v, home, now, "comida");
            if (market.Location != npc.CurrentLocation) return Walk(world, v, market.Location);
            if (!VisitSpending.EatOut(world, npc, market, ref v, now)) return Leave(world, ctx, npc, v, home, now, "comida");
            world.Ground!.Visits!.Put(v);
        }
        // quem adoeceu lá não passeia nem viaja de cama: fica no quarto enquanto o dinheiro paga, e só sem cama ou comida volta
        if (candidate != ActionType.Sleep && !ill) return ActionType.Socialize; // passeia e conversa onde está
        if (now < v.BedUntil) return v.InBed(npc.CurrentLocation) ? ActionType.Sleep : Walk(world, v, new CellCoord(v.BedX, v.BedY)); // a cama desta noite já está paga: é lá que se dorme
        if (VisitSpending.RoomFor(world, npc, city, v) is not { } room) return Leave(world, ctx, npc, v, home, now, "cama");
        if (room.Cell != npc.CurrentLocation) return Walk(world, v, room.Cell);
        if (!VisitSpending.PayBed(world, npc, room, ref v, now)) return Leave(world, ctx, npc, v, home, now, "cama");
        world.Ground!.Visits!.Put(v with { X = room.Cell.X, Y = room.Cell.Y, BedX = room.Cell.X, BedY = room.Cell.Y });
        return ActionType.Sleep;
    }

    private static ActionType Walk(WorldState world, CityVisit v, CellCoord to)
    {
        world.Ground!.Visits!.Put(v with { X = to.X, Y = to.Y });
        return ActionType.Travel;
    }

    /// <summary>Sai da cidade visitada: o evento tem o lugar, o que gastou e o motivo.</summary>
    private static ActionType Leave(WorldState world, TickContext ctx, Npc npc, CityVisit v, Household home, long now, string why)
    {
        Left(ctx, npc, v, now, why);
        world.Ground!.Visits!.Remember(new PastVisit(v.Npc, v.To, now, why is "tempo" or "trabalho"));
        return Walk(world, v with { Phase = VisitPhase.Returning }, home.Location);
    }

    /// <summary>Desiste no caminho: não chegou, não há partida a contar.</summary>
    private static ActionType TurnBack(WorldState world, CityVisit v, Household home, long now)
    {
        world.Ground!.Visits!.Remember(new PastVisit(v.Npc, v.To, now, Good: false));
        return Walk(world, v with { Phase = VisitPhase.Returning }, home.Location);
    }

    private static ActionType End(WorldState world, TickContext ctx, Npc npc, CityVisit v, long now, string why, ActionType candidate)
    {
        if (v.Phase == VisitPhase.There)
            Left(ctx, npc, v, now, why);
        world.Ground!.Visits!.Now.RemoveAt(world.Ground.Visits.IndexOf(v.Npc));
        return candidate;
    }

    private static void Left(TickContext ctx, Npc npc, CityVisit v, long now, string why) =>
        ctx.LogEvent(WorldEventKind.VisitorLeft, string.Create(CultureInfo.InvariantCulture,
            $"{v.Npc}|{v.From}|{v.To}|{npc.CurrentLocation.X}|{npc.CurrentLocation.Y}|{now - v.ArrivedTick}|{v.Nights}|{v.Lodging}|{v.Market}|{why}"),
            Source, v.ArrivedEvent);

    /// <summary>Quem morreu ou sumiu na viagem sai da lista; a lembrança velha demais para contar também.</summary>
    private static void Prune(WorldState world, VisitLedger ledger, long now)
    {
        long keep = (long)world.StreetRules.CityVisits!.NoveltyDays * world.Calendar.HoursPerDay;
        ledger.Now.RemoveAll(v => world.FindNpc(new NpcId(v.Npc)) is not { IsAlive: true });
        ledger.Past.RemoveAll(p => now - p.EndTick > keep || world.FindNpc(new NpcId(p.Npc)) is not { IsAlive: true });
    }

    internal static int YearOf(WorldState world) => (int)world.CurrentDate.Year;
}
