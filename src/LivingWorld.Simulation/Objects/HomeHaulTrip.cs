using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#422 (AD-360): a casa que o motor conduz traz o pedido do plano como o jogador traria, pelos mesmos verbos (<c>fetch</c>/<c>drop</c>, <c>load</c>/<c>unload</c>, <c>deliver</c>) e por dado
/// (<c>Home.haul.choice</c>): a peça que cabe nas mãos com a loja perto vai buscada a pé (o corpo anda a rota do chão até a soleira da loja, volta mais devagar com a carga e a deixa no depósito);
/// a que não cabe vai de carro se a casa tem um no <c>fleet</c> e o porta-malas a leva; senão, a entrega. A ida própria só vence se o tempo de quem vai (o salário da hora dele) custa menos que a taxa.
/// Quem da casa trabalha na loja leva a peça pequena na volta do turno. O estado da ida é o pedido (<see cref="Parcel.Fetcher"/>) e a tarefa do corpo (a fase em <c>Use</c>): nada escondido.</summary>
public static class HomeHaulTrip
{
    /// <summary>O <c>Action</c> do <see cref="BodyTask"/> de quem anda até a loja e volta com o móvel.</summary>
    public const string WalkAction = "haul-walk";

    /// <summary>#503: o <c>Action</c> do <see cref="BodyTask"/> de quem vai junto no carro para ajudar a erguer a peça pesada (<see cref="BodyTask.Partner"/>: quem dirige). O corpo anda com o carro; quem o move é o passo de quem dirige.</summary>
    public const string RideAction = "haul-ride";

    /// <summary>O sufixo do evento do passo (<see cref="BodyTaskSystem"/>).</summary>
    public const string EventKind = "pw";

    private const string Go = "go", Back = "back", DriveGo = "drive-go", DriveBack = "drive-back";
    /// <summary>#296: o <c>Use</c> de quem vai buscar o carro que ficou na rua sem ninguém (<see cref="DailyCar"/>): nenhum pedido, e o passo é o do carro.</summary>
    internal const string FetchCar = "car";

    private const string Board = "board", Alight = "alight"; // #296: da porta ao carro na vaga e dele à porta, a pé, quem dirige e a carona

    /// <summary>#296: o corpo está dentro do carro da busca (e não andando até ele ou dele até a porta).</summary>
    internal static bool InCar(BodyTask task) => task.Action == HomeFreight.DriveAction || task.Action == RideAction && task.Use is not (Board or Alight);

    /// <summary>#296: a ida é com o carro da casa, também enquanto a pessoa ainda anda até ele: ninguém mais o pega.</summary>
    internal static bool UsesCar(BodyTask task) => task.Action is HomeFreight.DriveAction or RideAction || task is { Action: WalkAction, Use: Board or Alight };
    private const long MinuteMs = 60_000L;

    /// <summary>Como o pedido vem: a entrega, nas mãos, de carro ou com o morador que trabalha na loja (na volta do turno).</summary>
    public enum Way { Delivery, Hands, Car, Worker }

    /// <summary>A escolha e a conta dela: os minutos da ida própria, a taxa da entrega e o quanto o tempo de quem vai custa (moedas; #503: o do ajudante também). <c>Helper</c>: quem da casa vai junto para
    /// erguer a peça pesada (nulo: ninguém).</summary>
    public readonly record struct Choice(Way Way, double Minutes, long Fee, double TimeCost, long? Helper = null);

    /// <summary>O que o balão diz de quem busca o móvel ("Buscar Tapete na loja", "Levar Tapete para casa") e para onde o corpo anda (em células); nulo fora da ida.</summary>
    public static (string Label, double Fx, double Fy)? ViewOf(WorldState world, BodyTask task)
    {
        if (task is { Action: WalkAction, Use: FetchCar }) return ("Buscar o carro", task.CellX + 0.5, task.CellY + 0.5);
        if (task is not ({ Action: WalkAction or RideAction } or { Action: HomeFreight.DriveAction, Use: DriveGo or DriveBack }) || world.FindBuilding(new BuildingId(task.Building)) is not { } home
            || HomeFreight.Find(home, (int)task.Units) is not { } parcel || world.ObjectCatalog is not { } catalog) return null;
        string name = HomeFreight.Name(catalog, parcel.Id);
        if (task.Action == RideAction) return (task.Use is DriveGo or Board ? $"Ajudar a buscar {name} na loja" : $"Ajudar a levar {name} para casa", task.CellX + 0.5, task.CellY + 0.5); // #503
        return (task.Use is Go or DriveGo or Board ? $"Buscar {name} na loja" : $"Levar {name} para casa", task.CellX + 0.5, task.CellY + 0.5);
    }

    /// <summary>A pessoa está buscando um móvel (a caminho da loja, nela, ou voltando com ele): fora de casa e fora da rotina, mas no mapa (o corpo anda e é visto, como na visita de vizinho). Lê só a tarefa do corpo.</summary>
    public static bool IsAway(Npc npc) => npc.BodyTask is { Action: WalkAction or RideAction } or { Action: HomeFreight.DriveAction, Use: DriveGo or DriveBack };

