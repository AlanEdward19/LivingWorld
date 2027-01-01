using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>Uma porta do prédio vista de fora do livro: o andar, a aresta (local), se é a da rua e o estado de agora.</summary>
public sealed record DoorView(int Floor, CellCoord A, CellCoord B, bool Front, string State, string? Why);

/// <summary>#325 (ADR-0055 6k): a porta como estado do mundo (aberta, fechada, trancada), tudo pelo dado (<see cref="PlanDoors"/>) e pela mesma regra para o NPC e o corpo do jogador. Quem fecha é quem age: quem começa
/// um uso privado (o banho, o vaso) fecha e tranca a porta do cômodo e a abre ao terminar; quem deita fecha a do quarto pelo barulho de quem está acordado, pelo casal ou pelo frio (no calor, sozinho, deixa aberta);
/// o último a deitar tranca a porta da rua, quem sai por último tranca, quem chega destranca; de dia, com calor e alguém acordado, a porta da rua fica aberta para ventilar. Quem anda pela casa abre a porta fechada
/// no caminho e a fecha de novo se alguém dorme do outro lado; os passos fazem barulho (<see cref="Noise.Footsteps"/>). A porta fechada abafa como parede, a aberta só <c>openShare</c> dela (<see cref="Noise.Through"/>).
/// Consumidores: o barulho que acorda, a privacidade (ninguém entra no banheiro trancado: bate e espera) e a visita (a porta da rua aberta: chama em vez da campainha).</summary>
internal static class Doors
{
    public const int Open = 0, Closed = 1, Locked = 2;
    public const string WhyPrivacy = "privacy", WhyAwake = "awake", WhyMate = "mate", WhyCold = "cold", WhyNight = "night", WhyEmpty = "empty", WhyAir = "air", WhyPass = "pass", WhyNoise = "noise";

    public static PlanDoors? Rules(WorldState world) => Rhythm.Rules(world)?.Doors;

    public static string Name(int state) => state switch { Closed => "closed", Locked => "locked", _ => "open" };

    private static int Parse(string state) => state switch { "closed" => Closed, "locked" => Locked, _ => Open };

    private static int StartOf(PlanDoors rules, bool front) => Parse(front ? rules.FrontStart : rules.InnerStart);

    /// <summary>A porta da rua: andar 0, a aresta entre a célula da porta e a de fora (locais).</summary>
    public static WallEdge? FrontOf(Building building)
    {
        if (building.Position is null) return null;
        var (door, facing) = BuildingLayoutCache.DoorOf(building);
        return WallEdge.Between(door, new CellCoord(door.X + facing.X, door.Y + facing.Y));
    }

    public static DoorMark? MarkOf(WorldState world, long building, int floor, WallEdge edge) => world.DoorStates?.Find(building, floor, edge.A.X, edge.A.Y, edge.B.X, edge.B.Y);

    public static int StateOf(WorldState world, PlanDoors rules, long building, int floor, WallEdge edge, bool front) => MarkOf(world, building, floor, edge)?.State ?? StartOf(rules, front);

    /// <summary>#722: a porta de dentro está fechada (ou trancada) agora; sem a regra de portas no cenário, aberta até alguém a marcar.</summary>
    public static bool InnerIsShut(WorldState world, long building, int floor, WallEdge edge) =>
        (MarkOf(world, building, floor, edge)?.State ?? (Rules(world) is { } rules ? StartOf(rules, front: false) : Open)) != Open;

    /// <summary>#722: a porta da rua está fechada (ou trancada) agora; sem a regra de portas no cenário, aberta até alguém a marcar.</summary>
    public static bool FrontIsShut(WorldState world, Building building) =>
        FrontOf(building) is not { } front || (MarkOf(world, building.Id.Value, 0, front)?.State ?? (Rules(world) is { } rules ? StartOf(rules, front: true) : Open)) != Open;

    private static bool Set(WorldState world, PlanDoors rules, long building, int floor, WallEdge edge, bool front, int state, long who, string why, long nowMs) =>
        world.SetDoor(new DoorMark { Building = building, Floor = floor, Ax = edge.A.X, Ay = edge.A.Y, Bx = edge.B.X, By = edge.B.Y, State = state, Who = who, Why = why, SinceMs = nowMs }, StartOf(rules, front));

