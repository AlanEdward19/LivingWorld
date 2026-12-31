using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>#954: quem conclui a possessão e é violento só bate no corpo ao alcance do braço e sem parede no meio. Longe, larga o que fazia e vai
/// até ele a pé (célula a célula, no passo dele, pelas portas e pela escada), atrás de onde o vê. Sem vê-lo, vai só pelo que sabe (#1059): onde o viu
/// por último ou lhe contaram, senão onde ele costuma estar nessa hora; num prédio, procura nos andares. Sem achá-lo, desiste e fica de vigia. Cada trecho é um evento agendado (<see cref="BodyTaskSystem"/>, carga
/// <c>id|início|pc ou pv|corpo</c>): nada por tick, e fora de uma caminhada destas nada roda.</summary>
public static class PossessionPursuit
{
    public const string Action = "confront";
    public const string StartKind = "pc";
    public const string StepKind = "pv";

    /// <summary>Quem caminha até o corpo fica fora da rotina até o evento da caminhada a encerrar (na hora cheia ele vem depois da decisão).</summary>
    internal static bool Holds(Npc npc, long nowMs) => npc.BodyTask is { Action: Action } task && nowMs <= task.UntilMs + WorldMillis.PerHour;

    /// <summary>A reação de quem conclui e é violento: o golpe agora, se dá; senão a caminhada, vigiando desde já (o que a interromper deixa a vigia).</summary>
    internal static void React(WorldState world, TickContext ctx, Suspicion s, Npc observer, Npc body)
    {
        if (InReach(world, observer, body)) { Strike(world, ctx, s, observer, body); return; }
        s.Vigil = true;
        bool near = observer.CurrentLocation == body.CurrentLocation || (observer.Household is { } home && home == body.Household);
        if (!near || !Free(world, observer)) { Confronted(ctx, observer, body, "vigilia"); return; }
        long now = world.CurrentDate.TotalMilliseconds;
        Schedule(ctx, observer, body, now, now + 1, StartKind); // o evento do próprio instante já passou
    }

    /// <summary>Pode largar o que faz e ir: acordado, por perto, sem ninguém que o conduza, prenda ou espere noutro lugar.</summary>
    private static bool Free(WorldState world, Npc npc) =>
        Able(world, npc) && !Visits.Holds(world, npc) && !HomeHaulTrip.Holds(world, npc)
        && !LivingWorld.Simulation.Fire.Fires.Holds(npc); // #1059: quem foge do fogo, ou o combate, não o larga para bater

    /// <summary>Segue senhor do próprio corpo: o que muda no meio da caminhada (adormecido, conduzido, sequestrado, fora da cidade) a encerra.</summary>
    private static bool Able(WorldState world, Npc npc) =>
        npc.ControllerId is null && CallingHelp.CanHelp(world, npc) && world.Crime?.CaptivityOf(npc.Id.Value) is null;

    private static void Confronted(TickContext ctx, Npc observer, Npc body, string how) =>
        ctx.LogEvent(WorldEventKind.PossessionConfronted, $"{observer.Id.Value}|{body.Id.Value}|{how}", PossessionSystem.SystemName);

    private static void Strike(WorldState world, TickContext ctx, Suspicion s, Npc observer, Npc body)
    {
        s.Vigil = false;
        LivingWorld.Simulation.Crime.Violence.Fight(world, ctx, observer, body, "possessao",
            ctx.OneShot($"possession-strike-{observer.Id.Value}-{body.Id.Value}-{ctx.CurrentTick}"));
        Confronted(ctx, observer, body, "ataque");
    }

    private static void Schedule(TickContext ctx, Npc observer, Npc body, long startedMs, long atMs, string kind = StepKind) =>
        ctx.ScheduleEventAtMs(atMs, BodyTaskSystem.SystemName, $"{observer.Id.Value}|{startedMs}|{kind}|{body.Id.Value}");

    /// <summary>O evento da caminhada: na primeira vez larga o que fazia; depois anda as células que cabem no tempo passado e, ao alcance, bate.</summary>
    internal static void Step(WorldState world, TickContext ctx, Npc observer, long startedMs, long bodyId, bool starts)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        var body = world.FindNpc(new NpcId(bodyId));
        if (starts)
        {
            if (body is not { IsAlive: true }) return;
            if (!Free(world, observer) || Known(world, observer, body, now) is not { } place) { Confronted(ctx, observer, body, "vigilia"); return; }
            SetOut(world, ctx, observer, body, place, startedMs, now);
        }

