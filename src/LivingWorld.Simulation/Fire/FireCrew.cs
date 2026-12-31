using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Fire;

/// <summary>#210: a gente diante do fogo: quem dorme acorda com a fumaça ou o grito, quem está dentro sai (e leva quem não anda), quem ouve
/// corre com balde, quem ficou se fere ou morre. Quem está nisso fica fora da rotina (<see cref="Fires.Holds"/>) até o fogo acabar.</summary>
internal static class FireCrew
{
    public const string Action = "fire", Fight = "fight", Flee = "flee", Arsonist = "arson";

    /// <summary>Quem não pode atender agora: na cadeia ou no asilo (#1338), preso noutra cena do corpo ou noutro incêndio, fora do mapa, sob ordem de um jogador.</summary>
    internal static bool Bound(WorldState world, Npc npc) => world.IsHeld(npc.Id) || Occupied(world, npc);

    /// <summary>O corpo não está livre para se mover agora, mesmo que a corte já não o segure (a cela que alguém abriu por causa do fogo).</summary>
    internal static bool Occupied(WorldState world, Npc npc) => npc.ControllerId is not null || Busy(world, npc);

    private static bool Busy(WorldState world, Npc npc) =>
        Fires.Holds(npc) || Fainting.Holds(npc) || CareerWork.IsAway(world, npc) || Visits.Holds(world, npc)
        || HomeHaulTrip.Holds(world, npc) || world.Crime?.CaptivityOf(npc.Id.Value) is not null || Pinned(world, npc);

    /// <summary>#1338: o corpo de um jogador que o deixou por conta própria, sem ordem em curso: foge do fogo como qualquer um. Os outros esperam a ordem.</summary>
    private static bool FleesAlone(WorldState world, Npc npc) =>
        npc.ControlledAction is null or ActionType.Idle && PlayerTasks.Of(world, npc) is null && !PlayerStance.Holds(world, npc)
        && (CriticalNeeds.FreeWillOn(world, npc) || BodyCare.IsOwn(npc) && BodyCare.OwnCareOn(world, npc));

    /// <summary>Trancado: o sequestrado no cativeiro, ou quem espera a corte ou cumpre pena na cadeia. Só sai se alguém abrir (<see cref="FireRescue"/>); quem está no
    /// asilo ou escondido sai com as próprias pernas.</summary>
    internal static bool Locked(WorldState world, Npc npc) =>
        world.Crime is { AnyHeld: true } crime && !FireRescue.Opened(world, npc.Id)
        && (crime.CaptivityOf(npc.Id.Value) is not null || crime.Court?.CustodyOf(npc.Id.Value) is { Kind: CustodyKind.Awaiting or CustodyKind.Sentence });

    /// <summary>Preso pelo poder de alguém ou no ar: o corpo não é dele para correr agora.</summary>
    internal static bool Pinned(WorldState world, Npc npc) => PowerCombat.IsHeld(world, npc) || PowerMobility.Aloft(world, npc);

    internal static void React(WorldState world, TickContext ctx, FireRules rules, ActiveFire fire, Building? building, FireCrowd crowd, WorldRng rng, long now)
    {
        double heat = fire.HeatPm / 1000.0;
        if (fire.NoticedMs == 0 && Noticed(world, rules, fire, building, crowd, heat)) fire.NoticedMs = now;

        List<CellCoord>? spots = null;
        List<CellCoord> Spots() => spots ??= SpotsAround(world, fire, building);

        if (building is not null) Evacuate(world, ctx, rules, fire, building, crowd, rng, Spots, now);
        Arrive(world, ctx, rules, fire, crowd, rng, now);
        if (fire.NoticedMs > 0 && rules.Brigade is { Station: not null } brigade) FireStation.Dispatch(world, ctx, rules, brigade, fire, crowd, Spots, now); // #748
        if (fire.NoticedMs > 0 && fire.Crew.Count < rules.MaxCrew) Muster(world, ctx, rules, fire, building, crowd, rng, Spots, now);
        if (fire.NoticedMs > 0 && building is not null) CallHome(world, ctx, rules, fire, building, crowd, Spots, now);
    }

    /// <summary>Alguém vê: quem está acordado lá dentro, quem passa na rua, e de dentro de outra casa só quem está perto.</summary>
    private static bool Noticed(WorldState world, FireRules rules, ActiveFire fire, Building? building, FireCrowd crowd, double heat)
    {
        double sight = rules.NoticeCells * (1 + 2 * heat);
        var box = Fires.BoxOf(world, fire);
        foreach (var body in crowd.Near(box, sight))
        {
            if (body.Npc.CurrentAction == ActionType.Sleep || Fainting.Holds(body.Npc)) continue;
            bool inside = building is not null && body.Inside == fire.Target;
            if (inside || Fires.Gap(box, (body.At.X, body.At.Y, body.At.X, body.At.Y)) <= (body.Inside is null ? sight : sight / 4)) return true;
        }

        return false;
    }

