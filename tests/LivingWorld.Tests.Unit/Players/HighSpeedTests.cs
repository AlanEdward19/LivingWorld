using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerClimbTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1163: quem corre muito acima de uma pessoa: o relógio que ele pede, a freada, o choque, a fome e quem o vê.</summary>
public class HighSpeedTests
{
    private static string Runner(string more = "") => Power("corredor", $"\"movement.sprint:24\", \"time.scale:8:50\", \"time.scale:20:10\"{more}", mode: "Passive");

    /// <summary>Tão depressa que 10% do mundo ainda o deixa se ver mais rápido que uma pessoa correndo.</summary>
    private static readonly string Swift = Power("corredor", "\"movement.sprint:90\", \"time.scale:80:10\"", mode: "Passive");

    private static PowerArena Arena(string? power = null, FastBodyRules? fast = null, bool on = true, int apart = 2) => Of(3, power ?? Runner(), "corredor", apart,
        rules: r => r with { Impact = on ? new BodyImpactRules() : null, Fast = on ? fast ?? new FastBodyRules() : null });

    /// <summary>O corredor num campo aberto, sem ninguém por perto, já no passo fino.</summary>
    private static CellCoord Field(PowerArena a, int width = 40, int depth = 9)
    {
        var o = Clearing(a, width, depth);
        var start = new CellCoord(o.X + 1, o.Y + depth / 2);
        a.ClearOutdoors(start, 200);
        Place(a.World, a.Other, new CellCoord(1, 1));
        Place(a.World, a.Hero, start);
        a.Hero.SetHealth(100);
        a.Hero.SetBody(1.75, 70, 30);
        a.Fast(Fine);
        return start;
    }

    private static void Run(PowerArena a, int dx, int dy, int ticks)
    {
        for (int i = 0; i < ticks && !Impacts.Down(a.World, a.Hero); i++)
        {
            a.Service.Walk(a.World, "alan", dx, dy, run: true);
            a.Fast(Fine);
        }
    }

    private static double X(PowerArena a) => PlayerCombat.Where(a.World, a.Hero).X;

    [Fact]
    public void The_steps_of_the_power_set_the_clock_of_whoever_plays_alone()
    {
        var a = Arena(Swift);
        Field(a);
        var host = new SimulationHost(new WorldHost(a.World, a.Clock));
        double Rate() => host.Plan(a.World, a.Service) is var p ? p.DeltaMs * p.TicksPerSecond / 1000 : 0;
        Assert.Equal(1, Rate(), 3);
        Assert.True(a.Service.Walk(a.World, "alan", 1000, 0, run: false).IsSuccess);
        Assert.Equal(1, Rate(), 3); // andando, o mundo é o de todos
        Assert.True(a.Service.Walk(a.World, "alan", 1000, 0, run: true).IsSuccess);
        Assert.Equal(0.1, Rate(), 3);
        Assert.Equal(20, host.Plan(a.World, a.Service).TicksPerSecond, 3); // tantos passos por segundo quanto antes: o corpo obedece igual
        host.SetPlayerSpeed(3);
        Assert.Equal(3, Rate(), 3); // quem escolheu acelerar manda
        host.SetPlayerSpeed(1);
        Assert.True(a.Service.Incarnate(a.World, a.Other.Id, "bia", PossessionMode.Full).IsSuccess);
        Assert.Equal(1, Rate(), 3); // ADR-0089: com mais alguém jogando, ninguém segura o relógio de todos
    }

