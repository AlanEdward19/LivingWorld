using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerClimbTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1361: até onde cada um corre e o que o derruba: o teto e o fôlego da pessoa, o chão, a curva e o mundo quase parado.</summary>
public class HighSpeedLimitsTests
{
    private static string Pace(int mps, string more = "") => Power("corredor", $"\"movement.sprint:{mps}\"{more}", mode: "Passive");

    private static readonly FastBodyRules Own = new() { SmoothTime = true, WeakHunger = 40, FaintHunger = 4, StopM = 12, CeilingSpread = 0.2, CeilingGain = 0.5, Strain = 2 };

    private static PowerArena Arena(string power, FastBodyRules fast, bool player = true)
    {
        var a = Of(3, power, "corredor", player: player, rules: r => r with { Impact = new BodyImpactRules(), Fast = fast });
        var o = Clearing(a, 40, 9);
        var start = new CellCoord(o.X + 1, o.Y + 4);
        a.ClearOutdoors(start, 200);
        Place(a.World, a.Other, new CellCoord(1, 1));
        Place(a.World, a.Hero, start);
        a.Hero.SetHealth(100);
        a.Hero.SetBody(1.75, 70, 30);
        a.Fast(Fine);
        a.Hero.SetBuiltinNeedAtMs("hunger", 95, a.World.CurrentDate.TotalMilliseconds);
        return a;
    }

    /// <summary>A mesma aderência nos três terrenos do mapa: o corredor cruza de um para outro em poucos passos.</summary>
    private static FastBodyRules On(double grip) => new() { TurnM = 2, TerrainGrip = new Dictionary<int, double> { [1] = grip, [2] = grip, [3] = grip } };