    // ---------------------------------------------------------------- quem está dentro

    /// <summary>Quem dorme no prédio e acorda neste passo, um sorteio por pessoa: a fumaça e o barulho do fogo, que crescem com o calor, e os gritos de quem já
    /// está acordado, que caem com a distância. A criança dorme mais fundo que o adulto.</summary>
    private static HashSet<long>? Woken(WorldState world, TickContext ctx, FireRules rules, ActiveFire fire, List<FireCrowd.Body> inside, FireCrowd crowd, WorldRng rng, double heat)
    {
        List<CellCoord>? voices = null;
        foreach (var body in inside)
            if (body.Npc.CurrentAction != ActionType.Sleep && body.Npc.ControllerId is null && Able(world, body.Npc) && !Locked(world, body.Npc)) (voices ??= []).Add(body.At);
        foreach (var npc in crowd.Held)
            if (npc.IsAlive && npc.BodyTask is { Action: Action } task && task.Units == fire.Id) (voices ??= []).Add(PlayerGround.PoseOf(world, npc));

        HashSet<long>? up = null;
        double smoke = Math.Min(1, rules.WakePerStep * (1 + 5 * heat));
        foreach (var body in inside)
        {
            if (body.Npc.CurrentAction != ActionType.Sleep || Fainting.Holds(body.Npc)) continue;
            double quiet = 1 - smoke;
            if (voices is not null)
            {
                double near = double.MaxValue;
                foreach (var voice in voices) near = Math.Min(near, Math.Max(Math.Abs(voice.X - body.At.X), Math.Abs(voice.Y - body.At.Y)));
                quiet *= 1 - rules.VoiceWake * Heard(rules, near);
            }

            double wakes = (1 - quiet) * (body.Npc.AgeYears(world.CurrentDate) < rules.ChildAge ? rules.ChildWake : 1);
            if (rng.NextDouble() >= wakes) continue;
            (up ??= []).Add(body.Npc.Id.Value);
        }

        return up;
    }

    /// <summary>Quanto do grito chega a <paramref name="cells"/> de distância: inteiro ao lado, nada além do alcance dele.</summary>
    private static double Heard(FireRules rules, double cells) => Math.Max(0, 1 - cells / (rules.ShoutCells + 1.0));

    private static void Evacuate(WorldState world, TickContext ctx, FireRules rules, ActiveFire fire, Building building, FireCrowd crowd, WorldRng rng, Func<List<CellCoord>> spots, long now)
    {
        List<FireCrowd.Body>? inside = null;
        foreach (var body in crowd.InsideOf(fire.Target))
            if (body.Npc.IsAlive) (inside ??= []).Add(body);
        if (inside is null) return;

        var up = Woken(world, ctx, rules, fire, inside, crowd, rng, fire.HeatPm / 1000.0);
        if (up is not null && fire.NoticedMs == 0) fire.NoticedMs = now;
        if (fire.NoticedMs > 0)
        {
            List<FireCrowd.Body> movers = [], left = [];
            foreach (var body in inside)
            {
                var npc = body.Npc;
                bool awake = npc.CurrentAction != ActionType.Sleep || up?.Contains(npc.Id.Value) == true;
                if (ChildCare.BearerOf(world, npc) is { } bearer && Bears(world, bearer, building.Id.Value)) continue; // no colo de quem está saindo
                if (npc.ControllerId is not null && (Locked(world, npc) || Fainting.Holds(npc) || awake && !Able(world, npc))) left.Add(body); // não sai sozinho: alguém o tira, ou não
                else if (npc.ControllerId is not null && !(awake && FleesAlone(world, npc)))
                {
                    if (npc.CurrentAction != ActionType.Sleep || !awake) continue;
                    Fainting.Drop(world, ctx, npc, ctx.CurrentMs); // acorda; sair é decisão do jogador
                    Shaken(world, rules, npc, fire, ctx.CurrentTick);
                }
                else if (Pinned(world, npc)) continue; // preso por um poder ou no ar: não larga nada, e o fogo não espera
                else (awake && Able(world, npc) && !Locked(world, npc) ? movers : left).Add(body);
            }

            if (left.Count > 0) FireRescue.Assign(world, ctx, rules, fire, left, movers, crowd, now);
            foreach (var body in movers)
            {
                Shaken(world, rules, body.Npc, fire, ctx.CurrentTick);
                Out(world, ctx, rules, fire, body.Npc, crowd, spots, now);
            }
        }

        if (fire.HeatPm < rules.DangerPm) return;
        foreach (var (npc, _, _) in inside)
            if (npc.IsAlive && npc.CurrentAction != ActionType.Travel && ChildCare.OnTheWayWith(world, npc) is null && PlayerGround.InsideBuilding(world, npc) == building.Id.Value)
                Hurt(world, ctx, fire, npc, npc.Health - Harm(rules, rng));
    }

