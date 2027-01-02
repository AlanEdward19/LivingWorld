using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Domain.Transit;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Transit;

/// <summary>A ida e a volta de ônibus que cabem nos planos de alguém: a linha, a parada, quando sai de casa, quando chega lá e a que horas está de volta à porta.</summary>
internal sealed record TransitPlan(TransitLine Line, TransitRoute Route, int Stop, long BoardMs, long InTownMs, long ReadyMs, long HomeMs);

/// <summary>#1367/#1541: quem anda de ônibus. O morador vai a pé à parada, espera, paga, vai sentado até fora do mapa (o trabalho, o passeio) e volta do mesmo jeito; o corpo dele se vê o tempo todo em que está no mapa. Sem ônibus,
/// sem lugar ou sem dinheiro, segue a pé. Quem joga sobe pela mesma porta e desce na parada que escolheu.</summary>
internal static class TransitRides
{
    internal const string Verb = "bus";
    private const long MinuteMs = 60_000L, PlayerStepMs = 500;
    private const int ReachCells = 2;       // até onde da placa se espera
    private const double RoundTheCorner = 1.3; // o caminho a pé é mais comprido que a reta

    // ---------------- os planos ----------------

    private static long WalkMs(WorldState world, int cells) => (long)(cells * RoundTheCorner + 2) * DailyCar.FootCellMs(world);

    /// <summary>A parada mais perto da casa dela, entre as linhas da cidade que têm garagem; nula sem nenhuma ao alcance.</summary>
    private static (TransitLine Line, TransitRoute Route, int Stop, long WalkMs)? Near(WorldState world, Npc npc)
    {
        if (world.TransitRules is not { } rules || world.Transit is not { Routes.Count: > 0 } book || npc.AgeYears(world.CurrentDate) < rules.MinAge
            || HomeLife.HomeOf(world, npc) is not { } home || PlayerGround.DoorOf(home) is not { } door) return null;
        (TransitLine Line, TransitRoute Route, int Stop)? best = null;
        int least = rules.WalkCells + 1;
        foreach (var line in rules.Lines)
        {
            if (npc.Wallet.Amount < 2 * line.Price || book.RouteOf(line.Id, home.City.Value) is not { } route || TransitBuses.GarageOf(world, line, home.City) is not { } garage || !TransitBuses.Staffed(world, garage)) continue;
            for (int i = 0; i < route.Stops.Count; i++)
                if (Far(route.Stops[i].Cell, door.Doorstep) is var far && far < least) (best, least) = ((line, route, i), far);
        }

        return best is { } b ? (b.Line, b.Route, b.Stop, WalkMs(world, least)) : null;
    }

