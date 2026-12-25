using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Afterlife;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Snapshot;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerClimbTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1188: quem morre fica no chão onde caiu até alguém o levar ou o prazo do cenário acabar.</summary>
public class LyingBodyTests
{
    private static PowerArena Arena(LyingDeadRules? rules = null) =>
        Of(3, Power("nada"), "nada", 2, rules: r => r with { Dead = rules });

    private static CellCoord Kill(PowerArena a)
    {
        var o = Clearing(a, 15, 7);
        a.ClearOutdoors(o, 90);
        Place(a.World, a.Hero, new CellCoord(o.X + 1, o.Y + 3));
        Place(a.World, a.Other, new CellCoord(o.X + 3, o.Y + 3));
        a.Fast(0);
        NpcDeath.Apply(a.World, a.Ctx, a.Other, WorldEventKind.Homicide, "golpe", a.Hero.Id);
        return new CellCoord(o.X + 3, o.Y + 3);
    }

    /// <summary>Avança <paramref name="minutes"/> de mundo em passos de um segundo.</summary>
    private static void Run(PowerArena a, int minutes)
    {
        Assert.True(a.Service.SetTickDelta(a.World, "admin", 1000).IsSuccess);
        for (int i = 0; i < minutes * 60; i++) a.Clock.Tick(a.World, 1000);
    }

    [Fact]
    public void Who_dies_lies_where_the_engine_had_them_turned_away_from_the_killer()
    {
        var a = Arena();
        var cell = Kill(a);
        var body = Assert.Single(a.World.LyingDead!);
        Assert.Equal(a.Other.Id.Value, body.NpcId);
        Assert.Equal(cell, LyingBodies.CellOf(body));
        Assert.True(body.WayX > 900 && Math.Abs(body.WayY) < 400, $"{body.WayX} {body.WayY}");
        Assert.Equal(24 * 3_600_000L, body.UntilMs - body.DiedMs);
        Run(a, 5);
        Assert.Equal(body, Assert.Single(a.World.LyingDead!)); // ninguém o leva antes do velório
    }

    [Fact]
    public void Someone_free_walks_to_the_body_and_takes_it_away()
    {
        var a = Arena(new LyingDeadRules { TakeAfterMinutes = 1 });
        var cell = Kill(a);
        var near = a.World.Npcs.First(n => n.IsAlive && n.Id != a.Hero.Id && n.AgeYears(a.World.CurrentDate) >= 18);
        near.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Idle, a.World.CurrentDate.TotalMilliseconds);
        Place(a.World, near, new CellCoord(cell.X + 6, cell.Y));
        a.Fast(0);
        for (int i = 0; i < 20 && a.World.LyingDead is not null; i++)
        {
            Run(a, 1);
            if (a.World.LyingDead is { } left && left[0].Taker is null && near.IsAlive) Place(a.World, near, new CellCoord(cell.X + 6, cell.Y));
        }
        var taken = Assert.Single(a.Sink.Events, e => e.Kind == WorldEventKind.BodyTaken);
        Assert.StartsWith($"{a.Other.Id.Value}|", taken.Payload, StringComparison.Ordinal);
        Assert.Null(a.World.LyingDead);
    }

    [Fact]
    public void Without_anyone_near_the_body_goes_at_the_end_of_the_deadline_of_the_scenario()
    {
        var a = Arena(new LyingDeadRules { Hours = 1, TakeAfterMinutes = 60 });
        Kill(a);
        Run(a, 58);
        Assert.Single(a.World.LyingDead!);
        Run(a, 3);
        Assert.Null(a.World.LyingDead);
        Assert.DoesNotContain(a.Sink.Events, e => e.Kind == WorldEventKind.BodyTaken);
    }

    [Fact]
    public void Turned_off_or_hour_by_hour_no_body_is_kept_and_the_saved_world_has_no_field()
    {
        var off = Arena(new LyingDeadRules { Hours = 0 });
        Kill(off);
        Assert.Null(off.World.LyingDead);
        var hourly = Arena();
        NpcDeath.Apply(hourly.World, hourly.Ctx, hourly.Other, WorldEventKind.Homicide, "golpe", hourly.Hero.Id);
        Assert.Null(hourly.World.LyingDead);
        Assert.DoesNotContain("\"LyingDead\"", WorldSnapshot.Serialize(hourly.World));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_body_survives_saving_and_loading(bool binary)
    {
        var a = Arena();
        Kill(a);
        var back = binary ? PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(a.World, out _)) : WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.Equal(a.World.LyingDead, back.LyingDead);
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(back));
    }

    [Fact]
    public void Limits_out_of_range_are_refused()
    {
        Assert.NotNull(new LyingDeadRules { Hours = -1 }.Validate());
        Assert.NotNull(new LyingDeadRules { TakeAfterMinutes = -1 }.Validate());
        Assert.Null(new LyingDeadRules().Validate());
    }
}