    /// <summary>Quem leva esta criança, ou esta pessoa crescida (#1361), já está saindo dali, ou pode sair com as próprias pernas.</summary>
    private static bool Bears(WorldState world, Npc bearer, long building) =>
        bearer.CurrentAction == ActionType.Travel || bearer is { Arms.Lifted: true, Fine: { HeadingX: not 0 } or { HeadingY: not 0 } } || bearer.ControllerId is null && PlayerGround.InsideBuilding(world, bearer) == building
            && bearer.CurrentAction != ActionType.Sleep && Able(world, bearer) && !Locked(world, bearer);

    internal static int Harm(FireRules rules, WorldRng rng) => rules.HarmMin + (int)(rng.NextDouble() * (rules.HarmMax - rules.HarmMin + 1));

    internal static void Hurt(WorldState world, TickContext ctx, ActiveFire fire, Npc npc, int health)
    {
        if (health > 0) { npc.SetHealth(health); return; }
        fire.Dead++;
        npc.SetHealth(0);
        bool murder = fire.Author is { } by && by != npc.Id.Value;
        NpcDeath.Apply(world, ctx, npc, murder ? WorldEventKind.Homicide : WorldEventKind.Accident, "fogo");
        if (murder) Arson.Killed(world, ctx, fire, npc);
    }

    /// <summary>Anda e entende: não é criança pequena nem o velho que depende de quem o cuide, não está caído nem de cama.</summary>
    internal static bool Able(WorldState world, Npc npc) =>
        npc.AgeYears(world.CurrentDate) >= 5 && !Fainting.Holds(npc) && !HouseholdCare.IsDependent(world, npc.Id) && !Health.SickBehavior.IsBedridden(world, npc.Id) && !world.Infections.Any(i => i.Npc == npc.Id && i.Bedridden && i.EndTick > world.CurrentDate.TotalHours);

    internal static void Shaken(WorldState world, FireRules rules, Npc npc, ActiveFire fire, long hours)
    {
        if (world.NeedsRules.Psyche.Enabled && npc.AgeYears(world.CurrentDate) >= 3)
            PsycheMechanic.Experience(world, npc, LivingWorld.Domain.Cognition.LifeEventKind.HouseFire, 0, hours, 1.0, rules.Escaped,
                place: world.FindBuilding(new BuildingId(fire.Target))?.Position ?? new CellCoord(fire.X, fire.Y));
    }

    internal static void Out(WorldState world, TickContext ctx, FireRules rules, ActiveFire fire, Npc npc, FireCrowd? crowd, Func<List<CellCoord>> spots, long now)
    {
        HeldBody.Release(world, ctx, npc); // o cativo sai com os outros e não é posto de volta
        if (Visits.Holds(world, npc))
        {
            Visits.GoHomeNow(world, ctx, npc); // a visita acaba na soleira
            crowd?.Away(npc);
            return;
        }

        bool free = !Busy(world, npc);
        if (free) Fainting.Drop(world, ctx, npc, ctx.CurrentMs);
        var at = IndoorCell(world, npc, fire);
        npc.ExitBuilding();
        npc.SetFine(null);
        var around = spots();
        var to = around.Count > 0 ? around[(int)(npc.Id.Value % Math.Min(around.Count, 12))] : npc.CurrentLocation;
        if (!free)
        {
            // caído: quem o levou o deixou lá fora, a cena dele segue
            Shift(world, npc, to, ctx.CurrentTick);
            crowd?.Away(npc);
            return;
        }

        bool fights = npc.ControllerId is null && CanFight(world, rules, npc) && fire.Crew.Count < rules.MaxCrew && !world.Fire!.Spent.Contains(npc.Id.Value);
        Shift(world, npc, at, ctx.CurrentTick);
        long arrives = Send(world, ctx, rules, fire, npc, fights ? Fight : Flee, at, to, now, 0);
        crowd?.Left(npc);
        if (fights) fire.Crew.Add(new FireHand { Npc = npc.Id.Value, ArrivesMs = arrives });
    }

    /// <summary>O corpo muda de lugar, e a pequena que ele leva nos braços vai com ele (#201).</summary>
    internal static void Shift(WorldState world, Npc npc, CellCoord to, long tick)
    {
        var from = npc.CurrentLocation;
        npc.MoveTo(to, tick);
        ChildCare.Follow(world, npc, from, tick);
    }

