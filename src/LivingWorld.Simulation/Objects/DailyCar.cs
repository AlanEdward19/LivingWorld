using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#296: o carro da casa no dia a dia (<see cref="HomeDaily"/>), a mesma regra para quem o motor decide e para o corpo do jogador. Uma ida longe (ou com compra grande, ou na chuva) vai de carro se ele está
/// na vaga e ninguém da casa vai precisar dele para o turno antes da volta; quem fica anda a pé. A ida é a de sempre (o turno, o mercado, o passeio, o chamado), mais curta; aqui mora só o carro: a rota
/// da vaga até onde ele para ou deixa o mapa, com quem dirige nela, e a volta. A posição é conta do relógio sobre <see cref="CarTrip"/>; os eventos só levam o corpo junto enquanto o carro anda no mapa.</summary>
public static class DailyCar
{
    /// <summary>O sufixo do evento do carro (<see cref="BodyTaskSystem"/>): <c>casa|saída|car</c>.</summary>
    public const string EventKind = "car";

    private const long MinuteMs = 60_000L;

    /// <summary>Quantas células, no máximo, o carro anda em linha reta para deixar o bairro quando o destino não tem ponto no mapa (o passeio, o chamado de fora).</summary>
    private const int LeaveCells = 24;

    /// <summary>Até onde o motor procura rota: um destino mais longe (outra cidade) sai do bairro em linha reta.</summary>
    private const int RouteCells = 64;

    public static HomeDaily? RulesOf(WorldState world) => HomeFreight.HaulOf(world)?.Daily;

    // ---------------- a escolha ----------------

    /// <summary>A ida de carro leva quanto, se é de carro que a pessoa vai agora; nulo: vai a pé. <paramref name="walkMs"/>: a caminhada; <paramref name="units"/>: a compra que ela traz; <paramref name="stayMin"/>:
    /// quanto fica lá. Só lê o mundo.</summary>
    public static long? GoMs(WorldState world, Npc npc, long walkMs, long units, int stayMin, long nowMs)
    {
        if (RulesOf(world) is not { } rule || walkMs <= rule.ShortWalkMin * MinuteMs) return null; // perto: nem olha a casa
        if (walkMs <= rule.MinWalkMin * MinuteMs && units < rule.LoadUnits && WeatherNow.RowAt(world, npc.CurrentLocation) is not { Kind: not Precipitation.None }) return null;
        if (DriveMs(world, rule, walkMs) is not { } go || go >= walkMs || !CanDrive(world, rule, npc) || HomeLife.HomeOf(world, npc) is not { } home || !AtHome(world, home)) return null;
        return Needed(world, rule, npc, nowMs, nowMs + 2 * go + stayMin * MinuteMs) ? null : go;
    }

    /// <summary>A ida ao turno: de carro, se a caminhada é longa e é desta pessoa que o carro é de manhã (<see cref="Commuter"/>); senão a pé. A hora de sair de casa sai desta conta.</summary>
    public static long CommuteMs(WorldState world, Npc npc, long walkMs)
    {
        if (RulesOf(world) is not { } rule || walkMs <= rule.MinWalkMin * MinuteMs || DriveMs(world, rule, walkMs) is not { } go || go >= walkMs) return walkMs;
        return HouseOf(world, npc) is { } house && Commuter(world, rule, house)?.Id == npc.Id && HomeLife.HomeOf(world, npc) is { } home && AtHome(world, home) ? go : walkMs;
    }

    private static long? DriveMs(WorldState world, HomeDaily rule, long walkMs) =>
        HomeFreight.HaulOf(world) is { } haul && HomeFreight.VehicleOf(haul) is { } car ? (long)(rule.ParkMin * MinuteMs + walkMs * Math.Max(0.3, world.Players.WalkMps) / car.Mps) : null;

    private static bool CanDrive(WorldState world, HomeDaily rule, Npc npc) => npc.IsAlive && npc.AgeYears(world.CurrentDate) >= rule.MinAgeYears;

    /// <summary>O carro está na vaga de casa, vazio e sem ninguém ao volante.</summary>
    private static bool AtHome(WorldState world, Building home) =>
        home.Edit is not { } edit || edit is { Trip: null, Car: null } && !edit.Parcels.Any(p => p.Where == "car") && (edit.Parcels.Count == 0 || HomeFreight.DriverOf(world, home) is null);