    /// <summary>#503: <see cref="IsAway"/> para a rotina, soltando a carona cuja ida acabou sem ela (quem dirigia morreu, foi assumido ou a ida é outra): o corpo volta à rotina de onde está.</summary>
    public static bool Holds(WorldState world, Npc npc)
    {
        if (npc.BodyTask is { Action: RideAction } ride && (world.FindNpc(new NpcId(ride.Partner)) is not { IsAlive: true } driver
            || driver.BodyTask is not ({ Action: HomeFreight.DriveAction } or { Action: WalkAction, Use: Board or Alight }) || driver.BodyTask is not { } d || d.Partner != npc.Id.Value || d.Units != ride.Units))
        {
            npc.SetBodyTask(null);
            return false;
        }

        return IsAway(npc);
    }

    private static HomeHaulChoice? ChoiceOf(WorldState world) => HomeFreight.HaulOf(world)?.Choice;

    // ---------------- a escolha ----------------

    /// <summary>A escolha de quem pesa trazer o pedido <paramref name="parcel"/> agora, pela regra do dado (chovendo, o carro antes da caminhada). Pura: só lê o mundo.</summary>
    public static Choice Choose(WorldState world, Npc npc, Building home, Parcel parcel, long nowMs)
    {
        var haul = HomeFreight.HaulOf(world);
        long fee = haul is null ? 0 : haul.Delivery.Fee + haul.Delivery.PerKg * (long)Math.Ceiling(haul.HeftOf(parcel.Id)?.Kg ?? 0);
        if (haul?.Choice is not { } rule || world.ObjectCatalog?.Home is not { } catalog || HomeCommands.Shop(world, catalog) is not { } shop) return new Choice(Way.Delivery, 0, fee, 0);
        var heft = haul.HeftOf(parcel.Id) ?? new HomeHeft(0, 0);
        bool hands = heft.Kg <= haul.Hands.MaxKg && heft.Liters <= haul.Hands.MaxLiters;
        bool waiting = nowMs - Math.Max(parcel.SinceMs, parcel.ReadyAtMs) < rule.WaitHours * WorldMillis.PerHour;
        if (hands && waiting && WorkerFor(world, npc, shop) is not null) return new Choice(Way.Worker, 0, fee, 0); // vem na volta do turno: não custa ida nenhuma

        double perHour = Math.Max(rule.IdleCoinsPerHour, CareerWork.WagePerHourOf(world, npc) ?? 0);
        Choice? walk = null;
        if (hands)
        {
            double go = ShopTrip.WalkMs(world, npc, shop, rule.WalkMaxMin) / (double)MinuteMs;
            double loaded = 1.0 + haul.Hands.SlowPercent / 100.0 * Math.Min(1.0, heft.Kg / haul.Hands.MaxKg); // a volta com a carga (a mesma conta do passo, HomeFreight.LoadFactor)
            double minutes = go + rule.StayMin + go * loaded;
            double cost = minutes / 60.0 * perHour;
            if (minutes <= rule.WalkMaxMin && cost < fee) walk = new Choice(Way.Hands, minutes, fee, cost);
            if (walk is { } dry && !Wet(world, npc)) return dry;
        }

        if (Vehicles.Of(haul, home) is { } car && (npc.Household is not { } payer || Vehicles.Dry(world, home, payer.Value) is null) && heft.Kg <= car.TrunkKg && heft.Liters <= car.TrunkLiters && DriveMs(world, home, shop, car) is { } drive)
        {
            double minutes = 2 * drive / (double)MinuteMs + 2 * rule.StayMin; // ida, volta, o balcão e pôr/tirar do porta-malas
            // #503: a peça que uma pessoa não ergue sozinha só vai de carro com alguém da casa junto (o vendedor ajuda a pôr no porta-malas, mas não vem tirar em casa), e o tempo dele também custa
            double lift = haul.Hands.LiftKg;
            bool heavy = lift > 0 && heft.Kg > lift;
            var helper = heavy && heft.Kg <= lift * haul.Hands.HelperFactor ? Companion(world, npc, shop, drive, rule, nowMs) : null;
            if (!heavy || helper is not null && car.Seats is not 1)
            {
                double cost = minutes / 60.0 * (perHour + (helper is null ? 0 : PerHour(world, rule, helper)));
                if (cost < fee) return new Choice(Way.Car, minutes, fee, cost, helper?.Id.Value); // na chuva, o carro antes da caminhada
            }
        }

        return walk ?? new Choice(Way.Delivery, 0, fee, 0); // a pé na chuva, sem carro: a ida espera estiar (Begin), até WaitHours
    }

    private static double PerHour(WorldState world, HomeHaulChoice rule, Npc who) => Math.Max(rule.IdleCoinsPerHour, CareerWork.WagePerHourOf(world, who) ?? 0);

