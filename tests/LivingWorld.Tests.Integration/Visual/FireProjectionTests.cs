using LivingWorld.Api.Packs;
using LivingWorld.Api.Periods;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Fire;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Integration.Visual;

/// <summary>#210: o cliente só desenha o fogo que o motor diz. O escopo projeta os focos (o que queima, onde, a força), o delta manda o que mudou
/// e o que apagou, e o prédio leva o estrago até o conserto — sem mexer no mundo. Os períodos do menu já pegam fogo.</summary>
public class FireProjectionTests
{
    private static (WorldState World, WorldClock Clock, VisualScope Scope) Burning()
    {
        var (world, clock) = ScenarioRunner.Create(3);
        world.UseFire(new FireRules { Causes = [new("cozinha", FireCause.Hearth, 0, 120)] });
        clock.Run(world, 27);
        var scope = new VisualScope(VisualScopeKind.City, world.ActiveCities().First().Id.ToString());
        var shown = LivingScopeProjector.Build(world, scope).Buildings.Select(b => b.Id).ToHashSet();
        var house = world.Buildings.First(b => shown.Contains(b.Id));
        Assert.NotNull(Fires.IgniteBuilding(world, new TickContext(world, world.Rng, world.Scheduler, null), "cozinha", house, 900));
        return (world, clock, scope);
    }

    [Fact]
    public void The_scope_carries_the_fire_and_the_delta_takes_it_away_without_touching_the_world()
    {
        var (world, clock, scope) = Burning();
        var fire = Assert.Single(world.Fire!.Active);
        string before = WorldSnapshot.Serialize(world);

        var lit = LivingScopeProjector.Build(world, scope);

        Assert.Equal(before, WorldSnapshot.Serialize(world));
        var seen = Assert.Single(lit.Fires!);
        Assert.Equal((fire.Id, "building", "cozinha", (long?)fire.Target), (seen.Id, seen.Kind, seen.Cause, seen.BuildingId));
        Assert.True(seen.HeatPm > 0 && seen.Width > 0 && seen.Height > 0);
        Assert.Empty(ScopeDeltaBuilder.Diff(1, lit, LivingScopeProjector.Build(world, scope)).FireUpserts!);

        for (int day = 0; day < 10 && world.Fire!.Burning; day++) clock.Run(world, 24);
        Assert.False(world.Fire!.Burning);
        var after = LivingScopeProjector.Build(world, scope);
        Assert.Contains(fire.Id, ScopeDeltaBuilder.Diff(2, lit, after).FireRemoved!);
        Assert.Contains(after.BuildingStates!, b => b.BuildingId == fire.Target && b.BurntPm > 0); // o estrago fica no prédio até o conserto
    }

    [Fact]
    public void A_world_without_fire_sends_nothing_new()
    {
        var (world, clock) = ScenarioRunner.Create(3);
        clock.Run(world, 27);
        var state = LivingScopeProjector.Build(world, new VisualScope(VisualScopeKind.City, world.ActiveCities().First().Id.ToString()));
        Assert.True(state.Fires is null or { Count: 0 });
        Assert.All(state.BuildingStates!, b => Assert.Null(b.BurntPm));
    }

    [Fact]
    public void Every_period_of_the_menu_can_catch_fire()
    {
        foreach (var id in DefaultPeriodSeeder.PresetIds)
            Assert.NotNull(ScenarioLoaderV2.LoadWorld(DefaultPeriodSeeder.PayloadFor(id)).Value.World.FireRules);
        var packs = new PackLibrary(null); // o período que declara pacotes (os mundos de herói) abre com eles, como no servidor
        foreach (var id in DefaultPeriodSeeder.DataPeriodIds)
        {
            var opened = packs.Open(DefaultPeriodSeeder.DataPayloadFor(id)!);
            Assert.True(opened.IsSuccess, $"{id}: {opened.Error}");
            var loaded = ScenarioLoaderV2.LoadWorld(opened.Value!);
            Assert.True(loaded.IsSuccess, $"{id}: {loaded.Error}");
            Assert.True(loaded.Value.World.FireRules is not null, id);
        }
    }
}
