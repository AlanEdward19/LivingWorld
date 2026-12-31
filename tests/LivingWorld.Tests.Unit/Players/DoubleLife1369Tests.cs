using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Packs;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;
using static LivingWorld.Tests.Unit.Players.PlayerWalkTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1369: a vida dupla num mundo comum, sem poder nenhum: vigilante ou vilão.</summary>
public class DoubleLife1369Tests
{
    private static (WorldState World, TickContext Ctx, Npc Hero, Npc Other, AllEvents Sink) Scene()
    {
        var (world, clock) = PackFixtures.World(LivingWorld.Api.Periods.DefaultPeriodSeeder.PayloadFor("vila-pequena"));
        world.UsePlayers(NoPace);
        var sink = new AllEvents();
        new WorldClock(clock.Systems, clock.MaxIterationsPerTick, sink).Run(world, 12);
        var grown = world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 18 && world.CarrierOf(n.Id) is null).OrderBy(n => n.Id.Value).ToList();
        var hero = grown[0];
        var other = grown.First(n => n.City == hero.City && n.Household != hero.Household);
        var at = OpenRun(world, hero, 6);
        foreach (var npc in world.Npcs.Where(n => n.IsAlive && n != hero && n != other)) Place(world, npc, new(at.X - 40 < 0 ? at.X + 30 : at.X - 30, at.Y));
        Place(world, hero, at);
        Place(world, other, new(at.X + 2, at.Y));
        return (world, new TickContext(world, world.Rng, world.Scheduler, sink), hero, other, sink);
    }

    private static void Tie(WorldState world, Npc from, Npc to, double affection)
    {
        var tie = world.GetOrCreateRelationship(new RelationshipKey(from.Id, to.Id), 0);
        tie.Shift(RelationshipAxis.Affection, affection - tie.Affection);
    }

    [Fact]
    public void A_masked_crime_does_not_lead_to_the_person()
    {
        var (world, ctx, hero, other, _) = Scene();
        DoubleLife.Begin(world, hero, HiddenLife.Outlaw, "Vulto");
        world.SetDoubleLife(world.DoubleLifeOf(hero.Id.Value)! with { Masked = true });

        var outcome = Justice.OnCrime(world, ctx, CrimeKind.Assault, hero, other, other.Id.Value, hero.CurrentLocation, 0, "corpo", "briga", caught: false, ctx.OneShot("t"), victimKnows: true);

        Assert.DoesNotContain(world.Crime!.Cases, c => c.Id == outcome.CaseId && c.Accused == hero.Id.Value);
        Assert.Equal(1, world.DoubleLifeOf(hero.Id.Value)!.Bad);
        Assert.False(DoubleLife.Knows(world, hero, other));
    }

    [Fact]
    public void Caught_in_the_act_the_mask_falls()
    {
        var (world, ctx, hero, other, _) = Scene();
        DoubleLife.Begin(world, hero, HiddenLife.Outlaw, null);
        world.SetDoubleLife(world.DoubleLifeOf(hero.Id.Value)! with { Masked = true });
        Justice.OnCrime(world, ctx, CrimeKind.Assault, hero, other, other.Id.Value, hero.CurrentLocation, 0, "corpo", "briga", caught: true, ctx.OneShot("t"), victimKnows: true);
        Assert.True(DoubleLife.Knows(world, hero, other));
        Assert.Contains(world.Crime!.Cases, c => c.Accused == hero.Id.Value);
    }

    [Theory]
    [InlineData(80, true)]
    [InlineData(-30, false)]
    public void Who_sees_the_change_knows_and_keeps_it_only_if_fond(double affection, bool keeps)
    {
        var (world, ctx, hero, other, _) = Scene();
        Tie(world, other, hero, affection);
        DoubleLife.Begin(world, hero, HiddenLife.Vigilant, "Sentinela");
        DoubleLife.Wear(world, ctx, hero, on: true);

        var view = DoubleLife.View(world, hero)!;
        Assert.True(view.Masked);
        Assert.Equal(0, view.Watchers); // quem olha já sabe
        var known = Assert.Single(view.Known);
        Assert.Equal((other.Id.Value, 100, keeps), (known.Id, known.Percent, known.Keeps));
    }

    [Fact]
    public void A_friend_who_sees_the_mask_up_close_grows_suspicious_once_a_day()
    {
        var (world, ctx, hero, other, _) = Scene();
        Tie(world, other, hero, 100);
        DoubleLife.Begin(world, hero, HiddenLife.Vigilant, null);
        world.SetDoubleLife(world.DoubleLifeOf(hero.Id.Value)! with { Masked = true });
        DoubleLife.Seen(world, ctx, hero);
        int once = DoubleLife.View(world, hero)!.Known.Single().Percent;
        Assert.InRange(once, 15, 30);
        DoubleLife.Seen(world, ctx, hero);
        Assert.Equal(once, DoubleLife.View(world, hero)!.Known.Single().Percent);
        Assert.Equal(1, DoubleLife.View(world, hero)!.Watchers);
    }

    [Fact]
    public void It_survives_the_save_and_a_world_without_it_stays_silent()
    {
        var (world, _, hero, _, _) = Scene();
        Assert.DoesNotContain("DoubleLives", WorldSnapshot.Serialize(world));
        DoubleLife.Begin(world, hero, HiddenLife.Vigilant, "Sentinela da Vila");
        Assert.Contains("Sentinela da Vila", WorldSnapshot.Serialize(world));
        Assert.Null(DoubleLife.NameProblem("Sentinela"));
        Assert.NotNull(DoubleLife.NameProblem("x"));
    }
}