        if (observer.BodyTask is not { Action: Action } task || task.StartedAtMs != startedMs) // outra coisa interrompeu a caminhada: fica a vigia
        {
            world.PursuitPaths?.Forget(observer.Id.Value);
            return;
        }

        if (body is null || !Able(world, observer)) // morto, noutra cidade ou no turno, ele só o descobre ao chegar aonde o viu (#1059)
        {
            GiveUp(world, ctx, observer, body, now);
            return;
        }

        long until = Math.Min(now, task.UntilMs);
        var s = world.PossessionBook().Of(observer.Id.Value, body.Id.Value);
        if (Notice(world, s, observer, body)) task = Aim(task, s.Seen!);
        while (!InReach(world, observer, body))
        {
            if (NextCell(world, observer, task) is not { } next)
            {
                if ((body.DeathDate is null || !InView(world, observer, body)) && Upstairs(world, observer, task) is { } higher) { task = higher; continue; }
                GiveUp(world, ctx, observer, body, now); // chegou e ele não está, ou não há caminho
                return;
            }

            var here = PlayerGround.PoseOf(world, observer);
            long cost = CellMs(world, observer, here, next.Cell);
            if (task.LastMs + cost > until)
            {
                if (now >= task.UntilMs) { GiveUp(world, ctx, observer, body, now); return; }
                observer.SetBodyTask(task);
                Schedule(ctx, observer, body, startedMs, Math.Max(now + 1, Math.Min(task.LastMs + cost, task.UntilMs)));
                return;
            }

            if (next.Floor == 0 && PlayerGround.FloorOf(observer) == 0 && Doors.Barred(world, ctx, observer, here, next.Cell) is not null) { GiveUp(world, ctx, observer, body, now); return; }
            Move(world, ctx, observer, task, here, next.Cell, next.Floor);
            task = task with { LastMs = task.LastMs + cost };
            if (Notice(world, s, observer, body)) task = Aim(task, s.Seen!);
        }