    /// <summary>#503: quem da casa pode ir junto erguer a peça: com idade, sem outro dono no corpo, não poupado pela gestação. De preferência quem pode sair agora (<see cref="FreeToGo"/>); senão o primeiro
    /// (a ida espera ele poder, até <c>WaitHours</c>). Nulo sem ninguém: a peça vai pela entrega.</summary>
    private static Npc? Companion(WorldState world, Npc npc, Workplace shop, long goMs, HomeHaulChoice rule, long nowMs)
    {
        if (npc.Household is not { } hid || world.FindHousehold(hid) is not { } household) return null;
        Npc? first = null;
        foreach (var id in household.Members.OrderBy(m => m.Value))
        {
            if (world.FindNpc(id) is not { } o || !Adult(world, o, npc, nowMs)) continue;
            if (FreeToGo(world, o, goMs, rule, shop, nowMs)) return o;
            first ??= o;
        }

        return first;
    }

    private static bool Adult(WorldState world, Npc o, Npc npc, long nowMs) =>
        o.Id != npc.Id && o.IsAlive && o.ControllerId is null && o.AgeYears(world.CurrentDate) >= HomeFreight.HelperMinAge && !PregnancyBody.Spared(world, o, nowMs);

    /// <summary>#503: o ajudante pode sair agora: em casa, sem ida nem visita, de pé, sem necessidade crítica e com a volta antes do próximo compromisso dele (as mesmas guardas de quem dirige).</summary>
    private static bool FreeToGo(WorldState world, Npc o, long goMs, HomeHaulChoice rule, Workplace shop, long nowMs) =>
        CriticalNeeds.AtHomeNow(world, o) && !CareerWork.IsAway(world, o) && !Visits.Holds(world, o) && !IsAway(o) && !Fainting.Holds(o) && !ObjectUsage.HasCriticalNeed(world, o, nowMs)
        && ShopTrip.Plan(world, o, goMs, rule.StayMin * 2, rule.StayMin, nowMs, shop.LocationType.Id) is not null;

    private static long? DriveMs(WorldState world, Building home, Workplace shop, HomeVehicle car)
    {
        if (HomeFreight.FrontOf(world, home) is not { } front) return null;
        var park = HomeFreight.ShopFront(world, shop).Park;
        long cells = Math.Max(Math.Abs(front.Park.X - park.X), Math.Abs(front.Park.Y - park.Y));
        int foot = DailyCar.RulesOf(world) is null ? 0 : Math.Max(Math.Abs(front.Park.X - front.Front.X), Math.Abs(front.Park.Y - front.Front.Y)) + 1; // #296: da porta ao carro na vaga, a pé
        return (long)(cells * 1.6 * world.Players.CellM / car.Mps * 1000) + 8000 // a mesma estimativa do "dirigir" do jogador
            + (long)(foot * world.Players.CellM / Math.Max(0.3, world.Players.WalkMps) * 1000);
    }

    /// <summary>Quem da casa de <paramref name="npc"/> trabalha no posto da loja (cargo no local, na equipe dela) e ninguém conduz: leva a peça pequena na volta do turno.</summary>
    private static Npc? WorkerFor(WorldState world, Npc npc, Workplace shop)
    {
        if (npc.Household is not { } hid || world.FindHousehold(hid) is not { } household) return null;
        foreach (var id in household.Members.OrderBy(m => m.Value))
            if (world.FindNpc(id) is { IsAlive: true, ControllerId: null } member && shop.Employees.Contains(member.Id) && CareerWork.OnSiteOf(world, member) is { } site && site.Job.Employer == shop.Id.Value)
                return member;
        return null;
    }

    // ---------------- o despacho ----------------

    /// <summary>O pedido do plano pronto na loja: pela escolha, sai para buscá-lo (verdadeiro se saiu ou pediu a entrega), deixa para quem trabalha na loja ou, sem dar para ir agora, espera até
    /// <c>WaitHours</c> e então pede a entrega. Sem <c>choice</c> no dado, a entrega de sempre.</summary>
    public static bool Dispatch(WorldState world, TickContext ctx, Npc npc, Building home, Parcel parcel, long nowMs)
    {
        if (parcel.Where != "shop" || parcel.ReadyAtMs > nowMs || parcel.Fetcher is not null) return false;
        if (parcel.ShutMs is { } shut) // #1418: a rua estava fechada e faltou o dinheiro da entrega: espera o dinheiro, a rua abrir ou o dia seguinte
        {
            if (HomeCommands.Apply(world, ctx, npc, home.Id.Value, $"deliver:{parcel.Seq}") is { IsSuccess: true }) return true;
            long day = world.Calendar.HoursPerDay * (long)WorldMillis.PerHour;
            if (shut / day == nowMs / day && !StreetOpen(world, npc, home)) return false;
            HomeFreight.Update(world, home, parcel, parcel = parcel with { ShutMs = null });
        }

        if (ChoiceOf(world) is { } rule)
        {
            if (parcel.SinceMs == 0) { HomeFreight.Update(world, home, parcel, parcel = parcel with { SinceMs = nowMs }); }
            var choice = Choose(world, npc, home, parcel, nowMs);
            if (choice.Way == Way.Worker) return false; // o colega da loja leva na volta do turno
            if (choice.Way is Way.Hands or Way.Car)
            {
                if (Begin(world, ctx, npc, home, parcel, choice.Way, choice.Helper, rule, nowMs)) return true;
                if (nowMs - Math.Max(parcel.SinceMs, parcel.ReadyAtMs) < rule.WaitHours * WorldMillis.PerHour) return false; // agora não dá (a loja fechada, o turno): olha de novo depois
            }
        }

        return HomeCommands.Apply(world, ctx, npc, home.Id.Value, $"deliver:{parcel.Seq}") is { IsSuccess: true };
    }

