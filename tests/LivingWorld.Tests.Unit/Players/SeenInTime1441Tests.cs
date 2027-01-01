using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerClimbTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1441: quem corre por poder vê o mundo devagar: desvia de quem está à vista no caminho e segura o corpo antes da parede. Só o que ele não tinha como ver, ou a força além do limite, o mata.</summary>
public class SeenInTime1441Tests
{
    internal const string Quick = "\"movement.sprint:260\", \"time.scale:12:70\", \"time.scale:24:46\", \"time.scale:240:7\", \"attribute.reaction-speed:2\"";

    internal static (PowerArena A, CellCoord Start) Arena(string? origins = null, bool quick = true, bool breath = false)
    {
        var a = Of(3, Power("corredor", quick ? Quick : Quick.Replace(", \"attribute.reaction-speed:2\"", ""), mode: "Passive", extra: "\"IntrinsicVulnerabilities\": [\"caco\"]" + (breath ? ", \"Breath\": { \"Max\": 100, \"SpendPerSecond\": 20, \"StillPerSecond\": 10, \"WalkPerSecond\": 2 }" : "")), "corredor", block: origins is null ? "" : $"\"Origins\": {origins}", rules: r => r with { Impact = new BodyImpactRules().ForNewWorld(), Fast = FastBodyRules.NewWorld });
        var open = Clearing(a, 40, 12);
        var start = new CellCoord(open.X + 1, open.Y + 6);
        a.ClearOutdoors(start, 200);
        Place(a.World, a.Other, new CellCoord(1, 1));
        Place(a.World, a.Hero, start);
        while (PowerSun.IsNight(a.World, a.World.CurrentDate.TotalMilliseconds)) a.Clock.Tick(a.World, LivingWorld.Domain.Shared.WorldMillis.HourTick);
        Place(a.World, a.Other, new CellCoord(1, 1));
        Place(a.World, a.Hero, start);
        a.Fast(Fine);
        a.Hero.SetHealth(100);
        a.Hero.SetHunger(100, a.World.CurrentDate.TotalHours);
        a.Hero.SetSleep(100, a.World.CurrentDate.TotalHours);
        return (a, start);
    }

    /// <summary>Vem embalado a esta velocidade, para leste, por tantos passos de 4 ms.</summary>
    private static void Come(PowerArena a, double mps, int steps, int pace = 100, int stepMs = 4, Func<bool>? until = null)
    {
        long now = a.World.CurrentDate.TotalMilliseconds;
        var at = PlayerGround.PoseOf(a.World, a.Hero);
        a.Hero.SetFine(new FinePose(at.X * FinePose.PerCell + 500, at.Y * FinePose.PerCell + 500, 1000, 0, now) { Run = true, CmdMs = now, Cmps = (int)(mps * 100), Pace = pace == 100 ? null : pace });
        Assert.True(a.Service.SetTickDelta(a.World, "admin", stepMs).IsSuccess);
        for (int i = 0; i < steps && a.Hero.Combat?.Thrown is null && a.Hero.IsAlive; i++)
        {
            a.Service.Walk(a.World, "alan", 1000, 0, true, 0, pace);
            a.Clock.Tick(a.World, stepMs);
            if (until?.Invoke() == true) break;
        }
    }

    [Theory]
    [InlineData(20)]
    [InlineData(60)]
    [InlineData(181)]
    [InlineData(250)]
    public void He_passes_beside_someone_standing_in_plain_sight_on_his_way(int mps)
    {
        var (a, start) = Arena();
        var there = new CellCoord(start.X + 22, start.Y);
        Place(a.World, a.Other, there);
        Place(a.World, a.Hero, new CellCoord(start.X + 2, start.Y));
        double health = a.Other.Health;
        Come(a, mps, 1 + (int)(26 * 1.5 / mps / 0.004));
        Assert.Null(a.Hero.Combat?.Thrown);
        Assert.Null(a.Other.Combat?.Thrown);
        Assert.True(PlayerCombat.Where(a.World, a.Hero).X > there.X + 1, $"{PlayerCombat.Where(a.World, a.Hero)}");
        Assert.Equal((100, health), (a.Hero.Health, a.Other.Health));
    }

    /// <summary>#1456: a 3 m, quem se segura no próprio ritmo ainda teve mais de meio segundo dele; quem se força além do limite, não.</summary>
    [Theory]
    [InlineData(100, null)]
    [InlineData(HighSpeed.MostPace, HighSpeed.Crash)]
    public void Someone_who_was_hidden_by_a_house_until_the_last_moment_is_still_run_over_beyond_the_limit(int pace, string? ends)
    {
        var (a, start) = Arena();
        Raise(a, new CellCoord(start.X + 2, start.Y - 3), 4, 7, 1);
        var out_ = new CellCoord(start.X + 7, start.Y);
        Place(a.World, a.Hero, out_);
        Place(a.World, a.Other, new CellCoord(out_.X + 2, out_.Y));
        double health = a.Other.Health;
        Come(a, 250, 6, pace);
        Assert.True(PlayerCombat.Where(a.World, a.Hero).X > out_.X + 1, "chegou a quem saiu de trás da casa");
        Assert.Equal(ends, a.Hero.Combat?.Thrown?.Cause);
        Assert.Equal(ends is not null, a.Other.Health < health || a.Other.Combat?.Thrown is not null);
    }