    [Fact]
    public void A_thing_in_the_air_takes_ten_times_the_real_time_and_the_same_world_time()
    {
        (long WorldMs, double RealMs) Fall(bool running)
        {
            var a = Arena(Swift);
            var start = Field(a);
            Place(a.World, a.Other, new CellCoord(start.X, start.Y + 3));
            a.Other.SetBody(1.75, 70, 30);
            var host = new SimulationHost(new WorldHost(a.World, a.Clock));
            a.Service.Walk(a.World, "alan", running ? 1000 : 0, 0, run: running);
            Impacts.Push(a.World, a.Ctx, a.Other, 0, 1, 70 * 5, Impacts.Blow, null, defended: false);
            var thrown = a.Other.Combat!.Thrown!;
            long end = thrown.Legs[0].EndMs;
            double real = 0;
            while (a.World.CurrentDate.TotalMilliseconds < end)
            {
                var plan = host.Cycle(a.Service);
                real += 1000 / plan.TicksPerSecond;
                if (running) Place(a.World, a.Hero, start); // dá voltas no lugar, sem sair do campo
                a.Service.Walk(a.World, "alan", running ? 1000 : 0, 0, run: running);
            }
            return (end - thrown.StartMs, real);
        }
        var usual = Fall(running: false);
        var slowed = Fall(running: true);
        Assert.Equal(usual.WorldMs, slowed.WorldMs);
        Assert.InRange(slowed.RealMs / usual.RealMs, 9, 11);
    }

    [Fact]
    public void The_scale_never_enters_the_world_the_same_acts_give_the_same_world_tick_by_tick()
    {
        var scaled = Arena();
        var plain = Arena(Power("corredor", "\"movement.sprint:24\"", mode: "Passive")); // o mesmo poder, sem a escala
        Field(scaled);
        Field(plain);
        var host = new SimulationHost(new WorldHost(scaled.World, scaled.Clock));
        int slow = 0;
        for (int i = 0; i < 160; i++)
        {
            int dx = i % 40 < 30 ? i % 80 < 40 ? 1000 : -1000 : 0;
            foreach (var a in new[] { scaled, plain }) a.Service.Walk(a.World, "alan", dx, 0, run: true);
            var plan = host.Cycle(scaled.Service);
            if (plan.DeltaMs < Fine) slow++;
            if (plain.World.TickDeltaMs != plan.DeltaMs) plain.Service.SetTickDelta(plain.World, "host", plan.DeltaMs);
            plain.Clock.Tick(plain.World, plan.DeltaMs);
            Assert.Equal(scaled.World.CurrentDate.TotalMilliseconds, plain.World.CurrentDate.TotalMilliseconds);
            Assert.Equal(PlayerCombat.Where(scaled.World, scaled.Hero), PlayerCombat.Where(plain.World, plain.Hero));
            Assert.Equal(scaled.World.Rng.Snapshot(), plain.World.Rng.Snapshot());
        }
        Assert.True(slow > 40, $"{slow} ticks devagar");
        Assert.Equal(scaled.Sink.Events.Select(e => (e.Tick, e.Kind, e.Payload)), plain.Sink.Events.Select(e => (e.Tick, e.Kind, e.Payload)));
    }

    [Fact]
    public void Letting_go_of_the_run_slides_to_a_stop_and_the_body_answers_again()
    {
        var a = Arena();
        Field(a);
        Run(a, 1000, 0, 5);
        double at = X(a);
        a.Service.Walk(a.World, "alan", 0, 0);
        var skid = a.Hero.Combat!.Thrown!;
        Assert.Equal((ThrownHow.Step, HighSpeed.Brake), (skid.How, skid.Cause));
        a.Fast(3000);
        Assert.InRange((X(a) - at) * a.World.Players.CellM, 4, 9); // v² / 2a = 24² / (2 × 39) = 7,3 m
        Assert.Equal(100, a.Hero.Health);
        Assert.Null(a.Hero.Combat?.Thrown);
        Assert.True(a.Service.Walk(a.World, "alan", 1000, 0).IsSuccess);
    }

    [Theory]
    [InlineData(12)]
    [InlineData(24)]
    public void Running_into_a_wall_hurts_by_the_speed(int mps)
    {
        double Lost(int speed, bool on = true)
        {
            var a = Arena(Power("corredor", $"\"movement.sprint:{speed}\"", mode: "Passive"), on: on);
            var start = Field(a);
            var wall = Raise(a, new CellCoord(start.X + 12, start.Y - 3), 4, 7, 1);
            Run(a, 1000, 0, 60);
            a.Fast(4000);
            Assert.True(X(a) < start.X + 12, "atravessou a parede");
            if (on) Assert.True(wall.DamagePm > 0, "a parede também sofre");
            return a.Hero.IsAlive ? 100 - a.Hero.Health : 100; // a 24 m/s, o choque mata
        }
        Assert.Equal(0, Lost(mps, on: false), 1);
        double hurt = Lost(mps);
        Assert.True(hurt > 0, $"{hurt}");
        if (mps == 12) Assert.True(hurt < Lost(16), "mais depressa, pior");
    }