    /// <summary>#1418: da casa se chega à loja agora, a pé e de carro, com os carros que estão parados?</summary>
    private static bool StreetOpen(WorldState world, Npc npc, Building home)
    {
        if (world.ObjectCatalog?.Home is not { } catalog || HomeCommands.Shop(world, catalog) is not { } shop || HomeFreight.FrontOf(world, home) is not { } front
            || HomeFreight.ShopBuilding(world, shop) is not { } building || PlayerGround.DoorOf(building) is not { } door) return false;
        PlayerGround.Spot? At(CellCoord c) => PlayerGround.At(world, c);
        var bay = DailyCar.BayAt(world, home, shop) ?? HomeFreight.ShopFront(world, shop).Park;
        return PlayerWalk.Route(world, npc, 0, front.Front, door.Doorstep, At, blocked: null) is not null
            && PlayerWalk.Route(world, npc, 0, front.Park, bay, At, DailyCar.Parked(world, home, front.Park, tight: true)) is not null;
    }

    /// <summary>Sai de casa para a loja: a pé até a soleira dela, ou de carro até a vaga em frente. As guardas comuns da ida (<see cref="ShopTrip.Plan"/>: acordado, a loja aberta na chegada, a volta antes
    /// do próximo compromisso, a refeição da casa primeiro). Falso se não deu para sair agora.</summary>
    private static bool Begin(WorldState world, TickContext ctx, Npc npc, Building home, Parcel parcel, Way way, long? helperId, HomeHaulChoice rule, long nowMs)
    {
        if (npc.ControllerId is not null || world.ObjectCatalog?.Home is not { Haul: { } haul } catalog || HomeCommands.Shop(world, catalog) is not { } shop || HomeFreight.FrontOf(world, home) is not { } front) return false;
        if (ObjectUsage.HasCriticalNeed(world, npc, nowMs) || Fainting.Holds(npc)) return false; // com sede, fome ou bexiga no limite (ou no chão), o móvel espera: primeiro o corpo
        if (PregnancyBody.Spared(world, npc, nowMs)) return false; // a gestante poupada dos afazeres não carrega móvel: fica para quem mais da casa olhar o pedido
        if (way == Way.Hands && Wet(world, npc)) return false; // ninguém leva o tapete a pé na chuva (nem volta com o agasalho encharcado): espera estiar; de carro, vai
        if (HomeFreight.ShopBuilding(world, shop) is not { } shopBuilding || PlayerGround.DoorOf(shopBuilding) is not { } shopDoor) return false;
        var car = Vehicles.Of(haul, home);
        long goMs = way == Way.Car && car is not null ? DriveMs(world, home, shop, car) ?? 0 : ShopTrip.WalkMs(world, npc, shop, rule.WalkMaxMin);
        if (ShopTrip.Plan(world, npc, goMs, rule.StayMin * (way == Way.Car ? 2 : 1), rule.StayMin, nowMs, shop.LocationType.Id) is not { } plan) return false;
        if (HomePlan.MealAtHand(world, npc, plan.BackMs)) return false; // o móvel não é urgente: quem voltaria com a refeição da casa já na mesa vai depois dela
        if (way == Way.Car && (DailyCar.Out(world, home) is not null || !DailyCar.ByBay(world, home))) return false; // o carro não está em frente de casa (#296: ou saiu com alguém)
        Npc? companion = null;
        if (helperId is { } helper) // #503: a peça pesada: quem ajuda a erguer precisa poder sair agora também; senão a ida espera
        {
            if (world.FindNpc(new NpcId(helper)) is not { } c || !Adult(world, c, npc, nowMs) || !FreeToGo(world, c, goMs, rule, shop, nowMs) || HomePlan.MealAtHand(world, c, plan.BackMs)) return false;
            companion = c;
        }

        if (way == Way.Car) DailyCar.ToBay(world, home);
        HomeFreight.Update(world, home, parcel, parcel with { Fetcher = npc.Id.Value });
        Wardrobe.Outing(world, npc, nowMs, shopDoor.Doorstep); // a roupa de sair (no frio, o agasalho), como para o mercado
        CareerWork.LeaveHome(world, ctx, npc, nowMs); // sai pela porta: a soleira, o barulho da porta
        bool boards = way == Way.Car && DailyCar.RulesOf(world) is not null; // #296: de carro, primeiro a pé da porta até ele; sem o bloco, já dentro dele, como antes
        var target = boards ? DailyCar.Beside(world, home, front) : way == Way.Car ? HomeFreight.ShopFront(world, shop).Park : shopDoor.Doorstep;
        string phase = boards ? Board : way == Way.Car ? DriveGo : Go;
        if (way == Way.Car) npc.MoveTo(boards && PlayerGround.DoorOf(home) is { } exit ? exit.Door : front.Park, ctx.CurrentTick);
        Hold(world, ctx, npc, new BodyTask(way == Way.Car && !boards ? HomeFreight.DriveAction : WalkAction, nowMs, nowMs + goMs + rule.StayMin * MinuteMs)
        {
            Use = phase,
            Building = home.Id.Value,
            Units = parcel.Seq,
            CellX = target.X,
            CellY = target.Y,
            LastMs = nowMs,
            Partner = companion?.Id.Value ?? 0,
        });
        if (companion is not null) // #503: vai junto, de verdade: sai pela porta, entra no carro e fica fora da rotina até a volta
        {
            Wardrobe.Outing(world, companion, nowMs, shopDoor.Doorstep);
            CareerWork.LeaveHome(world, ctx, companion, nowMs);
            companion.MoveTo(npc.CurrentLocation, ctx.CurrentTick);
            companion.SetBodyTask(new BodyTask(RideAction, nowMs, npc.BodyTask!.UntilMs) { Use = phase, Building = home.Id.Value, Units = parcel.Seq, CellX = target.X, CellY = target.Y, LastMs = nowMs, Partner = npc.Id.Value });
        }

        if (way == Way.Car && car is not null && npc.Household is { } burns) Vehicles.Burn(world, home, burns.Value, 2 * goMs / 1000.0 * car.Mps); // ida e volta
        if (way == Way.Car && !boards) Noise.Outside(world, ctx, home, front.Park, npc.Id.Value, Noise.EventCar, nowMs); // #283: o motor do carro na frente da casa
        return true;
    }