    /// <summary>De que célula do chão o corpo começa a sair: a em que está; de um andar que passa da planta do térreo, a da porta.</summary>
    internal static CellCoord IndoorCell(WorldState world, Npc npc, ActiveFire fire)
    {
        var at = PlayerGround.PoseOf(world, npc);
        if (PlayerGround.BuildingIdAt(world, at) == fire.Target) return at;
        return world.FindBuilding(new BuildingId(fire.Target)) is { } building && PlayerGround.DoorOf(building) is { } door ? door.Door : at;
    }

    /// <summary>Põe o corpo a correr de <paramref name="from"/> até <paramref name="to"/>, pela porta e pela rua (<see cref="FireExit"/>). Devolve quando chega.</summary>
    internal static long Send(WorldState world, TickContext ctx, FireRules rules, ActiveFire fire, Npc npc, string use, CellCoord from, CellCoord to, long now, long delayMs,
        long partner = 0, double mps = 0)
    {
        if (from == to && use is (Fight or Flee)) { Hold(npc, fire, ctx.CurrentMs, rules, use, to, 0); return now; }
        var path = FireExit.Path(world, npc, from, to);
        var dash = mps > 0 ? null : Dash(world, ctx, rules, npc, path);
        long arrives = now + 1 + delayMs + (dash?.Ms ?? RunMs(world, mps > 0 ? mps : npc.Arms is null ? rules.RunMps : rules.CarryMps, path));
        if (FireExit.Breaks(world, path) is > 0 and var walls) // #1018: a parede não cai de graça: leva tempo e machuca
        {
            arrives += walls * rules.BreachSeconds * 1000L;
            npc.SetHealth(Math.Max(Math.Min(1, npc.Health), npc.Health - walls * rules.BreachHarm));
        }

        return Escort(world, ctx, rules, fire, npc, use, to, arrives, partner, delayMs > 0 ? null : dash?.Mps);
    }

    /// <summary>O corpo parte de onde está e chega em <paramref name="arrives"/> (quem é levado chega junto com quem o leva).</summary>
    internal static long Escort(WorldState world, TickContext ctx, FireRules rules, ActiveFire fire, Npc npc, string use, CellCoord to, long arrives, long partner, double? dashMps = null)
    {
        long clock = ctx.CurrentMs;
        Hold(npc, fire, clock, rules, use, to, partner, dashMps);
        npc.SetCurrentActionAtMs(ActionType.Travel, clock);
        npc.SetTravelLeg(to, Math.Max(clock + 1, arrives));
        ctx.ScheduleEventAtMs(arrives, FireSystem.SystemName, $"{FireSystem.LandPayload}|{npc.Id.Value}|{fire.Id}");
        return arrives;
    }

    /// <summary>Quem vai pôr fogo sai de onde está e vai a pé até a soleira do alvo, pela porta e pela rua. O evento da chegada
    /// (<paramref name="payload"/>) acende; se ele morre, cai ou é solto no caminho, nada pega.</summary>
    internal static void Sneak(WorldState world, TickContext ctx, FireRules rules, Npc npc, long building, CellCoord to, string payload)
    {
        Fainting.Drop(world, ctx, npc, ctx.CurrentMs);
        var from = PlayerGround.PoseOf(world, npc);
        npc.ExitBuilding();
        npc.SetFine(null);
        npc.MoveTo(from, ctx.CurrentTick);
        long now = ctx.CurrentMs, arrives = now + 1;
        var path = FireExit.Path(world, npc, from, to);
        var dash = Dash(world, ctx, rules, npc, path);
        arrives += dash?.Ms ?? RunMs(world, rules.RunMps, path);
        npc.SetBodyTask(new BodyTask(Action, now, arrives + 1) { Use = Arsonist, Building = building, CellX = to.X, CellY = to.Y, Cmps = Cm(dash?.Mps) });
        npc.Step(arrives + 1, 0, now);
        if (from != to)
        {
            npc.SetCurrentActionAtMs(ActionType.Travel, now);
            npc.SetTravelLeg(to, arrives);
        }

        ctx.ScheduleEventAtMs(arrives, FireSystem.SystemName, payload);
    }

    /// <summary>Chegou ao alvo com o fogo na mão? Se sim, fica livre para sumir dali.</summary>
    internal static bool Arrived(WorldState world, TickContext ctx, Npc npc, long building)
    {
        if (npc.BodyTask is not { Action: Action, Use: Arsonist } task || task.Building != building) return false;
        npc.MoveTo(new CellCoord(task.CellX, task.CellY), ctx.CurrentTick);
        npc.SetCurrentActionAtMs(ActionType.Idle, ctx.CurrentMs);
        Free(world, npc);
        return true;
    }

