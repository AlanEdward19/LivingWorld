using LivingWorld.Api.Multiverse;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Integration.Multiverse;

/// <summary>#1453: o poder abre um portal; só viaja quem o atravessa andando. Fecha-se sozinho, dos dois lados, e por ele ainda se volta.</summary>
public class PortalTravelTests
{
    private const string Player = "alan", Power = "power.portal";
    private const int Step = 100, StaysMs = 12_000, AfterMs = 3000;
    private const long DayMs = MultiverseHost.DayMs;
    private static readonly PassageBreaks Safe = new() { Energy = new PassageBreak { Refund = true }, GiveUp = new PassageBreak { Refund = true } };

    private static MultiverseHost Host(bool portal = true, int population = 12) => new(population: population, rules: new MultiverseRules
    {
        Travel = new TravelRules { BaseDifficulty = 0, PerDecade = 0, FactWeight = 0, DriftDays = 0, Injury = 0 },
        Passages = [new PassageRules
        {
            Id = "porta", Prepare = new() { Ms = 1000, Breaks = Safe }, Open = new() { Ms = 1000, Breaks = Safe }, Pass = new() { Ms = 300 }, Arrive = new() { Ms = 1000 },
            Reactions = new() { Flee = 0, Stop = 0, Follow = 0 }, Portal = portal ? new() { StaysMs = StaysMs, MasteryMs = 20_000, AfterMs = AfterMs } : null,
        }],
    }, powers: new(true, [new PowerDescriptor(Power, "test", ["multiverse.jump:3600"], "Active", ["carrier.health:5"], "Guaranteed", [], [], [], [])]));

    private static TickContext Context(WorldState world) => new(world, world.Rng, world.Scheduler);