    /// <summary>Quem trabalha na loja larga o turno: com o pedido pequeno da casa pronto ali, sai pela porta da loja com ele nas mãos (o mesmo <c>fetch</c>) e vai para casa a pé, mais devagar.</summary>
    public static void AfterShift(WorldState world, TickContext ctx, Npc npc, long employer, long nowMs)
    {
        if (npc.ControllerId is not null || !npc.IsAlive || world.IsHeld(npc.Id) || ChoiceOf(world) is null || world.ObjectCatalog?.Home is not { } catalog || HomeCommands.Shop(world, catalog) is not { } shop || shop.Id.Value != employer
            || HomeLife.HomeOf(world, npc) is not { Edit.Parcels.Count: > 0 } home || HomeFreight.ShopBuilding(world, shop) is not { } shopBuilding || PlayerGround.DoorOf(shopBuilding) is not { } shopDoor
            || HomeFreight.FrontOf(world, home) is not { } front) return;
        Parcel? pick = null;
        foreach (var p in home.Edit!.Parcels)
            if (p.Buyer is not null && p.Where == "shop" && p.Fetcher is null && p.ReadyAtMs <= nowMs && Choose(world, npc, home, p, nowMs).Way == Way.Worker && (pick is null || p.Seq < pick.Seq)) pick = p;
        if (pick is null || Wet(world, npc) || PregnancyBody.Spared(world, npc, nowMs)) return; // na chuva, a peça fica na loja (a casa ainda pode buscar de carro ou pedir a entrega)
        var pose = PlayerGround.PoseOf(world, npc);
        bool atPost = npc.CurrentLocation == shop.Location || PlayerGround.InsideBuilding(world, npc) == shopBuilding.Id.Value
            || Math.Max(Math.Abs(pose.X - shopDoor.Doorstep.X), Math.Abs(pose.Y - shopDoor.Doorstep.Y)) <= HomeFreight.ReachCells(world, HomeFreight.HaulOf(world)!);
        if (!atPost) return; // já saiu do posto: a peça espera o próximo turno
        if (npc.Interior is not null) npc.ExitBuilding();
        npc.SetFine(null);
        npc.MoveTo(shopDoor.Doorstep, ctx.CurrentTick); // sai pela porta da loja
        if (HomeCommands.Apply(world, ctx, npc, home.Id.Value, $"fetch:{pick.Seq}") is not { IsSuccess: true }) return;
        if (HomeFreight.Find(home, pick.Seq) is { } held) HomeFreight.Update(world, home, held, held with { Fetcher = npc.Id.Value });
        npc.SetCurrentActionAtMs(ActionType.Idle, nowMs);
        Hold(world, ctx, npc, new BodyTask(WalkAction, nowMs, nowMs + 30 * MinuteMs) { Use = Back, Building = home.Id.Value, Units = pick.Seq, CellX = front.Front.X, CellY = front.Front.Y, LastMs = nowMs });
    }

    /// <summary>Chove ou neva onde a pessoa está (o tempo do lugar, <see cref="WeatherNow"/>).</summary>
    private static bool Wet(WorldState world, Npc npc) => WeatherNow.RowAt(world, npc.CurrentLocation) is { Kind: not Precipitation.None };

    // ---------------- o passo ----------------