    /// <summary>#1338: quem corre por poder também corre assim do fogo e para ele, pela regra de quem corre à visita (#1397), e paga na saída.</summary>
    private static (double Mps, long Ms)? Dash(WorldState world, TickContext ctx, FireRules rules, Npc npc, IReadOnlyList<CellCoord> path) =>
        world.Players.Fast is null ? null : HighSpeed.Dash(world, ctx, npc, path, Cities.Streets.Escape.Steps(world, path) * WorldScale.CellMeters, rules.RunMps);

    private static int? Cm(double? mps) => mps is { } dash ? (int)Math.Round(dash * 100) : null;

    private static long RunMs(WorldState world, double mps, IReadOnlyList<CellCoord> path) =>
        (long)(Cities.Streets.Escape.Steps(world, path) * WorldScale.CellMeters / mps * 1000);

    private static void Hold(Npc npc, ActiveFire fire, long now, FireRules rules, string use, CellCoord to, long partner, double? dashMps = null)
    {
        long until = now + rules.MaxHoldMinutes * 60_000L;
        npc.SetBodyTask(new BodyTask(Action, now, until) { Use = use, Units = fire.Id, Building = fire.Kind == FireTarget.Building ? fire.Target : 0, CellX = to.X, CellY = to.Y, Partner = partner, Cmps = Cm(dashMps) });
        npc.Step(until, 0, now);
    }

    // ---------------------------------------------------------------- quem acode

    internal static bool CanFight(WorldState world, FireRules rules, Npc npc) =>
        npc.AgeYears(world.CurrentDate) is var age && age >= rules.HelperMinAge && age <= rules.HelperMaxAge && npc.Health > 30 && npc.Arms is null && npc.CarriedBy is null && !world.IsHeld(npc.Id) && Able(world, npc);

    private static void Muster(WorldState world, TickContext ctx, FireRules rules, ActiveFire fire, Building? building, FireCrowd crowd, WorldRng rng, Func<List<CellCoord>> spots, long now)
    {
        var box = Fires.BoxOf(world, fire);
        List<(double Far, Npc Npc, CellCoord At, bool Slept)>? near = null;
        foreach (var body in crowd.Near(box, rules.AlarmCells))
        {
            double far = Fires.Gap(box, (body.At.X, body.At.Y, body.At.X, body.At.Y));
            bool slept = body.Npc.CurrentAction == ActionType.Sleep;
            if (far > rules.AlarmCells || slept && far > rules.ShoutCells) continue;
            if (!body.Npc.IsAlive || Bound(world, body.Npc) || !CanFight(world, rules, body.Npc) || world.Fire!.Spent.Contains(body.Npc.Id.Value)) continue;
            if (slept && rng.NextDouble() >= rules.HearPerStep * Heard(rules, far)) continue; // ainda não ouviu
            (near ??= []).Add((far, body.Npc, body.At, slept));
        }

        if (near is null) return;
        near.Sort(static (a, b) => a.Far != b.Far ? a.Far.CompareTo(b.Far) : a.Npc.Id.Value.CompareTo(b.Npc.Id.Value));
        long clock = ctx.CurrentMs;
        foreach (var (far, npc, at, slept) in near)
        {
            if (fire.Crew.Count >= rules.MaxCrew) return;
            // a vontade é uma por pessoa e por incêndio: quem não quis não é perguntado de novo a cada passo
            bool own = building is not null && (npc.Household is { } h && world.FindHousehold(h)?.Dwelling == building.Id || npc.Employer is { } w && world.FindWorkplace(w)?.Building == building.Id);
            if (!own && ctx.OneShot($"fire-help:{fire.Outbreak}:{npc.Id.Value}").NextDouble() >= rules.HelpWill + rules.HelpWillAltruism * npc.Personality.Altruism / 100.0) continue;
            Fainting.Drop(world, ctx, npc, clock);
            npc.ExitBuilding();
            npc.SetFine(null);
            if (npc.CurrentLocation != at) Shift(world, npc, at, ctx.CurrentTick); // quem viajava larga a viagem onde está
            var around = spots();
            var to = around.Count > 0 ? around[(fire.Crew.Count * 5 + 3) % around.Count] : new CellCoord(fire.X, fire.Y);
            long arrives = Send(world, ctx, rules, fire, npc, Fight, at, to, now, slept ? rules.RiseSeconds * 1000L : 0);
            crowd.Left(npc);
            fire.Crew.Add(new FireHand { Npc = npc.Id.Value, ArrivesMs = arrives });
        }
    }

