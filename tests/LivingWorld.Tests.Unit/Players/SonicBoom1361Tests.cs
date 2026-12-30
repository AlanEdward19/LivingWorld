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
        HighSpeed.Boom(a.World, a.Ctx, a.Hero, way, 400, crossed: true);
        int broken = building.DamagePm;
        Assert.InRange(broken, 1, 20);
        var hit = Assert.Single(a.Sink.Events, e => e.Kind == WorldEventKind.StructureDamaged && e.Payload.StartsWith($"{building.Id.Value}|"));
        Assert.Equal(a.Sink.Events.Single(e => e.Kind == WorldEventKind.SonicBoom).EventId, hit.CauseEventId);
        HighSpeed.Boom(a.World, a.Ctx, a.Hero, way, 400, crossed: false);
        Assert.Equal(broken, building.DamagePm);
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