    private static void Hold(WorldState world, TickContext ctx, Npc npc, BodyTask task)
    {
        npc.SetBodyTask(task with { Cmps = null, Boom = null });
        long foot = CellMs(world, npc, task);
        ctx.ScheduleEventAtMs(world.CurrentDate.TotalMilliseconds + (task.Action == WalkAction ? HighSpeed.FirstHopMs(world, npc, foot) : foot), BodyTaskSystem.SystemName, $"{npc.Id.Value}|{task.StartedAtMs}|{EventKind}");
    }

    /// <summary>Quanto leva uma célula: o passo do corpo (mais devagar com o móvel nas mãos, <see cref="HomeFreight.LoadFactor"/>) ou o carro.</summary>
    private static long CellMs(WorldState world, Npc npc, BodyTask task)
    {
        double cell = Math.Max(0.1, world.Players.CellM);
        if (task.Action == HomeFreight.DriveAction && HomeFreight.HaulOf(world) is { } haul && Vehicles.Of(haul, world.FindBuilding(new BuildingId(task.Building))) is { } car) return Math.Max(100, (long)(cell / car.Mps * 1000));
        return Math.Max(200, (long)(cell / Math.Max(0.3, world.Players.WalkMps) * HomeFreight.LoadFactor(world, npc) * 1000));
    }

    /// <summary>O evento do passo: anda o trecho da rota do chão que cabe no tempo desde o último passo; chegando, a fase seguinte. Evento de outra ida (a tarefa mudou) sai sem efeito.</summary>
    public static void Step(WorldState world, TickContext ctx, Npc npc, long startedAtMs)
    {
        if (npc.BodyTask is not { } task || task.StartedAtMs != startedAtMs || !IsAway(npc) || world.FindBuilding(new BuildingId(task.Building)) is not { } home) return;
        long now = world.CurrentDate.TotalMilliseconds;
        int seq = (int)task.Units;
        long partner = task.Partner;
        if (npc.ControllerId is not null) { Release(world, ctx, npc, partner); Drop(world, npc, home, seq); return; } // o jogador assumiu o corpo: a carga fica com ele, o resto é dele
        var goal = new CellCoord(task.CellX, task.CellY);
        var from = npc.CurrentLocation;
        if (InCar(task) && task.Action == HomeFreight.DriveAction && CarTraffic.Yields(world, npc, home, now)) // #1433: um carro passa ali na frente
        {
            Hold(world, ctx, npc, task with { LastMs = now, UntilMs = Math.Max(task.UntilMs, now + MinuteMs) });
            return;
        }

        var hopped = HighSpeed.Hop(world, ctx, npc, goal, task.LastMs, CellMs(world, npc, task));
        if (!npc.IsAlive) { Release(world, ctx, npc, partner); Drop(world, npc, home, seq); return; } // #1397: caiu correndo
        if (hopped.Lost) // #1361: não há caminho: a ida acaba onde ele está
        {
            Cut(world, ctx, npc);
            if (HomeFreight.Find(home, seq) is { Where: "shop" } left && HomeCommands.Apply(world, ctx, npc, home.Id.Value, $"deliver:{seq}") is not { IsSuccess: true }) // #1418: com a rua fechada, a loja entrega
                HomeFreight.Update(world, home, left, left with { ShutMs = now }); // sem como pagar, a casa desiste por hoje (Dispatch)
            npc.Step(now, 0, now);
            return;
        }

        bool arrived = hopped.Arrived && (task.Use != Board || npc.CurrentLocation == from); // #296: quem chega ao lado do carro ainda é visto ali antes de entrar
        Ride(world, ctx, npc, partner, task, now);
        if (!arrived)
        {
            npc.SetBodyTask(task with { LastMs = now, UntilMs = Math.Max(task.UntilMs, now + MinuteMs), Cmps = hopped.Cmps, Boom = hopped.Cmps is null ? null : npc.BodyTask?.Boom }); // a tarefa vale enquanto anda
            ctx.ScheduleEventAtMs(now + hopped.NextMs, BodyTaskSystem.SystemName, $"{npc.Id.Value}|{task.StartedAtMs}|{EventKind}");
            return;
        }

        var front = HomeFreight.FrontOf(world, home);
        switch (task.Use)
        {
            case Go:
                AtCounter(world, npc);
                if (HomeCommands.Apply(world, ctx, npc, home.Id.Value, $"fetch:{seq}") is not { IsSuccess: true }) Counter(world, ctx, npc, home, seq); // sem levar (a loja fechou, não coube): pede a entrega no balcão
                if (front is null) { Finish(world, ctx, npc, home, seq, partner); return; }
                Hold(world, ctx, npc, task with { Use = Back, CellX = front.Value.Front.X, CellY = front.Value.Front.Y, LastMs = now, UntilMs = Math.Max(task.UntilMs, now + MinuteMs) });
                return;
            case Board: // #296: ao lado do carro: entra e sai da vaga; se alguém o levou enquanto ela andava, volta para dentro e o pedido espera
                if (front is not { } park || world.ObjectCatalog?.Home is not { } goods || HomeCommands.Shop(world, goods) is not { } store || DailyCar.Out(world, home) is not null
                    || HomeFreight.CarCell(world, home) != park.Park || HomeFreight.DriverOf(world, home) is not null)
                {
                    Finish(world, ctx, npc, home, seq, partner);
                    return;
                }

                var bay = DailyCar.BayAt(world, home, store) ?? HomeFreight.ShopFront(world, store).Park;
                npc.MoveTo(park.Park, ctx.CurrentTick);
                Noise.Outside(world, ctx, home, park.Park, npc.Id.Value, Noise.EventCar, now); // #283: o motor do carro na frente da casa
                Hold(world, ctx, npc, task with { Action = HomeFreight.DriveAction, Use = DriveGo, CellX = bay.X, CellY = bay.Y, LastMs = now, UntilMs = Math.Max(task.UntilMs, now + MinuteMs) });
                Ride(world, ctx, npc, partner, npc.BodyTask!, now);
                return;
            case Alight: // #296: do carro à porta
                Finish(world, ctx, npc, home, seq, partner);
                return;
            case DriveGo:
                if (home.Edit is { } edit) { edit.Car = CarBays.SpotAt(world, home, npc.CurrentLocation); world.CarsStray = null; edit.Touch(); world.TouchBuildings(); } // estaciona na vaga da loja
                AtCounter(world, npc);
                if (HomeCommands.Apply(world, ctx, npc, home.Id.Value, $"load:{seq}") is not { IsSuccess: true } && HomeCommands.Apply(world, ctx, npc, home.Id.Value, $"loadhelp:{seq}") is not { IsSuccess: true })
                    Counter(world, ctx, npc, home, seq); // #503: a peça pesada vai ao porta-malas com quem veio junto (ou o vendedor)
                if (front is null) { Finish(world, ctx, npc, home, seq, partner); return; }
                Hold(world, ctx, npc, task with { Use = DriveBack, CellX = front.Value.Park.X, CellY = front.Value.Park.Y, LastMs = now, UntilMs = Math.Max(task.UntilMs, now + MinuteMs) });
                Ride(world, ctx, npc, partner, npc.BodyTask!, now);
                return;
            case DriveBack:
                if (home.Edit is { } parked) { parked.Car = npc.CurrentLocation == goal ? null : CarBays.SpotAt(world, home, npc.CurrentLocation); world.CarsStray = null; parked.Touch(); world.TouchBuildings(); } // de volta à vaga de casa
                Noise.Outside(world, ctx, home, goal, npc.Id.Value, Noise.EventCar, now);
                npc.SetBodyTask(null); // o corpo desce do carro: descarregar pede o corpo livre
                if (HomeCommands.Apply(world, ctx, npc, home.Id.Value, $"unload:{seq}") is not { IsSuccess: true }) HomeCommands.Apply(world, ctx, npc, home.Id.Value, $"unloadhelp:{seq}"); // #503: a dois
                if (DailyCar.RulesOf(world) is null || PlayerGround.DoorOf(home) is not { } door || !npc.IsAlive) { Finish(world, ctx, npc, home, seq, partner); return; }
                Hold(world, ctx, npc, task with { Action = WalkAction, Use = Alight, CellX = door.Door.X, CellY = door.Door.Y, LastMs = now, UntilMs = Math.Max(task.UntilMs, now + MinuteMs) }); // #296: a pé até a porta
                Ride(world, ctx, npc, partner, npc.BodyTask!, now);
                return;
            default: // Back: a soleira de casa
                HomeCommands.Apply(world, ctx, npc, home.Id.Value, $"drop:{seq}");
                Finish(world, ctx, npc, home, seq, partner);
                return;
        }
    }