    private static Household? HouseOf(WorldState world, Npc npc) => npc.Household is { } id ? world.FindHousehold(id) : null;

    /// <summary>De quem é o carro para o turno: o morador com a caminhada mais longa até o emprego fora do mapa, se ela pede carro (empate: o de menor id). Um carro por casa: os outros vão a pé.</summary>
    private static Npc? Commuter(WorldState world, HomeDaily rule, Household house)
    {
        if (world.Careers is not { } ledger || CareerWork.CatalogOf(world) is not { } careers) return null;
        Npc? best = null;
        long longest = (long)(rule.MinWalkMin * MinuteMs);
        foreach (var id in house.Members.OrderBy(m => m.Value))
            if (ledger.JobOf(id.Value) is { } job && careers.Find(job.Career) is { OnSite: false } def && world.FindNpc(id) is { } who && CanDrive(world, rule, who)
                && CareerWork.CommuteMsOf(world, who, def, job.Employer) is var walk && walk > longest) (best, longest) = (who, walk);
        return best;
    }

    /// <summary>Alguém da casa sai para o turno com o carro antes de ele voltar desta ida?</summary>
    private static bool Needed(WorldState world, HomeDaily rule, Npc npc, long nowMs, long backMs) =>
        HouseOf(world, npc) is { } house && Commuter(world, rule, house) is { } other && other.Id != npc.Id && world.Careers?.JobOf(other.Id.Value) is { } job
        && CareerWork.NextShift(world, CareerWork.CatalogOf(world)!, job, nowMs) is { } next && next.Leave < backMs + rule.SlackMin * MinuteMs;

    // ---------------- a ida ----------------

    /// <summary>A pessoa saiu de carro (o corpo já deixou a casa ou o posto): o carro sai da vaga com ela, chega em <paramref name="goMs"/> e está de volta em <paramref name="backMs"/>. <paramref name="to"/>: o lugar;
    /// nulo, fora do bairro.</summary>
    internal static void Depart(WorldState world, TickContext ctx, Npc npc, Workplace? to, long goMs, long backMs, long nowMs)
    {
        if (RulesOf(world) is not { } rule || HomeLife.HomeOf(world, npc) is not { } home || HomeFreight.FrontOf(world, home) is not { } front) return;
        var (route, off) = RouteTo(world, npc, front.Park, to);
        long cellMs = Math.Max(1, (long)(Math.Max(0.1, world.Players.CellM) / rule.StreetMps * 1000));
        if (route.Count > 1) cellMs = Math.Max(1, Math.Min(cellMs, goMs / (route.Count - 1))); // na chegada marcada o carro já está lá
        var edit = home.Edit ??= new HomeEdit();
        var rest = npc.CurrentLocation;
        edit.Trip = new CarTrip(npc.Id.Value, nowMs, backMs, cellMs, rest.X, rest.Y, route, off);
        Noise.Outside(world, ctx, home, front.Park, npc.Id.Value, Noise.EventCar, nowMs);
        Step(world, ctx, home, nowMs);
        world.TouchBuildings();
    }

    /// <summary>A volta mudou de hora (largou o turno passando mal): o carro volta com a pessoa.</summary>
    internal static void Reschedule(WorldState world, TickContext ctx, Npc npc, long backMs)
    {
        if (TripOf(world, npc) is not var (home, trip)) return;
        home.Edit!.Trip = trip with { HomeMs = backMs };
        Step(world, ctx, home, trip.OutMs);
    }

    /// <summary>Quem dirigia chegou: o carro está na vaga.</summary>
    internal static void End(WorldState world, TickContext ctx, Npc npc)
    {
        if (TripOf(world, npc) is var (home, _)) Park(world, ctx, home);
    }