    [Fact]
    public void Brushing_along_a_wall_does_not_stop_the_run()
    {
        var a = Arena();
        var start = Field(a);
        Raise(a, new CellCoord(start.X, start.Y + 1), 24, 3, 1);
        Run(a, 940, 342, 20);
        Assert.False(Impacts.Down(a.World, a.Hero));
        Assert.True(X(a) > start.X + 10);
    }

    [Theory]
    [InlineData(940, 342)]
    [InlineData(766, 643)]
    public void Letting_go_while_brushing_a_wall_slides_along_it_unhurt(int dx, int dy)
    {
        var a = Arena();
        var start = Field(a);
        Raise(a, new CellCoord(start.X, start.Y + 1), 30, 3, 1);
        Run(a, dx, dy, 10);
        double at = X(a);
        a.Service.Walk(a.World, "alan", 0, 0);
        a.Fast(3000);
        Assert.True(a.Hero.IsAlive);
        Assert.Equal(100, a.Hero.Health);
        Assert.True(X(a) > at + 1, $"{at} a {X(a)}");
        Assert.True(a.Service.Walk(a.World, "alan", 1000, 0).IsSuccess);
    }

    [Fact]
    public void Letting_go_at_the_last_moment_never_hurts_more_than_running_into_the_wall()
    {
        double Health(bool lets)
        {
            var a = Arena(Power("corredor", "\"movement.sprint:18\", \"attribute.reaction-speed:2\"", mode: "Passive"));
            var start = Field(a);
            Raise(a, new CellCoord(start.X + 12, start.Y - 3), 4, 7, 1);
            for (int i = 0; i < 60 && X(a) < start.X + 11 && !Impacts.Down(a.World, a.Hero); i++) Run(a, 1000, 0, 1);
            if (lets) a.Service.Walk(a.World, "alan", 0, 0);
            else Run(a, 1000, 0, 60);
            a.Fast(4000);
            return a.Hero.IsAlive ? a.Hero.Health : 0;
        }
        Assert.InRange(Health(lets: true), Health(lets: false), 100);
    }

    [Fact]
    public void Whoever_is_in_the_way_is_run_over_and_so_is_the_runner()
    {
        var a = Arena(Power("corredor", "\"movement.sprint:14\"", mode: "Passive"));
        var start = Field(a);
        Place(a.World, a.Other, new CellCoord(start.X + 8, start.Y));
        a.Other.SetHealth(100);
        a.Other.SetBody(1.75, 70, 30);
        Run(a, 1000, 0, 60);
        Assert.True(a.Other.Combat?.Thrown is { How: >= ThrownHow.Fall, Cause: Impacts.Body } t && t.By == a.Hero.Id.Value);
        Assert.True(Impacts.Down(a.World, a.Hero));
        Assert.True(a.Other.Health < 100 && a.Hero.Health < 100, $"{a.Other.Health} e {a.Hero.Health}");
    }

    [Fact]
    public void The_run_costs_hunger_by_distance_and_speed()
    {
        double Spent(double share)
        {
            var a = Arena(fast: new FastBodyRules { HungerShare = share });
            Field(a);
            long now = a.World.CurrentDate.TotalMilliseconds;
            a.Hero.SetBuiltinNeedAtMs("hunger", 90, now);
            HighSpeed.Exert(a.World, a.Ctx, a.Hero, 24, 10_000);
            return 90 - a.Hero.HungerNeed.ValueAtMs(now);
        }
        Assert.Equal(0, Spent(0), 6);
        Assert.InRange(Spent(1), 0.5, 89);
        Assert.Equal(2, Spent(1) / Spent(0.5), 3);
    }