    /// <summary>A porta de dentro entre os cômodos <paramref name="a"/> e <paramref name="b"/> do andar, ou nula (sem porta: só parede).</summary>
    public static WallSegment? Between(CachedRooms rooms, int floor, Room a, Room b)
    {
        foreach (var door in rooms.Floors[floor].Doors)
        {
            var ra = rooms.RoomAt(floor, door.A);
            var rb = rooms.RoomAt(floor, door.B);
            if (ReferenceEquals(ra, a) && ReferenceEquals(rb, b) || ReferenceEquals(ra, b) && ReferenceEquals(rb, a)) return door;
        }

        return null;
    }

    /// <summary>Quanto a fronteira entre os dois cômodos abafa, em paredes: a porta aberta <c>openShare</c>, a fechada (ou sem porta) uma parede inteira.</summary>
    public static double Crossing(WorldState world, PlanDoors? rules, long building, CachedRooms rooms, int floor, Room a, Room b)
    {
        if (rules is null || Between(rooms, floor, a, b) is not { } door) return 1;
        return StateOf(world, rules, building, floor, door.Edge, front: false) == Open ? rules.OpenShare : 1;
    }

    /// <summary>A parede de fora para o barulho da rua: a porta da rua aberta deixa passar como a de dentro.</summary>
    public static double Outer(WorldState world, Building home)
    {
        if (Rules(world) is not { } rules || FrontOf(home) is not { } front) return 1;
        return StateOf(world, rules, home.Id.Value, 0, front, front: true) == Open ? rules.OpenShare : 1;
    }

    // ---------------------------------------------------------------- quem fecha, abre e tranca

    /// <summary>Quem deita (o NPC na cama, o corpo do jogador que dorme): fecha a porta do quarto se há por quê (alguém acordado em casa, outra pessoa dormindo no quarto, frio; no calor o casal deixa aberta) e,
    /// no escuro e sem ninguém acordado em casa, tranca a porta da rua.</summary>
    public static void LieDown(WorldState world, Npc sleeper)
    {
        if (Rules(world) is not { } rules || sleeper.Interior is not { } at || world.FindBuilding(at.Building) is not { Position: { } origin } building || world.ObjectCatalog is not { } catalog) return;
        long now = world.CurrentDate.TotalMilliseconds;
        var rooms = BuildingRooms.Of(building, catalog);
        int floor = at.Floor.Value;
        if (rooms.RoomAt(floor, at.LocalCell) is not { } room) return;
        bool awake = false, mate = false;
        foreach (var n in Around(world, building, sleeper))
        {
            if (n.CurrentAction != ActionType.Sleep) awake = true;
            else if (n.Interior is { } other && other.Floor.Value == floor && ReferenceEquals(rooms.RoomAt(floor, other.LocalCell), room)) mate = true;
        }

        double? feel = rules.ColdBelowC is null && rules.HotAboveC is null ? null : Feel(world, origin);
        bool cold = feel < rules.ColdBelowC, hot = feel > rules.HotAboveC;
        string? why = rules.CloseIfAwake && awake ? WhyAwake : rules.CloseIfMate && mate && !hot ? WhyMate : cold ? WhyCold : null;
        if (why is not null)
            foreach (var door in rooms.Floors[floor].Doors)
                if ((ReferenceEquals(rooms.RoomAt(floor, door.A), room) || ReferenceEquals(rooms.RoomAt(floor, door.B), room)) && StateOf(world, rules, building.Id.Value, floor, door.Edge, false) == Open)
                    Set(world, rules, building.Id.Value, floor, door.Edge, false, Closed, sleeper.Id.Value, why, now);
        if (rules.LockAtNight && !awake && RoomLighting.IsDarkIndoors(world, 0) && FrontOf(building) is { } front && StateOf(world, rules, building.Id.Value, 0, front, true) != Locked)
            Set(world, rules, building.Id.Value, 0, front, true, Locked, sleeper.Id.Value, WhyNight, now);
    }

