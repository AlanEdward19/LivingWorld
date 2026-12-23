using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Multiverse;

/// <summary>#690: o poder que abre caminho só pede a travessia; o mundo não enxerga os outros e quem a leva adiante é o hospedeiro.</summary>
public class MultiverseMechanicTests
{
    private const string Power = "power.caminho";
    private const long DayMs = 24 * WorldMillis.PerHour;

    private static (WorldState World, Npc Carrier) World(string effect, bool on = true)
    {
        var (world, clock) = ScenarioRunner.Create(9, initialPopulation: 8, extraordinary: new ExtraordinaryScenarioData(true,
            [new PowerDescriptor(Power, "test", [effect], "Active", [], "Guaranteed", [], [], [], [])]));
        if (on) world.UseMultiverse(new MultiverseRules());
        clock.Run(world, 24 * 5);
        var carrier = world.Npcs.First(n => n.IsAlive);
        world.UpsertExtraordinaryCarrier(new ExtraordinaryCarrierState(carrier.Id, [Power], true, "active", new ExtraordinaryAppearanceState(1, "", ""), null, 1));
        return (world, carrier);
    }

    private static Result<ExtraordinaryInvocationResult> Use(WorldState world, Npc carrier) => ExtraordinaryInvocationEngine.InvokeAuthored(
        world, new TickContext(world, world.Rng, world.Scheduler), carrier.Id, Power, carrier.Id);

    [Theory]
    [InlineData("multiverse.jump:2", 3L)]
    [InlineData("multiverse.jump:3600", 0L)] // não há história antes do começo
    [InlineData("multiverse.cross", null)]
    public void Power_queues_one_crossing_and_changes_nobody(string effect, long? toDay)
    {
        var (world, carrier) = World(effect);
        int health = carrier.Health;
        var used = Use(world, carrier);
        Assert.True(used.IsSuccess, used.Error);
        var request = Assert.Single(world.Multiverse!.Requests);
        Assert.Equal((carrier.Id, Power, toDay * DayMs), (request.Npc, request.Source, request.ToMs));
        Assert.Equal((health, true), (carrier.Health, carrier.IsAlive));

        Assert.False(Use(world, carrier).IsSuccess); // uma travessia por vez
        Assert.Single(world.Multiverse!.Requests);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world))));
    }

    [Fact]
    public void Without_the_block_the_power_is_refused_and_nothing_is_queued()
    {
        var (world, carrier) = World("multiverse.cross", on: false);
        int health = carrier.Health;
        var used = Use(world, carrier);
        Assert.False(used.IsSuccess);
        Assert.StartsWith("Multiverse:", used.Error, StringComparison.Ordinal);
        Assert.Equal(health, carrier.Health);
        Assert.Null(world.Multiverse);
    }
}