    [Fact]
    public void The_common_eye_sees_a_streak_and_another_runner_sees_who_it_is()
    {
        var a = Arena();
        var start = Field(a);
        var o = new CellCoord(start.X + 6, start.Y + 3);
        Place(a.World, a.Other, o);
        a.Service.Walk(a.World, "alan", 1000, 0, run: true);
        Assert.False(HighSpeed.Recognizes(a.World, a.Other, a.Hero));
        Assert.DoesNotContain(PowerWitness.Of(a.World, a.Hero, o, PowerCombat.Motive), n => n.Id == a.Other.Id);
        a.Service.Walk(a.World, "alan", 1000, 0, run: false);
        a.Fast(3000); // #1361: largou a corrida: freia, e só então é gente de novo
        Place(a.World, a.Hero, start);
        a.Service.Walk(a.World, "alan", 1000, 0, run: false);
        Assert.True(HighSpeed.Recognizes(a.World, a.Other, a.Hero));
        Assert.Contains(PowerWitness.Of(a.World, a.Hero, o, PowerCombat.Motive), n => n.Id == a.Other.Id);

        var keen = Arena(Runner(", \"attribute.reaction-speed:3\""));
        Field(keen);
        Assert.True(HighSpeed.Recognizes(keen.World, keen.Hero, keen.Hero) && LivingWorld.Simulation.Extraordinary.Mechanics.AttributeMechanic.ReactionSpeedMultiplier(keen.World, keen.Hero) >= 3);
    }

    [Fact]
    public void A_runner_npc_arrives_at_the_speed_of_the_power()
    {
        var a = Of(3, Runner(), "corredor", player: false, rules: r => r with { Impact = new BodyImpactRules(), Fast = new FastBodyRules() });
        var start = Clearing(a, 40, 9);
        Place(a.World, a.Hero, start);
        a.Fast(Fine);
        var goal = new CellCoord(start.X + 30, start.Y);
        long usual = LivingWorld.Simulation.Emergence.Mobility.TravelMs(a.World, a.Hero, start, goal, 1);
        long trip = PowerMobility.TripMs(a.World, a.Hero, start, goal);
        Assert.InRange(trip, 1000, Math.Max(1000, (long)(usual * a.World.Players.WalkMps / 24 * 1.05) + 1));
    }

    [Fact]
    public void Passing_by_leaves_a_streak_in_the_memory_of_who_was_on_the_street()
    {
        var a = Arena();
        var start = Field(a);
        Place(a.World, a.Other, new CellCoord(start.X + 4, start.Y + 3));
        if (!a.World.NeedsRules.Psyche.Enabled) return; // sem psique ninguém guarda o susto
        var cells = Enumerable.Range(0, 20).Select(i => new CellCoord(start.X + i, start.Y)).ToList();
        HighSpeed.Passed(a.World, a.Ctx, a.Hero, cells, 24);
        HighSpeed.Passed(a.World, a.Ctx, a.Hero, cells, 24);
        var seen = Assert.Single(a.Sink.Events, e => e.Kind == WorldEventKind.StreakSeen && e.Payload.StartsWith($"{a.Other.Id.Value}|", StringComparison.Ordinal));
        Assert.StartsWith($"{a.Other.Id.Value}|-1|", seen.Payload, StringComparison.Ordinal);
    }

    private static string Pace(int mps) => Power("corredor", $"\"movement.sprint:{mps}\", \"time.scale:12:50\", \"time.scale:24:10\"", mode: "Passive");

    /// <summary>#1361: degraus em que quem corre se vê sempre mais depressa; os de <see cref="Pace"/> pedem mais do que isso deixa.</summary>
    private static string Curve(int mps) => Pace(mps).Replace("12:50", "12:70", StringComparison.Ordinal).Replace("24:10", "24:40", StringComparison.Ordinal);

    private static readonly FastBodyRules Hungry = new() { WeakHunger = 40, FaintHunger = 4 };

    private static void Feed(PowerArena a, double hunger) => a.Hero.SetBuiltinNeedAtMs("hunger", hunger, a.World.CurrentDate.TotalMilliseconds);