    /// <summary>Quem vai fazer barulho em (<paramref name="floor"/>, <paramref name="at"/>) (o uso ou a conversa com volume no dado) fecha antes a porta aberta do cômodo de quem dorme em outro cômodo do andar (<c>bedroom.shutForNoise</c>):
    /// quem chega e liga a TV com o outro cochilando de porta aberta.</summary>
    public static void Shield(WorldState world, Npc actor, Building building, int floor, CellCoord at)
    {
        if (Rules(world) is not { ShutForNoise: true } rules || world.ObjectCatalog is not { } catalog || world.AliveNpcIndex.InsideOf(building.Id.Value) is not { } inside) return;
        CachedRooms? rooms = null;
        Room? here = null;
        long now = world.CurrentDate.TotalMilliseconds;
        foreach (var n in inside) // fechar a porta não mexe no índice de quem está no prédio: sem cópia
        {
            if (n.Id == actor.Id || n.CurrentAction != ActionType.Sleep || n.Interior is not { } body || body.Floor.Value != floor) continue;
            rooms ??= BuildingRooms.Of(building, catalog);
            if (floor < 0 || floor >= rooms.Floors.Length) return;
            here ??= rooms.RoomAt(floor, at);
            if (rooms.RoomAt(floor, body.LocalCell) is not { } room || ReferenceEquals(room, here)) continue;
            foreach (var door in rooms.Floors[floor].Doors)
                if ((ReferenceEquals(rooms.RoomAt(floor, door.A), room) || ReferenceEquals(rooms.RoomAt(floor, door.B), room)) && StateOf(world, rules, building.Id.Value, floor, door.Edge, false) == Open)
                    Set(world, rules, building.Id.Value, floor, door.Edge, false, Closed, actor.Id.Value, WhyNoise, now);
        }
    }

    /// <summary>Quem passa pela porta da rua (<paramref name="who"/> sai ou chega): destranca; quem sai por último tranca (<c>lockWhenEmpty</c>), senão fecha atrás de si. Verdadeiro se a porta estava aberta
    /// (ninguém a bate: sem o barulho da porta).</summary>
    public static bool PassFront(WorldState world, Building home, long who)
    {
        if (Rules(world) is not { } rules || FrontOf(home) is not { } front) return false;
        long now = world.CurrentDate.TotalMilliseconds;
        int state = StateOf(world, rules, home.Id.Value, 0, front, true);
        var walker = world.FindNpc(new NpcId(who));
        bool leaving = walker is not null && PlayerGround.InsideBuilding(world, walker) != home.Id.Value;
        if (leaving && rules.LockWhenEmpty && walker is not null && !Around(world, home, walker).Any())
        {
            Set(world, rules, home.Id.Value, 0, front, true, Locked, who, WhyEmpty, now);
            return state == Open;
        }

        if (state == Open) return true;
        if (state == Locked) Set(world, rules, home.Id.Value, 0, front, true, Closed, who, WhyPass, now);
        return false;
    }

    /// <summary>O corpo anda de (<paramref name="fromFloor"/>, <paramref name="from"/>) a (<paramref name="toFloor"/>, <paramref name="to"/>) dentro do prédio (o NPC que o motor põe no lugar, o trajeto do corpo do jogador
    /// até a peça, o passo livre que cruza uma porta): abre a porta fechada no caminho e a deixa aberta, a não ser que alguém do outro lado durma ou esteja num uso privado (aí fecha atrás de si), e faz os passos.</summary>
    public static void Trip(WorldState world, TickContext ctx, Npc walker, Building building, int fromFloor, CellCoord from, int toFloor, CellCoord to)
    {
        if (fromFloor == toFloor && from == to || world.ObjectCatalog is not { } catalog || Rhythm.Rules(world) is not { } rhythm) return;
        var rules = rhythm.Doors;
        bool marks = world.DoorStates?.AnyIn(building.Id.Value) == true || rules is not null && Parse(rules.InnerStart) != Open;
        if (!marks && (rhythm.Noise.Footsteps is null || !AnyAsleep(world, building, walker))) return; // de dia, com as portas como o dado as deixa, andar pela casa não custa nada
        long now = world.CurrentDate.TotalMilliseconds;
        var rooms = BuildingRooms.Of(building, catalog);
        var path = fromFloor == toFloor && fromFloor >= 0 && fromFloor < rooms.Floors.Length ? Path(rooms, fromFloor, from, to) : [];
        Span<(int Floor, int X, int Y)> points = path.Length <= 30 ? stackalloc (int, int, int)[2 + 2 * path.Length] : new (int, int, int)[2 + 2 * path.Length]; // sem alocar: o trajeto cabe na pilha
        int k = 0;
        points[k++] = (fromFloor, from.X, from.Y);
        foreach (var door in path)
        {
            points[k++] = (fromFloor, door.A.X, door.A.Y);
            points[k++] = (fromFloor, door.B.X, door.B.Y);
            if (rules is not null) Pass(world, rules, walker, building, rooms, fromFloor, door, now);
        }

        points[k] = (toFloor, to.X, to.Y);
        Noise.Footsteps(world, ctx, walker, building, points, now);
    }