    /// <summary>#1338: a notícia de que a casa queima alcança quem mora nela, na festa, no posto ou na roça, no tempo de alguém correr até lá. Quem pode apaga; quem não
    /// pode, ou não cabe na fila dos baldes, fica por perto. Ninguém segue na festa com a casa em chamas.</summary>
    private static void CallHome(WorldState world, TickContext ctx, FireRules rules, ActiveFire fire, Building building, FireCrowd crowd, Func<List<CellCoord>> spots, long now)
    {
        var box = Fires.BoxOf(world, fire);
        foreach (var household in crowd.HomesOf(building))
            foreach (var id in household.Members)
            {
                if (world.FindNpc(id) is not { IsAlive: true } npc || npc.City != building.City || world.Fire!.Spent.Contains(id.Value) || Bound(world, npc) || !Able(world, npc)
                    || ChildCare.BearerOf(world, npc) is not null) continue;
                var at = PlayerGround.PoseOf(world, npc);
                double far = Fires.Gap(box, (at.X, at.Y, at.X, at.Y));
                if (far <= 0 || now < fire.NoticedMs + (long)(far * WorldScale.CellMeters / rules.RunMps * 1000)) continue; // ainda não soube
                Fainting.Drop(world, ctx, npc, ctx.CurrentMs);
                npc.ExitBuilding();
                npc.SetFine(null);
                if (npc.CurrentLocation != at) Shift(world, npc, at, ctx.CurrentTick);
                var around = spots();
                var to = around.Count > 0 ? around[(int)(id.Value % around.Count)] : new CellCoord(fire.X, fire.Y);
                bool fights = CanFight(world, rules, npc) && fire.Crew.Count < rules.MaxCrew;
                long arrives = Send(world, ctx, rules, fire, npc, fights ? Fight : Flee, at, to, now, 0);
                crowd.Left(npc);
                if (fights) fire.Crew.Add(new FireHand { Npc = id.Value, ArrivesMs = arrives });
                else world.Fire!.Spent.Add(id.Value); // já veio: não é chamado de novo a cada passo
            }
    }

    private static void Arrive(WorldState world, TickContext ctx, FireRules rules, ActiveFire fire, FireCrowd crowd, WorldRng rng, long now)
    {
        for (int i = fire.Crew.Count - 1; i >= 0; i--)
        {
            var hand = fire.Crew[i];
            if (world.FindNpc(new NpcId(hand.Npc)) is not { IsAlive: true } npc || !Fires.Holds(npc)) { fire.Crew.RemoveAt(i); continue; }
            if (ctx.CurrentMs >= npc.BodyTask!.UntilMs) { fire.Crew.RemoveAt(i); world.Fire!.Spent.Add(hand.Npc); Free(world, npc); continue; } // exausto: volta à vida dele
            if (now < hand.ArrivesMs) continue;

            // brasa, telha que cai: raramente fere quem apaga, e um desses ferimentos pode matar (#1338)
            if (rng.NextDouble() < rules.HelperHurtPerStep * fire.HeatPm / 1000) Hurt(world, ctx, fire, npc, rng.NextDouble() < rules.HelperFatalShare ? 0 : npc.Health - rules.HelperHarm);
        }

        foreach (var npc in crowd.Held) // quem só fugiu
        {
            if (!npc.IsAlive || npc.BodyTask is not { Action: Action, Use: not (Fight or Arsonist) } task || task.Units != fire.Id) continue;
            if (ctx.CurrentMs >= task.UntilMs) Free(world, npc);
        }
    }

    /// <summary>Chegou aonde corria (o evento marcado na saída).</summary>
    internal static void Land(WorldState world, TickContext ctx, long id, long fire, long now)
    {
        if (world.FindNpc(new NpcId(id)) is not { IsAlive: true, CurrentAction: ActionType.Travel, BodyTask: { Action: Action } task } npc || task.Units != fire) return;
        Shift(world, npc, new CellCoord(task.CellX, task.CellY), ctx.CurrentTick);
        npc.SetCurrentActionAtMs(ActionType.Idle, ctx.CurrentMs);
        if (task.Cmps is not null) npc.SetBodyTask(task = task with { Cmps = null }); // parou de correr
        if (npc.ControllerId is not null) // #1338: fora do fogo, o corpo volta a ser do jogador
        {
            if (task.Use == FireRescue.Carry) FireRescue.Outside(world, ctx, npc, task, now); // #746: com quem ele trouxe
            Free(world, npc);
            return;
        }

        if (task.Use == FireRescue.Fetch) FireRescue.Reached(world, ctx, npc, task, now);
        else if (task.Use is FireRescue.Carry or FireRescue.Carried) FireRescue.Outside(world, ctx, npc, task, now);
    }