    [Fact]
    public void Two_runners_of_different_speeds_have_a_different_world_and_a_different_hunger()
    {
        (double Scale, double PerKm) Of(int mps)
        {
            var a = Arena(Curve(mps), Hungry);
            Field(a);
            Feed(a, 95);
            a.Service.Walk(a.World, "alan", 1000, 0, run: true);
            double scale = HighSpeed.ScalePercent(a.World);
            double real = HighSpeed.MpsOf(a.World, a.Hero); // o chão tira um pouco
            if (mps == 18) Assert.Equal(1 / (1 / 70.0 + (1 / 40.0 - 1 / 70.0) * (real - 12) / 12), scale, 3); // entre dois degraus o mundo fica N vezes mais lento, com N na reta
            HighSpeed.Exert(a.World, a.Ctx, a.Hero, mps, 1000);
            return (scale, 95 - a.Hero.HungerNeed.ValueAtMs(a.World.CurrentDate.TotalMilliseconds));
        }
        var (weak, middle, strong) = (Of(9), Of(18), Of(24));
        Assert.InRange(weak.Scale, 80, 98); // pouco acima de uma pessoa: o mundo mal desacelera
        Assert.InRange(middle.Scale, 50, 62);
        Assert.InRange(strong.Scale, 40, 45);
        Assert.True(strong.PerKm > middle.PerKm * 1.2 && middle.PerKm > weak.PerKm * 1.2, $"{weak} {middle} {strong}");
    }

    [Fact]
    public void In_super_speed_the_held_guard_stays_up_and_its_wait_shrinks_with_the_slow_world()
    {
        var a = Arena(Curve(24), Hungry);
        Field(a);
        Feed(a, 95);
        a.Service.Walk(a.World, "alan", 1000, 0, run: true);
        double scale = HighSpeed.ScalePercent(a.World);
        Assert.InRange(scale, 40, 45);
        Assert.True(a.Service.Guard(a.World, "alan", CombatGuard.Block, hold: true).IsSuccess);
        Assert.Equal(CombatOutcome.Blocked, PlayerCombat.Incoming(a.World, a.Ctx, a.Other, a.Hero, a.World.CurrentDate.TotalMilliseconds + 3000, "revide").Outcome);
        Assert.True(a.Service.Guard(a.World, "alan", CombatGuard.Block, hold: false).IsSuccess);
        double wait = a.Hero.Combat!.GuardReadyAtMs - a.World.CurrentDate.TotalMilliseconds;
        Assert.InRange(wait, 1, a.World.Players.GuardCooldownMs / 4.0 * scale / 100 + 1);
    }

    [Fact]
    public void Without_the_data_hunger_does_not_slow_the_run()
    {
        var a = Arena(Curve(18));
        Field(a);
        Feed(a, 1);
        a.Service.Walk(a.World, "alan", 1000, 0, run: true);
        Assert.InRange(HighSpeed.ScalePercent(a.World), 50, 62);
        Assert.InRange(HighSpeed.MpsOf(a.World, a.Hero), 16, 18);
    }

    /// <summary>#1361: quem cria um corredor no sandbox, num mundo sem <c>Players.Fast</c>: segurar a corrida nunca faz a velocidade na tela cair, com escalas boas ou ruins.</summary>
    [Theory]
    [InlineData("time.scale:12:70", "time.scale:24:46", "time.scale:80:15")]
    [InlineData("time.scale:8:50", "time.scale:20:10")]
    [InlineData("time.scale:12:1", "time.scale:30:90", "time.scale:60:2")]
    public void In_the_sandbox_the_speed_on_the_screen_never_falls(params string[] steps)
    {
        var (world, clock, hero, service, start) = SandboxRunner(steps, rule: false);
        Assert.Null(world.Players.Fast);
        double seen = 0, slowest = 100;
        for (int i = 0; i < 60; i++)
        {
            if (i % 8 == 0) HighSpeedLimitsTests.Back(world, hero, start);
            Assert.True(service.Walk(world, "alan", 1000, 0, run: i >= 10).IsSuccess); // anda e então segura a corrida
            double scale = HighSpeed.ScalePercent(world), shown = HighSpeed.MpsOf(world, hero) * scale / 100;
            Assert.True(shown >= seen * 0.98, $"passo {i}: na tela, de {seen} a {shown} m/s"); // o chão de cada célula muda o passo
            (seen, slowest) = (Math.Max(seen, shown), Math.Min(slowest, scale));
            clock.Tick(world, 5);
        }
        Assert.True(seen > world.Players.RunMaxMps && slowest < 60, $"{seen} m/s na tela, mundo a {slowest}%");
        double before = 0;
        for (double mps = 0; mps <= 180; mps += 0.25)
        {
            double shown = mps * HighSpeed.ScaleAt(world, hero, mps) / 100;
            Assert.True(shown >= before - 1e-9, $"a {mps} m/s ele se vê a {shown}; antes, a {before}");
            before = shown;
        }
    }