    /// <summary>A porta fechada no caminho: quem passa a abre; fecha de novo atrás de si se alguém (fora ele) dorme ou está num uso privado num dos dois cômodos, senão a deixa aberta.</summary>
    private static void Pass(WorldState world, PlanDoors rules, Npc walker, Building building, CachedRooms rooms, int floor, WallSegment door, long now)
    {
        if (StateOf(world, rules, building.Id.Value, floor, door.Edge, false) == Open) return;
        var a = rooms.RoomAt(floor, door.A);
        var b = rooms.RoomAt(floor, door.B);
        if (world.AliveNpcIndex.InsideOf(building.Id.Value) is { } inside)
            foreach (var n in inside) // só quem tem o corpo num cômodo conta (sem o iterador de Around: o caminho é quente)
                if (n.Id != walker.Id && n.Interior is { } at && at.Floor.Value == floor && rooms.RoomAt(floor, at.LocalCell) is { } room && (ReferenceEquals(room, a) || ReferenceEquals(room, b))
                && (n.CurrentAction == ActionType.Sleep || PrivateUse(world, rules, n) is not null)) return;
        Set(world, rules, building.Id.Value, floor, door.Edge, false, Open, walker.Id.Value, WhyPass, now);
    }

    /// <summary>As portas no caminho de um cômodo a outro do andar (pela árvore de portas da planta: o caminho é único), em ordem.</summary>
    internal static WallSegment[] Path(CachedRooms rooms, int floor, CellCoord from, CellCoord to)
    {
        var start = rooms.RoomAt(floor, from);
        var goal = rooms.RoomAt(floor, to);
        if (start is null || goal is null || ReferenceEquals(start, goal)) return [];
        var list = rooms.Floors[floor].Rooms;
        int key = floor * 65536 + IndexOf(list, start) * 256 + IndexOf(list, goal);
        lock (rooms.DoorPaths)
        {
            if (rooms.DoorPaths.TryGetValue(key, out var cached)) return cached;
            var found = Search(rooms, floor, start, goal);
            rooms.DoorPaths[key] = found;
            return found;
        }
    }

    private static int IndexOf(IReadOnlyList<Room> rooms, Room room)
    {
        for (int i = 0; i < rooms.Count; i++)
            if (ReferenceEquals(rooms[i], room)) return i;
        return -1;
    }

    private static WallSegment[] Search(CachedRooms rooms, int floor, Room start, Room goal)
    {
        var doors = rooms.Floors[floor].Doors;
        var came = new Dictionary<Room, (Room From, WallSegment Door)>(ReferenceEqualityComparer.Instance);
        var queue = new Queue<Room>();
        queue.Enqueue(start);
        came[start] = (start, doors.Count > 0 ? doors[0] : null!);
        while (queue.Count > 0)
        {
            var room = queue.Dequeue();
            if (ReferenceEquals(room, goal)) break;
            foreach (var door in doors)
            {
                var ra = rooms.RoomAt(floor, door.A);
                var rb = rooms.RoomAt(floor, door.B);
                var next = ReferenceEquals(ra, room) ? rb : ReferenceEquals(rb, room) ? ra : null;
                if (next is null || came.ContainsKey(next)) continue;
                came[next] = (room, door);
                queue.Enqueue(next);
            }
        }

        if (!came.ContainsKey(goal)) return [];
        var path = new List<WallSegment>();
        for (var room = goal; !ReferenceEquals(room, start); room = came[room].From) path.Add(came[room].Door);
        path.Reverse();
        return path.ToArray();
    }

    /// <summary>A porta da rua da casa está aberta agora (a visita chama em vez de tocar).</summary>
    public static bool FrontIsOpen(WorldState world, Building home) =>
        Rules(world) is { } rules && FrontOf(home) is { } front && StateOf(world, rules, home.Id.Value, 0, front, true) == Open;