    private static int Far(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    /// <summary>A primeira viagem que parte da parada em <paramref name="fromMs"/> ou depois, na ida ou na volta, com motorista na escala.</summary>
    private static (long OutMs, long AtMs)? NextAt(WorldState world, TransitLine line, TransitRoute route, int stop, bool back, long fromMs)
    {
        if (TransitBuses.GarageOf(world, line, new CityId(route.City)) is not { } garage) return null;
        var shape = TransitRoutes.ShapeOf(world, line, route);
        int at = route.Stops[stop].At;
        long early = TransitBuses.HomeMs(line, shape, 0);
        foreach (long start in TransitBuses.Departures(world, line, Math.Max(0, fromMs - early)))
        {
            long home = TransitBuses.HomeMs(line, shape, start), leaves = back ? home - shape.ArriveMs(at, true) : start + shape.LeaveMs(at, false);
            if (leaves >= fromMs && TransitBuses.Scheduled(world, garage, start, home)) return (start, leaves);
        }

        return null;
    }

    /// <summary>A volta: o primeiro ônibus que sai de lá em <paramref name="readyMs"/> ou depois, até a porta de casa.</summary>
    private static long? BackHome(WorldState world, TransitLine line, TransitRoute route, int stop, long walkMs, long readyMs)
    {
        if (TransitBuses.GarageOf(world, line, new CityId(route.City)) is not { } garage) return null;
        var shape = TransitRoutes.ShapeOf(world, line, route);
        long away = TransitBuses.HomeMs(line, shape, 0) - shape.LegMs(true) - line.RideMin * MinuteMs;
        foreach (long start in TransitBuses.Departures(world, line, Math.Max(0, readyMs - away)).TakeWhile(at => at + away <= readyMs + (line.EveryMin + world.TransitRules!.WaitMin) * MinuteMs)) // o de amanhã não serve
            if (TransitBuses.HomeMs(line, shape, start) is var home && TransitBuses.Scheduled(world, garage, start, home)) return home - shape.ArriveMs(route.Stops[stop].At, true) + walkMs;
        return null;
    }

    private static TransitPlan? Plan(WorldState world, Npc npc, long nowMs, Func<long, long> readyMs)
    {
        if (world.IsHeld(npc.Id)) return null; // presa ou levada
        if (Near(world, npc) is not var (line, route, stop, walk) || NextAt(world, line, route, stop, back: false, nowMs + walk + world.TransitRules!.EarlyMin * MinuteMs / 2) is not var (start, board)
            || board - nowMs - walk > world.TransitRules.WaitMin * MinuteMs) return null; // falta muito para ele: agora não
        long there = start + TransitRoutes.ShapeOf(world, line, route).LegMs(false) + line.RideMin * MinuteMs, ready = readyMs(there);
        return BackHome(world, line, route, stop, walk, ready) is { } home ? new TransitPlan(line, route, stop, board, there, ready, home + world.TransitRules.PatienceMin * MinuteMs) : null;
    }

    /// <summary>O turno fora do mapa: de ônibus, se ele chega antes de quem vai a pé (<paramref name="walkMs"/>) e há um de volta depois do fim. Quem dirige o ônibus não conta com ele para ir trabalhar.</summary>
    internal static TransitPlan? ForShift(WorldState world, Npc npc, long employer, long startMs, long endMs, long nowMs, long walkMs) =>
        Reaches(world, employer) && Plan(world, npc, nowMs, _ => endMs) is { } plan && plan.InTownMs <= Math.Max(startMs, nowMs + walkMs) && plan.InTownMs < endMs ? plan : null;

    /// <summary>Com o carro na vaga, ela prefere o ônibus? O bolso contra o tempo: a vaga no centro de um lado; do outro, as duas passagens e as horas a mais que ele leva, que valem mais para quem ganha mais. Gente prudente
    /// poupa, a outra paga pelo conforto. Quem joga vai no carro que tem: o ônibus, ele pega na parada.</summary>
    internal static bool Rather(WorldState world, Npc npc, long employer) => Reaches(world, employer) && Rather(world, npc);

    private static bool Rather(WorldState world, Npc npc)
    {
        if (world.TransitRules is not { ParkPrice: > 0 } rules || npc.ControllerId is not null || Near(world, npc) is not var (line, _, _, _)) return false;
        double hours = 2 * (line.EveryMin / 2.0 + line.RideMin) / 60, worth = (CareerWork.WagePerHourOf(world, npc) ?? 0) * rules.TimeWorth;
        return 2 * line.Price + hours * worth < rules.ParkPrice * (1 + (npc.Personality.Conscientiousness - 50) / 200.0);
    }

    /// <summary>Quem vai de carro ao trabalho no centro paga a vaga do dia lá; o dinheiro sai da cidade com quem a aluga e volta pelo que o centro compra daqui (o caixa da cidade).</summary>
    internal static void Park(WorldState world, Npc npc, long employer)
    {
        if (!Reaches(world, employer) || world.TransitRules is not { ParkPrice: > 0 } rules || world.FindCity(npc.City) is not { } city) return;
        var price = new Money(Math.Min(rules.ParkPrice, npc.Wallet.Amount));
        if (price.Amount > 0 && npc.TryDebitWallet(price).IsSuccess) city.CreditTreasury(price);
    }

    private static bool Reaches(WorldState world, long employer)
    {
        if (world.TransitRules is not { } rules || world.FindWorkplace(new WorkplaceId(employer)) is not { Building: null } place) return false;
        for (int i = 0; i < rules.Lines.Count; i++) if (rules.Lines[i].EmployerType == place.LocationType.Id) return false;
        return true;
    }

    /// <summary>Quanto antes do turno (que começa em <paramref name="startMs"/>, de um dia qualquer) ela sai de casa para pegar o ônibus que chega a tempo; nulo: vai de outro jeito.</summary>
    internal static long? LeadMs(WorldState world, Npc npc, long employer, long startMs, long walkMs)
    {
        if (!Reaches(world, employer) || Near(world, npc) is not var (line, route, stop, walk) || TransitBuses.GarageOf(world, line, new CityId(route.City)) is not { } garage) return null;
        var shape = TransitRoutes.ShapeOf(world, line, route);
        long ride = shape.LegMs(false) + line.RideMin * MinuteMs;
        if (ride + walk >= walkMs) return null; // a pé chega antes
        long? lead = null;
        for (int minute = TransitBuses.LastBy(line, startMs - ride); minute >= line.FromHour * 60 + line.FromMin; minute -= line.EveryMin) // a última que chega a tempo e tem motorista
            if (minute * MinuteMs is var at && TransitBuses.Staffed(world, garage, at, TransitBuses.HomeMs(line, shape, at)))
            {
                lead = startMs - (at + shape.LeaveMs(route.Stops[stop].At, false) - walk - world.TransitRules!.EarlyMin * MinuteMs);
                break;
            }

        return lead < walkMs + line.EveryMin * MinuteMs ? lead : null;
    }

    /// <summary>O passeio lá fora, de <paramref name="stayMin"/> minutos, para quem não tem um carro livre em casa ou não quer pagar a vaga do centro.</summary>
    internal static TransitPlan? ForOuting(WorldState world, Npc npc, int stayMin, long nowMs) =>
        DailyCar.GoMs(world, npc, 60 * MinuteMs, 0, stayMin, nowMs) is null || Rather(world, npc) ? Plan(world, npc, nowMs, there => there + stayMin * MinuteMs) : null;

    /// <summary>A pessoa saiu pela porta da frente: anda até a parada.</summary>
    internal static void SetOut(WorldState world, TickContext ctx, Npc npc, TransitPlan plan, long nowMs)
    {
        var stop = plan.Route.Stops[plan.Stop].Cell;
        var path = HomeFreight.Path(world, npc, npc.CurrentLocation, stop);
        IReadOnlyList<CellCoord>? foot = path is null ? null : [npc.CurrentLocation, .. path];
        long there = foot is null ? Math.Max(nowMs, plan.BoardMs - MinuteMs) : nowMs + foot.Count * DailyCar.FootCellMs(world);
        Put(world, ctx, new TransitSeat(npc.Id.Value, plan.Line.Id, plan.Route.City, TransitSeat.Go, plan.Stop, TransitSeat.Town, there) { SinceMs = nowMs, Foot = foot, ReadyMs = plan.ReadyMs });
        Walk(world, ctx, npc, nowMs);
    }

    // ---------------- à vista ----------------

    /// <summary>A célula de quem está com o ônibus no mapa (a pé até ele, na parada, a bordo, ao volante ou a caminho da porta); nula para todos os outros.</summary>
    internal static CellCoord? SpotOf(WorldState world, Npc npc)
    {
        if (world.Transit is not { } book || book.Seats.Count == 0 && book.Runs.Count == 0) return null;
        long now = world.CurrentDate.TotalMilliseconds;
        if (book.Of(npc.Id.Value) is { } seat) return seat.Own || CareerWork.IsAway(world, npc) ? SpotOf(world, seat, now) : null;
        foreach (var run in book.Runs) if (run.Driver == npc.Id.Value && CareerWork.IsAway(world, npc)) return TransitBuses.SpotOf(world, run, now);
        return null;
    }

    private static CellCoord? SpotOf(WorldState world, TransitSeat seat, long nowMs) => seat.Phase switch
    {
        TransitSeat.Go or TransitSeat.Home => seat.Foot is { Count: > 0 } foot ? foot[(int)Math.Clamp((nowMs - seat.SinceMs) / DailyCar.FootCellMs(world), 0, foot.Count - 1)] : null,
        TransitSeat.Wait => world.Transit!.RouteOf(seat.Line, seat.City)?.Stops is { } stops && seat.Stop < stops.Count ? stops[seat.Stop].Cell : null,
        TransitSeat.Ride => world.Transit!.RunOf(seat.Line, seat.City) is { } run ? TransitBuses.SpotOf(world, run, nowMs) : null,
        _ => null,
    };

    internal static bool OnMap(WorldState world, Npc npc) => SpotOf(world, npc) is not null;

    /// <summary>Quem vai sentado no ônibus desta viagem, além de quem dirige: o cliente os põe nos bancos.</summary>
    internal static IReadOnlyList<long> Riders(WorldState world, TransitRun run) =>
        [.. world.Transit!.Seats.Where(s => s.Phase == TransitSeat.Ride && s.Line == run.Line && s.City == run.City).Select(s => s.Who)];

    /// <summary>Quem joga e vai no ônibus não anda até descer: o nome da linha e a parada em que desce.</summary>
    internal static string? Aboard(WorldState world, Npc npc) =>
        world.Transit?.Of(npc.Id.Value) is { Own: true, Phase: TransitSeat.Ride } seat && TransitBuses.LineOf(world, seat.Line) is { } line ? $"{line.Name} está andando: você desce na parada {seat.To + 1}" : null;

    // ---------------- o livro ----------------

    private static void Put(WorldState world, TickContext ctx, TransitSeat seat)
    {
        world.SetTransit(world.Transit!.Put(seat));
        if (seat.DueMs < long.MaxValue) ctx.ScheduleEventAtMs(seat.DueMs, TransitSystem.SystemName, $"{TransitSystem.Seat}|{seat.Who}|{seat.DueMs}");
        world.CareersChanged();
    }

    internal static void Drop(WorldState world, long who)
    {
        world.SetTransit(world.Transit!.Drop(who));
        world.CareersChanged();
    }

    internal static void Move(WorldState world, TickContext ctx, Npc npc, CellCoord cell)
    {
        if (npc.CurrentLocation == cell) return;
        var before = npc.CurrentLocation;
        npc.MoveTo(cell, ctx.CurrentTick);
        LivingWorld.Simulation.Population.Family.ChildCare.Follow(world, npc, before, ctx.CurrentTick); // quem está no colo vai junto
    }

    /// <summary>O corpo anda uma célula por vez até a parada ou a porta (só no mundo que anda de minuto: no de hora em hora ninguém o vê no meio do caminho).</summary>
    private static void Walk(WorldState world, TickContext ctx, Npc npc, long atMs)
    {
        if (world.FineTime) ctx.ScheduleEventAtMs(atMs + DailyCar.FootCellMs(world), TransitSystem.SystemName, $"{TransitSystem.Foot}|{npc.Id.Value}|{atMs + DailyCar.FootCellMs(world)}");
    }

    /// <summary>O evento de quem está com o ônibus: um passo a pé, a chegada à parada, a espera que passou do limite ou a chegada à porta.</summary>
    internal static void Step(WorldState world, TickContext ctx, Npc npc, TransitSeat seat, string kind, long atMs)
    {
        if (!npc.IsAlive || !seat.Own && !CareerWork.IsAway(world, npc)) { Drop(world, npc.Id.Value); return; } // foi pega, morreu ou a saída acabou de outro jeito
        if (TransitBuses.LineOf(world, seat.Line) is not { } line || world.Transit!.RouteOf(seat.Line, seat.City) is not { } route || seat.Stop >= route.Stops.Count) { Strand(world, ctx, npc, seat, atMs); return; }
        if (kind == TransitSystem.Foot)
        {
            if (seat.Phase is not (TransitSeat.Go or TransitSeat.Home) || seat.Foot is null || atMs > seat.DueMs || SpotOf(world, seat, atMs) is not { } cell) return;
            Move(world, ctx, npc, cell);
            Walk(world, ctx, npc, atMs);
            return;
        }

        if (seat.DueMs != atMs) return;
        switch (seat.Phase)
        {
            case TransitSeat.Go:
                Move(world, ctx, npc, route.Stops[seat.Stop].Cell);
                if (NextAt(world, line, route, seat.Stop, back: false, atMs) is not var (_, board) || !seat.Own && board - atMs > (world.TransitRules!.WaitMin + line.EveryMin) * MinuteMs) { Strand(world, ctx, npc, seat, atMs); return; }
                Put(world, ctx, seat with { Phase = TransitSeat.Wait, Foot = null, SinceMs = atMs, DueMs = board + world.TransitRules!.PatienceMin * MinuteMs });
                return;
            case TransitSeat.Ride:
                if (seat.Own && world.Transit!.RunOf(seat.Line, seat.City) is { } run) Sway(world, ctx, npc, seat, run, atMs);
                return;
            case TransitSeat.Home: Drop(world, npc.Id.Value); return;
            default: // o ônibus não veio, ou veio cheio
                if (seat.Own) Drop(world, npc.Id.Value);
                else Strand(world, ctx, npc, seat, atMs);
                return;
        }
    }

    /// <summary>Ficou sem ônibus: segue a pé. Da parada, para o trabalho (chega tarde) ou de volta para casa (o passeio acabou); de lá, para casa.</summary>
    private static void Strand(WorldState world, TickContext ctx, Npc npc, TransitSeat seat, long nowMs)
    {
        if (seat.Own || world.Careers is not { } ledger) { Drop(world, npc.Id.Value); return; }
        long walk = TransitBuses.LineOf(world, seat.Line) is { } line ? line.RideMin * 4 * MinuteMs : 60 * MinuteMs; // a pé, umas quatro vezes o tempo do ônibus
        if (seat.Phase != TransitSeat.Out && ledger.JobOf(npc.Id.Value) is { ReturnMs: > 0 } job && nowMs + walk < job.WorkEndMs)
        {
            CareerWork.ArriveLate(world, job, nowMs + walk);
            Put(world, ctx, seat with { Phase = TransitSeat.Out, Foot = null, SinceMs = nowMs, DueMs = long.MaxValue }); // a volta ainda é de ônibus
            return;
        }

        Drop(world, npc.Id.Value);
        SetReturn(world, ctx, npc, nowMs + walk);
    }

    /// <summary>A volta mudou de hora: o turno ou a saída em curso acaba em <paramref name="backMs"/>.</summary>
    private static void SetReturn(WorldState world, TickContext ctx, Npc npc, long backMs)
    {
        if (world.Careers?.JobOf(npc.Id.Value) is { ReturnMs: > 0 } job)
        {
            job.ReturnMs = backMs;
            ctx.ScheduleEventAtMs(backMs, CareerSystem.SystemName, $"r|{npc.Id.Value}|{backMs}");
        }
        else if (PastimeOuting.Of(world, npc) is { Place: PastimeOuting.Town } outing)
        {
            outing.BackMs = backMs;
            ctx.ScheduleEventAtMs(backMs, BodyTaskSystem.SystemName, $"{npc.Id.Value}|{backMs}|ob");
        }

        world.CareersChanged();
    }

    // ---------------- a porta do ônibus ----------------

    /// <summary>O ônibus parte da parada: sobe quem está nela para este sentido, enquanto há lugar e dinheiro.</summary>
    internal static void GetOn(WorldState world, TickContext ctx, TransitLine line, TransitRoute route, TransitRun run, int stop, bool back, long nowMs)
    {
        foreach (var seat in world.Transit!.Seats)
        {
            if (seat.Phase != TransitSeat.Wait || seat.Line != line.Id || seat.City != route.City || seat.Stop != stop || back != (seat.To != TransitSeat.Town && seat.To < stop)) continue;
            if (world.FindNpc(new NpcId(seat.Who)) is not { IsAlive: true } npc || world.IsHeld(npc.Id) || TransitBuses.Full(world, line, run)) continue;
            if (seat.Own && (npc.ControllerId is null || Impacts.Down(world, npc) || Far(PlayerGround.PoseOf(world, npc), route.Stops[stop].Cell) > ReachCells)) { Drop(world, seat.Who); continue; }
            if (!Pays(world, line, route, npc)) { if (seat.Own) Drop(world, seat.Who); else Strand(world, ctx, npc, seat, nowMs); continue; }
            var aboard = seat with { Phase = TransitSeat.Ride, SinceMs = nowMs, DueMs = seat.Own && world.FineTime ? nowMs + 1 : long.MaxValue };
            Put(world, ctx, aboard);
            if (seat.Own || seat.To != TransitSeat.Town || world.Careers?.JobOf(seat.Who) is not { ReturnMs: > 0 } job) continue;
            CareerWork.ArriveLate(world, job, nowMs + LeftMs(world, line, route, stop)); // a hora certa, agora que se sabe a do ônibus
        }
    }

    private static long LeftMs(WorldState world, TransitLine line, TransitRoute route, int stop)
    {
        var shape = TransitRoutes.ShapeOf(world, line, route);
        return shape.LegMs(false) - shape.LeaveMs(route.Stops[stop].At, false) + line.RideMin * MinuteMs;
    }

    private static bool Pays(WorldState world, TransitLine line, TransitRoute route, Npc npc)
    {
        if (!npc.TryDebitWallet(new Money(line.Price)).IsSuccess) return false;
        var fare = new Money(line.Price);
        if (TransitBuses.GarageOf(world, line, new CityId(route.City)) is { } garage) garage.CreditTreasury(fare);
        else world.FindCity(new CityId(route.City))?.CreditTreasury(fare);
        world.SetTransit(world.Transit! with { Fares = world.Transit!.Fares + 1 });
        return true;
    }

    /// <summary>O ônibus encostou: desce quem ia até esta parada.</summary>
    internal static void GetOff(WorldState world, TickContext ctx, TransitLine line, TransitRoute route, int stop, long nowMs)
    {
        foreach (var seat in world.Transit!.Seats)
        {
            if (seat.Phase != TransitSeat.Ride || seat.Line != line.Id || seat.City != route.City || seat.To != stop || world.FindNpc(new NpcId(seat.Who)) is not { } npc) continue;
            Alight(world, ctx, route, npc, seat, stop, nowMs);
        }
    }

    private static void Alight(WorldState world, TickContext ctx, TransitRoute route, Npc npc, TransitSeat seat, int stop, long nowMs)
    {
        if (npc.IsAlive) Move(world, ctx, npc, route.Stops[stop].Cell);
        if (seat.Own || !CareerWork.IsAway(world, npc))
        {
            npc.SetFine(null);
            Drop(world, seat.Who);
            return;
        }

        var path = HomeLife.HomeOf(world, npc) is { } home && PlayerGround.DoorOf(home) is { } door ? HomeFreight.Path(world, npc, npc.CurrentLocation, door.Doorstep) : null;
        IReadOnlyList<CellCoord>? foot = path is null ? null : [npc.CurrentLocation, .. path];
        long there = nowMs + (foot?.Count * DailyCar.FootCellMs(world) ?? MinuteMs);
        Put(world, ctx, seat with { Phase = TransitSeat.Home, SinceMs = nowMs, Foot = foot, DueMs = there });
        SetReturn(world, ctx, npc, there);
        Walk(world, ctx, npc, nowMs);
    }

    /// <summary>O ônibus chegou lá: quem ia trabalhar ou passear desce, e já sabe a que horas volta.</summary>
    internal static void InTown(WorldState world, TransitLine line, Domain.Cities.City city, long nowMs)
    {
        foreach (var seat in world.Transit!.Seats)
            if (seat.Phase == TransitSeat.Ride && !seat.Own && seat.To == TransitSeat.Town && seat.Line == line.Id && seat.City == city.Id.Value)
                world.SetTransit(world.Transit!.Put(seat with { Phase = TransitSeat.Out, SinceMs = nowMs, DueMs = long.MaxValue }));
    }

    /// <summary>O ônibus sai de lá: sobe quem já acabou o que foi fazer. Quem perde a hora da volta vai a pé (<see cref="Waiting"/>).</summary>
    internal static void FromTown(WorldState world, TickContext ctx, TransitLine line, TransitRoute route, TransitRun run, long nowMs)
    {
        var shape = TransitRoutes.ShapeOf(world, line, route);
        foreach (var seat in world.Transit!.Seats)
        {
            if (seat.Phase != TransitSeat.Out || seat.Line != line.Id || seat.City != route.City || seat.ReadyMs > nowMs || world.FindNpc(new NpcId(seat.Who)) is not { IsAlive: true } npc || world.IsHeld(npc.Id) || !CareerWork.IsAway(world, npc)) continue;
            if (TransitBuses.Full(world, line, run) || !Pays(world, line, route, npc)) { Strand(world, ctx, npc, seat, nowMs); continue; }
            Put(world, ctx, seat with { Phase = TransitSeat.Ride, To = seat.Stop, SinceMs = nowMs, DueMs = long.MaxValue });
            SetReturn(world, ctx, npc, run.HomeMs - shape.ArriveMs(route.Stops[seat.Stop].At, true) + world.TransitRules!.PatienceMin * MinuteMs + WalkMs(world, world.TransitRules.WalkCells)); // a hora certa vem ao descer
        }
    }

    /// <summary>É a hora de estar em casa, e o ônibus da volta não a trouxe (sem motorista, rua fechada, quebrado)? Vem a pé, mais tarde. No mundo de hora em hora a volta se acerta antes dos eventos da mesma
    /// hora: havendo ônibus na rua, ou motorista no posto, ela veio nele e a passagem se paga aqui.</summary>
    internal static bool Missed(WorldState world, TickContext ctx, Npc npc, long nowMs)
    {
        if (world.Transit?.Of(npc.Id.Value) is not { Own: false, Phase: TransitSeat.Out } seat || seat.ReadyMs > nowMs) return false;
        if (!world.FineTime && TransitBuses.LineOf(world, seat.Line) is { } line && world.Transit.RouteOf(seat.Line, seat.City) is { } route && TransitBuses.GarageOf(world, line, new CityId(seat.City)) is { } garage
            && (world.Transit.RunOf(seat.Line, seat.City) is { } run ? run.HomeMs >= seat.ReadyMs : !TransitBuses.Broken(world, line, seat.City, nowMs) && TransitBuses.DriverOf(world, garage, nowMs, nowMs) is not null) && Pays(world, line, route, npc))
        {
            Drop(world, seat.Who);
            return false;
        }

        Strand(world, ctx, npc, seat, nowMs);
        return true;
    }

    /// <summary>A viagem acabou: ninguém fica dentro, e todos descem na parada <paramref name="stop"/>, a mais perto do ônibus.</summary>
    internal static void Leftover(WorldState world, TickContext ctx, TransitLine line, TransitRoute route, int stop, long nowMs)
    {
        foreach (var seat in world.Transit!.Seats)
            if (seat.Phase == TransitSeat.Ride && seat.Line == line.Id && seat.City == route.City && world.FindNpc(new NpcId(seat.Who)) is { } npc) Alight(world, ctx, route, npc, seat, stop, nowMs);
    }

    // ---------------- quem joga ----------------

    internal static void ForSelf(WorldState world, Npc npc, List<OfferUse> uses)
    {
        if (world.TransitRules is not { } rules || world.Transit is not { } book || book.Of(npc.Id.Value) is { Phase: not TransitSeat.Wait } || CareerWork.IsAway(world, npc)) return;
        long now = world.CurrentDate.TotalMilliseconds;
        var here = PlayerGround.PoseOf(world, npc);
        foreach (var route in book.Routes)
            for (int i = 0; i < route.Stops.Count; i++)
            {
                if (Far(here, route.Stops[i].Cell) > ReachCells || TransitBuses.LineOf(world, route.Line) is not { } line) continue;
                for (int to = 0; to < route.Stops.Count; to++)
                    if (to != i && !(book.Of(npc.Id.Value) is { } had && had.Line == line.Id && had.To == to) && NextAt(world, line, route, i, back: to < i, now) is var (_, at))
                        uses.Add(new OfferUse($"{Verb}:{line.Id}:{i}:{to}", $"{line.Name} até a parada {to + 1} (passa às {CareerWork.Clock(world, at)}, {line.Price} moedas)", 0, null, false));
            }
    }

    internal static Result<string> Board(WorldState world, TickContext ctx, Npc npc, string arg)
    {
        string[] p = arg.Split(':');
        if (p.Length != 3 || TransitBuses.LineOf(world, p[0]) is not { } line || !int.TryParse(p[1], out int from) || !int.TryParse(p[2], out int to)
            || world.Transit!.Routes.FirstOrDefault(r => r.Line == line.Id && from >= 0 && from < r.Stops.Count && to >= 0 && to < r.Stops.Count && Far(PlayerGround.PoseOf(world, npc), r.Stops[from].Cell) <= ReachCells) is not { } route || from == to) return No("não há parada por perto");
        if (world.IsHeld(npc.Id)) return No("você não pode sair daqui");
        if (npc.Wallet.Amount < line.Price) return No("falta dinheiro para a passagem");
        long now = world.CurrentDate.TotalMilliseconds;
        if (NextAt(world, line, route, from, back: to < from, now) is not var (_, at)) return No("não há mais ônibus");
        Put(world, ctx, new TransitSeat(npc.Id.Value, line.Id, route.City, TransitSeat.Wait, from, to, at + world.TransitRules!.PatienceMin * MinuteMs) { SinceMs = now, Own = true });
        return Result<string>.Ok($"done|Espere na parada: {line.Name} passa às {CareerWork.Clock(world, at)}.");
    }

    private static Result<string> No(string why) => Result<string>.Fail($"{PlayerCommands.Conflict} {why}");

    /// <summary>Quem joga vai com o ônibus: o corpo está onde ele está.</summary>
    private static void Sway(WorldState world, TickContext ctx, Npc npc, TransitSeat seat, TransitRun run, long nowMs)
    {
        if (TransitBuses.LineOf(world, seat.Line) is not { } line || world.Transit!.RouteOf(seat.Line, seat.City) is not { } route) return;
        if (DailyCar.PointOf(TransitRoutes.TripOf(world, line, route, run), nowMs) is var (x, y, _, _))
        {
            var cell = new CellCoord(Math.Clamp((int)x, 0, world.Map.Width - 1), Math.Clamp((int)y, 0, world.Map.Height - 1));
            if (npc.CurrentAction == ActionType.Travel) npc.SetCurrentActionAtMs(ActionType.Idle, nowMs);
            Move(world, ctx, npc, cell);
            if (npc.Fine is { } pose) npc.SetFine(pose with { X = (long)(x * FinePose.PerCell), Y = (long)(y * FinePose.PerCell), AtMs = nowMs });
        }

        Put(world, ctx, seat with { DueMs = nowMs + PlayerStepMs });
    }
}
