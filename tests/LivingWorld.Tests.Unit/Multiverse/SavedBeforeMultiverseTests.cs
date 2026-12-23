using System.Text.Json.Nodes;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Tests.Unit.Multiverse;

/// <summary>#690: um mundo gravado antes do multiverso abre igual. O save antigo é o de agora sem o que a issue acrescentou à raiz do
/// snapshot; sem o bloco no cenário não pode sobrar diferença nenhuma, nem depois de viver.</summary>
public class SavedBeforeMultiverseTests
{
    private static readonly string[] Added = [nameof(WorldState.Multiverse)];

    [Fact]
    public void A_world_saved_without_the_new_fields_reopens_with_the_same_hash_and_lives_the_same_days()
    {
        var (world, clock) = ScenarioRunner.Create(7, initialPopulation: 20);
        clock.Run(world, 24 * 5);
        string hash = WorldSnapshot.CanonicalHash(world);
        var tree = JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject();
        foreach (string field in Added) tree.Remove(field);
        Assert.DoesNotContain("ultiverse", tree.ToJsonString(), StringComparison.Ordinal);

        var old = WorldSnapshot.Deserialize(tree.ToJsonString());
        Assert.Null(old.Multiverse);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(old));
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(old, out _))));

        clock.Run(world, 24 * 5);
        new WorldClock(ScenarioRunner.DefaultSystems()).Run(old, 24 * 5);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(old));
    }

    /// <summary>E o teste enxerga: com o bloco ligado, o campo está no save e no hash.</summary>
    [Fact]
    public void The_block_when_on_is_part_of_the_save_and_of_the_hash()
    {
        var (world, _) = ScenarioRunner.Create(7, initialPopulation: 5);
        string off = WorldSnapshot.CanonicalHash(world);
        world.UseMultiverse(new MultiverseRules());
        Assert.NotEqual(off, WorldSnapshot.CanonicalHash(world));
        Assert.True(JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject().ContainsKey(nameof(WorldState.Multiverse)));
    }
}