    /// <summary>Quanto de calor (milésimos) a gente tira neste passo: a água da casa primeiro, depois a fonte mais perto a pé, a encanada e a
    /// brigada; sem água, só abafar e abrir aceiro.</summary>
    internal static double Douse(WorldState world, FireRules rules, ActiveFire fire, Building? building, FireCrowd crowd, long now)
    {
        long stepMs = rules.StepMinutes * 60_000L;
        double hands = 0; // gente × passo inteiro
        double hoses = 0; // #748: o mesmo, de quem veio do quartel
        foreach (var hand in fire.Crew)
        {
            double there = Math.Clamp((now - hand.ArrivesMs) / (double)stepMs, hand.ArrivesMs <= now ? 0.2 : 0, 1);
            if (hand.Brigade) hoses += there;
            else hands += there;
        }

        double litres = 0;
        if (hoses > 0 && rules.Brigade is { Crew: > 0 } team) litres += hoses * team.LitresPerMinute * rules.StepMinutes / team.Crew;
        if (rules.Brigade is { Station: null } brigade && fire.NoticedMs > 0 && now >= fire.NoticedMs + brigade.ArrivesMinutes * 60_000L) litres += (double)brigade.LitresPerMinute * rules.StepMinutes;
        double grip = Grip(rules, fire);
        if (hands <= 0) return litres * grip;

        double seconds = rules.StepMinutes * 60;
        litres += hands * rules.PipedLitresPerMinute * rules.StepMinutes;
        double busy = 0; // parte do passo gasta com a água de casa
        double fromHome = hands * rules.BucketLitres * seconds / (rules.FillSeconds + 10);
        if (building is not null && FromStock(world, rules, crowd.HomesOf(building), fromHome) is var used and > 0)
        {
            litres += used;
            busy = used / fromHome;
        }

        if (busy < 1 && NaturalWaterSystem.NearestWater(world, new CellCoord(fire.X, fire.Y), rules.WaterCells) is { } spring)
        {
            double metres = Fires.Gap(world, fire, spring.Cell) * WorldScale.CellMeters * 1.3;
            double fetched = (1 - busy) * hands * rules.BucketLitres * seconds / (2 * metres / rules.RunMps + rules.FillSeconds);
            // na beira da água só cabe um balde por vez em cada célula: na nascente se faz fila, no riacho não
            double shore = WaterIndex.Within(world.Map, spring.Cell, 3).Count * rules.BucketLitres * seconds / Math.Max(1, rules.FillSeconds);
            litres += Math.Min(fetched, shore) * WeatherNow.SpringYield(world, spring.Cell);
        }

        return litres * grip + hands * rules.BeatPm;
    }

    private static double FromStock(WorldState world, FireRules rules, List<Household> homes, double wanted)
    {
        var water = new ResourceType(world.EconomyRules.WaterResourceId);
        double got = 0;
        foreach (var household in homes)
        {
            if (got >= wanted) break;
            long units = Math.Min(household.Stock.GetValueOrDefault(water), (long)Math.Ceiling((wanted - got) / rules.LitresPerStockUnit));
            if (units <= 0 || !household.Withdraw(water, units).IsSuccess) continue;
            world.RecordResourceConsumed(water, units);
            got += units * rules.LitresPerStockUnit;
        }

        return Math.Min(got, wanted);
    }

    /// <summary>#746: quem um jogador conduz entra na fila dos baldes, onde está, até o fogo apagar, cansar ou largar. Se ninguém tinha visto o fogo, ele grita.</summary>
    internal static void Join(WorldState world, TickContext ctx, FireRules rules, ActiveFire fire, Npc npc)
    {
        npc.SetFine(npc.Fine is { } pose ? pose with { HeadingX = 0, HeadingY = 0 } : null);
        Hold(npc, fire, ctx.CurrentMs, rules, Fight, PlayerGround.PoseOf(world, npc), 0);
        if (fire.Crew.Find(h => h.Npc == npc.Id.Value) is { } hand) hand.ArrivesMs = ctx.CurrentMs;
        else fire.Crew.Add(new FireHand { Npc = npc.Id.Value, ArrivesMs = ctx.CurrentMs });
        Helped(world, fire, npc, ctx.CurrentMs);
    }

    /// <summary>#746: um balde jogado agora: tira o calor que essa água tira na mão de qualquer um. O fogo que ele acaba apaga no próximo passo.</summary>
    internal static void Pour(WorldState world, FireRules rules, ActiveFire fire, Npc npc, double litres, long now)
    {
        fire.HeatPm = (int)Math.Max(0, fire.HeatPm - litres * Grip(rules, fire));
        Helped(world, fire, npc, now);
    }