    /// <summary>O passo livre do corpo (o jogador que anda, não o trajeto até uma peça, já contado ao começar o uso) que troca de cômodo pela porta: abre/fecha a porta e faz os passos.</summary>
    public static void Step(WorldState world, TickContext ctx, Npc npc, CellCoord fromWorld, CellCoord toWorld)
    {
        if (npc.BodyTask is { Action: ObjectUsage.Action, Doing: false } || Rhythm.Rules(world) is not { } rhythm || rhythm.Doors is null && rhythm.Noise.Footsteps is null) return;
        if (PlayerGround.At(world, toWorld) is not { } to || PlayerGround.At(world, fromWorld) is not { } from || from.Building.Id != to.Building.Id || world.ObjectCatalog is not { } catalog) return;
        int floor = PlayerGround.FloorOf(npc);
        var rooms = BuildingRooms.Of(to.Building, catalog);
        if (floor < 0 || floor >= rooms.Floors.Length) return;
        var a = new CellCoord(fromWorld.X - from.Origin.X, fromWorld.Y - from.Origin.Y);
        var b = new CellCoord(toWorld.X - to.Origin.X, toWorld.Y - to.Origin.Y);
        if (ReferenceEquals(rooms.RoomAt(floor, a), rooms.RoomAt(floor, b))) return;
        Trip(world, ctx, npc, to.Building, floor, a, floor, b);
    }

    /// <summary>O passo livre do corpo para dentro de um cômodo trancado por quem está num uso privado: bate (uma vez) e não entra. O motivo da recusa, ou nulo.</summary>
    public static string? Barred(WorldState world, TickContext ctx, Npc npc, CellCoord fromWorld, CellCoord toWorld)
    {
        if (world.DoorStates is null || PlayerGround.At(world, toWorld) is not { } to) return null;
        var local = new CellCoord(toWorld.X - to.Origin.X, toWorld.Y - to.Origin.Y);
        if (Occupied(world, to.Building, PlayerGround.FloorOf(npc), local, npc) is not { } busy) return null;
        if (PlayerGround.At(world, fromWorld) is { } from && from.Building.Id == to.Building.Id && world.ObjectCatalog is { } catalog
            && ReferenceEquals(BuildingRooms.Of(to.Building, catalog).RoomAt(PlayerGround.FloorOf(npc), new CellCoord(fromWorld.X - from.Origin.X, fromWorld.Y - from.Origin.Y)), BuildingRooms.Of(to.Building, catalog).RoomAt(PlayerGround.FloorOf(npc), local))) return null;
        Knock(world, ctx, npc, busy.Mark, busy.Occupant);
        return $"move: {busy.Occupant.Name} está lá dentro com a porta fechada";
    }

    // ---------------------------------------------------------------- privacidade

    /// <summary>O uso privado (dado <c>privacy.uses</c>) que <paramref name="npc"/> faz agora (na fase de fazer), ou nulo.</summary>
    private static UseTarget? PrivateUse(WorldState world, PlanDoors rules, Npc npc) =>
        npc.BodyTask is { Action: ObjectUsage.Action, Doing: true, Use: { } use } task && rules.PrivateUses.Contains(use) && ObjectUsage.Resolve(world, task.Building, task.Piece, use) is { IsSuccess: true } r ? r.Value : null;

    /// <summary>Quem começou um uso privado (o banho, o vaso) fecha a porta do cômodo da peça (e tranca com <c>privacy.lock</c>). A mesma regra para o NPC e o corpo do jogador.</summary>
    public static void BeginPrivate(WorldState world, Npc npc, UseTarget target)
    {
        if (Rules(world) is not { } rules || !rules.PrivateUses.Contains(target.Use.Id) || world.ObjectCatalog is not { } catalog || target.Building.Position is not { } origin) return;
        var rooms = BuildingRooms.Of(target.Building, catalog);
        if (target.Floor < 0 || target.Floor >= rooms.Floors.Length || rooms.RoomAt(target.Floor, new CellCoord(target.Cell.X - origin.X, target.Cell.Y - origin.Y)) is not { } room) return;
        long now = world.CurrentDate.TotalMilliseconds;
        foreach (var door in rooms.Floors[target.Floor].Doors)
            if (ReferenceEquals(rooms.RoomAt(target.Floor, door.A), room) || ReferenceEquals(rooms.RoomAt(target.Floor, door.B), room))
                Set(world, rules, target.Building.Id.Value, target.Floor, door.Edge, false, rules.PrivateLock ? Locked : Closed, npc.Id.Value, WhyPrivacy, now);
    }