    private static void AtCounter(WorldState world, Npc npc)
    {
        if (world.ObjectCatalog?.Home is { } catalog && HomeCommands.Shop(world, catalog) is { } shop) WorkTalk.AtCounter(world, npc, shop, world.CurrentDate.TotalMilliseconds); // #357: o freguês e quem atende trocam umas palavras
    }

    /// <summary>Na loja sem poder levar: pede a entrega ali mesmo (a mesma taxa) e volta para casa de mãos vazias.</summary>
    private static void Counter(WorldState world, TickContext ctx, Npc npc, Building home, int seq)
    {
        if (HomeFreight.Find(home, seq) is { Where: "shop" } p) HomeFreight.Update(world, home, p, p with { Fetcher = null });
        HomeCommands.Apply(world, ctx, npc, home.Id.Value, $"deliver:{seq}");
    }

    /// <summary>Chegou em casa: o pedido sai da marca da ida, o corpo entra pela porta e põe a peça no lugar (o mesmo <c>autoplace</c> do plano).</summary>
    private static void Finish(WorldState world, TickContext ctx, Npc npc, Building home, int seq, long partner)
    {
        Release(world, ctx, npc, partner);
        Drop(world, npc, home, seq);
        ShopTrip.Return(world, ctx, npc);
        HomePlan.PlaceNow(world, ctx, npc, world.CurrentDate.TotalMilliseconds);
    }