    /// <summary>O evento do carro: enquanto ele anda no mapa o corpo de quem dirige vai com ele, uma vez por tick; fora do mapa ou parado no destino, espera a hora de voltar. Quem dirigia não chegou (morreu, mudou
    /// de casa): um minuto depois da hora o carro está na vaga assim mesmo.</summary>
    internal static void Step(WorldState world, TickContext ctx, Building home, long outMs)
    {
        if (home.Edit?.Trip is not { } trip || trip.OutMs != outMs) return;
        long now = world.CurrentDate.TotalMilliseconds, leg = LegMs(trip);
        if (now >= trip.HomeMs + MinuteMs) { Park(world, ctx, home); return; }
        var spot = Spot(trip, now);
        if (world.FindNpc(new NpcId(trip.Driver)) is { IsAlive: true } driver)
        {
            var at = spot ?? new CellCoord(trip.RestX, trip.RestY);
            if (driver.CurrentLocation != at) driver.MoveTo(at, ctx.CurrentTick);
        }

        long next = now >= trip.HomeMs ? trip.HomeMs + MinuteMs
            : spot is not null ? now + Math.Max(trip.CellMs, world.TickDeltaMs)
            : Math.Max(now + 1, trip.HomeMs - leg);
        ctx.ScheduleEventAtMs(next, BodyTaskSystem.SystemName, $"{home.Id.Value}|{trip.OutMs}|{EventKind}");
    }

    private static void Park(WorldState world, TickContext ctx, Building home)
    {
        if (home.Edit is not { Trip: { } trip } edit) return;
        edit.Trip = null;
        world.TouchBuildings();
        Noise.Outside(world, ctx, home, trip.Route[0], trip.Driver, Noise.EventCar, world.CurrentDate.TotalMilliseconds);
    }

    /// <summary>A rota do carro da vaga ao lugar (a vaga em frente a ele, ou o ponto por onde se deixa o mapa) e se ele some no fim. Sem lugar ou sem caminho, a reta mais comprida de chão livre a partir da vaga.</summary>
    private static (IReadOnlyList<CellCoord> Route, bool Off) RouteTo(WorldState world, Npc npc, CellCoord park, Workplace? to)
    {
        if (to is not null)
        {
            var goal = to.Building is null ? to.Location : HomeFreight.ShopFront(world, to).Park;
            if (goal != park && Math.Max(Math.Abs(goal.X - park.X), Math.Abs(goal.Y - park.Y)) <= RouteCells && HomeFreight.Path(world, npc, park, goal) is { Count: > 0 } path)
                return ([park, .. path], to.Building is null);
        }

        List<CellCoord> best = [park];
        foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
        {
            List<CellCoord> line = [park];
            for (int i = 1; i <= LeaveCells && new CellCoord(park.X + dx * i, park.Y + dy * i) is var c && PlayerGround.Walkable(world, c) && PlayerGround.At(world, c) is null; i++) line.Add(c);
            if (line.Count > best.Count) best = line;
        }

        return (best, true);
    }

    // ---------------- onde o carro está ----------------

    private static long LegMs(CarTrip trip) => (trip.Route.Count - 1) * trip.CellMs;

    /// <summary>A ida de carro em curso desta pessoa, com a casa dela, ou nula.</summary>
    private static (Building Home, CarTrip Trip)? TripOf(WorldState world, Npc npc) =>
        HomeLife.HomeOf(world, npc) is { Edit.Trip: { } trip } home && trip.Driver == npc.Id.Value ? (home, trip) : null;

    /// <summary>A célula do carro que anda no mapa agora; nula com ele parado no destino ou fora do mapa.</summary>
    internal static CellCoord? Spot(CarTrip trip, long nowMs)
    {
        long leg = LegMs(trip);
        if (nowMs < trip.OutMs + leg) return trip.Route[(int)(Math.Max(0, nowMs - trip.OutMs) / trip.CellMs)];
        return nowMs >= trip.HomeMs - leg ? trip.Route[(int)(Math.Max(0, trip.HomeMs - nowMs + trip.CellMs - 1) / trip.CellMs)] : null;
    }

    /// <summary>A pessoa está ao volante no mapa agora: fora de casa, mas à vista.</summary>
    public static bool OnRoad(WorldState world, Npc npc) => TripOf(world, npc) is var (_, trip) && Spot(trip, world.CurrentDate.TotalMilliseconds) is not null;

    /// <summary>A pessoa saiu de carro e ainda não voltou.</summary>
    public static bool Drives(WorldState world, Npc npc) => TripOf(world, npc) is not null;

    /// <summary>O carro da casa saiu com alguém: ninguém mais o usa até ele voltar (o texto da recusa), ou nulo.</summary>
    internal static string? Out(WorldState world, Building home) =>
        home.Edit?.Trip is { } trip ? $"o carro saiu com {world.FindNpc(new NpcId(trip.Driver))?.GivenName ?? "alguém da casa"}: volta {CareerWork.When(world, trip.HomeMs)}" : null;
}