    /// <summary>#1383: o mesmo corredor no mundo novo, que já nasce com a regra: em linha reta, no mesmo chão, descansado e alimentado, a velocidade na tela sobe da arrancada
    /// até o máximo sem cair em passo nenhum, e fica lá. Curva, frio, chão ruim e fome a baixam de propósito, e têm testes próprios.</summary>
    [Theory]
    [InlineData("time.scale:12:70", "time.scale:24:46", "time.scale:80:15")]
    [InlineData("time.scale:8:50", "time.scale:20:10")]
    [InlineData("time.scale:12:1", "time.scale:30:90", "time.scale:60:2")]
    public void In_a_new_world_the_speed_on_the_screen_never_falls_up_to_the_top(params string[] steps)
    {
        var (world, clock, hero, service, start) = SandboxRunner(steps, rule: true);
        Assert.True(world.Players.Fast is { RampS: > 0 });
        long began = world.CurrentDate.TotalMilliseconds;
        hero.SetHealth(100);
        foreach (string need in new[] { "hunger", "sleep" }) hero.SetBuiltinNeedAtMs(need, 100, began); // só no começo: o que a corrida gastar conta
        double seen = 0, slowest = 100;
        int held = 0; // passos já no máximo
        var told = new List<string>();
        for (int i = 0; i < 1000 && held < 40; i++)
        {
            if (i % 8 == 0) HighSpeedLimitsTests.Back(world, hero, start);
            var walked = service.Walk(world, "alan", 1000, 0, run: i >= 10); // anda e então segura a corrida
            Assert.True(walked.IsSuccess && hero.Fine is not null, $"parou no passo {i}: {walked.Error}{Told()}");
            double mps = HighSpeed.MpsOf(world, hero), scale = HighSpeed.ScalePercent(world), shown = mps * scale / 100, legs = PlayerWalk.LegsNow(world, hero, hero.Fine!);
            told.Add(FormattableString.Invariant($"{world.CurrentDate.TotalMilliseconds - began} ms: {mps:0.00} m/s no mundo (pernas {legs:0.00}), escala {scale:0.00}%, {shown:0.000} m/s na tela, fome {hero.HungerNeed.ValueAtMs(world.CurrentDate.TotalMilliseconds):0.0}"));
            Assert.True(shown >= seen - 0.01, $"caiu no passo {i}, de {seen} a {shown} m/s na tela{Told()}"); // a pose guarda centímetros por segundo
            (seen, slowest) = (Math.Max(seen, shown), Math.Min(slowest, scale));
            if (i >= 10 && legs > world.Players.RunMaxMps && mps >= legs - 0.01) held++;
            clock.Tick(world, 5);
        }
        Assert.True(held == 40, "não chegou ao máximo" + Told());
        Assert.True(seen > world.Players.RunMaxMps && slowest < 60, $"{seen} m/s na tela, mundo a {slowest}%{Told()}");

        string Told() => "\n" + string.Join("\n", told);
    }

