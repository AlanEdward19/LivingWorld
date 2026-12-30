using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerClimbTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1361: quem passa do som leva a onda consigo, e ela pesa pela distância.</summary>
public class SonicBoom1361Tests
{
    private static PowerArena Arena()
    {
        var a = Of(3, Power("corredor", "\"movement.sprint:400\"", mode: "Passive"), "corredor", rules: r => r with { Impact = new BodyImpactRules(), Fast = FastBodyRules.NewWorld },
            history: HistoryRules.Default);
        var open = Clearing(a, 48, 16);
        var start = new CellCoord(open.X + 1, open.Y + 2);
        a.ClearOutdoors(start, 400);
        PlayerControlTests.Place(a.World, a.Hero, start);
        PlayerControlTests.Place(a.World, a.Other, new CellCoord(start.X + 20, start.Y + 2));
        return a;
    }

    private static List<CellCoord> Way(CellCoord start, int cells = 40) => Enumerable.Range(0, cells).Select(i => new CellCoord(start.X + i, start.Y)).ToList();

    private static double Lost(Npc npc) => (npc.Harms ?? []).Where(h => h.Kind == BodyHarm.Hearing).Sum(h => h.LostMilli) / 1000.0;

    [Fact]
    public void The_shock_grows_with_the_speed_and_fades_with_the_distance()
    {
        Assert.Equal(0, HighSpeed.ShockKPa(1, 3));
        Assert.True(HighSpeed.ShockKPa(1.2, 3) is > 8 and < 14);
        Assert.True(HighSpeed.ShockKPa(2, 3) > HighSpeed.ShockKPa(1.2, 3));
        Assert.True(HighSpeed.ShockKPa(1.2, 30) is > 1 and < 3);
        Assert.True(HighSpeed.ShockKPa(1.2, 100) < 1);
    }

    [Fact]
    public void Below_the_speed_of_sound_there_is_no_boom()
    {
        var a = Arena();
        HighSpeed.Passed(a.World, a.Ctx, a.Hero, Way(a.Hero.CurrentLocation), 0.98 * HighSpeed.SoundMps(a.World, a.Hero.CurrentLocation));
        Assert.Null(a.Other.Harms);
        Assert.DoesNotContain(a.Sink.Events, e => e.Kind == WorldEventKind.SonicBoom);
    }

    [Fact]
    public void It_hurts_the_ears_beside_the_way_and_not_of_who_was_left_behind()
    {
        var a = Arena();
        var start = a.Hero.CurrentLocation;
        HighSpeed.Passed(a.World, a.Ctx, a.Hero, Way(start), 400);
        double once = Lost(a.Other);
        Assert.True(once > 0);
        Assert.Equal(NoticeKind.Startle, a.World.NoticeOf(a.Other)?.Kind);
        Assert.Single(a.Sink.Events, e => e.Kind == WorldEventKind.SonicBoom);
        Assert.Contains(a.Other.Psyche!.Memories, m => m.Kind == LifeEventKind.SawPower);
        Assert.Null(a.Hero.Harms); // a onda fica para trás de quem corre
        HighSpeed.Passed(a.World, a.Ctx, a.Hero, Way(start), 400);
        Assert.Equal(once, Lost(a.Other)); // o mesmo zumbido, não o dobro

        var b = Arena();
        PlayerControlTests.Place(b.World, b.Other, new CellCoord(start.X, start.Y + 2));
        HighSpeed.Passed(b.World, b.Ctx, b.Hero, Way(new CellCoord(start.X + 5, start.Y), 30), 400);
        Assert.Null(b.Other.Harms);
    }

    [Fact]
    public void Who_he_carries_goes_with_the_wave_and_does_not_hear_it()
    {
        var a = Arena();
        var start = a.Hero.CurrentLocation;
        a.Other.MoveTo(start, a.World.CurrentDate.TotalHours);
        a.Hero.SetArms(new LivingWorld.Domain.Population.Family.ArmsLoad([a.Other.Id.Value], 60_000) { Lifted = true });
        a.Other.SetCarriedBy(a.Hero.Id.Value);
        HighSpeed.Boom(a.World, a.Ctx, a.Hero, [(start.X - 2, start.Y + 0.5), (start.X + 20, start.Y + 0.5)], 400, boom: null);
        Assert.Null(a.Other.Harms);
        a.Hero.SetArms(null);
        a.Other.SetCarriedBy(null);
        HighSpeed.Boom(a.World, a.Ctx, a.Hero, [(start.X - 2, start.Y + 0.5), (start.X + 20, start.Y + 0.5)], 400, boom: null);
        Assert.NotNull(a.Other.Harms);
    }

    [Fact]
    public void One_run_is_one_boom_however_many_steps_it_takes()
    {
        var a = Arena();
        PlayerControlTests.Place(a.World, a.Other, new CellCoord(1, 1));
        a.Fast(Fine);
        var start = PlayerGround.PoseOf(a.World, a.Hero);
        for (int i = 0; i < 60; i++)
        {
            HighSpeedLimitsTests.Back(a.World, a.Hero, start);
            if (a.Hero.Fine is { } pose) a.Hero.SetFine(pose with { Cmps = i % 7 == 6 ? 30_000 : 39_000 }); // oscila em torno do som, sem parar de correr
            Assert.True(a.Service.Walk(a.World, "alan", 1000, 0, true).IsSuccess);
            a.Clock.Tick(a.World, 5);
        }
        Assert.Single(a.Sink.Events, e => e.Kind == WorldEventKind.SonicBoom);
    }

