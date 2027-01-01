using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#325: a porta como estado do mundo (aberta, fechada, trancada) e o barulho dos passos. Quem fecha e por quê (o banho, o deitar, a saída, o calor), o barulho que passa pela porta aberta e não pela fechada,
/// os passos que acordam só quem dorme leve, a privacidade (bate e espera) e a visita (chama na porta aberta). Tudo no dado (<c>DayPlan.rhythm.doors</c>, <c>noise.footsteps</c>), a mesma regra para o NPC e o corpo do jogador.
/// Cada teste diz o controle (o botão do dado ou o estado da porta) com que ele falharia.</summary>
public class Doors325Tests
{
    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler, new AllEvents());

    private static JsonObject Plan() => JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["DayPlan"]!.DeepClone().AsObject();

    /// <summary>Edita o plano do dia do catálogo (<c>rhythm</c>) antes de carregar o mundo.</summary>
    private static Action<JsonObject> Rhythm_(Action<JsonObject> edit) => root =>
    {
        var plan = Plan();
        edit(plan["rhythm"]!.AsObject());
        root["DayPlan"] = plan;
    };

    private static bool NoiseWoke(WorldState world, Npc npc) => world.Careers?.Rhythms?.FirstOrDefault(r => r.Npc == npc.Id.Value) is { InterruptedMs: > 0 };

    private static long Interrupted(WorldState world, Npc npc) => world.Careers?.Rhythms?.FirstOrDefault(r => r.Npc == npc.Id.Value)?.InterruptedMs ?? 0;

    private static (int Floor, CellCoord Cell) Bed(WorldState world, Building home)
    {
        var bed = HomeFurniture.Of(home, world.ObjectCatalog!).First(p => p.Id == "bed").Spot!.Value;
        return (bed.Floor, bed.Cell);
    }

    private static void LayDown(WorldState world, Npc npc, Building home, int level, long atMs)
    {
        var (floor, cell) = Bed(world, home);
        npc.SetCurrentActionAtMs(ActionType.Sleep, atMs);
        npc.SetSleep(level, atMs / WorldMillis.PerHour);
        Assert.True(InteriorEntry.TryEnter(world, npc, home.Id, new FloorLevel(floor), cell).IsSuccess);
    }

    private static void Run(Run run, long ms, int step = 60_000)
    {
        long until = run.World.CurrentDate.TotalMilliseconds + ms;
        while (run.World.CurrentDate.TotalMilliseconds < until) run.Clock.Tick(run.World, step);
    }

    private static CachedRooms Rooms(WorldState world, Building home) => BuildingRooms.Of(home, world.ObjectCatalog!);

    /// <summary>A porta de dentro do cômodo <paramref name="kind"/> (a casa do sandbox: o quarto e o banheiro abrem para a sala).</summary>
    private static WallEdge DoorOf(WorldState world, Building home, string kind)
    {
        var rooms = Rooms(world, home);
        return rooms.Floors[0].Doors.Single(d => rooms.RoomAt(0, d.A)?.Kind == kind || rooms.RoomAt(0, d.B)?.Kind == kind).Edge;
    }

    private static int State(WorldState world, Building home, WallEdge edge, bool front = false) => Doors.StateOf(world, Doors.Rules(world)!, home.Id.Value, 0, edge, front);

    private static void Force(WorldState world, Building home, WallEdge edge, int state, bool front = false) =>
        world.SetDoor(new DoorMark { Building = home.Id.Value, Floor = 0, Ax = edge.A.X, Ay = edge.A.Y, Bx = edge.B.X, By = edge.B.Y, State = state, Why = "test" }, front ? Doors.Closed : Doors.Open);

    private static int PieceOf(WorldState world, Building home, string id) => HomeFurniture.Of(home, world.ObjectCatalog!).ToList().FindIndex(p => p.Id == id);

    private static CellCoord Local(Building home, CellCoord world) => new(world.X - home.Position!.Value.X, world.Y - home.Position!.Value.Y);

    // ---------------------------------------------------------------- o barulho pela porta

    /// <summary>Marina liga a TV da sala por 2,5 h quando Rafael dorme no quarto há 5 h (o sono leve), com a porta do quarto no estado <paramref name="door"/> (ninguém a fecha: <c>shutForNoise</c> desligado).</summary>
    private static bool TvWakes(ulong seed, int door)
    {
        var run = Couple(body: false, startHour: 3, seed: seed, edit: Rhythm_(r => r["doors"]!["bedroom"]!["shutForNoise"] = false));
        var world = run.World;
        var home = HomeLife.HomeOf(world, run.Rafael)!;
        long now = world.CurrentDate.TotalMilliseconds, until = now + 150 * 60_000L;
        LayDown(world, run.Rafael, home, 60, now - 5 * WorldMillis.PerHour);
        Force(world, home, DoorOf(world, home, "quarto"), door);
        int tv = PieceOf(world, home, "tv");
        var target = ObjectUsage.Resolve(world, home.Id.Value, tv, "watch").Value!;
        Assert.True(InteriorEntry.TryEnter(world, run.Marina, home.Id, new FloorLevel(target.Floor), Local(home, target.Cell)).IsSuccess);
        run.Marina.SetCurrentActionAtMs(ActionType.Idle, now);
        run.Marina.SetBodyTask(new BodyTask(ObjectUsage.Action, now, until) { Use = "watch", Building = home.Id.Value, Piece = tv, Doing = true, LastMs = now });
        Noise.FromUse(world, Ctx(world), run.Marina, target, now);
        Noise.Keep(world, Ctx(world), run.Marina, "watch", now, until);
        Assert.Equal(door, State(world, home, DoorOf(world, home, "quarto")));
        Run(run, 150 * 60_000L);
        return NoiseWoke(world, run.Rafael);
    }

    [Fact]
    public void With_the_bedroom_door_open_the_tv_in_the_living_room_wakes_more_than_with_it_closed()
    {
        // o aceite da issue. Controle: a porta do quarto fechada (abafa como parede)
        var seeds = Enumerable.Range(1, 16).Select(i => (ulong)(325 + i)).ToList();
        int open = seeds.Count(s => TvWakes(s, Doors.Open)), closed = seeds.Count(s => TvWakes(s, Doors.Closed));
        Assert.True(open > closed, $"porta aberta acordou {open} de {seeds.Count}, fechada {closed}");
        Assert.True(open >= closed + 6, $"com a porta aberta a TV acordou {open} de {seeds.Count}, fechada {closed}");
    }

    [Fact]
    public void An_open_door_lets_a_share_of_the_wall_through_and_without_the_doors_block_every_room_change_is_a_wall()
    {
        var run = Couple(body: false, startHour: 22, seed: 325);
        var world = run.World;
        var home = HomeLife.HomeOf(world, run.Rafael)!;
        var rooms = Rooms(world, home);
        var tv = Local(home, ObjectUsage.Resolve(world, home.Id.Value, PieceOf(world, home, "tv"), "watch").Value!.Cell);
        var (_, bed) = Bed(world, home);
        var door = DoorOf(world, home, "quarto");
        Assert.Equal(Doors.Rules(world)!.OpenShare, Noise.Through(world, Doors.Rules(world), home, rooms, 0, tv, 0, bed), 6);
        Force(world, home, door, Doors.Closed);
        Assert.Equal(1.0, Noise.Through(world, Doors.Rules(world), home, rooms, 0, tv, 0, bed), 6);
        Assert.Equal(Noise.Walls(rooms, 0, tv, 0, bed), Noise.Through(world, null, home, rooms, 0, tv, 0, bed), 6); // controle: sem o bloco, a conta de antes (#283)
    }

    [Fact]
    public void Who_makes_noise_first_shuts_the_door_of_who_sleeps_and_without_the_rule_the_door_stays_open()
    {
        foreach (bool shut in new[] { true, false })
        {
            var run = Couple(body: false, startHour: 22, seed: 325, edit: shut ? null : Rhythm_(r => r["doors"]!["bedroom"]!["shutForNoise"] = false));
            var world = run.World;
            var home = HomeLife.HomeOf(world, run.Rafael)!;
            LayDown(world, run.Rafael, home, 30, world.CurrentDate.TotalMilliseconds);
            var target = ObjectUsage.Resolve(world, home.Id.Value, PieceOf(world, home, "tv"), "watch").Value!;
            Noise.FromUse(world, Ctx(world), run.Marina, target, world.CurrentDate.TotalMilliseconds);
            Assert.Equal(shut ? Doors.Closed : Doors.Open, State(world, home, DoorOf(world, home, "quarto")));
            if (shut) Assert.Equal((Doors.WhyNoise, run.Marina.Id.Value), (Doors.MarkOf(world, home.Id.Value, 0, DoorOf(world, home, "quarto"))!.Why, Doors.MarkOf(world, home.Id.Value, 0, DoorOf(world, home, "quarto"))!.Who));
        }
    }

    [Fact]
    public void Who_leaves_for_the_shift_shuts_the_door_of_who_naps_before_the_front_door_and_without_the_rule_it_stays_open()
    {
        foreach (bool shut in new[] { true, false })
        {
            var run = Couple(body: false, startHour: 14, seed: 325, edit: shut ? null : Rhythm_(r => r["doors"]!["bedroom"]!["shutForNoise"] = false));
            var world = run.World;
            var home = HomeLife.HomeOf(world, run.Rafael)!;
            long now = world.CurrentDate.TotalMilliseconds;
            LayDown(world, run.Rafael, home, 30, now);
            Assert.Equal(Doors.Open, State(world, home, DoorOf(world, home, "quarto"))); // cochilo sozinho de dia: aberta
            Noise.AtDoor(world, Ctx(world), home, run.Marina.Id.Value, Noise.EventDoor, now); // Marina sai para o turno (CareerWork.Depart)
            Assert.Equal(shut ? Doors.Closed : Doors.Open, State(world, home, DoorOf(world, home, "quarto")));
        }
    }

    // ---------------------------------------------------------------- quem fecha o quarto ao deitar

    /// <summary>Rafael deita; <paramref name="marina"/> diz onde está a Marina (acordada na sala, dormindo na mesma cama ou fora de casa). O estado da porta do quarto depois.</summary>
    private static int AfterLyingDown(string marina, double coldBelow, double hotAbove)
    {
        var run = Couple(body: false, startHour: 22, seed: 325, edit: Rhythm_(r => { r["doors"]!["bedroom"]!["coldBelowC"] = coldBelow; r["doors"]!["bedroom"]!["hotAboveC"] = hotAbove; }));
        var world = run.World;
        var home = HomeLife.HomeOf(world, run.Rafael)!;
        long now = world.CurrentDate.TotalMilliseconds;
        switch (marina)
        {
            case "awake":
                var sofa = ObjectUsage.Resolve(world, home.Id.Value, PieceOf(world, home, "tv"), "watch").Value!;
                Assert.True(InteriorEntry.TryEnter(world, run.Marina, home.Id, new FloorLevel(0), Local(home, sofa.Cell)).IsSuccess);
                run.Marina.SetCurrentActionAtMs(ActionType.Idle, now);
                break;
            case "asleep":
                LayDown(world, run.Marina, home, 30, now);
                break;
            default:
                run.Marina.ExitBuilding();
                run.Marina.MoveTo(LivingWorld.Simulation.Players.PlayerGround.DoorOf(home)!.Value.Doorstep, 0);
                run.Marina.SetCurrentActionAtMs(ActionType.Idle, now);
                break;
        }

        LayDown(world, run.Rafael, home, 30, now);
        Doors.LieDown(world, run.Rafael);
        return State(world, home, DoorOf(world, home, "quarto"));
    }

    [Fact]
    public void Who_lies_down_shuts_the_bedroom_for_the_one_awake_the_couple_and_the_cold_and_alone_or_in_the_heat_leaves_it_open()
    {
        Assert.Equal(Doors.Closed, AfterLyingDown("awake", -60, 60)); // o barulho e a luz de quem está acordado
        Assert.Equal(Doors.Closed, AfterLyingDown("asleep", -60, 60)); // o casal
        Assert.Equal(Doors.Closed, AfterLyingDown("out", 60, 60)); // o frio, sozinho
        Assert.Equal(Doors.Open, AfterLyingDown("out", -60, 60)); // controle: sozinho, sem frio
        Assert.Equal(Doors.Open, AfterLyingDown("asleep", -60, -60)); // controle: o casal no calor deixa aberta
        Assert.Equal(Doors.Closed, AfterLyingDown("awake", -60, -60)); // o calor não abre contra o barulho de quem está acordado
    }

    [Fact]
    public void In_a_real_night_the_couple_sleeps_with_the_bedroom_door_shut_and_the_front_door_locked()
    {
        var run = Couple(body: false, startHour: 20, seed: 275);
        var world = run.World;
        var home = HomeLife.HomeOf(world, run.Rafael)!;
        while (world.CurrentDate.TotalMilliseconds / WorldMillis.PerHour % 24 != 2) run.Host.Cycle(run.Service);
        Assert.Equal(ActionType.Sleep, run.Rafael.CurrentAction);
        Assert.Equal(ActionType.Sleep, run.Marina.CurrentAction);
        Assert.Equal(Doors.Closed, State(world, home, DoorOf(world, home, "quarto")));
        Assert.Equal(Doors.Locked, State(world, home, Doors.FrontOf(home)!.Value, front: true));
    }

    // ---------------------------------------------------------------- a porta da rua

    [Fact]
    public void The_last_to_bed_locks_the_front_door_and_who_leaves_unlocks_it_and_the_last_to_leave_locks_it_again()
    {
        var run = Couple(body: false, startHour: 23, seed: 325);
        var world = run.World;
        var home = HomeLife.HomeOf(world, run.Rafael)!;
        var front = Doors.FrontOf(home)!.Value;
        long now = world.CurrentDate.TotalMilliseconds;
        var sofa = ObjectUsage.Resolve(world, home.Id.Value, PieceOf(world, home, "tv"), "watch").Value!;
        Assert.True(InteriorEntry.TryEnter(world, run.Marina, home.Id, new FloorLevel(0), Local(home, sofa.Cell)).IsSuccess);
        run.Marina.SetCurrentActionAtMs(ActionType.Idle, now);
        LayDown(world, run.Rafael, home, 30, now);
        Doors.LieDown(world, run.Rafael);
        Assert.Equal(Doors.Closed, State(world, home, front, true)); // Marina ainda está acordada: quem tranca é o último
        LayDown(world, run.Marina, home, 30, now);
        Doors.LieDown(world, run.Marina);
        Assert.Equal(Doors.Locked, State(world, home, front, true));

        var step = LivingWorld.Simulation.Players.PlayerGround.DoorOf(home)!.Value.Doorstep;
        foreach (var (who, expected) in new[] { (run.Marina, Doors.Closed), (run.Rafael, Doors.Locked) })
        {
            who.ExitBuilding();
            who.MoveTo(step, 0);
            who.SetCurrentActionAtMs(ActionType.Idle, now);
            Noise.AtDoor(world, Ctx(world), home, who.Id.Value, Noise.EventDoor, now); // o gancho de quem sai para o turno (CareerWork.Depart)
            Assert.Equal(expected, State(world, home, front, true)); // Marina sai: destranca e fecha (Rafael fica); Rafael sai por último: tranca
        }
    }

    [Fact]
    public void In_the_heat_of_the_day_with_someone_awake_at_home_the_front_door_stays_open_to_air_and_without_the_heat_it_stays_closed()
    {
        foreach (double air in new[] { -60.0, 60.0 })
        {
            var run = Couple(body: false, startHour: 11, seed: 325, edit: Rhythm_(r => r["doors"]!["front"]!["airAboveC"] = air));
            var world = run.World;
            var home = HomeLife.HomeOf(world, run.Rafael)!;
            world.Careers!.RemoveJob(run.Rafael.Id.Value);
            run.Rafael.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
            var cell = Local(home, ObjectUsage.Resolve(world, home.Id.Value, PieceOf(world, home, "tv"), "watch").Value!.Cell);
            Assert.True(InteriorEntry.TryEnter(world, run.Rafael, home.Id, new FloorLevel(0), cell).IsSuccess);
            Run(run, 31 * 60_000L);
            Assert.Equal(air < 0 ? Doors.Open : Doors.Closed, State(world, home, Doors.FrontOf(home)!.Value, true));
            Assert.Equal(air < 0, Doors.FrontIsOpen(world, home));
        }
    }

    /// <summary>A visita de verdade (<see cref="Visits"/>) chega à casa do casal; Marina dorme no quarto; só o chamado na porta (<c>call</c>) faz barulho (a campainha saiu do dado). <paramref name="air"/>: a porta da rua aberta no calor.</summary>
    private static bool CallWakes(bool air)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = 272UL;
        Rhythm_(r =>
        {
            var nz = r["noise"]!.AsObject();
            nz["uses"] = new JsonObject();
            nz["social"] = new JsonObject();
            nz.Remove("continuous");
            nz.Remove("footsteps");
            nz["events"]!.AsObject().Remove("doorbell");
            nz["events"]!["call"]!["db"] = 120;
            r["doors"]!["bedroom"]!["closeIfAwake"] = false;
            r["doors"]!["front"]!["airAboveC"] = air ? -60 : 60;
        })(root);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, clock) = loaded.Value;
        world.UsePlayers(null);
        world.ClearOpeningPass();
        while (world.CurrentDate.TotalMilliseconds / WorldMillis.PerHour % 24 != 15) clock.Tick(world, 1000); // #410 (AD-328): de tarde, entre as refeições (às 11 o almoço da Dona Lúcia é um uso da casa e ela come antes de sair, #297)
        var marina = world.Npcs.Single(n => n.Name == "Marina");
        var rafael = world.Npcs.Single(n => n.Name == "Rafael");
        var lucia = world.Npcs.Single(n => n.Name == "Dona Lúcia");
        world.Careers!.RemoveJob(rafael.Id.Value);
        foreach (var n in new[] { rafael, lucia })
        {
            var h = world.FindHousehold(n.Household!.Value)!;
            n.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
            if (n.CurrentLocation != h.Location) n.MoveTo(h.Location, 0);
        }

        var home = HomeLife.HomeOf(world, marina)!;
        LayDown(world, marina, home, 40, world.CurrentDate.TotalMilliseconds - 5 * WorldMillis.PerHour);
        for (int i = 0; i < 6000 && Visits.Of(world, lucia.Id.Value) is null; i++)
        {
            lucia.SetSocial(45, world.CurrentDate.TotalHours);
            clock.Tick(world, 500);
            Visits.TryDecide(world, Ctx(world), lucia);
        }

        Assert.Equal(home.Id.Value, Visits.Of(world, lucia.Id.Value)?.Building);
        long until = world.CurrentDate.TotalMilliseconds + 5 * 60_000L;
        while (Visits.Of(world, lucia.Id.Value) is { Stage: "walk" } && world.CurrentDate.TotalMilliseconds < until) clock.Tick(world, 500);
        Assert.NotEqual("walk", Visits.Of(world, lucia.Id.Value)?.Stage);
        Assert.Equal(air, Doors.FrontIsOpen(world, home));
        return NoiseWoke(world, marina);
    }

    [Fact]
    public void At_the_open_front_door_the_visitor_calls_instead_of_ringing_the_bell()
    {
        Assert.True(CallWakes(air: true), "a porta aberta: a visita chama (call), e o chamado acorda");
        Assert.False(CallWakes(air: false)); // controle: a porta fechada, a visita toca a campainha (que saiu do dado): ninguém acorda
    }

    // ---------------------------------------------------------------- os passos

    /// <summary>Rafael dorme há 5 h (sono leve) na cama do casal às 3 h; Marina levanta da mesma cama e vai ao vaso (o trajeto do motor). Verdadeiro se os passos o acordaram, e a sensibilidade dele.</summary>
    private static (bool Woke, double Sensitivity) StepsWake(ulong seed, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, startHour: 3, seed: seed, edit: Rhythm_(r => { r["noise"]!["uses"] = new JsonObject(); edit?.Invoke(r); }));
        var world = run.World;
        var home = HomeLife.HomeOf(world, run.Rafael)!;
        long now = world.CurrentDate.TotalMilliseconds;
        LayDown(world, run.Rafael, home, 80, now - 5 * WorldMillis.PerHour);
        LayDown(world, run.Marina, home, 80, now - 5 * WorldMillis.PerHour);
        run.Marina.SetCurrentActionAtMs(ActionType.Idle, now);
        var (_, bed) = Bed(world, home);
        var toilet = Local(home, ObjectUsage.Resolve(world, home.Id.Value, PieceOf(world, home, "toilet"), "toilet").Value!.Cell);
        Doors.Trip(world, Ctx(world), run.Marina, home, 0, bed, 0, toilet);
        return (NoiseWoke(world, run.Rafael), Rhythm.Rules(world) is { } r ? Noise.Sensitivity(world, run.Rafael, r.Noise) : 0);
    }

    [Fact]
    public void Footsteps_at_night_wake_only_light_sleepers_now_and_then_and_without_footsteps_in_the_data_nobody()
    {
        var draws = Enumerable.Range(1, 60).Select(i => StepsWake((ulong)(1000 + i))).ToList();
        int woke = draws.Count(d => d.Woke);
        Assert.True(woke >= 2, $"os passos acordaram {woke} de {draws.Count}");
        Assert.True(woke <= draws.Count / 4, $"de vez em quando: {woke} de {draws.Count}");
        Assert.All(draws.Where(d => d.Woke), d => Assert.True(d.Sensitivity < 0, $"acordou quem tem sono pesado (sensibilidade {d.Sensitivity:F1})")); // só o sono leve
        Assert.Equal(0, Enumerable.Range(1, 60).Count(i => StepsWake((ulong)(1000 + i), r => r["noise"]!.AsObject().Remove("footsteps")).Woke)); // controle: sem `noise.footsteps`
    }

    [Fact]
    public void Footsteps_are_louder_by_day_than_tiptoed_at_night_and_the_wooden_floor_creaks()
    {
        // o volume dos passos: o escuro (`nightDb`) e o piso (`floors.wood`). Controle: zerados, a mesma noite acorda tanto quanto o dia
        int Count(Action<JsonObject> edit) => Enumerable.Range(1, 60).Count(i => StepsWake((ulong)(1000 + i), edit).Woke);
        int night = Count(_ => { }), louder = Count(r => r["noise"]!["footsteps"]!["nightDb"] = 0), quietFloor = Count(r => r["noise"]!["footsteps"]!["floors"]!["wood"] = 0);
        Assert.True(louder > night, $"sem o pisar leve da noite: {louder} contra {night}");
        Assert.True(quietFloor < night, $"sem o rangido da madeira: {quietFloor} contra {night}");
    }

    [Fact]
    public void Footsteps_back_and_forth_all_night_do_not_yo_yo_who_sleeps_light()
    {
        // quem acorda pelos passos volta à cama e recomeça o sono fundo: as idas seguintes não o acordam de novo (no máximo uma vez em 2 h de idas a cada 10 min)
        ulong seed = Enumerable.Range(1, 200).Select(i => (ulong)(2000 + i)).First(s => StepsWake(s).Woke);
        var run = Couple(body: false, startHour: 3, seed: seed, edit: Rhythm_(r => r["noise"]!["uses"] = new JsonObject()));
        var world = run.World;
        var home = HomeLife.HomeOf(world, run.Rafael)!;
        long now = world.CurrentDate.TotalMilliseconds;
        LayDown(world, run.Rafael, home, 80, now - 5 * WorldMillis.PerHour);
        LayDown(world, run.Marina, home, 80, now - 5 * WorldMillis.PerHour);
        run.Marina.SetCurrentActionAtMs(ActionType.Idle, now);
        var (_, bed) = Bed(world, home);
        var toilet = Local(home, ObjectUsage.Resolve(world, home.Id.Value, PieceOf(world, home, "toilet"), "toilet").Value!.Cell);
        var wakes = new HashSet<long>();
        bool sleptAgain = false;
        for (int trip = 0; trip < 12; trip++)
        {
            Doors.Trip(world, Ctx(world), run.Marina, home, 0, trip % 2 == 0 ? bed : toilet, 0, trip % 2 == 0 ? toilet : bed);
            if (Interrupted(world, run.Rafael) is > 0 and var ms) wakes.Add(ms);
            for (int m = 0; m < 10; m++)
            {
                run.Clock.Tick(world, 60_000);
                if (wakes.Count > 0 && run.Rafael.CurrentAction == ActionType.Sleep) sleptAgain = true;
            }
        }

        Assert.Single(wakes);
        Assert.True(sleptAgain, "quem os passos acordaram voltou a dormir");
    }

    [Fact]
    public void The_trip_to_a_piece_makes_the_same_footsteps_for_the_player_body_and_the_npc()
    {
        // o mesmo trajeto (ObjectUsage.Begin até o vaso) do NPC e do corpo conduzido sorteia igual. Controle: sem `noise.footsteps`, nenhum acorda
        foreach (bool steps in new[] { true, false })
        {
            var outcomes = new List<(bool, bool)>();
            for (int i = 1; i <= 40; i++)
            {
                bool Woke(bool body)
                {
                    var run = Couple(body: body, startHour: 3, seed: (ulong)(1000 + i), edit: Rhythm_(r => { r["noise"]!["uses"] = new JsonObject(); if (!steps) r["noise"]!.AsObject().Remove("footsteps"); }));
                    var world = run.World;
                    var home = HomeLife.HomeOf(world, run.Rafael)!;
                    long now = world.CurrentDate.TotalMilliseconds;
                    LayDown(world, run.Rafael, home, 80, now - 5 * WorldMillis.PerHour);
                    LayDown(world, run.Marina, home, 80, now - 5 * WorldMillis.PerHour);
                    run.Marina.SetCurrentActionAtMs(ActionType.Idle, now);
                    Assert.True(ObjectUsage.Begin(world, Ctx(world), run.Marina, home.Id.Value, PieceOf(world, home, "toilet"), "toilet").IsSuccess);
                    return NoiseWoke(world, run.Rafael);
                }

                outcomes.Add((Woke(false), Woke(true)));
            }

            Assert.All(outcomes, o => Assert.Equal(o.Item1, o.Item2));
            Assert.Equal(steps, outcomes.Any(o => o.Item1));
        }
    }

    // ---------------------------------------------------------------- privacidade

    [Fact]
    public void The_shower_locks_the_bathroom_who_wants_in_knocks_once_and_waits_and_the_door_opens_when_it_ends()
    {
        var run = Couple(body: false, startHour: 10, seed: 325);
        var world = run.World;
        var home = HomeLife.HomeOf(world, run.Rafael)!;
        world.Careers!.RemoveJob(run.Marina.Id.Value);
        foreach (var n in new[] { run.Marina, run.Rafael }) n.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
        var door = DoorOf(world, home, "banheiro");
        Assert.True(ObjectUsage.Begin(world, Ctx(world), run.Rafael, home.Id.Value, PieceOf(world, home, "shower"), "shower").IsSuccess);
        Assert.Equal(Doors.Locked, State(world, home, door));
        Assert.Equal(Doors.WhyPrivacy, Doors.MarkOf(world, home.Id.Value, 0, door)!.Why);

        var refused = ObjectUsage.Begin(world, Ctx(world), run.Marina, home.Id.Value, PieceOf(world, home, "sink"), "wash");
        Assert.False(refused.IsSuccess);
        Assert.Contains("porta fechada", refused.Error);
        Assert.False(ObjectUsage.Begin(world, Ctx(world), run.Marina, home.Id.Value, PieceOf(world, home, "toilet"), "toilet").IsSuccess);
        Assert.Equal([run.Marina.Id.Value], Doors.MarkOf(world, home.Id.Value, 0, door)!.Knocks!); // bateu uma vez, não a cada tentativa
        Assert.False(SocialInteractions.Start(world, Ctx(world), run.Marina, run.Rafael, "chat").IsSuccess); // ninguém entra para conversar

        for (int i = 0; i < 240 && run.Rafael.BodyTask is { Use: "shower" }; i++) run.Clock.Tick(world, 30_000);
        Assert.NotEqual("shower", run.Rafael.BodyTask?.Use);
        Assert.Equal(Doors.Open, State(world, home, door));
        Assert.True(ObjectUsage.Begin(world, Ctx(world), run.Marina, home.Id.Value, PieceOf(world, home, "sink"), "wash").IsSuccess);
    }

    /// <summary>#830: a privacidade se confere na chegada também: entre a escolha e o fim do passo, outra pessoa fechou a porta.</summary>
    [Fact]
    public void Who_arrives_after_someone_locked_the_bathroom_does_not_go_in()
    {
        var run = Couple(body: false, startHour: 10, seed: 325);
        var world = run.World;
        var home = HomeLife.HomeOf(world, run.Rafael)!;
        world.Careers!.RemoveJob(run.Marina.Id.Value);
        run.Clock.Tick(world, 30_000); // o passo fino
        long now = world.CurrentDate.TotalMilliseconds;
        foreach (var n in new[] { run.Marina, run.Rafael }) { n.SetBodyTask(null); n.SetCurrentActionAtMs(ActionType.Idle, now); n.Step(now, 0, now); }
        run.Marina.Step(now + 60_000, 0, now); // o passo em curso
        Assert.True(ObjectUsage.Begin(world, Ctx(world), run.Marina, home.Id.Value, PieceOf(world, home, "sink"), "wash").IsSuccess);
        Assert.False(run.Marina.BodyTask!.Doing);
        Assert.True(ObjectUsage.Begin(world, Ctx(world), run.Rafael, home.Id.Value, PieceOf(world, home, "shower"), "shower").IsSuccess);

        for (int i = 0; i < 6; i++)
        {
            run.Clock.Tick(world, 30_000);
            Assert.Equal("shower", run.Rafael.BodyTask?.Use);
            Assert.False(run.Marina.BodyTask is { Doing: true, Use: "wash" }, "entrou no banheiro trancado");
        }
    }

    [Fact]
    public void The_player_body_is_barred_at_the_locked_bathroom_like_the_npc_and_without_privacy_in_the_data_both_go_in()
    {
        foreach (bool privacy in new[] { true, false })
        {
            var run = Couple(body: true, startHour: 10, seed: 325, edit: privacy ? null : Rhythm_(r => r["doors"]!["privacy"]!["uses"] = new JsonArray()));
            var world = run.World;
            var home = HomeLife.HomeOf(world, run.Rafael)!;
            world.Careers!.RemoveJob(run.Marina.Id.Value);
            foreach (var n in new[] { run.Marina, run.Rafael }) n.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
            Assert.True(ObjectUsage.Begin(world, Ctx(world), run.Rafael, home.Id.Value, PieceOf(world, home, "shower"), "shower").IsSuccess);
            var door = DoorOf(world, home, "banheiro");
            var rooms = Rooms(world, home);
            var (outside, inside) = rooms.RoomAt(0, door.A)?.Kind == "banheiro" ? (door.B, door.A) : (door.A, door.B);
            var origin = home.Position!.Value;
            var barred = Doors.Barred(world, Ctx(world), run.Marina, new CellCoord(origin.X + outside.X, origin.Y + outside.Y), new CellCoord(origin.X + inside.X, origin.Y + inside.Y));
            Assert.Equal(privacy, barred is not null); // o passo livre do jogador para dentro do banheiro trancado
            Assert.Equal(!privacy, ObjectUsage.Begin(world, Ctx(world), run.Marina, home.Id.Value, PieceOf(world, home, "sink"), "wash").IsSuccess); // e o uso pelo comando, a mesma regra do NPC
        }
    }

    [Fact]
    public void Nobody_starts_a_shower_with_someone_else_in_the_bathroom()
    {
        var run = Couple(body: false, startHour: 10, seed: 325);
        var world = run.World;
        var home = HomeLife.HomeOf(world, run.Rafael)!;
        world.Careers!.RemoveJob(run.Marina.Id.Value);
        foreach (var n in new[] { run.Marina, run.Rafael }) n.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
        Assert.True(ObjectUsage.Begin(world, Ctx(world), run.Marina, home.Id.Value, PieceOf(world, home, "sink"), "wash").IsSuccess);
        var refused = ObjectUsage.Begin(world, Ctx(world), run.Rafael, home.Id.Value, PieceOf(world, home, "shower"), "shower");
        Assert.False(refused.IsSuccess);
        Assert.Contains("Marina", refused.Error);
        Assert.True(ObjectUsage.Begin(world, Ctx(world), run.Rafael, home.Id.Value, PieceOf(world, home, "tv"), "watch").IsSuccess); // controle: o uso que não é privado vai
    }

    [Fact]
    public void Who_stands_idle_in_the_bathroom_steps_out_for_the_shower_and_the_player_body_does_not_move()
    {
        // o corpo do NPC fica onde o último uso acabou: à toa no banheiro, sai para a sala quando o outro vai tomar banho. Controle: o corpo conduzido pelo jogador não é movido, e o banho espera
        foreach (bool body in new[] { false, true })
        {
            var run = Couple(body: body, startHour: 10, seed: 325);
            var world = run.World;
            var home = HomeLife.HomeOf(world, run.Rafael)!;
            world.Careers!.RemoveJob(run.Marina.Id.Value);
            foreach (var n in new[] { run.Marina, run.Rafael }) n.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
            var sink = Local(home, ObjectUsage.Resolve(world, home.Id.Value, PieceOf(world, home, "sink"), "wash").Value!.Cell);
            Assert.True(InteriorEntry.TryEnter(world, run.Marina, home.Id, new FloorLevel(0), sink).IsSuccess);
            var shower = ObjectUsage.Begin(world, Ctx(world), run.Rafael, home.Id.Value, PieceOf(world, home, "shower"), "shower");
            var rooms = Rooms(world, home);
            Assert.Equal(!body, shower.IsSuccess);
            Assert.Equal(body ? "banheiro" : "sala", rooms.RoomAt(0, run.Marina.Interior!.LocalCell)!.Kind);
        }
    }

    /// <summary>#358: a louça por vontade na pia do banheiro (o passatempo, <c>Auto</c>) dá licença a quem está no crítico do vaso (bexiga abaixo de 14): o Rafael larga a louça e sai para a sala, e a Marina usa
    /// o vaso na hora (antes esperava os 25 min da louça e a bexiga chegava a 8 acordada, semente 275). Controles: só com vontade (60), ou com a louça por ordem, ele não é tirado e o vaso espera.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void The_dishes_by_will_make_way_for_the_toilet_and_the_ordered_ones_do_not(bool byWill, bool pressing)
    {
        var run = Couple(body: false, startHour: 10, seed: 325);
        var world = run.World;
        var home = HomeLife.HomeOf(world, run.Rafael)!;
        world.Careers!.RemoveJob(run.Marina.Id.Value);
        foreach (var n in new[] { run.Marina, run.Rafael }) n.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
        Assert.True(ObjectUsage.Begin(world, Ctx(world), run.Rafael, home.Id.Value, PieceOf(world, home, "sink"), "dishes").IsSuccess);
        Assert.True(run.Rafael.BodyTask is { Use: "dishes", Doing: true });
        if (byWill) run.Rafael.SetBodyTask(run.Rafael.BodyTask! with { Auto = true });
        long ms = world.CurrentDate.TotalMilliseconds;
        double bladder = HomeLife.Value(world, run.Marina, "bladder", ms) ?? 100;
        HomeLife.Add(world, run.Marina, "bladder", (pressing ? 10 : 60) - bladder, ms); // no crítico (abaixo de 14) ou só com vontade
        Assert.Equal(pressing ? 10 : 60, HomeLife.Value(world, run.Marina, "bladder", ms)!.Value, 1);

        var toilet = ObjectUsage.Begin(world, Ctx(world), run.Marina, home.Id.Value, PieceOf(world, home, "toilet"), "toilet");

        bool yields = byWill && pressing; // só o passatempo por vontade dá licença, e só a quem está no crítico
        Assert.Equal(yields, toilet.IsSuccess);
        Assert.Equal(yields ? null : "dishes", run.Rafael.BodyTask?.Use);
        Assert.Equal(yields ? "sala" : "banheiro", Rooms(world, home).RoomAt(0, run.Rafael.Interior!.LocalCell)!.Kind);
    }

    /// <summary>Depois de uma noite de verdade, a Marina entra no banho (porta trancada) 10 min antes de o almoço do Rafael abrir, sem que nenhum dos dois tenha almoçado.
    /// Devolve quantos minutos depois do fim do banho dela o Rafael almoçou (negativo: com ela ainda no chuveiro).</summary>
    private static long LunchAfterShower(int waitMin, ulong seed)
    {
        var run = Couple(body: false, startHour: 22, seed: seed, edit: root =>
        {
            SandboxFixtures.WithoutFaith(root); // #305: a cena troca o plano do dia, e a fé pede os passatempos dela
            // #289: a manhã desta semente é a do dado de antes (a campainha da madrugada acordava o Rafael e ele voltava do largo às 12h32, decidindo o almoço na chegada); no mundo de hoje ele dorme
            // mais, a janela abre 12h25 com ele à toa em casa e a fome posta à mão pelo teste não remarca o despertar: a medida da espera precisa da história em que ele decide na abertura
            SmallRealisms289Tests.Before(root);
            var plan = root["DayPlan"]!.DeepClone().AsObject();
            foreach (var h in plan["habits"]!.AsArray()) h!["waitMin"] = waitMin;
            plan.Remove("pastimes"); // #355: sem lazer em casa nesta medida. Com a sessão de TV do #295, o Rafael no sofá só olha o almoço no fim do trecho do programa (12h40), não na abertura da
                                     // janela (12h35), e o fim do banho (12h39) caía antes: a medida deixava de separar a espera do dado. À toa, a janela o acorda na hora, como a história pede.
            root["DayPlan"] = plan;
        });
        var world = run.World;
        var home = HomeLife.HomeOf(world, run.Rafael)!;
        foreach (var n in new[] { run.Marina, run.Rafael }) world.Careers!.RemoveJob(n.Id.Value);
        long Today(Npc n) => world.Careers!.HabitDoneOf(n.Id.Value, "lunch") is { } d && world.CurrentDate.TotalMilliseconds - d.AtMs < 6 * WorldMillis.PerHour ? d.AtMs : 0;
        while (world.CurrentDate.TotalMilliseconds / 60_000 % 1440 != 11 * 60) run.Clock.Tick(world, 60_000);
        // por construção: o banho dela começa 10 min antes de a janela do almoço dele abrir (a janela vem do hábito que os dias dele ensinaram e muda com a agenda da casa)
        long opens = HomePlan.WindowOf(world, run.Rafael, "lunch", world.CurrentDate.TotalMilliseconds)!.Value.From / 60_000 - 10;
        while (world.CurrentDate.TotalMilliseconds / 60_000 < opens) run.Clock.Tick(world, 60_000);
        Assert.Equal((0L, 0L), (Today(run.Marina), Today(run.Rafael)));
        // #371: os dois com a fome do meio-dia (75), por construção: a manhã de cada semente decide se o café foi tarde (com a fome a 93 às 12h25 ninguém almoça na janela e a medida não separa nada)
        foreach (var n in new[] { run.Marina, run.Rafael }) HomeLife.Add(world, n, "hunger", 75 - HomeLife.Value(world, n, "hunger", world.CurrentDate.TotalMilliseconds)!.Value, world.CurrentDate.TotalMilliseconds);
        HomeLife.Add(world, run.Marina, "hygiene", -60, world.CurrentDate.TotalMilliseconds); // ela quer o banho agora
        bool began = false;
        for (int i = 0; i < 5 && !began; i++)
        {
            began = ObjectUsage.Begin(world, Ctx(world), run.Marina, home.Id.Value, PieceOf(world, home, "shower"), "shower").IsSuccess;
            if (!began) run.Clock.Tick(world, 60_000);
        }

        Assert.True(began, "a Marina não entrou no banho");
        long showerEnds = run.Marina.BodyTask!.UntilMs;
        Assert.True(showerEnds - world.CurrentDate.TotalMilliseconds <= 20 * 60_000L, "o banho passa da espera do dado");
        for (int i = 0; i < 240 && Today(run.Rafael) == 0; i++) run.Clock.Tick(world, 30_000);
        Assert.True(Today(run.Rafael) > 0, "o Rafael não almoçou");
        return (Today(run.Rafael) - showerEnds) / 60_000;
    }

    [Fact]
    public void Who_is_about_to_eat_waits_for_the_mate_to_leave_the_shower_and_without_the_wait_eats_alone()
    {
        // a refeição da casa espera o outro sair do banho (até `waitMin`): os dois começam juntos. Controle: `waitMin = 0`, ele almoça com ela ainda no chuveiro
        // #409: cinco sementes. A 325 sozinha já não separa nada: com a manhã no minuto ele chega ao almoço 19 min depois do banho nos dois braços; nas outras quatro, 1 a 5 min depois com a espera e 3 a 4 antes sem ela
        var runs = new ulong[] { 325, 326, 328, 329, 330 }.Select(seed => (Seed: seed, Waited: LunchAfterShower(20, seed), Alone: LunchAfterShower(0, seed))).ToList();
        string table = "minutos do fim do banho dela ao almoço dele: " + string.Join("; ", runs.Select(r => $"{r.Seed}: com a espera {r.Waited}, sem {r.Alone}"));
        Assert.All(runs, r => Assert.True(r.Waited >= 0, table));
        Assert.True(runs.Count(r => r.Alone < 0) >= 4, table);
    }

    /// <summary>Quem do casal tem a janela do almoço abrindo depois (a do outro já aberta) com ela aberta há <paramref name="sinceOpenMin"/> min e o outro no banho (que acaba dentro de <c>waitMin</c>): verdadeiro se
    /// espera por ele (o almoço some das suas pressões). <paramref name="sick"/>: quem está no banho com intoxicação há 2 h (a náusea recusa comer).</summary>
    private static bool WaitsForShower(int sinceOpenMin, bool sick, string piece = "shower", string use = "shower", Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, startHour: 22, seed: 325, edit: edit);
        var world = run.World;
        var home = HomeLife.HomeOf(world, run.Rafael)!;
        var couple = new[] { run.Marina, run.Rafael };
        foreach (var n in couple) world.Careers!.RemoveJob(n.Id.Value);
        (long From, long To) Lunch(Npc n, long ms) => HomePlan.WindowOf(world, n, "lunch", ms)!.Value;
        void Tick()
        {
            foreach (var n in couple) HomeLife.Add(world, n, "hunger", 100, world.CurrentDate.TotalMilliseconds); // saciados até o instante do teste: ninguém almoça antes
            run.Clock.Tick(world, 60_000);
        }

        while (couple.Any(n => world.CurrentDate.TotalMilliseconds >= Lunch(n, world.CurrentDate.TotalMilliseconds).From)) Tick(); // a manhã seguinte, antes das duas janelas
        long dawn = world.CurrentDate.TotalMilliseconds;
        var (waiter, mate) = Lunch(run.Marina, dawn).From >= Lunch(run.Rafael, dawn).From ? (run.Marina, run.Rafael) : (run.Rafael, run.Marina);
        while (world.CurrentDate.TotalMilliseconds < Lunch(waiter, world.CurrentDate.TotalMilliseconds).From + sinceOpenMin * 60_000L) Tick();
        if (sick) Assert.True(BodySymptoms.Start(world, mate, "food-poisoning", world.CurrentDate.TotalMilliseconds - 2 * WorldMillis.PerHour));
        bool began = false;
        string? why = null;
        for (int i = 0; i < 5 && !began; i++) // o corpo ocupado num passo: tenta no minuto seguinte
        {
            if (use == "shower") HomeLife.Add(world, mate, "hygiene", -60, world.CurrentDate.TotalMilliseconds); // quer o banho agora (na TV, a higiene baixa o mandava ao chuveiro entre as tentativas)
            if (waiter.BodyTask is { Piece: var held } && held == PieceOf(world, home, piece)) waiter.SetBodyTask(null); // quem espera larga a peça (o teste mede a espera, não a disputa da TV)
            var r = ObjectUsage.Begin(world, Ctx(world), mate, home.Id.Value, PieceOf(world, home, piece), use);
            (began, why) = (r.IsSuccess, r.Error);
            if (!began) Tick();
        }

        Assert.True(began, $"{mate.GivenName} não começou {use}: {why} ({mate.CurrentAction} {mate.BodyTask?.Use} {mate.UseQueue?.Count} {world.CurrentDate.TotalMilliseconds / 60_000 % 1440})");
        long now = world.CurrentDate.TotalMilliseconds;
        Assert.True(now < Lunch(waiter, now).To && Lunch(mate, now).From <= now, "o teste quer as duas janelas abertas");
        Assert.True(sinceOpenMin >= 20 || now - Lunch(waiter, now).From < 20 * 60_000L, "a tentativa passou do waitMin da abertura");
        Assert.True(mate.BodyTask!.UntilMs - now <= 20 * 60_000L, $"{use} passa da espera do dado");
        if (sick) Assert.NotNull(BodySymptoms.Refusing(world, mate, "hunger", now));
        return !HomePlan.Pressures(world, waiter, now).Any(p => p.Habit?.Id == "lunch");
    }

    [Fact]
    public void The_meal_waits_for_the_mate_only_up_to_waitMin_after_the_window_opens_and_not_for_a_mate_who_cannot_eat()
    {
        // a espera pelo banho do outro vale logo que a janela abre; passado o `waitMin` (20) desde a abertura, não (a espera encadeada fazia os dois se esperarem até a fome apertar)
        Assert.True(WaitsForShower(1, sick: false), "logo que a janela abre, quem vai comer espera o outro sair do banho");
        Assert.False(WaitsForShower(25, sick: false), "passado o waitMin da abertura ainda esperou");
        // com a náusea o outro não vai comer: ninguém espera por ele (controle: o mesmo instante, sem a doença, espera)
        Assert.False(WaitsForShower(1, sick: true), "esperou quem a náusea impede de comer");
    }

    [Fact]
    public void Nobody_waits_for_a_mate_who_put_the_meal_off_for_the_TV_and_with_the_TV_off_the_pastimes_they_wait()
    {
        // a TV (encurtada a 10 min no dado) começada com a janela do outro aberta: ele também adiava a refeição, e os dois se esperariam até a fome apertar. Controle: a TV fora dos passatempos do dado, a mesma espera do banho
        static Action<JsonObject> Tv(bool pastime) => root =>
        {
            var tv = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["Objects"]!.AsArray().First(o => (string?)o!["id"] == "tv")!.DeepClone();
            foreach (var u in tv["uses"]!.AsArray())
                if ((string?)u!["id"] == "watch") u["durationMin"] = 10;
            root["Objects"] = new JsonArray(tv);
            if (pastime) return;
            var plan = Plan();
            var items = plan["pastimes"]!["items"]!.AsArray();
            items.Remove(items.First(i => (string?)i!["use"] == "watch"));
            root["DayPlan"] = plan;
        };
        Assert.False(WaitsForShower(1, sick: false, "tv", "watch", Tv(pastime: true)), "esperou quem adiava a refeição na frente da TV");
        Assert.True(WaitsForShower(1, sick: false, "tv", "watch", Tv(pastime: false)), "o controle (a TV fora dos passatempos) deveria esperar");
    }

    // ---------------------------------------------------------------- o estado, o hash e o dado

    [Fact]
    public void The_door_state_is_canonical_it_survives_the_snapshot_and_changes_the_hash()
    {
        var run = Couple(body: false, startHour: 22, seed: 325);
        var world = run.World;
        var home = HomeLife.HomeOf(world, run.Rafael)!;
        string before = LivingWorld.Simulation.Core.WorldSnapshot.CanonicalHash(world);
        Force(world, home, DoorOf(world, home, "quarto"), Doors.Closed);
        string after = LivingWorld.Simulation.Core.WorldSnapshot.CanonicalHash(world);
        Assert.NotEqual(before, after);
        var restored = LivingWorld.Simulation.Core.WorldSnapshot.Deserialize(LivingWorld.Simulation.Core.WorldSnapshot.Serialize(world));
        Assert.Equal(after, LivingWorld.Simulation.Core.WorldSnapshot.CanonicalHash(restored));
        Assert.Equal(Doors.Closed, restored.DoorStates!.Find(home.Id.Value, 0, DoorOf(world, home, "quarto").A.X, DoorOf(world, home, "quarto").A.Y, DoorOf(world, home, "quarto").B.X, DoorOf(world, home, "quarto").B.Y)!.State);
        Force(world, home, DoorOf(world, home, "quarto"), Doors.Open);
        Assert.Null(world.DoorStates); // de volta ao estado de partida: o livro some
        Assert.Equal(before, LivingWorld.Simulation.Core.WorldSnapshot.CanonicalHash(world));
    }

    [Fact]
    public void The_client_reads_every_door_and_its_state_from_the_engine()
    {
        var run = Couple(body: false, startHour: 22, seed: 325);
        var world = run.World;
        var home = HomeLife.HomeOf(world, run.Rafael)!;
        Force(world, home, DoorOf(world, home, "quarto"), Doors.Closed);
        var view = Doors.View(world, home)!;
        Assert.Equal(1 + Rooms(world, home).Floors[0].Doors.Count, view.Count);
        Assert.Single(view, d => d.Front && d.State == "closed");
        Assert.Single(view, d => !d.Front && d.State == "closed" && d.Why == "test");
        Assert.Equal(2, view.Count(d => !d.Front && d.State == "open"));
        var snapshot = LivingWorld.Api.Visual.Projection.InteriorProjector.Build(world, home.Id).Value!; // o contrato da API: `doors` na planta interior
        Assert.Equal(view, snapshot.Doors);

        var plain = Couple(body: false, startHour: 22, seed: 325, edit: Rhythm_(r => r.Remove("doors"))); // controle: sem o bloco no dado, o campo some (aditivo)
        Assert.Null(LivingWorld.Api.Visual.Projection.InteriorProjector.Build(plain.World, HomeLife.HomeOf(plain.World, plain.Rafael)!.Id).Value!.Doors);
    }

    [Fact]
    public void A_bad_doors_or_footsteps_block_names_the_field()
    {
        foreach (var (edit, field) in new (Action<JsonObject>, string)[]
                 {
                     (r => r["doors"]!["openShare"] = 2, "rhythm.doors.openShare"),
                     (r => r["doors"]!["inner"]!["start"] = "ajar", "rhythm.doors.inner.start"),
                     (r => r["doors"]!["privacy"]!["lock"] = 3, "rhythm.doors.privacy.lock"),
                     (r => r["doors"]!["front"]!["checkMin"] = 0, "rhythm.doors.front.checkMin"),
                     (r => r["noise"]!["footsteps"]!["floors"]!["marble"] = 2, "noise.footsteps.floors.marble"),
                     (r => r["noise"]!["footsteps"]!.AsObject().Remove("name"), "noise.footsteps.name"),
                     (r => r["noise"]!["footsteps"]!["nightDb"] = -90, "noise.footsteps.nightDb"),
                 })
        {
            var root = SandboxFixtures.Parse();
            Rhythm_(edit)(root);
            var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
            Assert.False(loaded.IsSuccess);
            Assert.Contains(field, loaded.Error);
        }
    }
}