    /// <summary>Quem cria um corredor no sandbox e o assume, parado num trecho aberto de um chão só; sem <paramref name="rule"/>, o mundo é o de antes da #1383.</summary>
    private static (WorldState World, WorldClock Clock, Npc Hero, PlayerService Service, CellCoord Start) SandboxRunner(string[] steps, bool rule)
    {
        string power = Power("corredor", "\"movement.sprint:90\", " + string.Join(", ", steps.Select(s => $"\"{s}\"")), mode: "Passive");
        string scenario = Packs.PackFixtures.Edit(LivingWorld.Api.Periods.DefaultPeriodSeeder.DataPayloadFor("sandbox-casal")!, root =>
        {
            root["Extraordinary"] = System.Text.Json.Nodes.JsonNode.Parse($$"""{ "Enabled": true, "Descriptors": [{{power}}] }""");
            if (rule) return;
            if (root["Players"] is not System.Text.Json.Nodes.JsonObject players) root["Players"] = players = [];
            players["Fast"] = null;
        });
        var (world, clock) = Packs.PackFixtures.World(scenario);
        var sink = new PlayerAbsenceTests.AllEvents();
        var hero = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 18);
        Assert.True(LivingWorld.Simulation.Extraordinary.Systems.ExtraordinaryStateSystem.GrantAuthored(world, new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler, sink), hero.Id, "corredor").IsSuccess);
        var service = new PlayerService(sink);
        Assert.True(service.Incarnate(world, hero.Id, "alan", PossessionMode.Full).IsSuccess);
        var start = PlayerWalkTests.OpenRun(world, hero, 4);
        Place(world, hero, start);
        Assert.True(service.SetTickDelta(world, "admin", 5).IsSuccess);
        return (world, clock, hero, service, start);
    }

    [Fact]
    public void A_starving_runner_is_slower_and_the_world_speeds_up_again()
    {
        var a = Arena(Curve(24), Hungry);
        Field(a);
        Feed(a, 90);
        a.Service.Walk(a.World, "alan", 1000, 0, run: true);
        double full = HighSpeed.MpsOf(a.World, a.Hero), slow = HighSpeed.ScalePercent(a.World);
        Feed(a, 20);
        Assert.InRange(HighSpeed.MpsOf(a.World, a.Hero), full * 0.5, full * 0.7);
        Assert.True(HighSpeed.ScalePercent(a.World) > slow * 1.25);
        Feed(a, 0);
        Assert.True(HighSpeed.MpsOf(a.World, a.Hero) <= a.World.Players.RunMaxMps + 0.01);
    }

    /// <summary>#1505: quem apaga a toda velocidade desliza no embalo, na direção em que ia, e depois não sai do lugar: nenhuma ordem de andar o move.</summary>
    [Fact]
    public void Who_faints_at_full_speed_slides_on_and_then_lies_still()
    {
        var a = Arena(Curve(24), Hungry);
        Field(a, 60);
        Feed(a, 90);
        for (int i = 0; i < 40; i++) { a.Service.Walk(a.World, "alan", 1000, 0, run: true); a.Fast(Fine); }
        double x = X(a), y = a.Hero.Fine!.Y;
        LivingWorld.Simulation.Objects.Fainting.Overcome(a.World, a.Ctx, a.Hero);
        Assert.True(LivingWorld.Simulation.Objects.Fainting.Down(a.Hero));
        for (int i = 0; i < 400; i++) { a.Service.Walk(a.World, "alan", 1000, 0, run: true); a.Fast(Fine); }
        double stopped = X(a);
        Assert.True(stopped >= x, $"{x} -> {stopped}");
        for (int i = 0; i < 200; i++) { a.Service.Walk(a.World, "alan", -1000, 0, run: true); a.Fast(Fine); }
        Assert.Equal(stopped, X(a), 3);
    }

    [Fact]
    public void Whoever_insists_on_running_starved_faints()
    {
        var a = Arena(Pace(24), Hungry);
        Field(a, 60);
        Feed(a, 4.005);
        Run(a, 1000, 0, 60);
        Assert.True(LivingWorld.Simulation.Objects.Fainting.Down(a.Hero), $"fome {a.Hero.HungerNeed.ValueAtMs(a.World.CurrentDate.TotalMilliseconds)}");
        double x = X(a);
        Run(a, 1000, 0, 20);
        Assert.Equal(x, X(a), 3);
        var fed = Arena(Pace(24), Hungry);
        Field(fed, 60);
        Feed(fed, 60);
        Run(fed, 1000, 0, 40);
        Assert.False(LivingWorld.Simulation.Objects.Fainting.Down(fed.Hero));
    }

    [Fact]
    public void A_starving_runner_npc_takes_longer_by_the_same_rule()
    {
        long Trip(double hunger)
        {
            var a = Of(3, Pace(24), "corredor", player: false, rules: r => r with { Impact = new BodyImpactRules(), Fast = Hungry });
            var start = Clearing(a, 40, 9);
            Place(a.World, a.Hero, start);
            a.Fast(Fine);
            Feed(a, hunger);
            return PowerMobility.TripMs(a.World, a.Hero, start, new CellCoord(start.X + 30, start.Y));
        }
        Assert.True(Trip(12) > Trip(90) * 1.5);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 3)]
    public void The_arms_of_a_runner_keep_up_with_the_legs_and_hunger_slows_them(bool quick, int least)
    {
        (long Wait, long Guard) After(double hunger, bool runner)
        {
            var a = Arena(runner ? null : Power("corredor", "\"attribute.strength:1.1\"", mode: "Passive"), new FastBodyRules { WeakHunger = 40, QuickHands = quick });
            Feed(a, hunger);
            long now = a.World.CurrentDate.TotalMilliseconds;
            a.Service.Walk(a.World, "alan", 1000, 0, run: true); // #1361: só com o poder em uso
            Assert.True(PlayerCombat.Guard(a.World, a.Hero, CombatGuard.Block).IsSuccess);
            PlayerCombat.Strike(a.World, a.Ctx, a.Hero, a.Other);
            return (a.Hero.Combat!.StrikeReadyAtMs - now, a.Hero.Combat.GuardReadyAtMs - now);
        }
        var (common, fed, weak) = (After(100, false), After(100, true), After(10, true));

        Assert.True(common.Wait >= least * fed.Wait && common.Guard >= least * fed.Guard, $"comum {common}, corredor {fed}");
        Assert.Equal(quick, weak.Wait > fed.Wait && fed.Wait < common.Wait);
        if (!quick) Assert.Equal(common, fed);
    }

    [Fact]
    public void Quick_hands_cost_hunger_and_only_come_with_the_power_in_use()
    {
        (long Wait, double Hunger) Blow(bool running, bool quick = true)
        {
            var a = Arena(fast: new FastBodyRules { WeakHunger = 40, QuickHands = quick });
            Feed(a, 90);
            long now = a.World.CurrentDate.TotalMilliseconds;
            if (running) a.Service.Walk(a.World, "alan", 1000, 0, run: true);
            PlayerCombat.Strike(a.World, a.Ctx, a.Hero, a.Other);
            return (a.Hero.Combat!.StrikeReadyAtMs - now, 90 - a.Hero.HungerNeed.ValueAtMs(now));
        }
        Assert.Equal(Blow(running: false, quick: false), Blow(running: false)); // parado, sem a forma: as mãos de qualquer um
        Assert.True(Blow(running: true).Wait * 3 <= Blow(running: false).Wait);
        Assert.True(Blow(running: true).Hunger > Blow(running: false).Hunger);
    }

    [Fact]
    public void The_edge_refuses_what_makes_no_sense()
    {
        Assert.Equal("Players.Fast: precisa de Players.Impact", new FastBodyRules().Validate(impact: false));
        Assert.StartsWith("Players.Fast.FaintHunger", new FastBodyRules { WeakHunger = 10, FaintHunger = 20 }.Validate(impact: true));
        Assert.StartsWith("Players.Fast.BrakeG", new FastBodyRules { BrakeG = 0 }.Validate(impact: true));
        Assert.Null(new FastBodyRules().Validate(impact: true));
        Assert.Contains("time.scale", LoadError(Power("x", "\"time.scale:10:100\"", mode: "Passive")));
    }
}