    private static void Master(PowerArena a, int milli) =>
        a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = (a.State.Runtime ?? new()) with { MasteryMilli = milli } });

    private static void Walk(PowerArena a, int dx, int dy) => a.Service.Walk(a.World, "alan", dx, dy, run: true);

    [Fact]
    public void Two_people_with_the_same_power_have_different_ceilings_and_practice_raises_them()
    {
        var a = Arena(Pace(100), Own);
        Assert.True(LivingWorld.Simulation.Extraordinary.Systems.ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Other.Id, "corredor").IsSuccess);
        double mine = HighSpeed.CeilingOf(a.World, a.Hero)!.Value, theirs = HighSpeed.CeilingOf(a.World, a.Other)!.Value;
        Assert.InRange(mine, 80, 120);
        Assert.InRange(theirs, 80, 120);
        Assert.True(Math.Abs(mine - theirs) > 0.5, $"{mine} e {theirs}");
        Assert.Equal(mine, HighSpeed.CeilingOf(a.World, a.Hero)!.Value); // é da pessoa, não do instante
        Master(a, 100_000);
        Assert.Equal(mine * 1.5, HighSpeed.CeilingOf(a.World, a.Hero)!.Value, 6);
        var plain = Arena(Pace(100), new FastBodyRules());
        Assert.Equal(100, HighSpeed.CeilingOf(plain.World, plain.Hero)!.Value, 6); // sem o dado, a velocidade é a do poder
    }

    [Fact]
    public void Whoever_masters_the_power_holds_the_own_ceiling_longer_and_near_it_the_run_costs_much_more()
    {
        double Left(int mastery, double strain = 2, string more = "")
        {
            var a = Arena(Pace(100, more), Own with { Strain = strain });
            Master(a, mastery);
            Walk(a, 1000, 0);
            return HighSpeed.LeftSeconds(a.World, a.Hero)!.Value;
        }
        double PerMeter(double strain, double share)
        {
            var a = Arena(Pace(100), Own with { Strain = strain });
            return HighSpeed.HungerPerMeter(a.World, a.Hero, HighSpeed.CeilingOf(a.World, a.Hero)!.Value * share);
        }
        Assert.Equal(3, PerMeter(2, 1) / PerMeter(0, 1), 6); // Strain inteiro no próprio teto
        Assert.Equal(1.03125, PerMeter(2, 0.5) / PerMeter(0, 0.5), 6); // e quase nada na metade dele
        Assert.InRange(Left(100_000) / Left(0), 1.9, 2.5); // alcança mais e, no próprio teto, ainda aguenta claramente mais
        Assert.InRange(Left(0, strain: 0) / Left(0), 1.02, 1.12); // com a fome ele logo cai do teto: quase todo o tempo é do fim, devagar
        var run = Arena(Pace(100), Own);
        Walk(run, 1000, 0);
        double near = HighSpeed.MpsOf(run.World, run.Hero) / HighSpeed.CeilingOf(run.World, run.Hero)!.Value; // o terreno tira um pouco: ele corre logo abaixo do teto
        Assert.InRange(near, 0.8, 1);
        var far = Arena(Power("corredor", "\"movement.sprint:20\"", mode: "Passive",
            extra: "\"Forms\": [{ \"Id\": \"solta\", \"EffectId\": \"x\", \"Effects\": [\"movement.sprint:100\"] }]"), Own);
        Walk(far, 1000, 0);
        double cruise = HighSpeed.LeftSeconds(far.World, far.Hero)!.Value;
        var top = Arena(Pace(20), Own);
        Walk(top, 1000, 0);
        Assert.InRange(cruise / HighSpeed.LeftSeconds(top.World, top.Hero)!.Value, 1.15, 1.5); // a mesma velocidade, longe do teto de quem pode mais
    }

    [Fact]
    public void The_npc_has_the_same_ceiling_as_when_played()
    {
        long Trip(int mastery)
        {
            var a = Arena(Pace(40), Own, player: false);
            Master(a, mastery);
            var at = PlayerGround.PoseOf(a.World, a.Hero);
            return PowerMobility.TripMs(a.World, a.Hero, at, new CellCoord(at.X + 36, at.Y));
        }
        var played = Arena(Pace(40), Own);
        var alone = Arena(Pace(40), Own, player: false);
        Assert.Equal(HighSpeed.CeilingOf(played.World, played.Hero), HighSpeed.CeilingOf(alone.World, alone.Hero));
        Assert.True(Trip(0) > Trip(100_000), $"{Trip(0)} e {Trip(100_000)}");
    }

    [Fact]
    public void Only_who_is_fast_enough_sees_the_world_stand_still_and_the_body_pays_for_it()
    {
        const string steps = ", \"time.scale:12:50\", \"time.scale:24:20\", \"time.scale:200:1\"";
        var strong = Arena(Pace(280, steps), Own);
        var weak = Arena(Pace(20, steps), Own);
        Walk(strong, 1000, 0);
        Walk(weak, 1000, 0);
        Assert.Equal(1, HighSpeed.ScalePercent(strong.World), 3);
        Assert.InRange(HighSpeed.ScalePercent(weak.World), 20, 60);
        double most = HighSpeed.LeftSeconds(strong.World, strong.Hero)!.Value;
        Assert.True(most < HighSpeed.LeftSeconds(weak.World, weak.Hero)!.Value / 50);
        double before = strong.Hero.HungerNeed.ValueAtMs(strong.World.CurrentDate.TotalMilliseconds);
        for (int i = 0; i < 5; i++) { strong.Clock.Tick(strong.World, 5); Walk(strong, 1000, 0); }
        Assert.True(strong.Hero.HungerNeed.ValueAtMs(strong.World.CurrentDate.TotalMilliseconds) < before - 1);
        double at = PlayerCombat.Where(strong.World, strong.Hero).X;
        strong.Service.Walk(strong.World, "alan", 0, 0);
        strong.Fast(3000);
        Assert.InRange((PlayerCombat.Where(strong.World, strong.Hero).X - at) * strong.World.Players.CellM, 1, 13); // para em StopM, não num quilômetro
        Assert.Equal(100, HighSpeed.ScalePercent(strong.World), 3); // parou, o mundo volta
    }

    private static void Aim(PowerArena a, double degrees) => Walk(a, (int)Math.Round(1000 * Math.Cos(degrees * Math.PI / 180)), (int)Math.Round(1000 * Math.Sin(degrees * Math.PI / 180)));

    /// <summary>Corre para leste e vira tantos graus em tantos comandos, um a cada <paramref name="stepMs"/> ms de mundo.</summary>
    private static (PowerArena Arena, bool Fell, double Lost, double Toward) Curve(int mps, double grip, double degrees, int commands, int stepMs = 5)
    {
        var a = Arena(Pace(mps), On(grip));
        Assert.True(a.Service.SetTickDelta(a.World, "admin", stepMs).IsSuccess);
        Aim(a, 0);
        for (int i = 0; i < 3; i++) a.Clock.Tick(a.World, stepMs);
        double before = HighSpeed.MpsOf(a.World, a.Hero), least = before;
        for (int i = 1; i <= commands; i++)
        {
            Aim(a, degrees * i / commands);
            if (a.Hero.Combat?.Thrown is { } thrown) return (a, thrown.Cause == HighSpeed.Slipped, 0, degrees * (i - 1) / commands * Math.PI / 180);
            a.Clock.Tick(a.World, stepMs);
            least = Math.Min(least, HighSpeed.MpsOf(a.World, a.Hero));
        }
        return (a, false, 1 - least / before, 0);
    }

    [Theory]
    [InlineData(5, 1.0, 90, 1, false)] // no passo de uma pessoa ninguém cai por virar
    [InlineData(24, 1.0, 45, 1, false)] // a diagonal do teclado
    [InlineData(24, 1.0, 90, 1, false)]
    [InlineData(24, 1.0, 180, 12, false)] // a volta aberta
    [InlineData(260, 1.0, 180, 3, true)] // meia-volta em três toques
    [InlineData(24, 0.3, 90, 3, true)] // a mesma curva que o chão firme segura
    [InlineData(24, 1.0, 90, 3, false)]
    public void The_ground_holds_so_much_of_a_curve_and_only_who_insists_falls(int mps, double grip, int degrees, int commands, bool falls)
    {
        var (a, fell, _, toward) = Curve(mps, grip, degrees, commands, stepMs: mps > 100 ? 1 : 5);
        Assert.Equal(falls, fell);
        if (!falls) return;
        var from = PlayerCombat.Where(a.World, a.Hero);
        a.Fast(3000);
        var to = PlayerCombat.Where(a.World, a.Hero);
        Assert.True((to.X - from.X) * Math.Cos(toward) + (to.Y - from.Y) * Math.Sin(toward) > 0.5, "cai para onde ia");
        Assert.True(a.Hero.Health < 100);
    }

    [Fact]
    public void Before_the_fall_he_skids_and_slows_and_no_degree_is_a_cliff()
    {
        Assert.Equal(0, Curve(24, 1, 45, 1).Lost, 2);
        var warned = Curve(260, 1, 140, 1, stepMs: 1);
        Assert.False(warned.Fell);
        Assert.True(HighSpeed.SkidOf(warned.Arena.World, warned.Arena.Hero) > 0.5);
        Assert.InRange(warned.Lost, 0.4, 0.7);
        for (int degrees = 60; degrees < 145; degrees++)
            Assert.InRange(Curve(24, 1, degrees + 1, 1).Lost - Curve(24, 1, degrees, 1).Lost, -0.01, 0.03);
        for (int i = 0; i < 40; i++) { Aim(warned.Arena, 140); warned.Arena.Clock.Tick(warned.Arena.World, 1); }
        Assert.False(Impacts.Down(warned.Arena.World, warned.Arena.Hero)); // aliviou: o chão deu conta
        Assert.Equal(0, HighSpeed.SkidOf(warned.Arena.World, warned.Arena.Hero));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)] // o forte que não cai no choque é quem ficava empurrando
    public void Pushing_a_wall_is_not_running_the_world_and_the_hunger_know_it(int strength)
    {
        var a = Arena(Pace(24, $", \"time.scale:8:50\", \"time.scale:20:10\", \"attribute.strength:{strength}\", \"attribute.reaction-speed:6\""), Own);
        var start = PlayerGround.PoseOf(a.World, a.Hero);
        Raise(a, new CellCoord(start.X + 6, start.Y - 3), 4, 7, 1);
        Walk(a, 1000, 0);
        a.Fast(Fine);
        Assert.InRange(HighSpeed.ScalePercent(a.World), 5, 40);
        for (int i = 0; i < 100; i++) { Walk(a, 1000, 0); a.Fast(Fine); }
        a.Hero.SetHealth(100);
        for (int i = 0; i < 100; i++) { Walk(a, 1000, 0); a.Fast(Fine); }
        Assert.False(Impacts.Down(a.World, a.Hero));
        Assert.True(PlayerCombat.Where(a.World, a.Hero).X < start.X + 6);
        Assert.Equal(100, a.Hero.Health); // encostado, não bate de novo a cada passo
        Assert.InRange(HighSpeed.MpsOf(a.World, a.Hero), 0, a.World.Players.RunMaxMps);
        Assert.Equal(100, HighSpeed.ScalePercent(a.World), 3);
        double Hunger() => a.Hero.HungerNeed.ValueAtMs(a.World.CurrentDate.TotalMilliseconds);
        double before = Hunger();
        for (int i = 0; i < 40; i++) { Walk(a, 1000, 0); a.Fast(Fine); }
        Assert.InRange(before - Hunger(), 0, 0.01);
    }

    [Fact]
    public void Scraping_a_wall_counts_only_the_axis_that_moves()
    {
        var a = Arena(Pace(16), Own);
        var start = PlayerGround.PoseOf(a.World, a.Hero);
        Raise(a, new CellCoord(start.X, start.Y + 1), 30, 3, 1);
        for (int i = 0; i < 12; i++) { Walk(a, 766, 643); a.Fast(Fine); }
        double x = PlayerCombat.Where(a.World, a.Hero).X, pace = PlayerWalk.PaceNow(a.World, a.Hero, a.Hero.Fine!);
        Assert.InRange(HighSpeed.MpsOf(a.World, a.Hero) / pace, 0.7, 0.8);
        Walk(a, 766, 643);
        a.Fast(Fine);
        Assert.InRange((PlayerCombat.Where(a.World, a.Hero).X - x) * a.World.Players.CellM / (HighSpeed.MpsOf(a.World, a.Hero) * Fine / 1000), 0.9, 1.1);
    }

    private const string Form = "\"Forms\": [{ \"Id\": \"solta\", \"EffectId\": \"x\", \"Effects\": [\"movement.sprint:200\"] }]";

    private static PowerArena Loose(FastBodyRules? rules = null)
    {
        var a = Arena(Power("corredor", "\"movement.sprint:20\"", mode: "Passive", extra: Form), rules ?? Own);
        a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = (a.State.Runtime ?? new()) with { FormId = "solta", LearnedForms = ["solta"], EnergyMilli = 1_000_000, EnergyAtMs = a.World.CurrentDate.TotalMilliseconds } });
        Assert.True(a.Service.SetTickDelta(a.World, "admin", 5).IsSuccess);
        Walk(a, 1000, 0);
        for (int i = 0; i < 2; i++) a.Clock.Tick(a.World, 5);
        Assert.True(a.Hero.Fine!.Cmps > 0);
        Assert.True(HighSpeed.MpsOf(a.World, a.Hero) > 100, $"{HighSpeed.MpsOf(a.World, a.Hero)}");
        return a;
    }

    [Fact]
    public void Losing_the_form_brakes_with_distance_and_fainting_at_full_speed_is_a_fall()
    {
        var ended = Loose();
        double x = PlayerCombat.Where(ended.World, ended.Hero).X;
        ended.World.UpsertExtraordinaryCarrier(ended.State with { Runtime = ended.State.Runtime! with { FormId = null } });
        Walk(ended, 1000, 0);
        Assert.Equal(HighSpeed.Brake, ended.Hero.Combat!.Thrown!.Cause);
        ended.Fast(3000);
        Assert.InRange((PlayerCombat.Where(ended.World, ended.Hero).X - x) * ended.World.Players.CellM, 4, 14);
        Assert.Equal(100, ended.Hero.Health);

        double Harm(int mps)
        {
            var a = Arena(Pace(mps), Own);
            Assert.True(a.Service.SetTickDelta(a.World, "admin", 5).IsSuccess);
            Walk(a, 1000, 0);
            for (int i = 0; i < 2; i++) a.Clock.Tick(a.World, 5);
            Assert.True(a.Hero.Fine!.Cmps > 0);
            double at = PlayerCombat.Where(a.World, a.Hero).X;
            a.Hero.SetBuiltinNeedAtMs("hunger", 0, a.World.CurrentDate.TotalMilliseconds);
            Fainting.Starved(a.World, a.Ctx, a.Hero);
            Assert.True(Fainting.Down(a.Hero) || !a.Hero.IsAlive);
            Assert.Equal(HighSpeed.Slipped, a.Hero.Combat!.Thrown!.Cause);
            a.Fast(3000);
            Assert.True(PlayerCombat.Where(a.World, a.Hero).X > at + 1, "o embalo o leva");
            return 100 - a.Hero.Health;
        }
        double slow = Harm(10), quick = Harm(30);
        Assert.True(quick > slow && quick > 0, $"{slow} e {quick}");
    }

    [Fact]
    public void Who_is_exhausted_runs_less_pays_more_and_is_told_why()
    {
        var tired = Own with { WeakSleep = 30, SleepShare = 0.25 };
        (double Mps, double Left, HighSpeed.Hold? Hold) Of(double sleep, FastBodyRules rules)
        {
            var a = Arena(Pace(24), rules);
            a.Hero.SetBuiltinNeedAtMs("sleep", sleep, a.World.CurrentDate.TotalMilliseconds);
            Walk(a, 1000, 0);
            return (HighSpeed.MpsOf(a.World, a.Hero), HighSpeed.LeftSeconds(a.World, a.Hero) ?? 0, HighSpeed.HoldOf(a.World, a.Hero));
        }
        var (rested, worn) = (Of(90, tired), Of(15, tired));
        Assert.Null(rested.Hold);
        Assert.Equal("tired", worn.Hold?.Why);
        Assert.InRange(worn.Mps, rested.Mps * 0.4, rested.Mps * 0.75);
        var without = Of(15, Own); // sem o dado, só o passo de sempre sente o sono
        Assert.Null(without.Hold);
        Assert.True(worn.Mps < without.Mps * 0.75, $"{worn} {without}");
        double fresh = rested.Left * rested.Mps, near = worn.Left * worn.Mps, free = without.Left * without.Mps; // mais devagar dura mais tempo; o cansaço corta até onde ele chega
        Assert.True(near < fresh * 0.95 && near < free * 0.75, $"{near} m exausto, {fresh} m descansado, {free} m exausto sem o dado");
        double Slept(FastBodyRules rules)
        {
            var a = Arena(Pace(24), rules);
            long now = a.World.CurrentDate.TotalMilliseconds;
            a.Hero.SetBuiltinNeedAtMs("sleep", 90, now);
            HighSpeed.Exert(a.World, a.Ctx, a.Hero, 24, 2000);
            return 90 - a.Hero.SleepNeed.ValueAtMs(now);
        }
        Assert.Equal(0, Slept(Own), 6);
        Assert.True(Slept(tired) > 0.1);
    }

    [Fact]
    public void The_npc_weighs_hunger_distance_and_risk_before_running()
    {
        double Plan(double hunger, double meters)
        {
            var a = Arena(Pace(200), Own with { PaceCost = 1900 }, player: false);
            a.Hero.SetBuiltinNeedAtMs("hunger", hunger, a.World.CurrentDate.TotalMilliseconds);
            return HighSpeed.PlanMps(a.World, a.Hero, PowerMobility.SprintOf(a.World, a.Hero)?.Mps ?? 0, meters);
        }
        double near = Plan(95, 30), far = Plan(95, 300), hopeless = Plan(95, 400_000);
        Assert.True(near > far && far > hopeless, $"{near} {far} {hopeless}");
        Assert.True(far > Plan(45, 300), "com fome ele escolhe menos");
        Assert.Equal(0, hopeless); // vai como qualquer pessoa
    }

    [Fact]
    public void An_npc_that_faints_on_the_way_falls_by_the_same_rule()
    {
        var a = Arena(Pace(20), Own, player: false);
        var at = PlayerGround.PoseOf(a.World, a.Hero);
        long now = a.World.CurrentDate.TotalMilliseconds;
        a.Hero.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Travel, now);
        a.Hero.SetTravelLeg(new CellCoord(at.X + 30, at.Y), now + 2500);
        Assert.InRange(HighSpeed.MpsOf(a.World, a.Hero), 15, 20);
        HighSpeed.OnTrip(a.World, a.Ctx, a.Hero, now + 1, "cai"); // outra ida: não vale mais
        Assert.False(Impacts.Down(a.World, a.Hero));
        HighSpeed.OnTrip(a.World, a.Ctx, a.Hero, now, "cai");
        Assert.True(Impacts.Down(a.World, a.Hero) || !a.Hero.IsAlive);
        Assert.Equal(HighSpeed.Slipped, a.Hero.Combat!.Thrown!.Cause);
        Assert.True(a.Hero.Health < 100);
    }

    [Fact]
    public void Poor_ground_makes_the_stop_longer_and_the_npc_more_careful()
    {
        (double Stop, long Trip) Of(double grip)
        {
            var a = Arena(Pace(20), On(grip));
            var at = PlayerGround.PoseOf(a.World, a.Hero);
            long trip = PowerMobility.TripMs(a.World, a.Hero, at, new CellCoord(at.X + 30, at.Y));
            for (int i = 0; i < 3; i++) { Walk(a, 1000, 0); a.Fast(Fine); }
            double x = PlayerCombat.Where(a.World, a.Hero).X;
            a.Service.Walk(a.World, "alan", 0, 0);
            a.Fast(4000);
            return (PlayerCombat.Where(a.World, a.Hero).X - x, trip);
        }
        var (firm, loose) = (Of(1), Of(0.4));
        Assert.InRange(loose.Stop / firm.Stop, 2, 3);
        Assert.True(loose.Trip > firm.Trip, $"{loose.Trip} e {firm.Trip}");
    }

    [Fact]
    public void The_edge_refuses_what_makes_no_sense()
    {
        static string? Of(FastBodyRules rules) => rules.Validate(impact: true);
        Assert.StartsWith("Players.Fast.TurnM", Of(new() { TurnM = -1 }));
        Assert.StartsWith("Players.Fast.FallDeg", Of(new() { SkidDeg = 90, FallDeg = 80 }));
        Assert.StartsWith("Players.Fast.SkidLoss", Of(new() { SkidLoss = 1 }));
        Assert.StartsWith("Players.Fast.ScrapeShare", Of(new() { ScrapeShare = 2 }));
        Assert.StartsWith("Players.Fast.DayGrip", Of(new() { DayGrip = new() { Mud = 0 } }));
        Assert.StartsWith("Players.Fast.WeakSleep", Of(new() { WeakSleep = 101 }));
        Assert.StartsWith("Players.Fast.StrainPower", Of(new() { StrainPower = 0 }));
        Assert.StartsWith("Players.Fast.PaceCost", Of(new() { PaceCost = -1 }));
        Assert.StartsWith("Players.Fast.StopM", Of(new() { StopM = -1 }));
        Assert.StartsWith("Players.Fast.TerrainGrip", Of(new() { TerrainGrip = new Dictionary<int, double> { [1] = 0 } }));
        Assert.StartsWith("Players.Fast.StiffSpanC", Of(new() { StiffBelowC = 5 }));
        Assert.StartsWith("Players.Fast.StiffBelowC", Of(new() { StiffBelowC = 500, StiffSpanC = 10 }));
        Assert.StartsWith("Players.Fast.CeilingSpread", Of(new() { CeilingSpread = 1 }));
        Assert.StartsWith("Players.Fast.CeilingGain", Of(new() { CeilingGain = -1 }));
        Assert.StartsWith("Players.Fast.Strain", Of(new() { Strain = double.NaN }));
        Assert.Null(Of(Own));
    }

    /// <summary>Quem é rápido por outro poder (o passo inteiro, não a corrida) não perde a corrida a cada passo.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Whoever_is_fast_by_another_power_is_not_held_by_the_brake(bool run)
    {
        var a = Arena(Power("corredor", "\"movement.speed-multiplier:10\"", mode: "Passive"), Own);
        double from = PlayerCombat.Where(a.World, a.Hero).X;
        for (int i = 0; i < 30; i++)
        {
            a.Service.Walk(a.World, "alan", 1000, 0, run);
            a.Fast(Fine);
            Assert.Null(a.Hero.Combat?.Thrown);
        }
        Assert.InRange((PlayerCombat.Where(a.World, a.Hero).X - from) * a.World.Players.CellM, 9, 25);
    }

    [Fact]
    public void Taking_off_forgets_the_speed_of_the_ground()
    {
        var a = Arena(Pace(24), Own);
        Walk(a, 1000, 0);
        a.Fast(200);
        Assert.True(a.Hero.Fine!.Cmps > 0);
        long now = a.World.CurrentDate.TotalMilliseconds;
        a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = (a.State.Runtime ?? new()) with { Air = new PowerAir("asas", PowerAir.Flight, now, now, 500, 500) { ClimbMps = 10 } } });
        Walk(a, 1000, 0);
        a.Clock.Tick(a.World, Fine);
        Assert.NotNull(PowerMobility.AirOf(a.World, a.Hero));
        Assert.Null(a.Hero.Fine!.Cmps);
        Assert.Equal(0, a.Hero.Fine.Lean);
    }

    /// <summary>Anda depressa por um poder e corre muito mais por outro: soltar a tecla de correr ainda é uma freada.</summary>
    [Fact]
    public void Letting_go_of_a_much_faster_run_still_slides_to_a_stop()
    {
        var a = Arena(Power("corredor", "\"movement.sprint:260\", \"movement.speed-multiplier:5\"", mode: "Passive"), Own);
        Assert.True(a.Service.SetTickDelta(a.World, "admin", 1).IsSuccess);
        for (int i = 0; i < 4; i++)
        {
            Walk(a, 1000, 0);
            a.Clock.Tick(a.World, 1);
        }
        Assert.True(HighSpeed.MpsOf(a.World, a.Hero) > 150);
        a.Service.Walk(a.World, "alan", 1000, 0, run: false);
        Assert.Equal("freada", a.Hero.Combat?.Thrown?.Cause);
    }

    /// <summary>Entrou no gelo já derrapando e vira para o outro lado: é o que salva, não o que derruba.</summary>
    [Fact]
    public void Steering_back_on_ice_does_not_knock_the_runner_down()
    {
        PowerArena OnIce(double then)
        {
            var a = Arena(Pace(260), On(1));
            Assert.True(a.Service.SetTickDelta(a.World, "admin", 1).IsSuccess);
            Aim(a, 0);
            for (int i = 0; i < 3; i++) a.Clock.Tick(a.World, 1);
            Aim(a, 90);
            Assert.Null(a.Hero.Combat?.Thrown);
            a.World.UsePlayers(a.World.Players with { Fast = On(0.3) });
            Aim(a, then);
            return a;
        }
        Assert.Null(OnIce(80).Hero.Combat?.Thrown);
        Assert.NotNull(OnIce(100).Hero.Combat?.Thrown);
    }

    /// <summary>A curva tem lado: virar de volta desfaz o que o embalo ainda não fez, e só quem insiste no mesmo lado cai.</summary>
    [Fact]
    public void Zigzagging_is_not_one_long_curve()
    {
        var a = Arena(Pace(260), On(1));
        Assert.True(a.Service.SetTickDelta(a.World, "admin", 1).IsSuccess);
        Aim(a, 0);
        for (int i = 0; i < 3; i++) a.Clock.Tick(a.World, 1);
        for (int i = 0; i < 8; i++)
        {
            Aim(a, i % 2 == 0 ? 50 : -39); // 89 graus para cada lado
            Assert.Null(a.Hero.Combat?.Thrown);
        }
        var same = Curve(260, 1, 178, 2, stepMs: 1);
        Assert.True(same.Fell);
    }
}
