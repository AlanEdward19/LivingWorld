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

    /// <summary>O sufixo do evento do passo (<see cref="BodyTaskSystem"/>).</summary>
    public const string EventKind = "pw";

    private const string Go = "go", Back = "back", DriveGo = "drive-go", DriveBack = "drive-back";
    private const long MinuteMs = 60_000L;

    /// <summary>Como o pedido vem: a entrega, nas mãos, de carro ou com o morador que trabalha na loja (na volta do turno).</summary>
    public enum Way { Delivery, Hands, Car, Worker }

    /// <summary>A escolha e a conta dela: os minutos da ida própria, a taxa da entrega e o quanto o tempo de quem vai custa (moedas).</summary>
    public readonly record struct Choice(Way Way, double Minutes, long Fee, double TimeCost);

    /// <summary>O que o balão diz de quem busca o móvel ("Buscar Tapete na loja", "Levar Tapete para casa") e para onde o corpo anda (em células); nulo fora da ida.</summary>
    public static (string Label, double Fx, double Fy)? ViewOf(WorldState world, BodyTask task)
    {
        if (task is not ({ Action: WalkAction } or { Action: HomeFreight.DriveAction, Use: DriveGo or DriveBack }) || world.FindBuilding(new BuildingId(task.Building)) is not { } home
            || HomeFreight.Find(home, (int)task.Units) is not { } parcel || world.ObjectCatalog is not { } catalog) return null;
        string name = HomeFreight.Name(catalog, parcel.Id);
        return (task.Use is Go or DriveGo ? $"Buscar {name} na loja" : $"Levar {name} para casa", task.CellX + 0.5, task.CellY + 0.5);
    }

    /// <summary>A pessoa está buscando um móvel (a caminho da loja, nela, ou voltando com ele): fora de casa e fora da rotina, mas no mapa (o corpo anda e é visto, como na visita de vizinho). Lê só a tarefa do corpo.</summary>
    public static bool IsAway(Npc npc) => npc.BodyTask is { Action: WalkAction } or { Action: HomeFreight.DriveAction, Use: DriveGo or DriveBack };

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

        if (HomeFreight.VehicleOf(haul) is { } car && heft.Kg <= car.TrunkKg && heft.Liters <= car.TrunkLiters && DriveMs(world, home, shop, car) is { } drive)
        {
            double minutes = 2 * drive / (double)MinuteMs + 2 * rule.StayMin; // ida, volta, o balcão e pôr/tirar do porta-malas
            double cost = minutes / 60.0 * perHour;
            if (cost < fee) return new Choice(Way.Car, minutes, fee, cost); // na chuva, o carro antes da caminhada
        }

        return walk ?? new Choice(Way.Delivery, 0, fee, 0); // a pé na chuva, sem carro: a ida espera estiar (Begin), até WaitHours
    }

    private static long? DriveMs(WorldState world, Building home, Workplace shop, HomeVehicle car)
    {
        if (HomeFreight.FrontOf(world, home) is not { } front) return null;
        var park = HomeFreight.ShopFront(world, shop).Park;
        long cells = Math.Max(Math.Abs(front.Park.X - park.X), Math.Abs(front.Park.Y - park.Y));
        return (long)(cells * 1.6 * world.Players.CellM / car.Mps * 1000) + 8000; // a mesma estimativa do "dirigir" do jogador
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
        if (ChoiceOf(world) is { } rule)
        {
            if (parcel.SinceMs == 0) { HomeFreight.Update(world, home, parcel, parcel = parcel with { SinceMs = nowMs }); }
            var choice = Choose(world, npc, home, parcel, nowMs);
            if (choice.Way == Way.Worker) return false; // o colega da loja leva na volta do turno
            if (choice.Way is Way.Hands or Way.Car)
            {
                if (Begin(world, ctx, npc, home, parcel, choice.Way, rule, nowMs)) return true;
                if (nowMs - Math.Max(parcel.SinceMs, parcel.ReadyAtMs) < rule.WaitHours * WorldMillis.PerHour) return false; // agora não dá (a loja fechada, o turno): olha de novo depois
            }
        }

        return HomeCommands.Apply(world, ctx, npc, home.Id.Value, $"deliver:{parcel.Seq}") is { IsSuccess: true };
    }

    /// <summary>Sai de casa para a loja: a pé até a soleira dela, ou de carro até a vaga em frente. As guardas comuns da ida (<see cref="ShopTrip.Plan"/>: acordado, a loja aberta na chegada, a volta antes
    /// do próximo compromisso, a refeição da casa primeiro). Falso se não deu para sair agora.</summary>
    private static bool Begin(WorldState world, TickContext ctx, Npc npc, Building home, Parcel parcel, Way way, HomeHaulChoice rule, long nowMs)
    {
        if (npc.ControllerId is not null || world.ObjectCatalog?.Home is not { Haul: { } haul } catalog || HomeCommands.Shop(world, catalog) is not { } shop || HomeFreight.FrontOf(world, home) is not { } front) return false;
        if (ObjectUsage.HasCriticalNeed(world, npc, nowMs) || Fainting.Holds(npc)) return false; // com sede, fome ou bexiga no limite (ou no chão), o móvel espera: primeiro o corpo
        if (PregnancyBody.Spared(world, npc, nowMs)) return false; // a gestante poupada dos afazeres não carrega móvel: fica para quem mais da casa olhar o pedido
        if (way == Way.Hands && Wet(world, npc)) return false; // ninguém leva o tapete a pé na chuva (nem volta com o agasalho encharcado): espera estiar; de carro, vai
        if (HomeFreight.ShopBuilding(world, shop) is not { } shopBuilding || PlayerGround.DoorOf(shopBuilding) is not { } shopDoor) return false;
        var car = HomeFreight.VehicleOf(haul);
        long goMs = way == Way.Car && car is not null ? DriveMs(world, home, shop, car) ?? 0 : ShopTrip.WalkMs(world, npc, shop, rule.WalkMaxMin);
        if (ShopTrip.Plan(world, npc, goMs, rule.StayMin * (way == Way.Car ? 2 : 1), rule.StayMin, nowMs, shop.LocationType.Id) is not { } plan) return false;
        if (HomePlan.MealAtHand(world, npc, plan.BackMs)) return false; // o móvel não é urgente: quem voltaria com a refeição da casa já na mesa vai depois dela
        if (way == Way.Car && HomeFreight.CarCell(world, home) != front.Park) return false; // o carro não está em frente de casa

        HomeFreight.Update(world, home, parcel, parcel with { Fetcher = npc.Id.Value });
        Wardrobe.Outing(world, npc, nowMs, shopDoor.Doorstep); // a roupa de sair (no frio, o agasalho), como para o mercado
        CareerWork.LeaveHome(world, ctx, npc, nowMs); // sai pela porta: a soleira, o barulho da porta
        var target = way == Way.Car ? HomeFreight.ShopFront(world, shop).Park : shopDoor.Doorstep;
        if (way == Way.Car) npc.MoveTo(front.Park, ctx.CurrentTick); // entra no carro, em frente à porta
        Hold(world, ctx, npc, new BodyTask(way == Way.Car ? HomeFreight.DriveAction : WalkAction, nowMs, nowMs + goMs + rule.StayMin * MinuteMs)
        {
            Use = way == Way.Car ? DriveGo : Go,
            Building = home.Id.Value,
            Units = parcel.Seq,
            CellX = target.X,
            CellY = target.Y,
            LastMs = nowMs,
        });
        if (way == Way.Car) Noise.Outside(world, ctx, home, front.Park, npc.Id.Value, Noise.EventCar, nowMs); // #283: o motor do carro na frente da casa
        return true;
    }

    /// <summary>Quem trabalha na loja larga o turno: com o pedido pequeno da casa pronto ali, sai pela porta da loja com ele nas mãos (o mesmo <c>fetch</c>) e vai para casa a pé, mais devagar.</summary>
    public static void AfterShift(WorldState world, TickContext ctx, Npc npc, long employer, long nowMs)
    {
        if (npc.ControllerId is not null || !npc.IsAlive || ChoiceOf(world) is null || world.ObjectCatalog?.Home is not { } catalog || HomeCommands.Shop(world, catalog) is not { } shop || shop.Id.Value != employer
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
        npc.SetBodyTask(task);
        ctx.ScheduleEventAtMs(world.CurrentDate.TotalMilliseconds + CellMs(world, npc, task), BodyTaskSystem.SystemName, $"{npc.Id.Value}|{task.StartedAtMs}|{EventKind}");
    }

    /// <summary>Quanto leva uma célula: o passo do corpo (mais devagar com o móvel nas mãos, <see cref="HomeFreight.LoadFactor"/>) ou o carro.</summary>
    private static long CellMs(WorldState world, Npc npc, BodyTask task)
    {
        double cell = Math.Max(0.1, world.Players.CellM);
        if (task.Action == HomeFreight.DriveAction && HomeFreight.HaulOf(world) is { } haul && HomeFreight.VehicleOf(haul) is { } car) return Math.Max(100, (long)(cell / car.Mps * 1000));
        return Math.Max(200, (long)(cell / Math.Max(0.3, world.Players.WalkMps) * HomeFreight.LoadFactor(world, npc) * 1000));
    }

    /// <summary>O evento do passo: anda o trecho da rota do chão que cabe no tempo desde o último passo; chegando, a fase seguinte. Evento de outra ida (a tarefa mudou) sai sem efeito.</summary>
    public static void Step(WorldState world, TickContext ctx, Npc npc, long startedAtMs)
    {
        if (npc.BodyTask is not { } task || task.StartedAtMs != startedAtMs || !IsAway(npc) || world.FindBuilding(new BuildingId(task.Building)) is not { } home) return;
        long now = world.CurrentDate.TotalMilliseconds;
        int seq = (int)task.Units;
        if (npc.ControllerId is not null) { Drop(world, npc, home, seq); return; } // o jogador assumiu o corpo: a carga fica com ele, o resto é dele
        var goal = new CellCoord(task.CellX, task.CellY);
        if (!Hop(world, ctx, npc, goal, task.LastMs, CellMs(world, npc, task)))
        {
            npc.SetBodyTask(task with { LastMs = now, UntilMs = Math.Max(task.UntilMs, now + MinuteMs) }); // a tarefa vale enquanto anda
            ctx.ScheduleEventAtMs(now + CellMs(world, npc, task), BodyTaskSystem.SystemName, $"{npc.Id.Value}|{task.StartedAtMs}|{EventKind}");
            return;
        }

        var front = HomeFreight.FrontOf(world, home);
        switch (task.Use)
        {
            case Go:
                AtCounter(world, npc);
                if (HomeCommands.Apply(world, ctx, npc, home.Id.Value, $"fetch:{seq}") is not { IsSuccess: true }) Counter(world, ctx, npc, home, seq); // sem levar (a loja fechou, não coube): pede a entrega no balcão
                if (front is null) { Finish(world, ctx, npc, home, seq); return; }
                Hold(world, ctx, npc, task with { Use = Back, CellX = front.Value.Front.X, CellY = front.Value.Front.Y, LastMs = now, UntilMs = Math.Max(task.UntilMs, now + MinuteMs) });
                return;
            case DriveGo:
                if (home.Edit is { } edit) { edit.Car = new CarSpot(goal.X, goal.Y); edit.Touch(); world.TouchBuildings(); } // estaciona na vaga da loja
                AtCounter(world, npc);
                if (HomeCommands.Apply(world, ctx, npc, home.Id.Value, $"load:{seq}") is not { IsSuccess: true }) Counter(world, ctx, npc, home, seq);
                if (front is null) { Finish(world, ctx, npc, home, seq); return; }
                Hold(world, ctx, npc, task with { Use = DriveBack, CellX = front.Value.Park.X, CellY = front.Value.Park.Y, LastMs = now, UntilMs = Math.Max(task.UntilMs, now + MinuteMs) });
                return;
            case DriveBack:
                if (home.Edit is { } parked) { parked.Car = null; parked.Touch(); world.TouchBuildings(); } // de volta à vaga de casa
                Noise.Outside(world, ctx, home, goal, npc.Id.Value, Noise.EventCar, now);
                npc.SetBodyTask(null); // o corpo desce do carro: descarregar pede o corpo livre
                HomeCommands.Apply(world, ctx, npc, home.Id.Value, $"unload:{seq}");
                Finish(world, ctx, npc, home, seq);
                return;
            default: // Back: a soleira de casa
                HomeCommands.Apply(world, ctx, npc, home.Id.Value, $"drop:{seq}");
                Finish(world, ctx, npc, home, seq);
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

    /// <summary>A trilha da rota do chão até <paramref name="goal"/> que cabe no tempo desde <paramref name="sinceMs"/>, uma célula a cada <paramref name="cellMs"/>, ao menos uma; sem rota, chega (nunca
    /// fica preso). Verdadeiro ao chegar. A mesma caminhada da visita de vizinho (#272).</summary>
    private static bool Hop(WorldState world, TickContext ctx, Npc npc, CellCoord goal, long sinceMs, long cellMs)
    {
        var here = npc.CurrentLocation;
        if (here == goal) return true;
        var route = PlayerWalk.Route(world, npc, 0, here, goal, c => PlayerGround.At(world, c));
        if (route is not { Count: > 0 }) { npc.MoveTo(goal, ctx.CurrentTick); return true; }
        long cells = Math.Clamp((world.CurrentDate.TotalMilliseconds - sinceMs) / Math.Max(1, cellMs), 1, route.Count);
        npc.MoveTo(route[(int)cells - 1], ctx.CurrentTick);
        return cells == route.Count;
    }

    /// <summary>Chegou em casa: o pedido sai da marca da ida, o corpo entra pela porta e põe a peça no lugar (o mesmo <c>autoplace</c> do plano).</summary>
    private static void Finish(WorldState world, TickContext ctx, Npc npc, Building home, int seq)
    {
        Drop(world, npc, home, seq);
        ShopTrip.Return(world, ctx, npc);
        HomePlan.PlaceNow(world, ctx, npc, world.CurrentDate.TotalMilliseconds);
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
