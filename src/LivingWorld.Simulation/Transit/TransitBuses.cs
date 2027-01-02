using System.Runtime.CompilerServices;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Domain.Transit;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Transit;

/// <summary>#1367: as viagens do ônibus. Cada uma precisa de um motorista no turno e da rua livre; entra por uma ponta do mapa, encosta em cada parada, sai pela outra e volta pelo mesmo caminho. Os carros das casas o veem na
/// rua como a um carro qualquer (<see cref="DailyCar.Going"/>).</summary>
internal static class TransitBuses
{
    internal const string Start = "run", Off = "off", On = "on", Town = "in", Back = "back", End = "end";
    private const long MinuteMs = 60_000L, RetryMs = 20_000L, OpenDoorMs = 2000L;
    private const int Retries = 9; // com a rua tomada, a saída espera até três minutos

    // ---------------- a tabela ----------------

    internal static long DayMs(WorldState world) => (long)world.Calendar.HoursPerDay * WorldMillis.PerHour;

    /// <summary>As saídas da linha em ordem, da primeira em <paramref name="fromMs"/> ou depois, por até dois dias.</summary>
    internal static IEnumerable<long> Departures(WorldState world, TransitLine line, long fromMs)
    {
        long day = fromMs / DayMs(world);
        for (long d = day; d <= day + 1; d++)
            for (int minute = line.FromHour * 60 + line.FromMin; minute < line.ToHour * 60; minute += line.EveryMin)
                if (d * DayMs(world) + minute * MinuteMs is var at && at >= fromMs) yield return at;
    }

    /// <summary>O minuto da última saída do dia até <paramref name="ms"/> (contados da meia-noite); -1 sem nenhuma.</summary>
    internal static int LastBy(TransitLine line, long ms)
    {
        int first = line.FromHour * 60 + line.FromMin;
        long by = Math.Min(ms / MinuteMs, line.ToHour * 60 - 1);
        return ms < 0 || by < first ? -1 : first + (int)((by - first) / line.EveryMin) * line.EveryMin;
    }

    internal static long HomeMs(TransitLine line, CarTrip shape, long outMs) => outMs + shape.LegMs(false) + line.AwayMin * MinuteMs + shape.LegMs(true);

    /// <summary>A garagem da linha nesta cidade: um lugar fora do mapa. Nula sem ela, ou fechada.</summary>
    internal static Workplace? GarageOf(WorldState world, TransitLine line, CityId city)
    {
        foreach (var w in world.Workplaces) if (w.LocationType.Id == line.EmployerType && w.City == city && !w.Closed) return w;
        return null;
    }

    /// <summary>Há motorista com turno nessa hora? É a tabela no poste: quem falta ao trabalho só se descobre na parada.</summary>
    internal static bool Scheduled(WorldState world, Workplace garage, long outMs, long homeMs)
    {
        foreach (var job in world.Careers?.Jobs ?? [])
            if (job.Employer == garage.Id.Value && CareerWork.ShiftOn(world, job, outMs / DayMs(world)) is var (start, end) && start <= outMs && end >= homeMs) return true;
        return false;
    }

    /// <summary>Num dia de trabalho qualquer, há na folha da garagem quem dirija entre estas horas (contadas da meia-noite)? Nulas: a qualquer hora.</summary>
    internal static bool Staffed(WorldState world, Workplace garage, long? outMs = null, long? homeMs = null)
    {
        if (CareerWork.CatalogOf(world) is not { } catalog) return false;
        foreach (var job in world.Careers?.Jobs ?? [])
            if (job.Employer == garage.Id.Value && (outMs is null || CareerWork.Resolve(catalog, job) is { } r && CareerWork.Shift(world, r.Level, 0) is var (start, end) && start <= outMs && end >= homeMs)) return true;
        return false;
    }

    internal static Npc? DriverOf(WorldState world, Workplace garage, long outMs, long homeMs)
    {
        foreach (var job in world.Careers?.Jobs ?? [])
            if (job.Employer == garage.Id.Value && job.ReturnMs > 0 && job.ArriveMs <= outMs && job.WorkEndMs >= homeMs && world.FindNpc(new NpcId(job.Npc)) is { IsAlive: true } npc && !world.IsHeld(npc.Id) && !Busy(world, job.Npc, outMs)) return npc;
        return null;
    }

    /// <summary>Já está ao volante de outra linha?</summary>
    private static bool Busy(WorldState world, long driver, long atMs)
    {
        foreach (var run in world.Transit!.Runs) if (run.Driver == driver && run.HomeMs > atMs) return true;
        return false;
    }

    /// <summary>#1541: o ônibus quebrou hoje? A chance é por dia de serviço (<c>Breakdown</c>), a hora é do sorteio, e dali até a noite nenhuma viagem sai: quem está na parada espera, desiste e vai a pé.</summary>
    internal static bool Broken(WorldState world, TransitLine line, Guid city, long ms)
    {
        if (line.Breakdown <= 0) return false;
        long day = ms / DayMs(world);
        double draw = world.Rng.DrawFor("transit-breakdown", day * 4096 - IdOf(world, line, city));
        return draw < line.Breakdown && ms - day * DayMs(world) >= (line.FromHour + draw / line.Breakdown * (line.ToHour - line.FromHour)) * WorldMillis.PerHour;
    }