    /// <summary>#503: o pedido que ficou no porta-malas com o carro em casa (quem ia ajudar a tirar se perdeu na ida): quem olha os pedidos sai até o carro, descarrega (sozinho se ergue; senão com quem da casa
    /// está em casa) e entra de novo. Sem como erguer agora, nem sai: espera alguém da casa chegar.</summary>
    internal static bool UnloadAtHome(WorldState world, TickContext ctx, Npc npc, Building home, int seq)
    {
        if (npc.ControllerId is not null || npc.BodyTask is { Auto: false } || !CriticalNeeds.AtHomeNow(world, npc) || HomeFreight.HaulOf(world) is not { } haul || HomeFreight.Find(home, seq) is not { Where: "car" } parcel
            || HomeFreight.FrontOf(world, home) is not { } front || DailyCar.Out(world, home) is not null || !DailyCar.ByBay(world, home) || HomeFreight.DriverOf(world, home) is not null) return false;
        long nowMs = world.CurrentDate.TotalMilliseconds;
        bool alone = haul.Hands.LiftKg <= 0 || (haul.HeftOf(parcel.Id)?.Kg ?? 0) <= haul.Hands.LiftKg;
        if (!alone && (world.FindHousehold(npc.Household!.Value) is not { } household
            || !household.Members.Any(m => world.FindNpc(m) is { } o && Adult(world, o, npc, nowMs) && CriticalNeeds.AtHomeNow(world, o) && o.CurrentAction != ActionType.Sleep))) return false;
        if (ObjectUsage.Active(npc)) ObjectUsage.Stop(world, ctx, npc); // larga o passatempo, como quem é chamado
        DailyCar.ToBay(world, home);
        CareerWork.LeaveHome(world, ctx, npc, nowMs);
        npc.MoveTo(front.Park, ctx.CurrentTick);
        bool done = HomeCommands.Apply(world, ctx, npc, home.Id.Value, $"{(alone ? "unload" : "unloadhelp")}:{seq}") is { IsSuccess: true };
        ShopTrip.Return(world, ctx, npc);
        return done;
    }

    /// <summary>#503: a carona anda com o carro (a mesma célula de quem dirige) e diz a fase; a que o jogador assumiu sai da ida onde está.</summary>
    private static void Ride(WorldState world, TickContext ctx, Npc driver, long partner, BodyTask task, long nowMs)
    {
        if (world.FindNpc(new NpcId(partner)) is not { } c || c.BodyTask is not { Action: RideAction } ride || ride.Partner != driver.Id.Value) return;
        if (c.ControllerId is not null || !c.IsAlive) { c.SetBodyTask(null); return; }
        if (c.CurrentLocation != driver.CurrentLocation) c.MoveTo(driver.CurrentLocation, ctx.CurrentTick);
        c.SetBodyTask(ride with { Use = task.Use, CellX = task.CellX, CellY = task.CellY, LastMs = nowMs, UntilMs = Math.Max(ride.UntilMs, task.UntilMs) });
    }

    /// <summary>#503: a ida acabou: a carona desce do carro e entra em casa (ou, se a ida parou no caminho, volta à rotina de onde está).</summary>
    private static void Release(WorldState world, TickContext ctx, Npc driver, long partner)
    {
        if (world.FindNpc(new NpcId(partner)) is not { } c || c.BodyTask is not { Action: RideAction } ride || ride.Partner != driver.Id.Value) return;
        c.SetBodyTask(null);
        if (c.ControllerId is null && c.CurrentLocation == driver.CurrentLocation) ShopTrip.Return(world, ctx, c);
    }

    /// <summary>#1264: pega no meio da busca do móvel: a carona volta à vida dela, o pedido volta a esperar e o carro que ficou na rua volta à vaga (#296).</summary>
    internal static void Cut(WorldState world, TickContext ctx, Npc npc)
    {
        if (!IsAway(npc) || npc.BodyTask is not { } task) return;
        if (task.Action == RideAction) { npc.SetBodyTask(null); return; } // só ia junto
        if (world.FindBuilding(new BuildingId(task.Building)) is not { } home) { npc.SetBodyTask(null); return; }
        Release(world, ctx, npc, task.Partner);
        Drop(world, npc, home, (int)task.Units);
        if (task.Action != HomeFreight.DriveAction || home.Edit is not { Car: not null } edit) return;
        edit.Car = null;
        world.CarsStray = null;
        edit.Touch();
        world.TouchBuildings();
    }

    private static void Drop(WorldState world, Npc npc, Building home, int seq)
    {
        if (npc.BodyTask is not null && IsAway(npc)) npc.SetBodyTask(null);
        if (HomeFreight.Find(home, seq) is { Fetcher: not null } p) HomeFreight.Update(world, home, p, p with { Fetcher = null });
    }

    /// <summary>O pedido marcado com quem foi buscá-lo, mas ninguém está mais na ida (o evento se perdeu: morreu, mudou de casa, o jogador assumiu): a marca sai e o pedido volta a esperar.</summary>
    internal static void Heal(WorldState world, Building home, Parcel parcel)
    {
        if (parcel.Fetcher is not { } fetcher) return;
        if (world.FindNpc(new NpcId(fetcher)) is { IsAlive: true } who && IsAway(who) && who.BodyTask!.Units == parcel.Seq) return;
        HomeFreight.Update(world, home, parcel, parcel with { Fetcher = null });
    }
}