    /// <summary>O uso privado acabou (ou foi interrompido): quem o fazia destranca e abre a porta que fechou ao sair.</summary>
    public static void EndPrivate(WorldState world, Npc npc, BodyTask task)
    {
        if (Rules(world) is not { } rules || task.Use is not { } use || !rules.PrivateUses.Contains(use) || world.DoorStates is not { } ledger) return;
        long now = world.CurrentDate.TotalMilliseconds;
        foreach (var mark in ledger.Marks.FindAll(m => m.Building == task.Building && m.Who == npc.Id.Value && m.Why == WhyPrivacy))
            Set(world, rules, mark.Building, mark.Floor, new WallEdge(new CellCoord(mark.Ax, mark.Ay), new CellCoord(mark.Bx, mark.By)), false, Open, npc.Id.Value, WhyPass, now);
    }

    /// <summary>A porta fechada por quem está num uso privado no cômodo da célula (<paramref name="local"/>), e quem está lá dentro; nulo se o cômodo está livre (ou a porta aberta). Quem está lá dentro não se barra.</summary>
    public static (DoorMark Mark, Npc Occupant)? Occupied(WorldState world, Building building, int floor, CellCoord local, Npc except)
    {
        if (world.DoorStates is not { } ledger || !ledger.AnyIn(building.Id.Value) || Rules(world) is not { PrivateUses.Count: > 0 } rules || world.ObjectCatalog is not { } catalog) return null;
        CachedRooms? rooms = null;
        Room? room = null;
        foreach (var mark in ledger.Marks)
        {
            if (mark.Building != building.Id.Value || mark.Floor != floor || mark.State == Open || mark.Why != WhyPrivacy || mark.Who == except.Id.Value) continue;
            if (world.FindNpc(new NpcId(mark.Who)) is not { IsAlive: true } occupant || PrivateUse(world, rules, occupant) is not { } use || use.Building.Id != building.Id) continue;
            rooms ??= BuildingRooms.Of(building, catalog);
            room ??= rooms.RoomAt(floor, local);
            var origin = building.Position!.Value;
            if (room is null || use.Floor != floor || !ReferenceEquals(rooms.RoomAt(floor, new CellCoord(use.Cell.X - origin.X, use.Cell.Y - origin.Y)), room)) continue;
            if (except.Interior is { } here && here.Building == building.Id && here.Floor.Value == floor && ReferenceEquals(rooms.RoomAt(floor, here.LocalCell), room)) return null; // quem já estava dentro não se barra
            return (mark, occupant);
        }

        return null;
    }

    /// <summary>#412: os dois usos são no mesmo cômodo e um deles é privado: não podem ser ao mesmo tempo.</summary>
    internal static bool PrivateTogether(WorldState world, UseTarget a, UseTarget b)
    {
        if (a.Building.Id != b.Building.Id || a.Floor != b.Floor || Rules(world) is not { } rules || !rules.PrivateUses.Contains(a.Use.Id) && !rules.PrivateUses.Contains(b.Use.Id)
            || world.ObjectCatalog is not { } catalog || a.Building.Position is not { } origin) return false;
        var rooms = BuildingRooms.Of(a.Building, catalog);
        return a.Floor >= 0 && a.Floor < rooms.Floors.Length && rooms.RoomAt(a.Floor, new CellCoord(a.Cell.X - origin.X, a.Cell.Y - origin.Y)) is { } room
            && ReferenceEquals(room, rooms.RoomAt(b.Floor, new CellCoord(b.Cell.X - origin.X, b.Cell.Y - origin.Y)));
    }

    /// <summary>#922: quando <paramref name="npc"/> começa de fato o uso <paramref name="mine"/> no passo de hora cheia: em <paramref name="now"/>, ou quando acaba o uso em curso de outra pessoa na mesma peça ou, se um dos
    /// dois é privado, no mesmo cômodo. Quem decide na mesma hora cheia tem o corpo ainda na entrada da casa, e <see cref="Occupied"/> e <see cref="Present"/> (pela célula do corpo) não o viam lá dentro. Ninguém perde a vez nem muda de plano.</summary>
    internal static long TurnMs(WorldState world, Npc npc, UseTarget mine, long now)
    {
        if (Rules(world) is not { PrivateUses.Count: > 0 }) return now;
        long start = now;
        foreach (var other in world.AliveNpcIndex.Alive) // como em OccupiedBy: pelo uso em curso, não pelo corpo
            if (other.Id != npc.Id && other.BodyTask is { Action: ObjectUsage.Action, Doing: true, Use: { } use } task && task.Building == mine.Building.Id.Value && task.UntilMs > start
                && ObjectUsage.Resolve(world, task.Building, task.Piece, use) is { IsSuccess: true, Value: { } theirs } && (task.Piece == mine.Piece && mine.Use.Occupies && theirs.Use.Occupies || PrivateTogether(world, mine, theirs)))
                start = task.UntilMs;
        return start;
    }