    // ---------------- o veículo ----------------

    private static readonly ConditionalWeakTable<TransitRules, System.Collections.Concurrent.ConcurrentDictionary<(string Line, Guid City), Building>> Bodies = new();

    /// <summary>O ônibus como os carros o veem: um "dono" sem casa, de id negativo, fora do mundo e do snapshot.</summary>
    internal static Building BodyOf(WorldState world, TransitLine line, Guid city)
    {
        var known = Bodies.GetValue(world.TransitRules!, static _ => []);
        return known.TryGetValue((line.Id, city), out var body) ? body : known.GetOrAdd((line.Id, city), new Building(new BuildingId(IdOf(world, line, city)), new CityId(city), 0, 0) { Vehicle = new OwnedVehicle(line.Vehicle, line.Color ?? TransitRoutes.VehicleOf(world, line)?.Color ?? "5b7fa6", 0) });
    }

    /// <summary>O número do ônibus para quem o desenha: negativo, para não ser o de casa nenhuma.</summary>
    internal static long IdOf(WorldState world, TransitLine line, Guid city)
    {
        int at = 0;
        while (world.TransitRules!.Lines[at].Id != line.Id) at++;
        long town = 0;
        foreach (var c in world.Cities) { if (c.Id.Value == city) break; town++; }
        return -(town * 8 + at + 2); // -1 é "ninguém" nos contratos
    }

    /// <summary>As viagens em curso, para os carros da rua.</summary>
    internal static IEnumerable<(Building Home, CarTrip Trip)> Going(WorldState world)
    {
        if (world.Transit is not { Runs.Count: > 0 } book) yield break;
        foreach (var run in book.Runs)
            if (LineOf(world, run.Line) is { } line && book.RouteOf(run.Line, run.City) is { } route) yield return (BodyOf(world, line, run.City), TransitRoutes.TripOf(world, line, route, run));
    }

    internal static TransitLine? LineOf(WorldState world, string id)
    {
        foreach (var line in world.TransitRules?.Lines ?? []) if (line.Id == id) return line;
        return null;
    }

    internal static TransitLine? LineOf(WorldState world, ReadOnlySpan<char> id)
    {
        foreach (var line in world.TransitRules?.Lines ?? []) if (id.SequenceEqual(line.Id)) return line;
        return null;
    }

    /// <summary>A célula do ônibus no mapa agora; nula fora dele.</summary>
    internal static CellCoord? SpotOf(WorldState world, TransitRun run, long nowMs) =>
        LineOf(world, run.Line) is { } line && world.Transit!.RouteOf(run.Line, run.City) is { } route && nowMs >= run.OutMs && nowMs < run.HomeMs
            ? DailyCar.Spot(TransitRoutes.TripOf(world, line, route, run), nowMs) : null;

    // ---------------- a viagem ----------------

    /// <summary>A hora de uma saída: com motorista e rua livre, o ônibus entra no mapa. Senão tenta mais um pouco, e a viagem não sai.</summary>
    internal static void Leave(WorldState world, TickContext ctx, TransitLine line, City city, long dueMs, int tried, long nowMs)
    {
        var book = world.Transit!;
        if (book.RunOf(line.Id, city.Id.Value) is { } last && last.HomeMs > nowMs || GarageOf(world, line, city.Id) is not { } garage || TransitRoutes.Of(world, line, city, nowMs / DayMs(world)) is not { } route) return;
        var shape = TransitRoutes.ShapeOf(world, line, route);
        long home = HomeMs(line, shape, nowMs);
        if (!Scheduled(world, garage, dueMs, HomeMs(line, shape, dueMs))) return; // fora do turno de todos: não está na tabela
        if (Broken(world, line, city.Id.Value, nowMs)) { world.SetTransit(world.Transit! with { Missed = world.Transit!.Missed + 1 }); return; }
        var driver = DriverOf(world, garage, nowMs, home);
        var body = BodyOf(world, line, city.Id.Value);
        if (driver is null || !CarTraffic.Clear(world, body, shape with { Driver = driver.Id.Value, OutMs = nowMs, HomeMs = home }))
        {
            if (tried < Retries) ctx.ScheduleEventAtMs(nowMs + RetryMs, TransitSystem.SystemName, $"{Start}|{line.Id}|{city.Id.Value:N}|{dueMs}|{tried + 1}");
            else world.SetTransit(world.Transit! with { Missed = world.Transit!.Missed + 1 });
            return;
        }

        int seats = Math.Max(1, (TransitRoutes.VehicleOf(world, line)?.Seats ?? 20) - 1);
        double share = line.RushHours.Contains((int)(dueMs % DayMs(world) / WorldMillis.PerHour)) ? line.Rush : line.Crowd;
        int others = (int)Math.Min(seats, Math.Round(seats * share * (0.7 + 0.6 * ctx.OneShot($"transit-{line.Id}-{city.Id.Value:N}-{dueMs}").NextDouble())));
        var run = new TransitRun(line.Id, city.Id.Value, driver.Id.Value, nowMs, home, others);
        world.SetTransit(world.Transit! with { Made = world.Transit!.Made + 1 });
        world.SetTransit(world.Transit!.Put(run));
        long fares = (long)Math.Floor(2 * others * line.Price * line.FareShare);
        ServiceIncome.Transfer(world, ctx, city, garage, Math.Min(fares, CareerWork.OutsideFunds(world, city)));
        for (int i = 0; i < route.Stops.Count; i++)
        {
            int at = route.Stops[i].At;
            At(nowMs + shape.ArriveMs(at, false) + OpenDoorMs, Off, i, 0);
            At(nowMs + shape.LeaveMs(at, false), On, i, 0);
            At(home - shape.LeaveMs(at, true) + OpenDoorMs, Off, i, 1);
            At(home - shape.ArriveMs(at, true), On, i, 1);
        }

        At(nowMs + shape.LegMs(false) + line.RideMin * MinuteMs, Town, 0, 0);
        At(home - shape.LegMs(true) - line.RideMin * MinuteMs, Back, 0, 1);
        At(home, End, 0, 1);
        Carry(world, ctx, run, nowMs);

        void At(long ms, string kind, int stop, int back) => ctx.ScheduleEventAtMs(ms, TransitSystem.SystemName, $"{kind}|{line.Id}|{city.Id.Value:N}|{run.OutMs}|{stop}|{back}");
    }

