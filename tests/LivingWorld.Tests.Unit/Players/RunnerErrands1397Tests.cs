using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1397: quem corre por poder e vive sozinho corre à visita, à loja e ao turno, pela regra de quem viaja.</summary>
public class RunnerErrands1397Tests
{
    private sealed record Street(WorldState World, WorldClock Clock, TickContext Ctx, Npc Goer, Npc Host)
    {
        public long Now => World.CurrentDate.TotalMilliseconds;
        public double Hunger => Goer.HungerNeed.ValueAtMs(Now);
    }

    private static Street Load(bool runner, CellCoord? shard = null)
    {
        var root = LivingWorld.Tests.Unit.Cities.SandboxFixtures.Parse();
        root["Extraordinary"] = JsonNode.Parse($$"""{ "Enabled": true, "Descriptors": [{{Power("corredor", "\"movement.sprint:24\"", mode: "Passive", extra: "\"IntrinsicVulnerabilities\": [\"caco\"]")}}]{{(shard is { } at ? $", \"Origins\": {{ \"Emitters\": [{{ \"Id\": \"caco\", \"Type\": \"caco\", \"Source\": \"place:{at.X}:{at.Y}\", \"RadiusM\": 6 }}] }}" : "")}} }""");
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, clock) = loaded.Value;
        world.ClearOpeningPass();
        var sink = new AllEvents();
        var ctx = new TickContext(world, world.Rng, world.Scheduler, sink);
        var goer = world.Npcs.Single(n => n.Name == "Dona Lúcia");
        var host = world.Npcs.Single(n => n.Name == "Helena");
        while (world.CurrentDate.TotalMilliseconds / 3_600_000 % 24 != 10) clock.Tick(world, 60_000);
        Assert.True(new PlayerService(sink).SetTickDelta(world, "admin", Fine).IsSuccess);
        if (runner) Assert.True(ExtraordinaryStateSystem.GrantAuthored(world, ctx, goer.Id, "corredor").IsSuccess);
        foreach (var npc in new[] { goer, host })
        {
            npc.SetBodyTask(null);
            npc.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Idle, world.CurrentDate.TotalMilliseconds);
            npc.MoveTo(world.FindHousehold(npc.Household!.Value)!.Location, 0);
            var rhythm = world.CareersLedger().RhythmFor(npc.Id.Value); // de pé há horas: o costume da visita deixa sair e receber
            (rhythm.Asleep, rhythm.WokeMs) = (false, world.CurrentDate.TotalMilliseconds - 5 * 3_600_000L);
            world.Careers!.RemoveJob(npc.Id.Value);
            npc.SetBuiltinNeedAtMs("hunger", 95, world.CurrentDate.TotalMilliseconds);
            npc.SetBuiltinNeedAtMs("sleep", 95, world.CurrentDate.TotalMilliseconds);
        }
        return new Street(world, clock, ctx, goer, host);
    }

    /// <summary>A ida inteira até a porta: quanto durou (ms), a maior velocidade vista e a fome que custou.</summary>
    private static (long Ms, double Top, double Hunger) Visit(Street s)
    {
        double before = s.Hunger, top = 0;
        long from = s.Now;
        Assert.True(Visits.SeekOut(s.World, s.Ctx, s.Goer, s.Host, "teste", 1000, s.Now));
        while (Visits.Of(s.World, s.Goer.Id.Value) is { Stage: "walk" } && s.Now - from < 600_000)
        {
            s.Clock.Tick(s.World, Fine);
            top = Math.Max(top, HighSpeed.MpsOf(s.World, s.Goer));
        }
        Assert.Equal("ring", Visits.Of(s.World, s.Goer.Id.Value)?.Stage);
        return (s.Now - from, top, before - s.Hunger);
    }

    /// <summary>#1464: o morador que corre passa pelo que o enfraquece no passo de qualquer pessoa, sem cair.</summary>
    [Fact]
    public void The_runner_slows_before_what_weakens_him_and_does_not_fall()
    {
        var plain = Load(runner: true);
        var way = PlayerWalk.Route(plain.World, plain.Goer, 0, plain.Goer.CurrentLocation, plain.Host.CurrentLocation, c => PlayerGround.At(plain.World, c))!;
        var s = Load(runner: true, shard: way[way.Count * 2 / 3]);
        bool weak = false, down = false;
        double top = 0;
        long from = s.Now;
        Assert.True(Visits.SeekOut(s.World, s.Ctx, s.Goer, s.Host, "teste", 1000, s.Now));
        while (Visits.Of(s.World, s.Goer.Id.Value) is { Stage: "walk" } && s.Now - from < 600_000)
        {
            s.Clock.Tick(s.World, Fine);
            top = Math.Max(top, HighSpeed.MpsOf(s.World, s.Goer));
            weak |= LivingWorld.Simulation.Extraordinary.Realtime.PowerMobility.Weakened(s.World, s.Goer);
            down |= Impacts.Down(s.World, s.Goer);
        }
        Assert.True(weak && top > 9, $"{weak} {top} m/s em {way.Count} células");
        Assert.True(!down && s.Goer.IsAlive);
        Assert.Equal("ring", Visits.Of(s.World, s.Goer.Id.Value)?.Stage);
    }

    [Fact]
    public void The_runner_runs_to_the_neighbour_and_pays_for_it()
    {
        var fast = Visit(Load(runner: true));
        var walks = Visit(Load(runner: false));
        Assert.True(fast.Ms * 3 < walks.Ms, $"{fast.Ms} e {walks.Ms} ms");
        Assert.True(fast.Top > 9, $"{fast.Top} m/s");
        Assert.Equal(0, walks.Top);
        Assert.True(fast.Hunger > walks.Hunger, $"{fast.Hunger} e {walks.Hunger}");
    }

    [Fact]
    public void A_hungry_runner_walks_to_the_neighbour()
    {
        var s = Load(runner: true);
        s.Goer.SetBuiltinNeedAtMs("hunger", 35, s.Now);
        Assert.Equal(0, Visit(s).Top);
    }

    [Fact]
    public void People_on_the_way_make_the_runner_slow_down()
    {
        var s = Load(runner: true);
        var from = s.Goer.CurrentLocation;
        var way = Enumerable.Range(0, 30).Select(i => new CellCoord(from.X + i, from.Y)).ToList();
        foreach (var npc in s.World.Npcs) if (npc.Id != s.Goer.Id) npc.MoveTo(new CellCoord(1, 1), 0);
        Assert.Equal(40, HighSpeed.Considerate(s.World, s.Goer, 40, from, way));
        int step = 0;
        foreach (var npc in s.World.Npcs.Where(n => n.Id != s.Goer.Id).Take(3))
        {
            npc.ExitBuilding();
            npc.MoveTo(way[step += 7], 0);
        }
        Assert.InRange(HighSpeed.Considerate(s.World, s.Goer, 40, from, way), s.World.Players.RunMaxMps, 39);
        Assert.Equal(40, HighSpeed.Considerate(s.World, s.Goer, 40, from, way.Take(5).ToList())); // só conta quem está no caminho
    }

    [Fact]
    public void A_long_walk_is_short_for_the_runner_and_the_same_for_everyone_else()
    {
        var s = Load(runner: true);
        const long walk = 600_000;
        long takes = HighSpeed.OnFootMs(s.World, s.Goer, walk);
        Assert.InRange(takes, 1000, walk / 5);
        Assert.Equal(walk, HighSpeed.OnFootMs(s.World, s.Host, walk));
        double before = s.Hunger;
        HighSpeed.PayOnFoot(s.World, s.Ctx, s.Goer, walk, takes);
        Assert.True(s.Hunger < before && s.Hunger >= s.World.Players.Fast!.WeakHunger, $"{before} e {s.Hunger}"); // paga a ida e a volta, sem passar fome por uma compra
        s.Goer.SetBuiltinNeedAtMs("hunger", 30, s.Now);
        Assert.Equal(walk, HighSpeed.OnFootMs(s.World, s.Goer, walk));
    }
}