    /// <summary>Outra pessoa (fora <paramref name="except"/>) com o corpo no cômodo da célula agora: quem vai tomar banho espera ela sair.</summary>
    public static Npc? Present(WorldState world, Building building, int floor, CellCoord local, Npc except)
    {
        if (world.ObjectCatalog is not { } catalog || world.AliveNpcIndex.InsideOf(building.Id.Value) is not { } inside) return null;
        var rooms = BuildingRooms.Of(building, catalog);
        if (floor < 0 || floor >= rooms.Floors.Length || rooms.Floors[floor].Rooms.Count < 2 || rooms.RoomAt(floor, local) is not { } room) return null;
        Npc? found = null;
        foreach (var n in inside)
            if (n.Id != except.Id && n.Interior is { } at && at.Floor.Value == floor && ReferenceEquals(rooms.RoomAt(floor, at.LocalCell), room) && (found is null || n.Id.Value < found.Id.Value)) found = n;
        return found;
    }

    /// <summary>Quem está à toa no cômodo (corpo de NPC acordado, sem uso em curso: o corpo do NPC fica onde o último uso acabou) sai para o cômodo vizinho, pela porta, para o outro começar o uso privado; devolve se saiu.
    /// Quem está usando algo ali, dorme, está preso ali (#1123) ou é conduzido por um jogador não é tirado: o uso espera.</summary>
    public static bool StepOut(WorldState world, Building building, int floor, Npc idle)
    {
        if (idle.ControllerId is not null || idle.CurrentAction == ActionType.Sleep || idle.BodyTask is { Doing: true } || idle.Interior is not { } at || world.ObjectCatalog is not { } catalog || world.IsHeld(idle.Id)) return false;
        var rooms = BuildingRooms.Of(building, catalog);
        var room = rooms.RoomAt(floor, at.LocalCell);
        foreach (var door in rooms.Floors[floor].Doors)
        {
            var (inside, outside) = ReferenceEquals(rooms.RoomAt(floor, door.A), room) ? (door.A, door.B) : ReferenceEquals(rooms.RoomAt(floor, door.B), room) ? (door.B, door.A) : (door.A, door.A);
            if (inside == outside || rooms.RoomAt(floor, outside) is null) continue;
            if (InteriorEntry.TryEnter(world, idle, building.Id, new LivingWorld.Domain.Geography.Spatial.FloorLevel(floor), outside).IsSuccess) return true;
        }

        return false;
    }

    /// <summary><paramref name="target"/> está num uso privado com a porta do cômodo fechada e <paramref name="actor"/> está do lado de fora: a conversa (que poria um ao lado do outro) não começa.</summary>
    public static bool Behind(WorldState world, Npc actor, Npc target)
    {
        if (world.DoorStates is null || target.BodyTask is not { Action: ObjectUsage.Action, Doing: true } task || world.FindBuilding(new BuildingId(task.Building)) is not { Position: { } origin } building) return false;
        if (Rules(world) is not { } rules || PrivateUse(world, rules, target) is not { } use) return false;
        return Occupied(world, building, use.Floor, new CellCoord(use.Cell.X - origin.X, use.Cell.Y - origin.Y), actor) is { } busy && busy.Occupant.Id == target.Id;
    }

    /// <summary>Quem quer entrar no cômodo trancado bate na porta, uma vez por fechamento (o barulho da batida, <c>noise.events.knock</c>, e o aviso a quem conduz um dos dois).</summary>
    public static void Knock(WorldState world, TickContext ctx, Npc who, DoorMark mark, Npc occupant)
    {
        if (mark.Knocks?.Contains(who.Id.Value) == true || world.FindBuilding(new BuildingId(mark.Building)) is not { } building) return;
        world.NoteKnock(mark, who.Id.Value);
        long now = world.CurrentDate.TotalMilliseconds;
        Noise.Emit(world, ctx, building, mark.Floor, mark.Ax, mark.Ay, Rhythm.Rules(world)?.Noise.Events?.GetValueOrDefault(Noise.EventKnock)?.Db ?? 0, who.Id.Value, now, Rhythm.Rules(world)!.Noise,
            Rhythm.Rules(world)?.Noise.Events?.GetValueOrDefault(Noise.EventKnock)?.Name, salt: "-" + Noise.EventKnock);
        foreach (var body in new[] { who, occupant })
            if (body.ControllerId is not null) HomePlan.Note(world, body, now, HomePlan.SaidKnock(world, who, occupant));
    }