        Finish(world, observer, now);
        Strike(world, ctx, s, observer, body);
    }

    private static void SetOut(WorldState world, TickContext ctx, Npc observer, Npc body, BodySighting place, long startedMs, long now)
    {
        var from = PlayerGround.PoseOf(world, observer);
        Fainting.Drop(world, ctx, observer, now);
        observer.SetFine(null);
        if (PlayerGround.FloorOf(observer) == 0)
        {
            if (observer.Interior is not null) observer.ExitBuilding();
            var left = observer.CurrentLocation;
            if (left != from) observer.MoveTo(from, ctx.CurrentTick);
            LivingWorld.Simulation.Population.Family.ChildCare.Follow(world, observer, left, ctx.CurrentTick); // #201
        }

        var task = new BodyTask(Action, startedMs, startedMs + world.Players.Possession.PursuitMinutes * 60_000L) { LastMs = startedMs, Partner = body.Id.Value };
        observer.SetBodyTask(Aim(task, place));
    }

    /// <summary>Aonde ir: célula, andar (<see cref="BodyTask.Piece"/>) e prédio.</summary>
    private static BodyTask Aim(BodyTask task, BodySighting place) =>
        task with { CellX = place.X, CellY = place.Y, Piece = place.Floor, Building = place.Building };

    /// <summary>Se <paramref name="observer"/> vê o corpo agora, guarda onde e diz que sim.</summary>
    internal static bool Notice(WorldState world, Suspicion s, Npc observer, Npc body)
    {
        if (observer.CurrentAction == ActionType.Sleep || !Sees(world, observer, body)) return false;
        var at = PlayerGround.PoseOf(world, body);
        world.PossessionBook(); // o livro muda: marca o bloco para o hash
        s.Seen = new BodySighting(at.X, at.Y, PlayerGround.FloorOf(body), PlayerGround.InsideBuilding(world, body) ?? BodySighting.Street, world.CurrentDate.TotalMilliseconds);
        return true;
    }

    /// <summary>#1059: onde <paramref name="observer"/> acha que o corpo está, sem consultar onde ele está de verdade: o lugar em que o viu ou lhe disseram, se
    /// recente; senão o trabalho, na hora em que a pessoa costuma trabalhar, ou a casa; senão o lugar antigo. Nulo = não faz ideia.</summary>
    private static BodySighting? Known(WorldState world, Npc observer, Npc body, long now)
    {
        var s = world.PossessionBook().Of(observer.Id.Value, body.Id.Value);
        if (Notice(world, s, observer, body)) return s.Seen;
        if (s.Seen is { } seen && now - seen.AtMs <= world.Players.Possession.SightingMinutes * 60_000L) return seen;
        var stage = world.LifeStageRules.LifeStageOf(body.AgeYears(world.CurrentDate));
        var habit = LivingWorld.Simulation.Careers.CareerRoutine.Now(world, body, world.ActionCatalog, body.Profession == ProfessionType.None ? null : body.Profession, stage);
        if (habit == ActionType.Work && body.Employer is { } employer && world.FindWorkplace(employer) is { } work) return Place(world, work.Building, work.Location, now);
        if (body.Household is { } h && world.FindHousehold(h) is { } home) return Place(world, home.Dwelling, home.Location, now);
        return s.Seen;
    }

    /// <summary>A porta (por dentro) do prédio, ou a célula do lugar sem prédio.</summary>
    private static BodySighting Place(WorldState world, BuildingId? building, CellCoord at, long now) =>
        building is { } id && world.FindBuilding(id) is { } place && place.CompletedAtTick <= world.CurrentDate.TotalHours && PlayerGround.DoorOf(place) is { } door
            ? new BodySighting(door.Door.X, door.Door.Y, 0, id.Value, now)
            : new BodySighting(at.X, at.Y, 0, BodySighting.Street, now);

    /// <summary>Chegou ao prédio e não o acha neste andar: o de cima, pela escada; nulo no último, sem escada ou fora dele (a caminhada
    /// gravada antes do #1059 traz o prédio 0 para a rua, e 0 é id de prédio).</summary>
    private static BodyTask? Upstairs(WorldState world, Npc observer, BodyTask task)
    {
        int floor = PlayerGround.FloorOf(observer);
        if (PlayerGround.InsideBuilding(world, observer) != task.Building || floor != task.Piece || PlayerGround.PoseOf(world, observer) != new CellCoord(task.CellX, task.CellY)
            || world.FindBuilding(new BuildingId(task.Building)) is not { } place || StairOf(world, task.Building) is not { } stair
            || floor + 1 >= BuildingLayoutCache.Of(place).Layout.FloorLayouts.Count) return null;
        return task with { CellX = stair.X, CellY = stair.Y, Piece = floor + 1 };
    }

    /// <summary>A próxima célula do caminho até onde o corpo foi visto, com o andar em que se pisa nela; nulo se já está lá ou se não há caminho.
    /// Com o alvo noutro andar, o caminho é até a escada (a mesma célula em todos os andares) e dela para o andar seguinte.</summary>
    private static (CellCoord Cell, int Floor)? NextCell(WorldState world, Npc observer, BodyTask task)
    {
        var here = PlayerGround.PoseOf(world, observer);
        int floor = PlayerGround.FloorOf(observer);
        var goal = new CellCoord(task.CellX, task.CellY);
        long? inside = floor > 0 ? observer.Interior!.Building.Value : null;
        if (floor != task.Piece || floor > 0 && inside != task.Building)
        {
            bool down = floor > 0 && (inside != task.Building || floor > task.Piece); // o alvo está abaixo, na rua ou noutro prédio
            if (StairOf(world, inside ?? task.Building) is not { } stair) return null;
            if (here == stair) return (stair, down ? floor - 1 : floor + 1);
            goal = stair;
        }

        return (world.PursuitPaths ??= new PursuitPaths()).Next(world, observer.Id.Value, floor, observer.Interior?.Building, here, goal) is { } next ? (next, floor) : null;
    }

    private static CellCoord? StairOf(WorldState world, long building)
    {
        if (world.FindBuilding(new BuildingId(building)) is not { Position: { } origin } place) return null;
        var plan = LivingWorld.Simulation.Cities.BuildingLayoutCache.Of(place);
        foreach (var local in plan.WalkableByFloor[0])
            if (plan.MaterialAt(0, local.Cell) == BuildingMaterial.Stair) return new CellCoord(origin.X + local.Cell.X, origin.Y + local.Cell.Y);
        return null;
    }

    private static long CellMs(WorldState world, Npc npc, CellCoord from, CellCoord to) =>
        Math.Max(1, (long)Math.Ceiling(world.Players.CellM / Math.Max(0.1, PlayerWalk.SpeedMps(world, npc, from, to)) * 1000));

    private static void Move(WorldState world, TickContext ctx, Npc npc, BodyTask task, CellCoord from, CellCoord to, int floor)
    {
        if (floor == 0)
        {
            if (npc.Interior is not null) npc.ExitBuilding();
            npc.MoveTo(to, ctx.CurrentTick);
            LivingWorld.Simulation.Population.Family.ChildCare.Follow(world, npc, from, ctx.CurrentTick); // #201
            if (from != to) Doors.Step(world, ctx, npc, from, to);
            return;
        }

        var building = npc.Interior?.Building ?? new BuildingId(task.Building);
        var origin = world.FindBuilding(building)!.Position!.Value;
        npc.EnterBuilding(building, new FloorLevel(floor), new CellCoord(to.X - origin.X, to.Y - origin.Y));
    }

    /// <summary>Vê o corpo: no mesmo prédio e andar (a régua de quem mora junto, <see cref="ReturnNews.Sees"/>) ou, na rua, a até <see cref="PlayerRules.SightCells"/>
    /// células sem prédio no meio.</summary>
    private static bool Sees(WorldState world, Npc observer, Npc body) => Present(world, observer, body) && InView(world, observer, body);

    /// <summary>#1059: o corpo está mesmo onde o mapa o põe: vivo, na cidade e não no turno, no mercado ou numa viagem.</summary>
    private static bool Present(WorldState world, Npc observer, Npc body) =>
        body.IsAlive && body.City == observer.City && !LivingWorld.Simulation.Careers.CareerWork.IsAway(world, body);

    private static bool InView(WorldState world, Npc observer, Npc body)
    {
        if (!PlayerGround.SameLevel(observer, body)) return false;
        if (PlayerGround.InsideBuilding(world, observer) is { } building && PlayerGround.InsideBuilding(world, body) == building) return true;
        var p = PlayerGround.PoseOf(world, observer);
        var q = PlayerGround.PoseOf(world, body);
        return Math.Max(Math.Abs(p.X - q.X), Math.Abs(p.Y - q.Y)) <= world.Players.SightCells && PowerShots.InSight(world, observer, body);
    }

    /// <summary>Ao alcance do braço (<see cref="PlayerRules.StrikeReachM"/>, o do golpe de qualquer um), no mesmo andar e sem parede nem porta fechada pelo
    /// chão entre os dois.</summary>
    internal static bool InReach(WorldState world, Npc a, Npc b)
    {
        if (!PlayerGround.SameLevel(a, b) || !Present(world, a, b)) return false;
        long now = world.CurrentDate.TotalMilliseconds;
        FinePose p = PlayerWalk.FineOf(world, a, now), q = PlayerWalk.FineOf(world, b, now);
        double dx = q.X - p.X, dy = q.Y - p.Y, cells = Math.Sqrt(dx * dx + dy * dy) / FinePose.PerCell;
        double flat = cells * world.Players.CellM, high = PowerMobility.HeightM(world, a) - PowerMobility.HeightM(world, b);
        if (Math.Sqrt(flat * flat + high * high) > world.Players.StrikeReachM) return false;
        int floor = PlayerGround.FloorOf(a), steps = Math.Max(1, (int)Math.Ceiling(cells * 4));
        var prev = new CellCoord(p.CellX, p.CellY);
        for (int i = 1; i <= steps; i++)
        {
            var cell = new CellCoord((int)Math.Floor((p.X + dx * i / steps) / FinePose.PerCell), (int)Math.Floor((p.Y + dy * i / steps) / FinePose.PerCell));
            if (cell == prev) continue;
            if (PlayerGround.TerrainRefusal(world, floor, a.Interior?.Building, prev, cell, c => PlayerGround.At(world, c, floor)) is not null) return false;
            prev = cell;
        }

        return true;
    }

    private static void GiveUp(WorldState world, TickContext ctx, Npc observer, Npc? body, long now)
    {
        Finish(world, observer, now);
        if (body is { IsAlive: true }) Confronted(ctx, observer, body, "vigilia"); // a vigia está ligada desde que saiu
    }

    /// <summary>O corpo volta à vida dele: dentro de um prédio, no térreo, ocupa o cômodo em que parou; e decide de novo.</summary>
    private static void Finish(WorldState world, Npc observer, long now)
    {
        world.PursuitPaths?.Forget(observer.Id.Value);
        observer.SetBodyTask(null);
        observer.Step(now, 0, now);
        if (observer.Interior is null && PlayerGround.At(world, observer.CurrentLocation) is { } spot)
            InteriorEntry.TryEnter(world, observer, spot.Building.Id, new FloorLevel(0), new CellCoord(observer.CurrentLocation.X - spot.Origin.X, observer.CurrentLocation.Y - spot.Origin.Y));
        if (observer.ControllerId is null) PlayerCommands.WakeNow(world, observer);
    }
}