    /// <summary>Um momento da viagem: encostou, partiu, chegou lá, saiu de lá ou acabou.</summary>
    internal static void Beat(WorldState world, TickContext ctx, TransitLine line, City city, TransitRun run, string kind, int stop, bool back, long nowMs)
    {
        if (world.Transit!.RouteOf(line.Id, city.Id.Value) is not { } route || stop >= route.Stops.Count) return;
        if (world.FindNpc(new NpcId(run.Driver)) is not { IsAlive: true } wheel || world.IsHeld(wheel.Id)) // sem quem dirija, a viagem acaba ali: todos descem
        {
            int near = Nearest(route, SpotOf(world, run, nowMs));
            world.SetTransit(world.Transit!.Drop(run));
            TransitRides.Leftover(world, ctx, line, route, near, nowMs);
            return;
        }

        Carry(world, ctx, run, nowMs);
        switch (kind)
        {
            case Off: TransitRides.GetOff(world, ctx, line, route, stop, nowMs); break;
            case On: TransitRides.GetOn(world, ctx, line, route, run, stop, back, nowMs); break;
            case Town: TransitRides.InTown(world, line, city, nowMs); break;
            case Back: TransitRides.FromTown(world, ctx, line, route, run, nowMs); break;
            default:
                world.SetTransit(world.Transit!.Drop(run));
                TransitRides.Leftover(world, ctx, line, route, 0, nowMs); // de volta à garagem: a ponta de onde saiu
                break;
        }

        world.CareersChanged(); // quem está à vista mudou
    }

    /// <summary>A parada mais perto de onde o ônibus está; fora do mapa, a última.</summary>
    private static int Nearest(TransitRoute route, CellCoord? at)
    {
        int best = route.Stops.Count - 1;
        if (at is not { } cell) return best;
        for (int i = best - 1; i >= 0; i--) if (Away(i) < Away(best)) best = i;
        return best;
        int Away(int i) => Math.Max(Math.Abs(route.Stops[i].X - cell.X), Math.Abs(route.Stops[i].Y - cell.Y));
    }

    /// <summary>O corpo de quem dirige e de quem viaja vai com o ônibus, parada a parada.</summary>
    private static void Carry(WorldState world, TickContext ctx, TransitRun run, long nowMs)
    {
        if (SpotOf(world, run, nowMs) is not { } cell) return;
        if (world.FindNpc(new NpcId(run.Driver)) is { IsAlive: true } driver && CareerWork.IsAway(world, driver)) driver.MoveTo(cell, ctx.CurrentTick);
        foreach (var seat in world.Transit!.Seats)
            if (seat.Phase == TransitSeat.Ride && seat.Line == run.Line && seat.City == run.City && world.FindNpc(new NpcId(seat.Who)) is { IsAlive: true } rider) TransitRides.Move(world, ctx, rider, cell);
    }

    internal static bool Full(WorldState world, TransitLine line, TransitRun run)
    {
        int aboard = run.Others + 1;
        foreach (var seat in world.Transit!.Seats) if (seat.Phase == TransitSeat.Ride && seat.Line == run.Line && seat.City == run.City) aboard++;
        return aboard >= (TransitRoutes.VehicleOf(world, line)?.Seats ?? 20);
    }
}
