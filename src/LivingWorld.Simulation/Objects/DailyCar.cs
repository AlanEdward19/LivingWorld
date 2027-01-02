using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Cities;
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

    /// <summary>Os passos a mais que a reta na primeira busca de rota (<see cref="ShortPath"/>).</summary>
    private const int NearSteps = 4;

    public static HomeDaily? RulesOf(WorldState world) => HomeFreight.HaulOf(world)?.Daily;

    // ---------------- a escolha ----------------

    /// <summary>A ida de carro leva quanto, se é de carro que a pessoa vai agora; nulo: vai a pé. <paramref name="walkMs"/>: a caminhada; <paramref name="units"/>: a compra que ela traz; <paramref name="stayMin"/>:
    /// quanto fica lá. Só lê o mundo.</summary>
    public static long? GoMs(WorldState world, Npc npc, long walkMs, long units, int stayMin, long nowMs)
    {
        if (RulesOf(world) is not { } rule || walkMs <= rule.ShortWalkMin * MinuteMs) return null; // perto: nem olha a casa
        if (walkMs <= rule.MinWalkMin * MinuteMs && units < rule.LoadUnits && (WeatherNow.RowAt(world, npc.CurrentLocation) is not { Kind: not Precipitation.None } || Vehicles.IsOpen(world, npc))) return null; // #1426: de moto também se molha
        if (DriveMs(world, rule, npc, walkMs) is not { } go || go >= Making.TripMs(world, npc, walkMs, nowMs) || !CanDrive(world, rule, npc) || HomeLife.HomeOf(world, npc) is not { } home || !AtHome(world, npc, home) || !Leaves(world, npc, home) || npc.Household is { } payer && Vehicles.Dry(world, home, payer.Value) is not null) return null;
        return Needed(world, rule, npc, nowMs, nowMs + 2 * go + stayMin * MinuteMs) ? null : go;
    }

    /// <summary>A ida ao turno: de carro, se a caminhada é longa e é desta pessoa que o carro é de manhã (<see cref="Commuter"/>); senão a pé. A hora de sair de casa sai desta conta.</summary>
    public static long CommuteMs(WorldState world, Npc npc, long walkMs)
    {
        if (RulesOf(world) is not { } rule || walkMs <= rule.MinWalkMin * MinuteMs || DriveMs(world, rule, npc, walkMs) is not { } go || go >= Making.TripMs(world, npc, walkMs, world.CurrentDate.TotalMilliseconds)) return walkMs; // #304: o veículo que a casa fez e que chega antes
        return HouseOf(world, npc) is { } house && Commuter(world, rule, house)?.Id == npc.Id && HomeLife.HomeOf(world, npc) is { } home && AtHome(world, npc, home) && Leaves(world, npc, home) && Vehicles.Dry(world, home, house.Id.Value) is null ? go : walkMs;
    }

    /// <summary>O carro sai mesmo da vaga de <paramref name="home"/> agora, com os que alguém largou fora de vaga? A mesma busca de <see cref="Depart"/>: quem não tem por onde sair vai a pé, no tempo de quem anda.</summary>
    private static bool Leaves(WorldState world, Npc npc, Building home)
    {
        if (!CarBays.Leaves(world, home)) return false;
        if (!CarWalk.AnyStray(world)) return true;
        var strays = CarWalk.StraysOf(world, CarBays.Of(world)!);
        return strays.Leaves(world, home, out var asked) ?? strays.Keep(home, asked, HomeFreight.FrontOf(world, home) is { } front && GetsOut(world, npc, home, front.Park, Parked(world, home)));
    }

    /// <summary>#1367: com os mesmos carros parados e o mesmo chão, a resposta é a de antes: quem trabalha longe pergunta isso várias vezes por hora.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CarBays.Lot, System.Collections.Concurrent.ConcurrentDictionary<long, (CellCoord Park, CarGround.Body Body, HashSet<CellCoord> Parked, bool Out)>> Known = new();

    private static bool GetsOut(WorldState world, Npc npc, Building home, CellCoord park, HashSet<CellCoord> parked)
    {
        if (CarBays.Of(world) is not { } lot || CarGround.BodyOf(world, home) is not { } body) return WayOut(world, npc, home, park, null, parked) is not null;
        var known = Known.GetOrCreateValue(lot);
        if (known.TryGetValue(home.Id.Value, out var last) && last.Park == park && last.Body.Equals(body) && last.Parked.SetEquals(parked)) return last.Out;
        bool gets = WayOut(world, npc, home, park, null, parked) is not null;
        known[home.Id.Value] = (park, body, parked, gets);
        return gets;
    }

    private static long? DriveMs(WorldState world, HomeDaily rule, Npc npc, long walkMs) =>
        HomeFreight.HaulOf(world) is { } haul && Vehicles.Of(haul, HomeLife.HomeOf(world, npc)) is { } car ? (long)(rule.ParkMin * MinuteMs + walkMs * Math.Max(0.3, world.Players.WalkMps) / (car.Mps * CarCrash.Pace(world, HomeLife.HomeOf(world, npc)))) : null;

    private static bool CanDrive(WorldState world, HomeDaily rule, Npc npc) => npc.IsAlive && !CarCrash.Afraid(world, HomeLife.HomeOf(world, npc), npc) && !world.IsHeld(npc.Id) && npc.AgeYears(world.CurrentDate) >= Math.Max(rule.MinAgeYears, HomeFreight.HaulOf(world) is { } haul && Vehicles.Of(haul, HomeLife.HomeOf(world, npc)) is { MinAge: { } own } ? own : 0);

    /// <summary>O carro está na vaga de casa, vazio e sem ninguém ao volante. #1233: casa sem frente não tem vaga, e quem mora nela vai a pé.</summary>
    private static bool AtHome(WorldState world, Npc npc, Building home)
    {
        if (TripOf(world, npc) is not null || HomeFreight.FrontOf(world, home) is null || home.Edit is { } edit && (edit.Trip is not null || edit.Car is not null && !ByBay(world, home) || edit.Parcels.Any(p => p.Where == "car"))) return false;
        if (HouseOf(world, npc) is not { } house) return true;
        for (int i = 0; i < house.Members.Count; i++) // só quem mora na casa dirige o carro dela, também sem encomenda (o jogador que vai à loja de carro vazio)
            if (world.FindNpc(house.Members[i])?.BodyTask is { } task && HomeHaulTrip.UsesCar(task) && task.Building == home.Id.Value) return false;
        return true;
    }

    /// <summary>#1418: o carro está na vaga de casa ou ao lado dela, e ela está livre? Quem volta e acha a vaga tomada para ali perto; ele continua sendo o carro da casa, e a próxima ida sai da vaga.</summary>
    internal static bool ByBay(WorldState world, Building home)
    {
        if (home.Edit?.Trip is not null || HomeFreight.FrontOf(world, home) is not { } front) return false;
        if (home.Edit?.Car is not { } car) return true;
        if (car.By is not null) return false; // #1369: está nas mãos de alguém
        return HomeFreight.HaulOf(world) is { } haul && Far(new CellCoord(car.X, car.Y), front.Park) <= 2 * HomeFreight.ReachCells(world, haul) && !Parked(world, home).Contains(front.Park);
    }

    /// <summary>Quem vai usar o carro parado ao lado da vaga o põe nela (<see cref="ByBay"/>).</summary>
    internal static void ToBay(WorldState world, Building home)
    {
        if (home.Edit is not { Car: not null } edit) return;
        edit.Car = null;
        world.CarsStray = null;
        edit.Touch();
        world.TouchBuildings();
    }

    private static Household? HouseOf(WorldState world, Npc npc) => npc.Household is { } id ? world.FindHousehold(id) : null;

    /// <summary>De quem é o carro para o turno: o morador com a caminhada mais longa até o emprego fora do mapa, se ela pede carro (empate: o de menor id). Um carro por casa: os outros vão a pé.</summary>
    private static Npc? Commuter(WorldState world, HomeDaily rule, Household house)
    {
        if (world.Careers is not { } ledger || CareerWork.CatalogOf(world) is not { } careers) return null;
        Npc? best = null;
        long longest = (long)(rule.MinWalkMin * MinuteMs);
        for (int i = 0; i < house.Members.Count; i++) // sem ordenar nem alocar: o empate é pelo id
            if (house.Members[i] is var id && ledger.JobOf(id.Value) is { } job && careers.Find(job.Career) is { OnSite: false } def && world.FindNpc(id) is { } who && CanDrive(world, rule, who)
                && HighSpeed.OnFootMs(world, who, CareerWork.CommuteMsOf(world, who, def, job.Employer)) is var walk && (walk > longest || walk == longest && best is not null && id.Value < best.Id.Value)) (best, longest) = (who, walk);
        return best;
    }

    /// <summary>Alguém da casa sai para o turno com o carro antes de ele voltar desta ida?</summary>
    private static bool Needed(WorldState world, HomeDaily rule, Npc npc, long nowMs, long backMs) =>
        HouseOf(world, npc) is { } house && Commuter(world, rule, house) is { } other && other.Id != npc.Id && world.Careers?.JobOf(other.Id.Value) is { } job
        && CareerWork.NextShift(world, CareerWork.CatalogOf(world)!, job, nowMs) is { } next && next.Leave < backMs + rule.SlackMin * MinuteMs;

    // ---------------- a ida ----------------

    /// <summary>A pessoa saiu de carro (o corpo já deixou a casa ou o posto): o carro sai da vaga com ela, chega em <paramref name="goMs"/> e está de volta em <paramref name="backMs"/>. <paramref name="to"/>: o lugar;
    /// nulo, fora do bairro. <paramref name="foot"/>: o que quem está no posto anda antes até o carro (<see cref="FootTo"/>); a ida e a volta de carro cabem entre as duas caminhadas. Sem ele, a pessoa sai de casa e anda
    /// da porta ao carro e, na volta, dele à porta: os segundos disso saem do <c>ParkMin</c> que a ida já conta.</summary>
    internal static void Depart(WorldState world, TickContext ctx, Npc npc, Workplace? to, long goMs, long backMs, long nowMs, IReadOnlyList<CellCoord>? foot = null)
    {
        if (RulesOf(world) is not { } rule || HomeLife.HomeOf(world, npc) is not { } home || HomeFreight.FrontOf(world, home) is not { } front) return;
        if (RouteTo(world, npc, home, front.Park, to) is not var (way, off)) return; // #1432: sem passagem em que o carro caiba
        double mps = HomeFreight.HaulOf(world) is { } haul && Vehicles.Of(haul, home) is { } car ? car.Mps * CarCrash.Pace(world, home) : rule.StreetMps;
        long cellMs = Math.Max(1, (long)(Math.Max(0.1, world.Players.CellM) * (way.Line is null ? 1 : 0.5) / Math.Min(rule.StreetMps, mps) * 1000)), stepMs = FootCellMs(world);
        double metres = 2 * Math.Max(0, goMs - rule.ParkMin * MinuteMs) / 1000.0 * mps; // ida e volta
        if (foot is null)
        {
            foot = ToCar(world, npc, npc.CurrentLocation, home, front) is { } path ? npc.CurrentLocation == front.Front && PlayerGround.DoorOf(home) is { } door ? [door.Door, .. path] : path : null;
            if (foot is not null && foot.Count * stepMs > goMs / 2) foot = null; // sem tempo para estacionar no dado, ninguém chega atrasado por isso
            goMs -= (foot?.Count ?? 0) * stepMs;
        }

        var rest = npc.CurrentLocation;
        long walked = (foot?.Count ?? 0) * stepMs;
        var trip = CarTraffic.Fit(world, home, Made(way, off), patient: false);
        if (trip is null) // #1433: a espera por outro carro passa do máximo: outra rua, ou sair mais tarde
        {
            trip = RouteTo(world, npc, home, front.Park, to, CarTraffic.Contested(world, home, Made(way, off))) is var (around, gone) ? CarTraffic.Fit(world, home, Made(around, gone), patient: false) : null;
            trip ??= CarTraffic.Fit(world, home, Made(way, off), patient: true);
            if (trip is null) return;
        }

        var route = trip.Route;
        if (npc.Household is { } burns) Vehicles.Burn(world, home, burns.Value, metres); // #1426
        npc.ExitBuilding(); // quem parte do posto (o chamado) deixa o prédio; de casa, a porta já o tirou
        npc.SetFine(null);
        Set(world, home, trip);
        if (foot is null) Noise.Outside(world, ctx, home, front.Park, npc.Id.Value, Noise.EventCar, nowMs); // de longe, o motor só liga quando ela chega ao carro
        CarCrash.Plan(world, ctx, home, npc, nowMs + walked, route.Count, trip.LegMs(false), trip);
        Step(world, ctx, home, nowMs + walked);
        world.TouchBuildings();

        CarTrip Made(Way by, bool leaves) =>
            new(npc.Id.Value, nowMs + walked, backMs - walked, by.Cells.Count > 1 ? Math.Max(1, Math.Min(cellMs, goMs / (by.Cells.Count - 1))) : cellMs, // na chegada marcada o carro já está lá
                rest.X, rest.Y, by.Cells, leaves, foot, foot is null ? 0 : stepMs)
            {
                Line = by.Line
            };
    }

    internal static long FootCellMs(WorldState world) => Math.Max(1, (long)(world.Players.CellM / Math.Max(0.3, world.Players.WalkMps) * 1000));

    /// <summary>A caminhada de quem está no posto <paramref name="from"/> até o carro na vaga de casa (as células do chão, a última ao lado do carro) e quanto ela leva; nula sem caminho: aí não vai de carro.</summary>
    internal static (IReadOnlyList<CellCoord> Cells, long Ms)? FootTo(WorldState world, Npc npc, Workplace from)
    {
        if (HomeLife.HomeOf(world, npc) is not { } home || HomeFreight.FrontOf(world, home) is not { } front) return null;
        var door = HomeFreight.ShopFront(world, from).Front;
        return ToCar(world, npc, door, home, front) is { } cells ? (cells, cells.Count * FootCellMs(world)) : null;
    }

    /// <summary>As células do chão de <paramref name="from"/> (ela inclusive) até o lado do carro na vaga de <paramref name="home"/>, sem passar por cima do carro de ninguém (#1417); nulas sem caminho. A volta é a mesma caminhada, ao contrário.</summary>
    internal static List<CellCoord>? ToCar(WorldState world, Npc npc, CellCoord from, Building home, (CellCoord Front, CellCoord Park) front)
    {
        var to = Beside(world, home, front);
        if (Far(from, to) > RoadCells) return null; // #1369: de outra cidade ninguém volta a pé até o carro da casa
        if (CarWalk.Cells(world) is { } cars && ShortPath(world, npc, from, to, cars) is { } around) return [from, .. around];
        return ShortPath(world, npc, from, to, null) is { } path ? [.. CarWalk.Round(world, [from, .. path])] : null;
    }

    /// <summary>A rota de <see cref="HomeFreight.Path"/>, procurada primeiro só perto da reta (<see cref="NearSteps"/> passos de folga, o caso comum na rua) e, sem ela, no bairro todo: a mais curta, na mesma ordem.</summary>
    private static List<CellCoord>? ShortPath(WorldState world, Npc npc, CellCoord from, CellCoord to, IReadOnlySet<CellCoord>? blocked) =>
        HomeFreight.Path(world, npc, from, to, blocked, Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y)) + NearSteps) ?? HomeFreight.Path(world, npc, from, to, blocked);

    /// <summary>A célula de quem entra no carro parado na vaga ou sai dele: ao lado da porta do carro (que fica paralelo à fachada), a mais perto da soleira e fora do carro dos outros; sem chão livre ali, a própria soleira.</summary>
    internal static CellCoord Beside(WorldState world, Building home, (CellCoord Front, CellCoord Park) front)
    {
        var (along, _) = HomeFreight.HeadingAt(world, home);
        int side = along != 0 ? Math.Sign(front.Front.Y - front.Park.Y) : Math.Sign(front.Front.X - front.Park.X);
        if (side == 0) side = 1;
        var cars = CarWalk.Taken(world);
        for (int k = 0; k < 6; k++, side = -side)
        {
            int shift = k < 2 ? 0 : k < 4 ? 1 : -1; // #1426: ao lado da porta e, com outro carro encostado ali, um passo para a frente ou para trás
            var c = along != 0 ? new CellCoord(front.Park.X + shift, front.Park.Y + side) : new CellCoord(front.Park.X + side, front.Park.Y + shift);
            if (c == front.Front || PlayerGround.Walkable(world, c) && PlayerGround.At(world, c) is null && !cars.Contains(c)) return c;
        }

        return front.Front;
    }

    /// <summary>A volta mudou de hora (largou o turno passando mal): o carro volta com a pessoa. #1233: quem ainda ia dá meia-volta no ponto em que está, a pé ou ao volante, e faz de volta só o que andou.</summary>
    internal static void Reschedule(WorldState world, TickContext ctx, Npc npc, long backMs)
    {
        if (TripOf(world, npc) is not var (home, trip)) return;
        long now = world.CurrentDate.TotalMilliseconds, leg = trip.LegMs(true);
        if (now < trip.OutMs && trip.Foot is { Count: > 0 } foot) // a pé, sem chegar ao carro
        {
            int walked = (int)Math.Clamp((now - trip.OutMs + FootMs(trip)) / trip.FootCellMs, 0, foot.Count - 1);
            trip = trip with { OutMs = now, HomeMs = now, Route = [trip.Route[0]], Line = null, Waits = null, WaitsBack = null, Foot = [.. foot.Take(walked + 1)] };
        }
        else if (Going(trip, now))
        {
            double passed = trip.Along(now - trip.OutMs, false);
            int ahead = Math.Min((int)passed + 1, trip.Route.Count - 1); // a célula para a qual ia
            trip = trip with { OutMs = now - ahead * trip.CellMs, HomeMs = now + (long)(passed * trip.CellMs), Waits = null, WaitsBack = null, Route = [.. trip.Route.Take(ahead + 1)], Line = trip.Line is { } line ? [.. line.Take(ahead + 1)] : null };
        }
        else if (now >= trip.HomeMs - leg) return; // já vem vindo
        else
        {
            trip = trip with { HomeMs = Math.Max(now + leg, backMs - FootMs(trip)) }; // e a caminhada do carro à porta dentro da hora
            if (CarTraffic.Fit(world, home, trip, patient: true) is { } calm) trip = trip with { WaitsBack = calm.WaitsBack };
        }
        Set(world, home, trip);
        Step(world, ctx, home, trip.OutMs);
    }

    /// <summary>Quem dirigia foi preso, sequestrado ou saiu do mundo no meio da ida: dali em diante ela não mexe no corpo, nem se ele for solto antes da hora da volta. O que ainda estava na vaga (ela andava até
    /// ele, ou já o tinha deixado) fica lá; o que estava na rua para onde ela foi pega, sem ninguém dentro, até alguém da casa ir buscá-lo (<see cref="Fetch"/>).</summary>
    internal static void Lose(WorldState world, TickContext ctx, Npc npc)
    {
        if (TripOf(world, npc) is var (home, trip)) Strand(world, ctx, home, trip);
    }

    /// <summary>O carro perde quem o levava: para onde está. A casa dá pela falta dele na hora da volta; se quem se perdeu foi quem o buscava, tenta de novo daí a uma hora.</summary>
    private static void Strand(WorldState world, TickContext ctx, Building home, CarTrip trip, long? whenMs = null)
    {
        long now = world.CurrentDate.TotalMilliseconds, when = whenMs ?? now;
        int last = trip.Route.Count - 1, at = CellIndex(trip, when) ?? last;
        if (InPark(trip, when) || at == 0 && last > 0) Set(world, home, null);
        else
        {
            long due = Math.Max(now + 1, trip.Fetch ? now + WorldMillis.PerHour : trip.HomeMs);
            Set(world, home, trip with { OutMs = now, HomeMs = due, Route = at == last ? trip.Route : [.. trip.Route.Take(at + 1)], Line = at == last || trip.Line is null ? trip.Line : [.. trip.Line.Take(at + 1)], Off = trip.Off && at == last, Foot = null, FootCellMs = 0, Lost = true, Fetch = false, Waits = null, WaitsBack = null });
            Schedule(ctx, home, due, now);
        }

        world.TouchBuildings();
    }

    /// <summary>#1433: bateu e não segue: o carro fica onde está, e quem dirigia continua a pé.</summary>
    internal static void Halt(WorldState world, TickContext ctx, Building home, long whenMs)
    {
        if (home.Edit?.Trip is { Lost: false } trip) Strand(world, ctx, home, trip, whenMs);
    }

    internal static bool TripUnderWay(Building home) => home.Edit?.Trip is { Lost: false };

    /// <summary>Quem está ao volante na célula <paramref name="cell"/> desta saída, de onde vinha e a que velocidade; nulo se a saída já é outra ou ninguém dirige.</summary>
    internal static (Npc Driver, CellCoord From, CellCoord At, double Mps)? DriverAt(WorldState world, Building home, long outMs, int cell)
    {
        if (home.Edit?.Trip is not { Lost: false, Fetch: false } trip || trip.OutMs != outMs || cell < 1 || cell >= trip.Route.Count || world.FindNpc(new NpcId(trip.Driver)) is not { } driver || !Moves(world, home, driver)) return null;
        return (driver, trip.Route[cell - 1], trip.Route[cell], Math.Max(0.1, world.Players.CellM) * (trip.Line is null ? 1 : 0.5) * 1000 / trip.CellMs);
    }

    /// <summary>O carro ficou sem ninguém na rua e já devia ter voltado: um adulto livre em casa anda até ele pela rota e o traz. Sem ninguém agora, tenta de hora em hora. Se na casa só há corpo conduzido por jogador, que
    /// não sai sem ordem, o carro que estava fora do mapa fica parado na entrada do bairro, ao alcance dele (<c>drive</c>).</summary>
    private static void Fetch(WorldState world, TickContext ctx, Building home, CarTrip trip, HomeDaily rule)
    {
        long now = world.CurrentDate.TotalMilliseconds, step = FootCellMs(world), leg = trip.LegMs(true);
        long back = now + trip.Route.Count * step + (long)(rule.ParkMin * MinuteMs / 2) + leg;
        if (CarCrash.Stuck(world, home) is not null) // #1433: batido, espera o conserto onde parou
        {
            Schedule(ctx, home, now + WorldMillis.PerHour, trip.OutMs);
            return;
        }

        bool conducted = false, others = false;
        foreach (var who in world.AliveNpcIndex.LivingIn(home.City))
        {
            if (!who.IsAlive || HomeLife.HomeOf(world, who)?.Id != home.Id || who.AgeYears(world.CurrentDate) < rule.MinAgeYears) continue;
            if (who.ControllerId is not null) { conducted = true; continue; }
            others = true;
            if (!CanDrive(world, rule, who) || TripOf(world, who) is not null || PlayerGround.InsideBuilding(world, who) != home.Id.Value || CareerWork.IsAway(world, who) || Visits.Holds(world, who) || HomeHaulTrip.IsAway(who)
                || Health.SickBehavior.IsBedridden(world, who.Id) || Extraordinary.Mechanics.ControlMechanic.IsPossessed(world, who) || ShopTrip.Plan(world, who, (back - now) / 2, 0, rule.SlackMin, now, 0) is null) continue;
            CareerWork.LeaveHome(world, ctx, who, now);
            var rest = who.CurrentLocation;
            who.SetBodyTask(new BodyTask(HomeHaulTrip.WalkAction, now, back) { Use = HomeHaulTrip.FetchCar, Building = home.Id.Value, Units = -1, CellX = trip.Route[^1].X, CellY = trip.Route[^1].Y });
            var brings = trip with { Driver = who.Id.Value, OutMs = now, HomeMs = back, RestX = rest.X, RestY = rest.Y, FootCellMs = step, Lost = false, Fetch = true };
            Set(world, home, CarTraffic.Fit(world, home, brings, patient: true) ?? brings);
            world.TouchBuildings();
            Step(world, ctx, home, now);
            return;
        }

        if (trip.Off && conducted && !others)
        {
            Set(world, home, trip.Route.Count > 1 ? trip with { Off = false } : null);
            world.TouchBuildings();
        }
        else Schedule(ctx, home, now + WorldMillis.PerHour, trip.OutMs);
    }

    /// <summary>Um jogador da casa senta ao volante do carro que ficou na rua: a ida que o deixou ali acaba, e ele é um carro parado fora da vaga, como o de quem dirigiu até lá.</summary>
    internal static void TakeOver(WorldState world, Building home)
    {
        if (home.Edit is not { Trip: { Lost: true, Off: false } trip } edit) return;
        edit.Car = CarBays.SpotAt(world, home, trip.Route[^1]);
        Set(world, home, null);
    }

    /// <summary>Quem dirigia chegou: o carro está na vaga e o corpo, de onde saiu (em casa ou no posto).</summary>
    internal static void End(WorldState world, TickContext ctx, Npc npc)
    {
        if (TripOf(world, npc) is not var (home, trip)) return;
        Park(world, ctx, home);
        var rest = new CellCoord(trip.RestX, trip.RestY);
        if (npc is { IsAlive: true, Interior: null } && npc.CurrentLocation != rest && (trip.Route.Contains(npc.CurrentLocation) || trip.Foot?.Contains(npc.CurrentLocation) == true)) npc.MoveTo(rest, ctx.CurrentTick);
        if (npc is { IsAlive: true, ControllerId: null, Interior: null } && npc.CurrentLocation == rest && PlayerGround.At(world, rest) is { Building: { Position: { } origin } post }) // de volta ao posto: dentro dele
            Cities.InteriorEntry.TryEnter(world, npc, post.Id, new FloorLevel(0), new CellCoord(rest.X - origin.X, rest.Y - origin.Y));
    }

    /// <summary>A volta de quem saiu com o carro de uma casa que já não é a sua (separou-se ou mudou no meio da ida): o carro fica na vaga dela e a pessoa, ali, onde o deixou; vai a pé para a casa nova. Falso: a ida é da casa dela.</summary>
    internal static bool LeftElsewhere(WorldState world, TickContext ctx, Npc npc)
    {
        if (TripOf(world, npc) is not var (home, _) || HomeLife.HomeOf(world, npc) is not { } own || own.Id == home.Id) return false;
        End(world, ctx, npc);
        return true;
    }

    /// <summary>O evento do carro: enquanto ele anda no mapa o corpo de quem dirige vai com ele, uma vez por tick; fora do mapa ou parado no destino, espera a hora de voltar. Sem ninguém que possa dirigir (morreu, está
    /// preso, caído ou já dentro de um prédio), o carro para ali mesmo. Quem dirigia não encerrou a ida: um minuto depois da hora o carro está na vaga assim mesmo.</summary>
    internal static void Step(WorldState world, TickContext ctx, Building home, long outMs)
    {
        if (home.Edit?.Trip is not { } trip || trip.OutMs != outMs) return;
        long now = world.CurrentDate.TotalMilliseconds, leg = trip.LegMs(true), foot = FootMs(trip), end = trip.HomeMs + foot;
        if (trip.Lost)
        {
            if (now >= trip.HomeMs && RulesOf(world) is { } rule) Fetch(world, ctx, home, trip, rule);
            return;
        }

        var driver = world.FindNpc(new NpcId(trip.Driver));
        if (trip.Fetch && now >= trip.HomeMs)
        {
            driver?.SetBodyTask(null);
            if (driver is not null && Moves(world, home, driver)) ShopTrip.Return(world, ctx, driver);
            Park(world, ctx, home);
            return;
        }

        if (now >= end + MinuteMs)
        {
            if (driver is { IsAlive: true })
            {
                if (Moves(world, home, driver)) End(world, ctx, driver); // acelerado, este evento pode vir antes do da volta do mesmo passo: o corpo não fica ao lado do carro
                Park(world, ctx, home); // sem efeito se já encerrou
            }
            else Strand(world, ctx, home, trip, trip.HomeMs - leg); // num passo grande a volta inteira passou de uma vez: quem morreu fora não a fez
            return;
        }

        if (driver is not null && !trip.Fetch && trip.Route.Count > 1 && now - (trip.HomeMs - leg) is >= 0 and var late && late < trip.CellMs && !Going(trip, now) && !Open(world, home, trip) && Turn(world, driver, home, trip, now) is { } other)
        {
            Set(world, home, trip = other);
            world.TouchBuildings();
            (leg, foot, end) = (trip.LegMs(true), FootMs(trip), trip.HomeMs + FootMs(trip));
        }

        var walk = WalkSpot(trip, now);
        var spot = BodySpot(trip, now);
        if (driver is not null && Moves(world, home, driver))
        {
            var at = spot ?? new CellCoord(trip.RestX, trip.RestY);
            if (driver.CurrentLocation != at) driver.MoveTo(at, ctx.CurrentTick);
        }
        else if (spot is not null)
        {
            if (trip.Fetch && driver?.BodyTask is { Action: HomeHaulTrip.WalkAction, Use: HomeHaulTrip.FetchCar }) driver.SetBodyTask(null);
            Strand(world, ctx, home, trip);
            return;
        }

        if (walk is null && CellIndex(trip, now) is { } at0 && driver is not null && trip.Route.Count > 1 && (now >= trip.OutMs || trip.Fetch) && now < trip.HomeMs)
        {
            bool back = !Going(trip, now);
            if (CarTraffic.Look(world, ctx, home, trip, driver, at0, back, now, out bool stuck) is { } changed) // #1433: freou, ou deu a volta
            {
                Set(world, home, trip = changed);
                world.TouchBuildings();
                (leg, end) = (trip.LegMs(true), trip.HomeMs + foot);
            }
            else if (stuck) Strand(world, ctx, home, trip);
            if (home.Edit?.Trip != trip) return; // bateu e ficou ali, ou esperou o máximo sem ter por onde ir: larga o carro
        }

        if (foot > 0 && (now == trip.OutMs || now == trip.HomeMs) || trip.Fetch && now == trip.HomeMs - leg) Noise.Outside(world, ctx, home, trip.Fetch ? trip.Route[^1] : trip.Route[0], trip.Driver, Noise.EventCar, now);
        long next = trip.Fetch && now < trip.HomeMs - leg ? Math.Min(trip.HomeMs - leg, now + trip.FootCellMs - (now - trip.OutMs) % trip.FootCellMs)
            : now >= end ? end + MinuteMs
            : walk is not null ? now + (now < trip.OutMs ? trip.FootCellMs - (now - trip.OutMs + foot) % trip.FootCellMs : (end - now - 1) % trip.FootCellMs + 1)
            : now >= trip.HomeMs ? trip.HomeMs + MinuteMs
            : spot is not null ? NextTurn(trip, now) // a virada da célula
            : Math.Max(now + 1, trip.HomeMs - leg);
        Schedule(ctx, home, next, trip.OutMs);
    }

    /// <summary>A rua por onde o carro veio ainda serve para voltar? Não, se ergueram algo nela enquanto a pessoa estava fora, se largaram um carro nela, ou se a vaga da casa mudou de lugar.</summary>
    private static bool Open(WorldState world, Building home, CarTrip trip)
    {
        if (CarBays.Of(world) is not { } lot || trip.Line is not { Count: > 1 } points || CarGround.BodyOf(world, home) is not { } body) return !trip.Route.Skip(1).Any(c => Cities.BuildingGroundIndex.Covered(world, c));
        if (HomeFreight.FrontOf(world, home)?.Park != trip.Route[0]) return false;
        if (CarWalk.AnyStray(world) && Parked(world, home) is var left && trip.Route.SkipLast(1).Any(left.Contains)) return false; // alguém largou um carro nela
        List<(double X, double Y)> line = [.. points.Select(p => (p.X / 2.0, p.Y / 2.0))];
        lock (lot.Gate)
        {
            var ground = lot.FitOf(body).Ground;
            for (double at = 0; at <= line.Count - 1; at += 0.5)
                if (CarGround.PoseOn(line, at, body.Axle * 2) is var (x, y, cos, sin) && !ground.Clear(x, y, cos, sin)) return false;
        }
        return true;
    }

    /// <summary>A volta por outra rua, de onde o carro está até a vaga de casa, com a mesma hora de chegada: pela que ele cabe ou, sem nenhuma, pelo chão livre. Nula sem caminho: volta por onde veio.</summary>
    private static CarTrip? Turn(WorldState world, Npc driver, Building home, CarTrip trip, long now)
    {
        if (HomeFreight.FrontOf(world, home) is not { } front || front.Park == trip.Route[^1]) return null;
        var parked = Parked(world, home);
        var way = Road(world, driver, front.Park, trip.Route[^1], parked, home);
        if (way is null && (ShortPath(world, driver, front.Park, trip.Route[^1], parked) ?? ShortPath(world, driver, front.Park, trip.Route[^1], null)) is { Count: > 0 } path) way = new Way([front.Park, .. path], null);
        if (way is not { Cells.Count: > 1 }) return null;
        long cellMs = Math.Max(1, Math.Min(trip.CellMs, (trip.HomeMs - now) / (way.Cells.Count - 1)));
        var (foot, stepMs) = (trip.Foot, trip.FootCellMs);
        if (front.Park != trip.Route[0] && foot is { Count: > 0 } && (Cities.BuildingGroundIndex.Covered(world, foot[0]) && foot.Count > 1 ? 1 : 0) is var door && ToCar(world, driver, foot[door], home, front) is { } walk) // a vaga mudou: anda dela à porta, no mesmo tempo
        {
            foot = door > 0 ? [foot[0], .. walk] : walk;
            stepMs = Math.Max(1, FootMs(trip) / foot.Count);
        }

        long legMs = (way.Cells.Count - 1) * cellMs;
        return trip with { Route = way.Cells, Line = way.Line, CellMs = cellMs, Waits = null, WaitsBack = null, OutMs = Math.Min(trip.OutMs, now - legMs), Foot = foot, FootCellMs = stepMs };
    }

    /// <summary>O carro leva o corpo desta pessoa: ela é dona dele e está fora de casa, nesta cidade. Preso, seguro por um poder, desmaiado, arremessado, fora do mundo ou já dentro de um prédio, não.</summary>
    private static bool Moves(WorldState world, Building home, Npc npc) =>
        npc is { IsAlive: true, IsAway: false, Interior: null } && npc.City == home.City && !Crime.Seizure.Holds(world, npc) && !Fainting.Down(npc) && !Impacts.Down(world, npc);

    private static void Schedule(TickContext ctx, Building home, long atMs, long outMs) => ctx.ScheduleEventAtMs(atMs, BodyTaskSystem.SystemName, $"{home.Id.Value}|{outMs}|{EventKind}");

    private static void Park(WorldState world, TickContext ctx, Building home)
    {
        if (home.Edit is not { Trip: { } trip }) return;
        Set(world, home, null);
        world.TouchBuildings();
        if (trip.Foot is null) Noise.Outside(world, ctx, home, trip.Route[0], trip.Driver, Noise.EventCar, world.CurrentDate.TotalMilliseconds);
    }

    /// <summary>Guarda a ida na casa e quem dirige no índice (<see cref="TripOf"/>). Só daqui a ida muda.</summary>
    private static void Set(WorldState world, Building home, CarTrip? trip)
    {
        var index = Index(world);
        var edit = home.Edit ??= new HomeEdit();
        if (edit.Trip is { } old && index.TryGetValue(old.Driver, out var at) && at == home.Id) index.Remove(old.Driver);
        edit.Trip = trip;
        if (trip is not null) edit.Car = null; // saiu de ao lado da vaga
        world.CarsStray = null;
        if (trip is { Lost: false }) index[trip.Driver] = home.Id;
    }

    private static Dictionary<long, BuildingId> Index(WorldState world)
    {
        if (world.CarsOut is { } known) return known;
        var index = new Dictionary<long, BuildingId>();
        foreach (var building in world.Buildings)
            if (building.Edit?.Trip is { Lost: false } trip) index[trip.Driver] = building.Id;
        return world.CarsOut = index;
    }

    /// <summary>A rota do carro da vaga ao lugar (a vaga em frente a ele, ou o ponto por onde se deixa o mapa), desviando dos carros parados, e se ele some no fim. Sem lugar ou sem caminho, a reta mais comprida
    /// de chão livre a partir da vaga.</summary>
    private static (Way Way, bool Off)? RouteTo(WorldState world, Npc npc, Building home, CellCoord park, Workplace? to, HashSet<CellCoord>? avoid = null)
    {
        var parked = Parked(world, home);
        if (avoid is not null) parked.UnionWith(avoid);
        bool bays = CarBays.Of(world) is not null;
        if (to is not null && (to.Building is not null || !bays))
        {
            var goal = to.Building is null ? to.Location : BayAt(world, home, to) ?? park; // sem vaga livre lá: deixa o carro fora do bairro
            int far = Far(goal, park);
            if (far is > 0 and <= RouteCells && Road(world, npc, park, goal, parked, home) is { } path && (to.Building is not null || path.Cells.Count <= 2 * far + 1)) // quem só deixa o mapa não dá a volta no bairro: sai por outro lado
                return to.Building is null ? (new Way(InSight(path.Cells), null), true) : (path, false);
        }

        if (bays) return WayOut(world, npc, home, park, to, parked) is { } way ? (way, true) : null;

        List<CellCoord> best = [park];
        foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
        {
            List<CellCoord> line = [park];
            for (int i = 1; i <= LeaveCells && new CellCoord(park.X + dx * i, park.Y + dy * i) is var c && !parked.Contains(c) && PlayerGround.Walkable(world, c) && PlayerGround.At(world, c) is null; i++) line.Add(c);
            if (line.Count > best.Count) best = line;
        }

        return (new Way(InSight(best), null), true);

        // até a borda da cidade: além dela a pessoa sai do retrato, e o carro andaria sem ninguém
        IReadOnlyList<CellCoord> InSight(IReadOnlyList<CellCoord> route)
        {
            if (world.FindCity(home.City) is not { } city) return route;
            var bounds = Cities.CityOccupancy.ResolveGrownBounds(world, city, Cities.Queries.CityPopulationQuery.Population(world, city.Id)).Bounds;
            int seen = 1;
            while (seen < route.Count && bounds.Contains(route[seen])) seen++;
            return seen > 1 ? [.. route.Take(seen)] : route;
        }
    }

    private static int Far(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    /// <summary>#1418: deixa o mapa pela rua que chega à borda, a mais perto (e do lado do lugar, se ele tem ponto), sem sumir no meio do bairro; nula sem passagem para o carro.</summary>
    private static Way? WayOut(WorldState world, Npc npc, Building home, CellCoord park, Workplace? to, HashSet<CellCoord> parked)
    {
        if (world.FindCity(home.City) is not { } town) return null;
        var ends = CarRoad.Exits(CityStreets.Of(world, town), world.Map.Width, world.Map.Height).Where(e => Far(e, park) is > 0 and <= RouteCells).OrderBy(e => Far(e, park) + (to is null ? 0 : Far(e, to.Location))).ToArray();
        for (int i = 0; i < ends.Length; i++)
        {
            if (Road(world, npc, park, ends[i], parked, home) is { } way) return way;
            if (i == 0 && ends.Length > 2 && CarBays.Of(world) is { } lot && Array.TrueForAll(ends, e => lot.BayAt(e) < 0)) // a busca que não acha olha a cidade inteira: uma pergunta por todas as saídas diz se vale procurar cada uma
                lock (lot.Gate) if (CarRoad.Find(world, CityStreets.Of(world, town), lot, CarGround.BodyOf(world, home)!.Value, park, AxisOf(lot, park), ends, null, parked) is null) return null;
        }
        return null;
    }

    /// <summary>As ruas já achadas com estas vagas (<see cref="CarBays.Lot"/>, que se refaz quando muda prédio, quintal, calçamento, poço, mina ou o tamanho da cidade) ou, sem elas, com os prédios desta foto
    /// (<see cref="Cities.BuildingGroundIndex"/>): o carro da casa faz quase sempre as mesmas idas. Fora do estado do mundo: a busca daria a mesma resposta.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, List<(CellCoord From, CellCoord To, HashSet<CellCoord> Parked, CarGround.Body? Body, Way? Path)>> Roads = new();

    private const int RoadsKept = 64;
    private const int RoadCells = 6 * RouteCells; // #1369: o carro da casa só vai a RouteCells; num mapa de quilômetros, a rua até a outra cidade ninguém a pede, e procurá-la leva minutos

    /// <summary>Por onde o carro anda, da vaga ao fim: as células e, com vaga na rua, a linha de meia em meia célula de que elas saem (<see cref="CarTrip.Line"/>).</summary>
    internal sealed record Way(IReadOnlyList<CellCoord> Cells, IReadOnlyList<CellCoord>? Line);

    internal static Way? Road(WorldState world, Npc npc, CellCoord from, CellCoord to, HashSet<CellCoord> parked, Building? home = null)
    {
        if (Far(from, to) > RoadCells || Far(from, to) > RouteCells && Away(world, npc, to)) return null;
        var body = CarGround.BodyOf(world, home);
        Cities.BuildingGroundIndex.Covering(world, from); // confere a foto dos prédios
        if (world.GroundCover is not { } cover) return Search(world, npc, from, to, parked, home);
        object? lot = CarBays.Of(world);
        if (lot is null && (world.Mines is not null || world.Ground?.Wells is { Count: > 0 })) return Search(world, npc, from, to, parked, home); // a mina e o poço mudam o chão sem mudar a foto
        var known = Roads.GetValue(lot ?? cover, static _ => []);
        lock (known)
            foreach (var road in known)
                if (road.From == from && road.To == to && road.Body == body && road.Parked.SetEquals(parked)) return road.Path;
        var path = Search(world, npc, from, to, parked, home);
        lock (known)
        {
            if (known.Count >= RoadsKept) known.Clear();
            known.Add((from, to, parked, body, path));
        }

        return path;
    }

    /// <summary>#1505: longe e fora das ruas da cidade do carro (o aeroporto, a cidade vizinha): não há rua até lá, e procurar pelo mato abre milhões de pontos.</summary>
    private static bool Away(WorldState world, Npc npc, CellCoord to)
    {
        if (!world.StreetsOn || world.FindCity(npc.City) is not { } city) return false;
        var net = CityStreets.Of(world, city);
        for (int k = 0; k < 25; k++) if (net.Contains(new(to.X + k % 5 - 2, to.Y + k / 5 - 2))) return false;
        return true;
    }

    /// <summary>A busca que <see cref="Road"/> guarda: pela rua, se as casas têm vaga nela (#1418).</summary>
    internal static Way? Search(WorldState world, Npc npc, CellCoord from, CellCoord to, HashSet<CellCoord> parked, Building? home = null)
    {
        if (CarBays.Of(world) is not { } lot || world.FindCity(npc.City) is not { } city) return ShortPath(world, npc, from, to, parked) is { Count: > 0 } path ? new Way([from, .. path], null) : null;
        List<CellCoord>? line;
        lock (lot.Gate) line = CarRoad.Find(world, CityStreets.Of(world, city), lot, CarGround.BodyOf(world, home)!.Value, from, AxisOf(lot, from), [to], AxisOf(lot, to), parked);
        return line is null ? null : new Way([.. line.Select(p => CarRoad.CellOf(world, p.X, p.Y))], line);
    }

    private static (int X, int Y)? AxisOf(CarBays.Lot lot, CellCoord at)
    {
        foreach (var bay in lot.Of.Values)
            if (bay.At == at) return bay.Axis;
        return null;
    }

    /// <summary>#1418: onde quem vai a <paramref name="to"/> para: a vaga dele ou, se o carro ali encostaria em outro (parado, a caminho, ou que volta para a vaga dele), a mais perto da porta em que não encosta em nenhum.
    /// Nula se não há: vai a pé.</summary>
    internal static CellCoord? BayAt(WorldState world, Building home, Workplace to)
    {
        var (door, own) = HomeFreight.ShopFront(world, to);
        if (CarBays.Of(world) is not { } lot || CarGround.BodyOf(world, home) is not { } body) return own;
        var taken = new List<(CellCoord At, (int X, int Y) Axis, CarGround.Body Body)>();
        foreach (var car in Cars(world, home.City))
        {
            if (car.Home == home.Id.Value || InHands(world, car.Home)) continue;
            var other = world.FindBuilding(new BuildingId(car.Home));
            var size = CarGround.BodyOf(world, other) ?? body;
            if (car.Trip is null || !car.Trip.Off) taken.Add((car.Cell, Along(car.HeadX), size));
            if (car.Trip is { } trip) taken.Add((trip.Route[0], other is not null ? Along(HomeFreight.HeadingAt(world, other).X) : (1, 0), size));
        }
        if (Free(own, AxisOf(lot, own) ?? (1, 0))) return own;
        CellCoord? best = null;
        int least = NextBayCells + 1;
        foreach (var (id, bay) in lot.Of.OrderBy(b => b.Key))
            if (id != home.Id.Value && Math.Max(Math.Abs(bay.At.X - door.X), Math.Abs(bay.At.Y - door.Y)) is var far && far < least && Free(bay.At, bay.Axis)) (best, least) = (bay.At, far);
        return best;

        bool Free(CellCoord at, (int X, int Y) axis) => !taken.Exists(t => CarGround.Meet((at, axis, body), t));
        static (int X, int Y) Along(int headX) => headX != 0 ? (1, 0) : (0, 1);
    }

    /// <summary>#1369: erguido por alguém, o carro não está no chão para barrar os outros.</summary>
    private static bool InHands(WorldState world, long home) => world.FindBuilding(new BuildingId(home))?.Edit?.Car?.By is not null;

    private const int NextBayCells = 24; // até onde se anda da vaga de outro prédio à porta

    /// <summary>Os carros parados no caminho de quem dirige agora (a busca do móvel, #422; o corpo do jogador ao volante, #265), os das vagas também; nulo para quem anda a pé e sem o bloco no dado, em que o carro dos
    /// outros não aparece. <paramref name="tight"/>: só a folga de quem passa ao lado, para a rua em que a outra não cabe; o carro em que este já encosta em <paramref name="from"/> não o prende.</summary>
    internal static IReadOnlySet<CellCoord>? ParkedAhead(WorldState world, Npc npc, CellCoord from, bool tight) =>
        npc.BodyTask is { Building: { } id } task && HomeHaulTrip.InCar(task) && RulesOf(world) is not null && world.FindBuilding(new BuildingId(id)) is { } home ? Parked(world, home, from, tight) : null;

    /// <summary>As células em que o meio do carro de <paramref name="home"/> não passa sem encostar num carro parado de outra casa, em qualquer rumo (a pegada de <c>sizeM</c> dos dois). Com vaga na rua
    /// (<see cref="CarBays"/>), só os largados fora dela: os das vagas a busca já conta (#1432). Quem anda sem ela, de <paramref name="ahead"/>, conta todos.</summary>
    internal static HashSet<CellCoord> Parked(WorldState world, Building home, CellCoord? ahead = null, bool tight = false)
    {
        var blocked = new HashSet<CellCoord>();
        if (CarGround.BodyOf(world, home) is not { } body) return blocked;
        var lot = CarBays.Of(world);
        var bay = HomeFreight.FrontOf(world, home)?.Park;
        long now = world.CurrentDate.TotalMilliseconds;
        foreach (var car in ahead is null && lot is not null && lot.Of.ContainsKey(home.Id.Value) ? Astray(world, home.City, lot) : Cars(world, home.City))
        {
            if (car.Home == home.Id.Value || InHands(world, car.Home)) continue;
            if (car.Trip is not { } trip) { Cover(car.Home, car.Cell, car.HeadX); continue; }
            Cover(car.Home, trip.Route[0], world.FindBuilding(new BuildingId(car.Home)) is { } other ? HomeFreight.HeadingAt(world, other).X : 1); // a vaga dele: ele pode voltar antes
            if (!trip.Off && Spot(trip, now) is null) Cover(car.Home, car.Cell, car.HeadX); // parado no destino
        }

        return blocked;

        void Cover(long owner, CellCoord at, int headX)
        {
            if (ahead is null && lot?.BayAt(at) >= 0 && at != bay) return; // a busca não conta a vaga de que sai: o carro de outra casa nela entra aqui
            var other = CarGround.BodyOf(world, world.FindBuilding(new BuildingId(owner))) ?? body;
            double wide = tight ? body.Side : body.Half, alongX = wide + (headX != 0 ? other.Half : other.Side), alongY = wide + (headX != 0 ? other.Side : other.Half);
            if (tight && ahead is { } from && Math.Abs(from.X - at.X) < alongX && Math.Abs(from.Y - at.Y) < alongY) return;
            for (int dy = -(int)alongY; dy <= (int)alongY; dy++)
                for (int dx = -(int)alongX; dx <= (int)alongX; dx++)
                    if (Math.Abs(dx) < alongX && Math.Abs(dy) < alongY) blocked.Add(new CellCoord(at.X + dx, at.Y + dy));
        }
    }

    // ---------------- onde o carro está ----------------

    /// <summary>#1433: as idas com alguém ao volante, cada uma com a casa dona do carro; em ordem qualquer.</summary>
    internal static IEnumerable<(Building Home, CarTrip Trip)> Going(WorldState world)
    {
        foreach (var id in Index(world).Values)
            if (world.FindBuilding(id) is { Edit.Trip: { Lost: false } trip } home) yield return (home, trip);
        foreach (var bus in Transit.TransitBuses.Going(world)) yield return bus; // #1367
    }

    /// <summary>#1433: quem já está na rua, do ponto e rumo em que parou até <paramref name="goal"/>, sem passar por <paramref name="blocked"/>.</summary>
    internal static List<CellCoord>? Resume(WorldState world, Npc npc, Building home, (CellCoord Point, int X, int Y) facing, CellCoord from, CellCoord goal, bool off, HashSet<CellCoord> blocked)
    {
        if (CarBays.Of(world) is not { } lot || world.FindCity(npc.City) is not { } city || CarGround.BodyOf(world, home) is not { } body) return null;
        lock (lot.Gate) return CarRoad.Find(world, CityStreets.Of(world, city), lot, body, from, null, [goal], off ? null : AxisOf(lot, goal), blocked, resume: facing);
    }

    /// <summary>Quando o carro que anda chega ao ponto seguinte, ou acaba de esperar neste.</summary>
    private static long NextTurn(CarTrip trip, long nowMs)
    {
        int at = CellIndex(trip, nowMs)!.Value;
        if (Going(trip, nowMs)) return trip.OutMs + trip.LeaveMs(at, false) is var goes && goes > nowMs ? goes : trip.OutMs + trip.ArriveMs(at + 1, false);
        return Math.Max(nowMs + 1, trip.HomeMs - trip.ArriveMs(at, true) is var comes && comes > nowMs ? comes : trip.HomeMs - trip.LeaveMs(Math.Max(0, at - 1), true));
    }

    private static long FootMs(CarTrip trip) => (trip.Foot?.Count ?? 0) * trip.FootCellMs;

    /// <summary>A célula de quem ainda anda até o carro, ou já voltou com ele e anda até a porta (de casa ou do posto); nula no resto da ida.</summary>
    private static CellCoord? WalkSpot(CarTrip trip, long nowMs)
    {
        if (trip.Fetch) return nowMs < trip.HomeMs - trip.LegMs(true) ? trip.Route[(int)Math.Clamp((nowMs - trip.OutMs) / trip.FootCellMs, 0, trip.Route.Count - 1)] : null; // vai buscar o carro pela rota dele
        if (trip.Foot is not { Count: > 0 } foot) return null;
        if (nowMs < trip.OutMs) return foot[(int)Math.Clamp((nowMs - trip.OutMs + FootMs(trip)) / trip.FootCellMs, 0, foot.Count - 1)];
        long left = trip.HomeMs + FootMs(trip) - nowMs;
        return nowMs >= trip.HomeMs && left > 0 ? foot[(int)Math.Clamp((left - 1) / trip.FootCellMs, 0, foot.Count - 1)] : null;
    }

    /// <summary>A célula do corpo de quem saiu de carro: a pé até ele, ao volante ou de volta a pé; nula fora do mapa.</summary>
    internal static CellCoord? BodySpot(CarTrip trip, long nowMs) => WalkSpot(trip, nowMs) ?? Spot(trip, nowMs);

    /// <summary>O carro está na vaga de casa embora a ida não tenha acabado: quem dirige ainda anda até ele, ou já o deixou lá.</summary>
    internal static bool InPark(CarTrip trip, long nowMs) => trip.Foot is not null && (nowMs < trip.OutMs || nowMs >= trip.HomeMs);

    /// <summary>A ida de carro em curso desta pessoa, com a casa dona do carro (a dela, ou a que deixou no meio da ida), ou nula (também se ela já não volta com ele, <see cref="Lose"/>).</summary>
    internal static (Building Home, CarTrip Trip)? TripOf(WorldState world, Npc npc) =>
        Index(world) is { Count: > 0 } index && index.TryGetValue(npc.Id.Value, out var id) && world.FindBuilding(id) is { Edit.Trip: { Lost: false } trip } home && trip.Driver == npc.Id.Value ? (home, trip) : null;

    /// <summary>O carro ainda vai (e não volta): na busca de um que ficou na rua, só há volta.</summary>
    private static bool Going(CarTrip trip, long nowMs) => !trip.Fetch && nowMs < trip.OutMs + trip.LegMs(false);

    /// <summary>Em que célula da rota está o carro que anda no mapa agora; nulo com ele parado, no destino ou na rua, ou fora do mapa.</summary>
    private static int? CellIndex(CarTrip trip, long nowMs) =>
        trip.Lost ? null
        : Going(trip, nowMs) ? (int)trip.Along(nowMs - trip.OutMs, false)
        : nowMs >= trip.HomeMs - trip.LegMs(true) ? (int)Math.Ceiling(trip.Along(trip.HomeMs - nowMs, true)) : null;

    /// <summary>A célula do carro que anda no mapa agora; nula com ele parado (no destino, ou sem ninguém na rua) ou fora do mapa.</summary>
    internal static CellCoord? Spot(CarTrip trip, long nowMs) => CellIndex(trip, nowMs) is { } i ? trip.Route[i] : null;

    /// <summary>O ponto do carro que anda no mapa agora (células, com fração) e para onde ele vai (um passo por eixo); nulo com ele parado no destino ou fora do mapa. A conta de <see cref="Spot"/>, contínua.</summary>
    internal static (double X, double Y, int DirX, int DirY)? PointOf(CarTrip trip, long nowMs)
    {
        if (Spot(trip, nowMs) is null || trip.Route.Count < 2) return null;
        bool going = Going(trip, nowMs);
        double at = going ? trip.Along(nowMs - trip.OutMs, false) : trip.Along(trip.HomeMs - nowMs, true);
        int i = Math.Min((int)at, trip.Route.Count - 2);
        var ((ax, ay), (bx, by)) = (trip.PointAt(i), trip.PointAt(i + 1));
        int way = going ? 1 : -1;
        return (ax + (bx - ax) * (at - i), ay + (by - ay) * (at - i), Math.Sign(bx - ax) * way, Math.Sign(by - ay) * way);
    }

    /// <summary>A pessoa está ao volante no mapa agora, ou anda até o carro: fora de casa, mas à vista.</summary>
    public static bool OnRoad(WorldState world, Npc npc) =>
        TripOf(world, npc) is var (_, trip) && BodySpot(trip, world.CurrentDate.TotalMilliseconds) is not null;

    /// <summary>A pessoa saiu de carro e ainda não voltou.</summary>
    public static bool Drives(WorldState world, Npc npc) => TripOf(world, npc) is not null;

    /// <summary>O carro de cada casa da cidade, para quem o desenha: a célula e o eixo do comprimento com ele parado, ou a ida em curso. Fica de fora o que alguém dirige na busca de um móvel (#265: ele segue o corpo).
    /// Vazio sem o bloco no dado. Só lê.</summary>
    public static IReadOnlyList<(long Home, CellCoord Cell, int HeadX, int HeadY, CarTrip? Trip)> InCity(WorldState world, CityId city)
    {
        if (RulesOf(world) is null || HomeFreight.HaulOf(world) is not { } haul || HomeFreight.VehicleOf(haul) is null) return [];
        var list = new List<(long Home, CellCoord Cell, int HeadX, int HeadY, CarTrip? Trip)>();
        Fill(world, city, list, []);
        return list;
    }

    [ThreadStatic] private static (List<(long Home, CellCoord Cell, int HeadX, int HeadY, CarTrip? Trip)> Cars, HashSet<long> Seen)? _scratch;

    /// <summary>O mesmo de <see cref="InCity"/>, numa lista reaproveitada, para quem só a percorre: a próxima chamada a refaz (#1367: quem trabalha longe pergunta pelos carros parados várias vezes por hora).</summary>
    private static List<(long Home, CellCoord Cell, int HeadX, int HeadY, CarTrip? Trip)> Cars(WorldState world, CityId city)
    {
        var (list, seen) = _scratch ??= ([], []);
        list.Clear();
        seen.Clear();
        if (RulesOf(world) is not null && HomeFreight.HaulOf(world) is { } haul && HomeFreight.VehicleOf(haul) is not null) Fill(world, city, list, seen);
        return list;
    }

    /// <summary>#1367: os de <see cref="Cars"/> sem os que dormem na própria vaga, que a busca já conta: olha só os poucos prédios que sobram.</summary>
    private static List<(long Home, CellCoord Cell, int HeadX, int HeadY, CarTrip? Trip)> Astray(WorldState world, CityId city, CarBays.Lot lot)
    {
        var (list, seen) = _scratch ??= ([], []);
        list.Clear();
        seen.Clear();
        if (RulesOf(world) is null || HomeFreight.HaulOf(world) is not { } haul || HomeFreight.VehicleOf(haul) is null) return list;
        foreach (var building in CarWalk.StraysOf(world, lot).Loose(world))
            if (building.City == city && LivedIn(world, building.Id, city)) Add(world, building, list);
        if (list.Count == 0) return list;
        foreach (var npc in world.AliveNpcIndex.LivingIn(city))
            if (npc.BodyTask is { Building: { } b } task && HomeHaulTrip.InCar(task)) seen.Add(b);
        if (seen.Count > 0) list.RemoveAll(car => seen.Contains(car.Home));
        return list;
    }

    private static bool LivedIn(WorldState world, BuildingId home, CityId city)
    {
        var families = world.HouseholdsIn(home);
        for (int i = 0; i < families.Count; i++)
            for (int k = 0; k < families[i].Members.Count; k++)
                if (world.FindNpc(families[i].Members[k]) is { IsAlive: true } npc && npc.City == city && npc.Household == families[i].Id) return true;
        return false;
    }

    private static void Fill(WorldState world, CityId city, List<(long Home, CellCoord Cell, int HeadX, int HeadY, CarTrip? Trip)> list, HashSet<long> seen)
    {
        HashSet<long>? driven = null;
        var people = world.AliveNpcIndex.LivingIn(city); // #921: só quem mora nela, não os vivos do mundo
        foreach (var npc in people)
            if (npc.BodyTask is { Building: { } b } task && HomeHaulTrip.InCar(task)) (driven ??= []).Add(b);
        foreach (var npc in people)
        {
            if (npc.Household is not { } hid || world.FindHousehold(hid)?.Dwelling is not { } id || !seen.Add(id.Value) || driven?.Contains(id.Value) == true || world.FindBuilding(id) is not { Position: not null } home || home.City != city) continue;
            Add(world, home, list);
        }

        list.Sort(static (a, b) => a.Home.CompareTo(b.Home));
    }

    private static void Add(WorldState world, Building home, List<(long Home, CellCoord Cell, int HeadX, int HeadY, CarTrip? Trip)> list)
    {
        if (home.Edit?.Trip is { } trip)
        {
            var (x, y) = trip.EndHeading;
            list.Add((home.Id.Value, trip.Route[^1], x, y, trip)); // parado no destino, como chegou
        }
        else
        {
            var (x, y) = home.Edit?.Car is null ? HomeFreight.HeadingAt(world, home) : HomeFreight.HeadingAt(home);
            list.Add((home.Id.Value, HomeFreight.CarCell(world, home), x, y, null));
        }
    }

    /// <summary>O carro da casa saiu com alguém: ninguém mais o usa até ele voltar (o texto da recusa), ou nulo.</summary>
    internal static string? Out(WorldState world, Building home) =>
        CarLift.HolderOf(world, home) is { } strong ? $"{strong.GivenName} está com o carro nas mãos" : // #1369
        home.Edit?.Trip is not { } trip || trip is { Lost: true, Off: false } ? null // sem ninguém na rua: um carro parado longe da vaga
        : (world.FindNpc(new NpcId(trip.Driver))?.GivenName ?? "alguém da casa") is var who && trip.Lost && world.CurrentDate.TotalMilliseconds >= trip.HomeMs ? $"o carro saiu com {who} e não voltou"
        : !InPark(trip, world.CurrentDate.TotalMilliseconds) ? $"o carro saiu com {who}: volta {CareerWork.When(world, trip.HomeMs)}"
        : world.CurrentDate.TotalMilliseconds < trip.OutMs ? $"{who} já vem buscar o carro: volta com ele {CareerWork.When(world, trip.HomeMs)}"
        : $"{who} ainda está com a chave do carro: chega {(HomeFreight.FrontOf(world, home)?.Front == new CellCoord(trip.RestX, trip.RestY) ? "em casa" : "ao trabalho")} {CareerWork.When(world, trip.HomeMs + FootMs(trip))}";
}
