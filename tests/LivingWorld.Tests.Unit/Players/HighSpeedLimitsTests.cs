using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Extraordinary.Realtime;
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
    private static FastBodyRules On(double grip) => new() { TurnDeg = 75, TerrainGrip = new Dictionary<int, double> { [1] = grip, [2] = grip, [3] = grip } };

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
        Assert.True(Left(100_000) > Left(0) * 1.4, $"{Left(100_000)} contra {Left(0)}");
        var run = Arena(Pace(100), Own);
        Walk(run, 1000, 0);
        double near = HighSpeed.MpsOf(run.World, run.Hero) / HighSpeed.CeilingOf(run.World, run.Hero)!.Value; // o terreno tira um pouco: ele corre logo abaixo do teto
        Assert.InRange(near, 0.8, 1);
        Assert.Equal(1 + 2 * Math.Pow(near, 6), Left(0, strain: 0) / Left(0), 6); // Strain inteiro só no próprio teto
        var far = Arena(Power("corredor", "\"movement.sprint:20\"", mode: "Passive",
            extra: "\"Forms\": [{ \"Id\": \"solta\", \"EffectId\": \"x\", \"Effects\": [\"movement.sprint:100\"] }]"), Own);
        Walk(far, 1000, 0);
        double cruise = HighSpeed.LeftSeconds(far.World, far.Hero)!.Value;
        var top = Arena(Pace(20), Own);
        Walk(top, 1000, 0);
        Assert.InRange(cruise / HighSpeed.LeftSeconds(top.World, top.Hero)!.Value, 1 + 1.9 * Math.Pow(near, 6), 3.01); // a mesma velocidade, longe do teto de quem pode mais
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

    [Theory]
    [InlineData(1.0, 60, false)]
    [InlineData(1.0, 85, true)]
    [InlineData(0.3, 60, true)] // o mesmo giro que o chão firme segura
    [InlineData(0.3, 15, false)]
    public void A_turn_the_ground_does_not_hold_throws_the_runner_the_way_he_was_going(double grip, int degrees, bool falls)
    {
        var a = Arena(Pace(16), On(grip));
        Assert.Equal(grip, HighSpeed.Grip(a.World, a.Hero), 6);
        for (int i = 0; i < 5; i++) { Walk(a, 1000, 0); a.Fast(Fine); }
        double x = PlayerCombat.Where(a.World, a.Hero).X, turn = degrees * Math.PI / 180;
        Walk(a, (int)(1000 * Math.Cos(turn)), (int)(1000 * Math.Sin(turn)));
        Assert.Equal(falls, Impacts.Down(a.World, a.Hero));
        if (!falls) return;
        Assert.Equal(HighSpeed.Skid, a.Hero.Combat!.Thrown!.Cause);
        a.Fast(3000);
        Assert.True(PlayerCombat.Where(a.World, a.Hero).X > x + 1, "cai para onde ia");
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
        Assert.StartsWith("Players.Fast.TurnDeg", Of(new() { TurnDeg = 200 }));
        Assert.StartsWith("Players.Fast.StopM", Of(new() { StopM = -1 }));
        Assert.StartsWith("Players.Fast.TerrainGrip", Of(new() { TerrainGrip = new Dictionary<int, double> { [1] = 0 } }));
        Assert.StartsWith("Players.Fast.StiffSpanC", Of(new() { StiffBelowC = 5 }));
        Assert.StartsWith("Players.Fast.StiffBelowC", Of(new() { StiffBelowC = 500, StiffSpanC = 10 }));
        Assert.StartsWith("Players.Fast.CeilingSpread", Of(new() { CeilingSpread = 1 }));
        Assert.StartsWith("Players.Fast.CeilingGain", Of(new() { CeilingGain = -1 }));
        Assert.StartsWith("Players.Fast.Strain", Of(new() { Strain = double.NaN }));
        Assert.Null(Of(Own));
    }
}
