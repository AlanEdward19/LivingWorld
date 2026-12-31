using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerClimbTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1361: forçar além do limite dá mais velocidade por pouco tempo, e é o corpo que paga.</summary>
public class BeyondLimit1361Tests
{
    private static PowerArena Arena(bool player = true)
    {
        var a = Of(3, Power("corredor", "\"movement.sprint:60\"", mode: "Passive"), "corredor", player: player,
            rules: r => r with { Impact = new BodyImpactRules(), Fast = FastBodyRules.NewWorld });
        var open = Clearing(a, 48, 16);
        var start = new CellCoord(open.X + 1, open.Y + 2);
        a.ClearOutdoors(start, 400);
        PlayerControlTests.Place(a.World, a.Hero, start);
        PlayerControlTests.Place(a.World, a.Other, new CellCoord(start.X + 20, start.Y + 6));
        a.Fast(Fine);
        LiftedPeople1361Tests.EmptyArms(a, a.Hero);
        return a;
    }

    /// <summary>Corre em linha, voltando ao começo da pista: conta só o corpo, não o caminho.</summary>
    private static double Run(PowerArena a, int pace, double seconds)
    {
        var start = PlayerGround.PoseOf(a.World, a.Hero);
        double top = 0;
        for (int i = 0; i < seconds * 1000 / Fine && a.Hero.IsAlive && !Impacts.Down(a.World, a.Hero) && !Fainting.Down(a.Hero); i++)
        {
            if (a.Hero.Fine is { } pose && pose.CellX > start.X + 20) a.Hero.SetFine(pose with { X = start.X * FinePose.PerCell + 500 });
            if (a.Hero.CurrentLocation.X > start.X + 20) a.Hero.MoveTo(start, a.World.CurrentDate.TotalHours);
            var walked = a.Service.Walk(a.World, "alan", 1000, 0, true, 0, pace);
            if (!walked.IsSuccess) break;
            a.Clock.Tick(a.World, Fine);
            top = Math.Max(top, HighSpeed.MpsOf(a.World, a.Hero));
        }
        return top;
    }

    [Fact]
    public void Forcing_the_body_goes_faster_and_wounds()
    {
        var calm = Arena();
        double limit = Run(calm, 100, 3);
        Assert.Equal(100, calm.Hero.Health);
        var a = Arena();
        double beyond = Run(a, HighSpeed.MostPace, 3);
        Assert.True(beyond > limit * 1.1, $"{beyond} contra {limit} m/s");
        Assert.InRange(a.Hero.Health, 70, 99);
    }

    [Fact]
    public void More_than_the_body_gives_is_refused()
    {
        var a = Arena();
        Assert.False(a.Service.Walk(a.World, "alan", 1000, 0, true, 0, HighSpeed.MostPace + 1).IsSuccess);
    }

    [Fact]
    public void Who_insists_faints_or_dies_of_it()
    {
        var a = Arena();
        for (int i = 0; i < 6000 && a.Hero.IsAlive && !Impacts.Down(a.World, a.Hero) && !Fainting.Down(a.Hero); i++)
        {
            HighSpeed.Overexert(a.World, a.Ctx, a.Hero, 60 * 1.3, Fine);
            a.Clock.Tick(a.World, Fine);
        }
        Assert.True(!a.Hero.IsAlive || Fainting.Down(a.Hero) || Impacts.Down(a.World, a.Hero));
        Assert.True(a.Hero.Health < 80);
    }

    [Fact]
    public void Nearly_dead_the_effort_kills_and_the_death_says_so()
    {
        var a = Arena();
        a.Hero.SetHealth(6);
        a.Sink.Events.Clear();
        for (int i = 0; i < 400 && a.Hero.IsAlive; i++)
        {
            HighSpeed.Overexert(a.World, a.Ctx, a.Hero, 200, Fine);
            a.Clock.Tick(a.World, Fine);
        }
        Assert.False(a.Hero.IsAlive);
        Assert.Contains(a.Sink.Events, e => e.Kind == WorldEventKind.Death && e.Payload == $"{a.Hero.Id.Value}|{PowerToll.UseCause}");
    }

    [Fact]
    public void Nobody_forces_the_body_for_a_stranger_and_for_a_loved_one_yes()
    {
        var a = Arena(player: false);
        var stranger = HighSpeed.Rescue(a.World, a.Hero, a.Other);
        Assert.True(stranger is { Beyond: false, Mps: > 7 }, $"{stranger}");
        a.World.ImportRelationship(new RelationshipKey(a.Hero.Id, a.Other.Id), Relationship.FromAxes(100, 100, 0, 0, 0));
        a.Hero.Marry(a.Other.Id);
        bool dares = PossessionWill.CareFor(a.World, a.Hero, a.Other) > a.Hero.Personality.RiskAversion;
        var loved = HighSpeed.Rescue(a.World, a.Hero, a.Other);
        Assert.Equal(dares, loved!.Value.Beyond);
        if (dares) Assert.True(loved.Value.Mps > stranger!.Value.Mps);
        a.Hero.SetHealth(40);
        Assert.NotEqual(true, HighSpeed.Rescue(a.World, a.Hero, a.Other)?.Beyond);
    }
}