    private static Npc Embodied(MultiverseHost host, int masteryMilli = 0)
    {
        host.Live(6);
        host.LiveHours(10);
        host.Host.Clock.Tick(host.World, Step);
        var world = host.World;
        var npc = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) is > 20 and < 45);
        npc.MarkPlayerCharacter(Player);
        Assert.True(host.Gateway.Embody(Player, npc.Id, PossessionMode.Common));
        long now = world.CurrentDate.TotalMilliseconds;
        npc.SetBodyTask(null);
        npc.SetCurrentActionAtMs(ActionType.Idle, now);
        if (npc.Interior is not null) npc.ExitBuilding();
        npc.MoveTo(ArrivalSpot.For(world, npc).Cell, world.CurrentDate.TotalHours);
        npc.SetHealth(90);
        foreach (string need in new[] { "hunger", "thirst", "sleep" }) npc.SetBuiltinNeedAtMs(need, 100, now);
        world.UpsertExtraordinaryCarrier(new ExtraordinaryCarrierState(npc.Id, [Power], true, "active", new ExtraordinaryAppearanceState(1, "", ""), null, 1,
            Runtime: new() { MasteryMilli = masteryMilli }));
        return npc;
    }

    private static void Go(MultiverseHost host, int ms, Func<bool>? until = null)
    {
        for (int at = 0; at < ms && until?.Invoke() != true; at += Step)
        {
            host.Host.Clock.Tick(host.World, Step);
            host.Service.Following.GetAwaiter().GetResult();
            host.Service.Running.GetAwaiter().GetResult(); // o outro lado vive antes o tempo em que ficou parado
        }
    }

    private static WorldPortal OpenPortal(MultiverseHost host, Npc me)
    {
        Assert.Equal(MultiverseService.Preparing, host.Service.Jump(3 * DayMs, true, "A volta", Player, host.Service.VoyagerOf(Player)).Value!.Outcome);
        Go(host, 4000, () => host.World.Multiverse!.Portals is not null);
        return Assert.Single(host.World.Multiverse!.Portals!);
    }

    /// <summary>Anda de verdade, com as pernas, célula a célula, até pisar no portal.</summary>
    private static void WalkInto(MultiverseHost host, WorldPortal portal)
    {
        var world = host.World;
        for (int i = 0; i < 100 && ReferenceEquals(world, host.World); i++)
        {
            var me = PlayerCommands.ControlledBy(world, Player)!;
            if (world.Multiverse!.OngoingOf(me.Id) is { Step: PassageStep.Pass } || world.Multiverse.Requests.Count > 0) return;
            var at = PlayerGround.PoseOf(world, me);
            if (at == portal.Cell) // pisou-o dentro do passo que acabou: entra no seguinte
            {
                Go(host, Step);
                if (!ReferenceEquals(world, host.World) || world.Multiverse!.OngoingOf(me.Id) is { Step: PassageStep.Pass } || world.Multiverse.Requests.Count > 0) return;
            }
            Assert.True(at != portal.Cell && world.Multiverse.PortalOf(portal.Number) is not null, $"{at} no portal {portal.Cell} aos {world.CurrentDate.TotalMilliseconds}, e nada; ele se fecha aos {portal.ClosesMs}");
            var ahead = PlayerWalk.Route(world, me, 0, at, portal.Cell, cell => PlayerGround.At(world, cell))!;
            var next = ahead.First(c => c != at);
            Assert.True(PlayerWalk.Walk(world, Context(world), me, (next.X - at.X) * 1000, (next.Y - at.Y) * 1000).IsSuccess);
            Go(host, Step);
        }
        Assert.Fail("não chegou ao portal");
    }

    [Fact]
    public void Only_who_walks_into_the_portal_travels()
    {
        using var host = Host();
        var me = Embodied(host);
        var home = host.World;
        var portal = OpenPortal(host, me);
        Assert.Null(home.Multiverse!.Ongoing); // o corpo está livre
        Assert.Empty(home.Multiverse.Requests);
        var at = PlayerGround.PoseOf(home, me);
        Assert.InRange(Math.Abs(portal.Cell.X - at.X) + Math.Abs(portal.Cell.Y - at.Y), 1, 3);
        Assert.Equal(0, PlayerGround.CrowdAt(home, me, portal.Cell, 0, null, out _));
        var seen = Assert.Single(host.Service.Passages(Player)!.Portals);
        Assert.Equal((portal.Cell.X, portal.Cell.Y, true, false, portal.ClosesMs), (seen.X, seen.Y, seen.Mine, seen.Used, seen.ClosesMs));
        Assert.False(host.Service.Jump(2 * DayMs, true, null, Player, host.Service.VoyagerOf(Player)).Ok); // um de cada vez
        Go(host, 2000);
        Assert.Same(home, host.World);

        WalkInto(host, portal);
        Go(host, 1000, () => !ReferenceEquals(home, host.World));
        Assert.NotSame(home, host.World);
        Assert.Equal("A volta", host.View(host.Library.CurrentId).Name);
        var there = PlayerCommands.ControlledBy(host.World, Player)!;
        var spot = PlayerGround.PoseOf(host.World, there);
        Assert.All(host.World.Npcs.Where(n => n.IsAlive && n.Id != there.Id && n.City == there.City), n => Assert.NotEqual(spot, PlayerGround.PoseOf(host.World, n)));
        var far = Assert.Single(host.World.Multiverse!.Portals!); // o outro lado, ao pé dele e não em cima
        Assert.NotEqual(spot, far.Cell);
        Assert.Equal((portal.Link, home.Seed, true), (far.Link, far.ToSeed!.Value, far.Used));
        Go(host, 1000 + AfterMs + Step);
        Assert.Null(host.World.Multiverse.Portals); // e some
    }

    private static double Turn(CellCoord from, CellCoord to, CellCoord look) =>
        ((to.X - from.X) * look.X + (to.Y - from.Y) * look.Y) / Math.Sqrt((Math.Pow(to.X - from.X, 2) + Math.Pow(to.Y - from.Y, 2)) * (look.X * look.X + look.Y * look.Y));

    /// <summary>Diante dos olhos de quem o abre, para onde quer que ele esteja virado; com a frente tomada, ao lado; só então às costas.</summary>
    [Fact]
    public void It_opens_in_front_of_whoever_is_looking()
    {
        using var host = Host();
        var me = Embodied(host);
        var world = host.World;
        var at = PlayerGround.PoseOf(world, me);
        bool Free(CellCoord cell) => PlayerGround.StepRefusal(world, me, at, cell) is null && PlayerGround.BuildingIdAt(world, cell) == PlayerGround.BuildingIdAt(world, at)
            && PlayerGround.CrowdAt(world, me, cell, 0, null, out _) == 0;
        var open = new[] { new CellCoord(100, 0), new(-100, 0), new(0, 100), new(0, -100) }.Where(d => Free(new(at.X + d.X / 100, at.Y + d.Y / 100))).ToList();
        Assert.True(open.Count >= 2, "o lugar não tem duas saídas livres");
        foreach (var look in open) Assert.True(Turn(at, Portals.SpotFor(world, me, look), look) >= 0.819, $"olhando para {look}, abriu em {Portals.SpotFor(world, me, look)}, e ele está em {at}");

        var way = open[^1];
        Assert.Equal(MultiverseService.Preparing, host.Service.Jump(3 * DayMs, true, "A volta", Player, host.Service.VoyagerOf(Player)! with { Look = way }).Value!.Outcome);
        Go(host, 4000, () => world.Multiverse!.Portals is not null);
        Assert.True(Turn(PlayerGround.PoseOf(world, me), Assert.Single(world.Multiverse!.Portals!).Cell, way) >= 0.819);
    }

    /// <summary>A câmera fica atrás do corpo: uma quina de casa pode tapar a ela o que ele vê. Onde há lugar à vista, é ali que o portal se abre.</summary>
    [Fact]
    public void It_does_not_open_behind_a_corner()
    {
        using var host = Host();
        var me = Embodied(host);
        var world = host.World;
        const double Back = 2.2;
        int hidden = 0, asked = 0;
        foreach (var house in world.Buildings.Where(b => b.Position is not null).Take(40))
            foreach (var (dx, dy) in new[] { (-1, -1), (-1, 0), (0, -1), (-2, 1), (1, -2) })
            {
                var at = new CellCoord(house.Position!.Value.X + dx, house.Position.Value.Y + dy);
                if (at.X < 4 || at.Y < 4 || at.X >= world.Map.Width - 4 || at.Y >= world.Map.Height - 4 || PlayerGround.BuildingIdAt(world, at) is not null) continue;
                me.MoveTo(at, world.CurrentDate.TotalHours);
                for (int turn = 0; turn < 16; turn++)
                {
                    double way = turn * Math.PI / 8, x = Math.Cos(way), y = Math.Sin(way);
                    CellCoord Look(double back) => new((int)Math.Round(x * back * 100), (int)Math.Round(y * back * 100));
                    if (Hidden(at) > 0) continue; // a câmera não fica dentro de uma casa
                    var above = Portals.SpotFor(world, me, Look(30)); // de cima das casas nada tapa: só o rumo conta
                    if (above == at || Hidden(above) < 15) continue;
                    asked++;
                    var near = Portals.SpotFor(world, me, Look(Back));
                    if (Hidden(near) >= 15 && Ring(at).Any(c => Turn(at, c, Look(1)) >= 0.819 && Hidden(c) + Hidden(c, 0.05) + Hidden(c, -0.05) == 0 && PlayerGround.StepRefusal(world, me, at, c) is null && PlayerGround.CrowdAt(world, me, c, 0, null, out _) == 0)) hidden++;

                    int Hidden(CellCoord to, double beside = 0) // quantos centésimos da linha do olho até ele passam por dentro de uma casa
                    {
                        double ex = at.X + 0.5 - x * Back - y * beside, ey = at.Y + 0.5 - y * Back + x * beside;
                        return Enumerable.Range(0, 101).Count(i => PlayerGround.BuildingIdAt(world, new((int)Math.Floor(ex + (to.X + 0.5 - ex) * i / 100), (int)Math.Floor(ey + (to.Y + 0.5 - ey) * i / 100))) is not null);
                    }
                }
            }
        Assert.True(asked > 0, "em nenhum lugar uma quina taparia o portal: o teste não mede nada");
        Assert.Equal(0, hidden);

        static IEnumerable<CellCoord> Ring(CellCoord at) => [new(at.X + 1, at.Y), new(at.X - 1, at.Y), new(at.X, at.Y + 1), new(at.X, at.Y - 1)];
    }

    [Fact]
    public void With_people_ahead_it_opens_beside_him_before_behind_him()
    {
        using var host = Host();
        var me = Embodied(host);
        var world = host.World;
        var at = PlayerGround.PoseOf(world, me);
        var others = new Queue<Npc>(world.Npcs.Where(n => n.IsAlive && n.Id != me.Id && !n.IsAway));
        var look = new CellCoord(0, 0);
        foreach (var way in new[] { new CellCoord(1, 0), new(-1, 0), new(0, 1), new(0, -1) })
            if (PlayerGround.StepRefusal(world, me, at, new(at.X + way.Y, at.Y + way.X)) is null || PlayerGround.StepRefusal(world, me, at, new(at.X - way.Y, at.Y - way.X)) is null) { look = way; break; }
        Assert.NotEqual(new CellCoord(0, 0), look);
        for (int dx = -3; dx <= 3; dx++)
            for (int dy = -3; dy <= 3; dy++)
                if ((dx, dy) != (0, 0) && Math.Abs(dx) + Math.Abs(dy) <= 3 && Turn(at, new(at.X + dx, at.Y + dy), look) >= 0.819)
                {
                    var body = others.Dequeue();
                    if (body.Interior is not null) body.ExitBuilding();
                    body.MoveTo(new CellCoord(at.X + dx, at.Y + dy), world.CurrentDate.TotalHours);
                }
        Assert.InRange(Turn(at, Portals.SpotFor(world, me, look), look), -0.574, 0.818);
    }

    /// <summary>O corpo tem outro número do outro lado; o que o desenho lê para o rosto e as cores é o de casa, na rua e dentro de um prédio, com genes de aparência no mundo ou sem eles.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public void He_looks_the_same_on_the_other_side(bool genes)
    {
        using var host = Host();
        var me = Embodied(host);
        var home = host.World;
        typeof(Npc).GetProperty(nameof(Npc.Appearance))!.SetValue(me, genes ? Appearance.Create(40, 60, 20, 50).Value : null);
        Assert.Null(Seen(home, me).Face);
        WalkInto(host, OpenPortal(host, me));
        Go(host, 1000, () => !ReferenceEquals(home, host.World));
        var there = PlayerCommands.ControlledBy(host.World, Player)!;
        Assert.NotEqual(me.Id, there.Id);
        Assert.Equal(me.Appearance, there.Appearance);
        Assert.Equal(me.Id.Value, Seen(host.World, there).Face);

        var opened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(host.World)); // nada de novo no save: o que já se guardava de quem viajou basta
        Assert.Equal(me.Id.Value, opened.Multiverse!.FaceOf(there.Id));
    }

    private static NpcObservable Seen(WorldState world, Npc npc) => ObservableProjector.Npc(new ObservableContext(world), npc, null);

    /// <summary>Entre sair de um mundo e estar no outro, o corpo não está em nenhum: quem pergunta nesse meio ouve que ele está indo, e não que se perdeu.</summary>
    [Fact]
    public void While_the_body_is_in_neither_world_he_is_told_to_be_leaving()
    {
        using var host = Host();
        var me = Embodied(host);
        var home = host.World;
        var portal = OpenPortal(host, me);
        var between = new List<PassagesView?>();
        host.OnClock = () =>
        {
            if (ReferenceEquals(home, host.World) && PlayerCommands.ControlledBy(home, Player) is null) between.Add(host.Service.Passages(Player));
        };
        WalkInto(host, portal);
        Go(host, 1000, () => !ReferenceEquals(home, host.World));
        Assert.NotSame(home, host.World);
        Assert.NotEmpty(between);
        Assert.All(between, seen => Assert.True(seen is { Leaving: true }));
        Assert.False(host.Service.Passages(Player)!.Leaving);
    }

    [Fact]
    public void Left_alone_it_closes_and_what_was_paid_stays_paid()
    {
        using var host = Host();
        var me = Embodied(host);
        var home = host.World;
        var portal = OpenPortal(host, me);
        int paid = me.Health;
        Assert.Equal(StaysMs, portal.ClosesMs - portal.OpenedMs);
        Go(host, StaysMs - 1500);
        Assert.NotNull(home.Multiverse!.Portals);
        Go(host, 2000);
        Assert.Null(home.Multiverse.Portals);
        Assert.Equal((home, paid), (host.World, me.Health));
        me.SetFine(null);
        me.MoveTo(portal.Cell, home.CurrentDate.TotalHours);
        Portals.Stepped(home, Context(home), me, portal.Cell);
        Go(host, 500);
        Assert.Same(home, host.World); // fechado, já não leva ninguém
    }

    /// <summary>Com o tempo acelerado o jogo volta ao ritmo normal, e o portal espera por quem joga o prazo inteiro: ele nunca vai sem o atravessar.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // a passagem acaba de se abrir dentro de um passo de uma hora
    public void Opened_while_time_runs_fast_the_clock_slows_and_the_portal_waits_for_the_player(bool byTheHour)
    {
        using var host = Host();
        var me = Embodied(host);
        var home = host.World;
        host.Simulation.SetAccelerated(true);
        Assert.False(host.Service.Passages(Player)!.Slowed);
        Assert.Equal(MultiverseService.Preparing, host.Service.Jump(3 * DayMs, true, "A volta", Player, host.Service.VoyagerOf(Player)).Value!.Outcome);
        if (byTheHour) host.Host.Clock.Tick(home);
        for (int i = 0; i < 400 && home.Multiverse!.Portals is null; i++) host.Simulation.Cycle(host.Players);
        var portal = Assert.Single(home.Multiverse!.Portals!);
        Assert.Equal(StaysMs, portal.ClosesMs - portal.OpenedMs);
        host.Simulation.Cycle(host.Players);
        Assert.Equal((false, RhythmMode.RealTime), (host.Simulation.Accelerated, host.Simulation.LastPlan.Mode));
        Assert.True(host.Service.Passages(Player)!.Slowed);
        for (int i = 0; i < 2000 && home.CurrentDate.TotalMilliseconds < portal.ClosesMs - 500; i++) host.Simulation.Cycle(host.Players);
        Assert.Same(home, host.World);
        Assert.NotNull(home.Multiverse.PortalOf(portal.Number)); // o prazo inteiro, em tempo normal
        host.StepInto(me, portal);
        Go(host, 1000, () => !ReferenceEquals(home, host.World));
        Assert.Equal("A volta", host.View(host.Library.CurrentId).Name);
    }

    /// <summary>O passo que o administrador fixou não se desfaz: se é grande demais para alguém andar, a passagem é recusada antes do preço.</summary>
    [Fact]
    public void A_step_the_admin_fixed_too_wide_to_walk_refuses_before_the_price()
    {
        using var host = Host();
        var me = Embodied(host);
        host.Simulation.SetManualDelta(LivingWorld.Domain.Shared.WorldMillis.HourTick);
        host.Simulation.Cycle(host.Players);
        int health = me.Health;
        var refused = host.Service.Jump(3 * DayMs, true, "A volta", Player, host.Service.VoyagerOf(Player));
        Assert.Contains("depressa demais", refused.Error, StringComparison.Ordinal);
        Assert.Null(host.World.Multiverse!.OngoingOf(me.Id));
        Assert.Equal(health, me.Health); // o poder cobra saúde: nada saiu
        host.Simulation.SetManualDelta(null);
        host.Simulation.Cycle(host.Players);
        Assert.True(host.Service.Jump(3 * DayMs, true, "A volta", Player, host.Service.VoyagerOf(Player)).Ok);
    }

    /// <summary>Um mundo salvo antes de haver portais guarda a passagem sem ele: quem joga também ali só viaja atravessando, pelo portal comum.</summary>
    [Fact]
    public void A_passage_saved_before_there_were_portals_still_has_to_be_walked_through()
    {
        using var host = Host(portal: false);
        var me = Embodied(host);
        var home = host.World;
        Assert.DoesNotContain("\"Portal\"", WorldSnapshot.Serialize(home), StringComparison.Ordinal); // a regra guardada é a de então
        Assert.NotNull(host.Service.Preview(2 * DayMs, null, Player).Value!.Passage!.PortalMs);
        var portal = OpenPortal(host, me);
        Assert.Equal(PassageRules.Plain.Portal!.StaysMs, portal.ClosesMs - portal.OpenedMs);
        Go(host, 3000);
        Assert.Same(home, host.World);
        host.StepInto(me, portal);
        Go(host, 2000, () => !ReferenceEquals(home, host.World));
        Assert.Equal("A volta", host.View(host.Library.CurrentId).Name);
        Assert.Single(host.World.Multiverse!.Portals!); // e por ele ainda se volta
    }

    private static void Fly(WorldState world, Npc npc, int cm, long due = 0)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        var carrier = world.CarrierOf(npc.Id)!;
        world.UpsertExtraordinaryCarrier(carrier with { Runtime = carrier.Runtime! with { Air = cm < 0 ? null : new PowerAir(Power, PowerAir.Flight, now, now, cm, cm) { DueMs = due } } });
    }

    /// <summary>A altura conta: quem passa voando por cima não o toca; quem desce nele, ou passa rente ao chão, vai.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public void Who_flies_over_it_is_not_taken(bool lands)
    {
        using var host = Host();
        var me = Embodied(host);
        var home = host.World;
        var portal = OpenPortal(host, me);
        Fly(home, me, 5000);
        host.StepInto(me, portal);
        Go(host, 1000);
        Assert.Same(home, host.World);
        Assert.Null(home.Multiverse!.OngoingOf(me.Id));
        Assert.False(home.Multiverse.PortalOf(portal.Number)!.Used);
        if (lands)
        {
            long due = home.CurrentDate.TotalMilliseconds;
            Fly(home, me, 0, due);
            LivingWorld.Simulation.Extraordinary.Realtime.PowerMobility.OnDue(home, Context(home), me, due);
            Assert.Equal(portal.Cell, PlayerGround.PoseOf(home, me));
        }
        else
        {
            Fly(home, me, 100);
            host.StepInto(me, portal);
        }
        Go(host, 2000, () => !ReferenceEquals(home, host.World));
        Assert.Equal("A volta", host.View(host.Library.CurrentId).Name);
    }

    /// <summary>Gente em todas as células a que ele chegaria em três passos.</summary>
    private static List<Npc> Surround(WorldState world, Npc me)
    {
        var at = PlayerGround.PoseOf(world, me);
        var cells = Enumerable.Range(-3, 7).SelectMany(x => Enumerable.Range(-3, 7).Select(y => (X: x, Y: y))).Where(c => Math.Abs(c.X) + Math.Abs(c.Y) is > 0 and <= 3)
            .Select(c => new CellCoord(at.X + c.X, at.Y + c.Y)).ToList();
        var crowd = world.Npcs.Where(n => n.IsAlive && n.Id != me.Id && n.City == me.City).Take(cells.Count).ToList();
        Assert.Equal(cells.Count, crowd.Count);
        foreach (var (npc, cell) in crowd.Zip(cells))
        {
            npc.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
            if (npc.Interior is not null) npc.ExitBuilding();
            npc.SetFine(null);
            npc.MoveTo(cell, world.CurrentDate.TotalHours);
            world.ReplaceNpcWakeAtMs(npc.Id.Value, world.CurrentDate.TotalMilliseconds + LivingWorld.Domain.Shared.WorldMillis.PerHour);
        }
        return crowd;
    }

    /// <summary>Sem onde o portal caiba, nada se cobra e quem joga sabe por quê, antes de começar ou com a abertura já em curso.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void With_no_room_around_him_nothing_opens_and_nothing_is_paid(bool midway)
    {
        using var host = Host(population: 40);
        var me = Embodied(host);
        var home = host.World;
        Outcome<JumpResponse> Jump() => host.Service.Jump(3 * DayMs, true, "A volta", Player, host.Service.VoyagerOf(Player));
        if (midway)
        {
            Assert.True(Jump().Ok);
            Go(host, 1500, () => home.Multiverse!.OngoingOf(me.Id) is { Step: PassageStep.Open });
            Assert.Equal(85, me.Health);
        }
        Surround(home, me);
        if (!midway)
        {
            var refused = Jump();
            Assert.Contains("não há espaço", refused.Error, StringComparison.Ordinal);
            Assert.Null(home.Multiverse!.OngoingOf(me.Id));
        }
        else
        {
            Go(host, 2000, () => home.Multiverse!.OngoingOf(me.Id) is null);
            Assert.Equal(("noRoom", true, 0), (host.Service.Passages(Player)!.Last!.Cause, host.Service.Passages(Player)!.Last!.Refund, host.Service.Passages(Player)!.Last!.Injury));
        }
        Assert.Null(home.Multiverse!.Portals);
        Assert.Equal(90, me.Health);
    }

    /// <summary>Ele entrou e o mundo não o pôde levar: o preço volta, e o portal não fica ali de graça.</summary>
    [Fact]
    public void A_departure_that_is_refused_gives_the_price_back_and_closes_the_portal()
    {
        using var host = Host();
        var me = Embodied(host);
        var home = host.World;
        var portal = OpenPortal(host, me);
        Assert.Equal(85, me.Health);
        Assert.True(host.Gateway.Embody("outro", home.Npcs.First(n => n.IsAlive && n.ControllerId is null && n.AgeYears(home.CurrentDate) > 20).Id, PossessionMode.Common));
        host.StepInto(me, portal);
        Go(host, 1000, () => host.Service.CurrentJob is { Done: true });
        Assert.Equal("refused", host.Service.CurrentJob!.Stage);
        Assert.Same(home, host.World);
        Assert.Equal((90, null), (me.Health, home.Multiverse!.Portals));
    }

    /// <summary>Quem ninguém conduz não abre portal nem muda o passo do tempo: vai no fim da abertura.</summary>
    [Fact]
    public void Who_nobody_drives_goes_at_once_and_leaves_the_clock_alone()
    {
        using var host = Host();
        var npc = Embodied(host);
        var home = host.World;
        npc.ReleaseController();
        host.Simulation.SetAccelerated(true);
        Assert.True(LivingWorld.Simulation.Extraordinary.Engine.ExtraordinaryInvocationEngine.InvokeAuthored(home, Context(home), npc.Id, Power, npc.Id).IsSuccess);
        host.Host.Clock.Tick(home);
        Assert.DoesNotContain(host.Lived, e => e.Kind == Domain.History.WorldEventKind.PortalOpened);
        Assert.True(npc.IsAway);
        Assert.Same(home, host.World);
        Assert.Equal((true, false), (host.Simulation.Accelerated, home.OwnPaceRequested));
    }

    [Fact]
    public void Mastery_keeps_it_open_longer()
    {
        using var host = Host();
        var me = Embodied(host, masteryMilli: 50_000);
        var portal = OpenPortal(host, me);
        Assert.Equal(StaysMs + 10_000, portal.ClosesMs - portal.OpenedMs);
        Assert.Equal(StaysMs + 10_000, host.Service.Preview(2 * DayMs, null, Player).Value!.Passage!.PortalMs);
    }

    [Fact]
    public void While_it_lasts_one_comes_back_through_the_same_portal()
    {
        using var host = Host();
        var me = Embodied(host);
        var (home, line) = (host.World, host.Library.CurrentId);
        host.StepInto(me, OpenPortal(host, me));
        Go(host, 2000, () => !ReferenceEquals(home, host.World));
        var (past, there) = (host.World, host.Library.CurrentId);
        Assert.NotEqual(line, there);
        Go(host, 1500);
        host.StepInto(PlayerCommands.ControlledBy(past, Player)!, Assert.Single(past.Multiverse!.Portals!));
        Go(host, 2000, () => !ReferenceEquals(past, host.World));
        Assert.Equal((line, me.Id), (host.Library.CurrentId, PlayerCommands.ControlledBy(host.World, Player)!.Id));
        var portal = Assert.Single(host.World.Multiverse!.Portals!); // o mesmo, que já só dá para a linha aberta
        Assert.Equal((null, true), (portal.ToMs, portal.Used));
        Assert.Equal(host.View(there).Id, host.Service.Universes().Single(u => u.Id == there).Id);
        Go(host, 1000 + AfterMs + Step);
        Assert.Null(host.World.Multiverse.Portals);
        Assert.Equal(2, host.Service.Universes().Count); // ir e voltar por ele abriu uma linha só
    }

    /// <summary>#1463: sem poder nem objeto, a marca de onde chegou leva para casa, e só depois do tempo dela.</summary>
    [Fact]
    public void Who_lost_every_means_goes_home_through_the_place_he_came_by()
    {
        using var host = Host();
        var me = Embodied(host);
        var (home, line) = (host.World, host.Library.CurrentId);
        host.StepInto(me, OpenPortal(host, me));
        Go(host, 2000, () => !ReferenceEquals(home, host.World));
        Go(host, 1000 + AfterMs + Step);
        var past = host.World;
        var there = PlayerCommands.ControlledBy(past, Player)!;
        Assert.Null(host.Service.Passages(Player)!.WayHome); // tem com que voltar
        var had = past.CarrierOf(there.Id)!;
        past.UpsertExtraordinaryCarrier(had with { PowerIds = [] });
        var way = host.Service.Passages(Player)!.WayHome!;
        var spot = new CellCoord(way.X, way.Y);
        Assert.Contains("a sua marca", host.Service.Preview(null, line, Player).Value!.Passage!.Refusal, StringComparison.Ordinal);

        void Step1() { there.SetFine(null); if (there.Interior is not null) there.ExitBuilding(); there.MoveTo(spot, past.CurrentDate.TotalHours); Portals.Stepped(past, Context(past), there, spot); }
        Step1();
        Assert.Null(past.Multiverse!.Portals); // cedo demais
        for (int hour = 0; hour < 5 * MultiverseHost.Day && past.CurrentDate.TotalMilliseconds < way.FromMs; hour++) // ele come, bebe e dorme enquanto espera
        {
            foreach (string need in new[] { "hunger", "thirst", "sleep" }) there.SetBuiltinNeedAtMs(need, 100, past.CurrentDate.TotalMilliseconds);
            host.LiveHours(1);
        }
        Assert.True(past.CurrentDate.TotalMilliseconds >= way.FromMs, "a marca não chegou à hora");
        Assert.Same(past, host.World);
        Assert.True(there.IsAlive && there.ControllerId == Player, $"vivo: {there.IsAlive}; de quem: {there.ControllerId}; {host.StoryOf(there.Id)}");
        Step1();
        var portal = Assert.Single(past.Multiverse.Portals!);
        Assert.Equal(home.Seed, portal.ToSeed);
        host.StepInto(there, portal);
        Go(host, 3000, () => !ReferenceEquals(past, host.World));
        Assert.False(ReferenceEquals(past, host.World), $"não partiu: {past.Multiverse.OngoingOf(there.Id)}; fim {past.Multiverse.EndOf(there.Id)}; portais {string.Join(' ', past.Multiverse.Portals ?? [])}; andamento {host.Service.CurrentJob}; agora {past.CurrentDate.TotalMilliseconds}, em {PlayerGround.PoseOf(past, there)}; {host.StoryOf(there.Id)}");
        Assert.Equal((line, me.Id), (host.Library.CurrentId, PlayerCommands.ControlledBy(host.World, Player)!.Id));
        Assert.Null(host.Service.Passages(Player)!.WayHome);
    }

    /// <summary>Num mundo de antes da marca, ela se fixa no primeiro passo: sem isso mudaria de lugar com a casa de quem espera por ela.</summary>
    [Fact]
    public void The_mark_of_an_older_world_stays_where_it_was_first_shown()
    {
        using var host = Host();
        var me = Embodied(host);
        var home = host.World;
        host.StepInto(me, OpenPortal(host, me));
        Go(host, 2000, () => !ReferenceEquals(home, host.World));
        Go(host, 1000 + AfterMs + Step);
        var (past, there) = (host.World, PlayerCommands.ControlledBy(host.World, Player)!);
        past.UpsertExtraordinaryCarrier(past.CarrierOf(there.Id)! with { PowerIds = [] });
        past.TouchMultiverse().Arrived(past.Multiverse!.LinkOf(there.Id)! with { Spot = null });
        var shown = host.Service.Passages(Player)!.WayHome!;
        Portals.Stepped(past, Context(past), there, there.CurrentLocation);
        Assert.Equal(new CellCoord(shown.X, shown.Y), past.Multiverse.LinkOf(there.Id)!.Spot);
    }

    [Fact]
    public void It_is_saved_with_the_world()
    {
        using var host = Host();
        var me = Embodied(host);
        var portal = OpenPortal(host, me);
        var copy = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(host.World));
        Assert.Equal(WorldSnapshot.CanonicalHash(host.World), WorldSnapshot.CanonicalHash(copy));
        var kept = Assert.Single(copy.Multiverse!.Portals!);
        Assert.Equal((portal.Cell, portal.ClosesMs, portal.ToMs, portal.Rolled), (kept.Cell, kept.ClosesMs, kept.ToMs, kept.Rolled));
    }
}