    internal static void Helped(WorldState world, ActiveFire fire, Npc npc, long now)
    {
        if (fire.NoticedMs == 0) fire.NoticedMs = now;
        if (fire.Helped?.Contains(npc.Id.Value) != true) (fire.Helped ??= []).Add(npc.Id.Value);
        world.TouchFire();
    }

    /// <summary>Quanto calor (milésimos) cada litro tira: o fogo pequeno se alcança inteiro; no telhado em chamas quase toda a água se perde no caminho.</summary>
    private static double Grip(FireRules rules, ActiveFire fire) => rules.HeatPmPerLitre * 0.3 / (0.1 + fire.HeatPm / 1000.0);

    // ---------------------------------------------------------------- o fim

    /// <summary>Solta quem apagava ou esperava este foco. Devolve quantos de fora da casa ajudaram.</summary>
    internal static int Release(WorldState world, ActiveFire fire, FireCrowd crowd, long now)
    {
        int helpers = 0;
        foreach (var hand in fire.Crew)
            if (hand.ArrivesMs <= now) helpers++;
        foreach (var npc in crowd.Held)
            if (npc.IsAlive && Fires.Holds(npc) && npc.BodyTask!.Units == fire.Id) Free(world, npc);
        return helpers;
    }

    internal static void ReleaseAll(WorldState world)
    {
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (Fires.Holds(npc)) Free(world, npc);
    }

    internal static void Free(WorldState world, Npc npc)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        if (npc.CurrentAction == ActionType.Travel)
        {
            var at = TravelPose.OnLeg(world, npc, now); // ia a caminho: para onde chegou
            Shift(world, npc, at, world.CurrentDate.TotalHours);
            npc.SetCurrentActionAtMs(ActionType.Idle, now);
        }

        npc.SetBodyTask(null);
        npc.Step(now, 0, now);
        world.ReplaceNpcWakeAtMs(npc.Id.Value, world.FineTime ? now + 1 : (world.CurrentDate.TotalHours + 1) * WorldMillis.PerHour);
    }

    /// <summary>As células livres em volta do foco, da mais perto da porta (ou do canto) para a mais longe.</summary>
    internal static List<CellCoord> SpotsAround(WorldState world, ActiveFire fire, Building? building)
    {
        var box = Fires.BoxOf(world, fire);
        var door = building is not null && PlayerGround.DoorOf(building) is { } d ? d.Doorstep : new CellCoord(fire.X, fire.Y);
        var spots = new List<(int Far, CellCoord Cell)>();
        for (int y = box.Y0 - 3; y <= box.Y1 + 3; y++)
            for (int x = box.X0 - 3; x <= box.X1 + 3; x++)
            {
                if (x >= box.X0 - 1 && x <= box.X1 + 1 && y >= box.Y0 - 1 && y <= box.Y1 + 1) continue;
                var cell = new CellCoord(x, y);
                if (!world.Map.TryGetCell(cell, out var ground) || ground.HasWater || BuildingGroundIndex.Covering(world, cell) is not null) continue;
                spots.Add((Math.Abs(x - door.X) + Math.Abs(y - door.Y), cell));
            }

        spots.Sort(static (a, b) => a.Far != b.Far ? a.Far.CompareTo(b.Far) : a.Cell.Y != b.Cell.Y ? a.Cell.Y.CompareTo(b.Cell.Y) : a.Cell.X.CompareTo(b.Cell.X));
        return spots.ConvertAll(static s => s.Cell);
    }

    /// <summary>O corpo diante do fogo, para o cliente: apagando ou esperando do lado de fora; no caminho, quem leva alguém no colo e quem é levado (#869).</summary>
    internal static BodyView? ViewOf(WorldState world, Npc npc)
    {
        if (npc.BodyTask is not { Action: Action } task) return null;
        if (npc.CurrentAction == ActionType.Travel) // correndo para lá, é quem viaja
            return task.Use == FireRescue.Carry ? new BodyView("carrying", "Tirando alguém do fogo", "carry", task.Partner)
                : task.Use == FireRescue.Carried ? new BodyView("carried", "No colo", "carried", task.Partner)
                : task.Use == Arsonist ? null : FireExit.HowOf(world, npc) switch // #1018: por onde sai quem não tem porta
                {
                    FireExit.Window => new BodyView("fleeing", "Saindo pela janela", "walk", null),
                    FireExit.Breach => new BodyView("fleeing", "Arrombando a passagem para sair", "walk", null),
                    FireExit.Over => new BodyView("fleeing", "Passando por cima dos móveis", "walk", null),
                    _ => null,
                };
        return task.Use == Fight ? new BodyView("firefighting", "Apagando o incêndio", "douse", null) : new BodyView("fleeing", "Fugindo do fogo", "watch", null);
    }
}
