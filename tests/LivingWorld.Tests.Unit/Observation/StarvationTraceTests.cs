using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Observation;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Observation;

/// <summary>#125: o evento da morte passou a trazer a causa e a cidade depois do id, e o rastro ainda liga a morte à herança.</summary>
public class StarvationTraceTests
{
    [Theory]
    [InlineData("")]
    [InlineData("|fome|cidade")]
    public void The_line_of_a_death_carries_the_estate_of_the_same_person(string afterTheId)
    {
        var world = ScenarioRunner.Create(1).World;
        long dead = world.Npcs[2].Id.Value;
        var lines = new List<string>();
        var trace = new StarvationTrace(world, 1, lines);
        trace.Record(new WorldEvent(5, WorldEventKind.EstateSettled, $"{dead}|x|50", 1, null, "NpcDeath"));
        trace.Record(new WorldEvent(5, WorldEventKind.Starvation, $"{dead}{afterTheId}", 2, null, "NpcDeath"));
        Assert.Contains(" heranca=50 ", Assert.Single(lines), StringComparison.Ordinal);
    }
}