    [Fact]
    public void Step_by_step_a_house_shakes_once_and_far_away_nothing_does()
    {
        var a = Arena();
        var building = a.World.Buildings.Where(b => b.Position is not null).OrderBy(b => b.Id.Value).First();
        var at = building.Position!.Value;
        int whole = 0;
        for (int i = -20; i < 40; i++)
        {
            int had = building.DamagePm;
            HighSpeed.Boom(a.World, a.Ctx, a.Hero, [(at.X + i, at.Y - 2.5), (at.X + i + 1, at.Y - 2.5)], 400, boom: 1);
            if (building.DamagePm != had) whole++;
        }
        Assert.Equal(1, whole);
        var before = a.World.NoticeOf(a.Other);
        double far = 1;
        while (HighSpeed.ShockKPa(1.2, far) >= 0.2) far *= 1.1;
        PlayerControlTests.Place(a.World, a.Other, a.Hero.CurrentLocation);
        double cells = far * 1.3 / a.World.Players.CellM;
        HighSpeed.Boom(a.World, a.Ctx, a.Hero, [(a.Other.CurrentLocation.X - 3, a.Other.CurrentLocation.Y + cells), (a.Other.CurrentLocation.X + 3, a.Other.CurrentLocation.Y + cells)], 1.15 * HighSpeed.SoundMps(a.World, a.Hero.CurrentLocation), boom: 1);
        Assert.Same(before, a.World.NoticeOf(a.Other)); // o susto que ele já tinha tomado, e nenhum novo
    }

    [Fact]
    public void The_ringing_goes_away_by_itself()
    {
        var a = Arena();
        HighSpeed.Passed(a.World, a.Ctx, a.Hero, Way(a.Hero.CurrentLocation), 360);
        Assert.True(Lost(a.Other) > 0);
        var health = new PhysiologySystem();
        for (int day = 0; day < 12; day++) health.Tick(a.World, a.Ctx);
        Assert.Equal(0, Lost(a.Other));
    }

    [Fact]
    public void Glass_breaks_once_and_waits_for_the_repair()
    {
        var a = Arena();
        var building = a.World.Buildings.Where(b => b.Position is not null).OrderBy(b => b.Id.Value).First();
        var at = building.Position!.Value;
        var way = Enumerable.Range(-6, 20).Select(i => (at.X + i + 0.5, at.Y - 2.5)).ToList();
        HighSpeed.Boom(a.World, a.Ctx, a.Hero, way, 400, boom: null);
        int broken = building.DamagePm;
        Assert.InRange(broken, 1, 20);
        var hit = Assert.Single(a.Sink.Events, e => e.Kind == WorldEventKind.StructureDamaged && e.Payload.StartsWith($"{building.Id.Value}|"));
        Assert.Equal(a.Sink.Events.Single(e => e.Kind == WorldEventKind.SonicBoom).EventId, hit.CauseEventId);
        HighSpeed.Boom(a.World, a.Ctx, a.Hero, way, 400, boom: 1);
        Assert.Equal(broken, building.DamagePm);
    }

    [Fact]
    public void Glass_broken_farther_on_points_to_the_boom_of_that_run()
    {
        var a = Arena();
        PlayerControlTests.Place(a.World, a.Other, new CellCoord(1, 1));
        var building = a.World.Buildings.Where(b => b.Position is not null).OrderBy(b => b.Id.Value).First();
        var at = building.Position!.Value;
        var pose = new FinePose((at.X - 40) * 1000L + 500, (at.Y - 3) * 1000L + 500, 1000, 0, 0);
        for (int i = 0; i < 70; i++)
        {
            long next = pose.X + 1000;
            pose = pose with { Boom = HighSpeed.BoomStep(a.World, a.Ctx, a.Hero, pose, next, pose.Y, 400), X = next };
        }
        long boom = a.Sink.Events.Single(e => e.Kind == WorldEventKind.SonicBoom).EventId;
        Assert.All(a.Sink.Events.Where(e => e.Kind == WorldEventKind.StructureDamaged), e => Assert.Equal(boom, e.CauseEventId));
        Assert.Contains(a.Sink.Events, e => e.Kind == WorldEventKind.StructureDamaged && e.Payload.StartsWith($"{building.Id.Value}|"));
    }

    [Fact]
    public void Only_who_does_not_care_goes_through_the_sound_in_town()
    {
        var a = Arena();
        var from = a.Hero.CurrentLocation;
        PlayerControlTests.Place(a.World, a.Other, new CellCoord(1, 1));
        a.Hero.ImprintPersonality(a.Hero.Personality with { Agreeableness = 60 });
        Assert.True(HighSpeed.Considerate(a.World, a.Hero, 400, from, null) < HighSpeed.SoundMps(a.World, from));
        a.Hero.ImprintPersonality(a.Hero.Personality with { Agreeableness = 10 });
        Assert.Equal(400, HighSpeed.Considerate(a.World, a.Hero, 400, from, null));
    }
}