    [Fact]
    public void In_his_own_time_he_holds_back_before_a_wall_and_beyond_the_limit_he_cannot()
    {
        (int Harm, bool Alive, bool Fell) Wall(int pace)
        {
            var (a, start) = Arena();
            Raise(a, new CellCoord(start.X + 12, start.Y - 3), 4, 7, 1);
            Come(a, 181, 60, pace);
            Assert.True(PlayerCombat.Where(a.World, a.Hero).X > start.X + 11, "chegou à parede");
            var thrown = a.Hero.Combat?.Thrown;
            if (thrown is not null) Assert.Equal(HighSpeed.Crash, thrown.Cause);
            a.Fast(3000);
            return (thrown?.Harm ?? 0, a.Hero.IsAlive, thrown is not null);
        }
        var (held, forced) = (Wall(100), Wall(HighSpeed.MostPace));
        Assert.Equal((0, true, false), held); // #1456: no ritmo em que ele se vê, encosta e para
        Assert.True(!forced.Alive && forced.Harm >= 100, $"{forced}");
    }

    /// <summary>O emissor invisível à saída da cidade: a 227 m/s o poder sumia de uma vez, e o tombo matava.</summary>
    [Theory]
    [InlineData(60, 100, 4)]
    [InlineData(227, 100, 4)]
    [InlineData(250, 130, 4)]
    [InlineData(227, 100, 50)] // com outro jogador o relógio de todos não muda, e o passo é inteiro
    public void Running_into_what_weakens_him_the_strength_ebbs_and_he_does_not_fall(int mps, int pace, int stepMs)
    {
        var (_, open) = Arena();
        var shard = new CellCoord(open.X + 34, open.Y);
        var (a, start) = Arena($$"""{ "Emitters": [{ "Id": "caco", "Type": "caco", "Source": "place:{{shard.X}}:{{shard.Y}}", "RadiusM": 10 }] }""");
        Assert.Equal(open, start);
        a.Hero.SetHealth(31);
        Come(a, mps, 4000 / stepMs, pace, stepMs, until: () => (shard.X - PlayerCombat.Where(a.World, a.Hero).X) * a.World.Players.CellM < 8);
        Assert.True(a.Hero.IsAlive && a.Hero.Combat?.Thrown is null, $"{a.Hero.Combat?.Thrown}");
        Assert.True(PowerMobility.Weakened(a.World, a.Hero), "chegou ao que o enfraquece");
        Assert.True((shard.X - PlayerCombat.Where(a.World, a.Hero).X) * a.World.Players.CellM < 10);
        Assert.True(HighSpeed.MpsOf(a.World, a.Hero) <= a.World.Players.RunMaxMps * 1.5, $"{HighSpeed.MpsOf(a.World, a.Hero)} m/s");
        Assert.InRange(a.Hero.Health, 25, 31);
    }

    [Fact]
    public void Before_he_gets_there_the_pose_says_what_holds_him()
    {
        var (_, open) = Arena();
        var (a, _) = Arena($$"""{ "Emitters": [{ "Id": "caco", "Type": "caco", "Source": "place:{{open.X + 34}}:{{open.Y}}", "RadiusM": 10 }] }""");
        var told = new List<string?>();
        Come(a, 227, 60, until: () => { told.Add(HighSpeed.HoldOf(a.World, a.Hero)?.Why); return PowerMobility.Weakened(a.World, a.Hero); });
        Assert.True(told.TakeWhile((_, i) => i < told.Count - 1).Count(w => w == "weakness") > 5, string.Join(",", told));
    }

    /// <summary>O que o enfraquece ao lado do caminho, ou atrás dele, não segura a corrida.</summary>
    [Theory]
    [InlineData(12, 9)]
    [InlineData(-8, 0)]
    public void What_is_beside_or_behind_him_does_not_hold_him(int dx, int dy)
    {
        var (free, open) = Arena();
        var (a, _) = Arena($$"""{ "Emitters": [{ "Id": "caco", "Type": "caco", "Source": "place:{{open.X + dx}}:{{open.Y + dy}}", "RadiusM": 10 }] }""");
        Assert.True(a.World.Map.TryGetCell(new CellCoord(open.X + dx, open.Y + dy), out _));
        foreach (var arena in new[] { free, a }) Come(arena, 227, 30);
        Assert.Equal(HighSpeed.MpsOf(free.World, free.Hero), HighSpeed.MpsOf(a.World, a.Hero), 6);
        Assert.NotEqual("weakness", HighSpeed.HoldOf(a.World, a.Hero)?.Why);
    }
}