    // ---------------------------------------------------------------- a porta da rua ao calor

    /// <summary>De dia, com o calor do dado (<c>front.airAboveC</c>) e alguém da casa acordado lá dentro, a porta da rua fica aberta para ventilar; sem isso, quem está em casa a fecha. Conferido a cada <c>front.checkMin</c>.</summary>
    public static void Tick(WorldState world)
    {
        if (Rules(world) is not { AirAboveC: { } air } rules || world.Weather is null) return;
        long now = world.CurrentDate.TotalMilliseconds, every = Math.Max(1, rules.CheckMin) * 60_000L;
        if (now / every == (now - Math.Max(1, world.TickDeltaMs)) / every) return;
        bool dark = RoomLighting.IsDarkIndoors(world, 0);
        foreach (var household in world.Households)
        {
            if (household.Dwelling is not { } dwelling || world.FindBuilding(dwelling) is not { Position: { } origin } home || FrontOf(home) is not { } front) continue;
            int state = StateOf(world, rules, home.Id.Value, 0, front, true);
            if (state == Locked) continue; // trancada à noite ou com a casa vazia: quem chega destranca
            Npc? awake = null;
            foreach (var id in household.Members)
                if (world.FindNpc(id) is { IsAlive: true } m && m.CurrentAction is not (ActionType.Sleep or ActionType.Travel) && PlayerGround.InsideBuilding(world, m) == home.Id.Value) { awake = m; break; }
            bool want = !dark && awake is not null && Feel(world, origin) >= air;
            if (want == (state == Open)) continue;
            Set(world, rules, home.Id.Value, 0, front, true, want ? Open : Closed, awake?.Id.Value ?? 0, WhyAir, now);
        }
    }

    // ---------------------------------------------------------------- leitura

    /// <summary>As portas do prédio e o estado de cada uma, para o cliente desenhar; nulo sem o bloco <c>doors</c> no dado.</summary>
    public static IReadOnlyList<DoorView>? View(WorldState world, Building building)
    {
        if (Rules(world) is not { } rules || world.ObjectCatalog is not { } catalog) return null;
        var rooms = BuildingRooms.Of(building, catalog);
        var list = new List<DoorView>();
        if (FrontOf(building) is { } front)
        {
            var mark = MarkOf(world, building.Id.Value, 0, front);
            list.Add(new DoorView(0, front.A, front.B, true, Name(mark?.State ?? StartOf(rules, true)), mark?.Why));
        }

        for (int floor = 0; floor < rooms.Floors.Length; floor++)
            foreach (var door in rooms.Floors[floor].Doors)
            {
                var mark = MarkOf(world, building.Id.Value, floor, door.Edge);
                list.Add(new DoorView(floor, door.Edge.A, door.Edge.B, false, Name(mark?.State ?? StartOf(rules, false)), mark?.Why));
            }

        return list;
    }

    /// <summary>Quem mais está no prédio agora (fora <paramref name="except"/>): os que têm o corpo dentro e os da casa no térreo sem posição (o corpo conduzido).</summary>
    private static IEnumerable<Npc> Around(WorldState world, Building building, Npc except)
    {
        if (world.AliveNpcIndex.InsideOf(building.Id.Value) is { } inside)
            foreach (var n in inside)
                if (n.Id != except.Id) yield return n;
        foreach (var household in world.Households)
        {
            if (household.Dwelling != building.Id) continue;
            foreach (var id in household.Members)
                if (id != except.Id && world.FindNpc(id) is { IsAlive: true, Interior: null } m && PlayerGround.InsideBuilding(world, m) == building.Id.Value) yield return m;
        }
    }

    private static bool AnyAsleep(WorldState world, Building building, Npc except)
    {
        if (world.AliveNpcIndex.InsideOf(building.Id.Value) is not { } inside) return false;
        foreach (var n in inside)
            if (n.Id != except.Id && n.CurrentAction == ActionType.Sleep) return true;
        return false;
    }

    /// <summary>A temperatura de fora na porta da casa agora (o tempo do motor); sem o tempo, nula.</summary>
    private static double? Feel(WorldState world, CellCoord at) =>
        world.Weather is null ? null : WeatherNow.TemperatureAt(world, at, world.CurrentDate.TotalHours);
}
