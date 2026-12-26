using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Tests.Unit.Snapshot;

/// <summary>#691: numa lista em que ninguém mudou nem entrou, só saiu alguém (ou só trocou a ordem), a saída era gravada no diff e esquecida na leitura: aquele
/// save nunca mais abria (o hash não batia). O universo parado tentava todo dia, e a colisão dele nunca chegava.</summary>
public class OnlyRemovedDiff691Tests
{
    private const string Base = """{"L":[{"Id":{"Value":1},"V":1},{"Id":{"Value":2},"V":2},{"Id":{"Value":3},"V":3}],"D":{"a":1,"b":2},"P":7}""";

    [Theory]
    [InlineData("""{"L":[{"Id":{"Value":2},"V":2},{"Id":{"Value":3},"V":3}],"D":{"a":1,"b":2},"P":7}""")]
    [InlineData("""{"L":[{"Id":{"Value":1},"V":1},{"Id":{"Value":3},"V":3}],"D":{"b":2},"P":7}""")]
    [InlineData("""{"L":[{"Id":{"Value":1},"V":1}],"D":{"a":1,"b":2},"P":7}""")]
    [InlineData("""{"L":[],"D":{},"P":7}""")]
    [InlineData("""{"L":[{"Id":{"Value":3},"V":3},{"Id":{"Value":1},"V":1},{"Id":{"Value":2},"V":2}],"D":{"a":1,"b":2},"P":7}""")]
    [InlineData("""{"L":[{"Id":{"Value":3},"V":3},{"Id":{"Value":1},"V":1}],"D":{"b":2,"a":1},"P":7}""")]
    [InlineData("""{"L":[{"Id":{"Value":3},"V":9},{"Id":{"Value":4},"V":4},{"Id":{"Value":1},"V":1}],"D":{"a":1,"b":2},"P":7}""")]
    public void Diff_applied_to_its_base_gives_the_current_tree(string current)
    {
        var tree = JsonNode.Parse(Base)!.AsObject();
        using var document = JsonDocument.Parse(current);
        using var output = new PooledBufferWriter(1 << 10);
        SnapshotTreeDiff.Diff([.. document.RootElement.EnumerateObject().Select(p => new KeyValuePair<string, JsonElement>(p.Name, p.Value))],
            SnapshotFingerprint.Of(tree), null, output);

        Assert.Equal(current, SnapshotTreeDiff.Apply(tree, JsonNode.Parse(output.WrittenSpan)!.AsObject()).ToJsonString());
    }

    /// <summary>O mesmo com o mundo de verdade: um prédio some da vila e nenhum outro muda.</summary>
    [Fact]
    public void World_that_only_lost_a_building_reopens_with_its_hash()
    {
        var (world, _) = ScenarioRunner.Create(seed: 9, initialPopulation: 5);
        byte[] full = PositionalSnapshot.EncodeFull(world, out var snapshotBase);
        world.RemoveBuilding(world.Buildings[^1]);
        byte[] delta = PositionalSnapshot.EncodeDelta(world, snapshotBase);
        long tick = world.CurrentDate.TotalHours;

        var reopened = PositionalSnapshot.Decode(delta, tick + 1, tick, _ => full, out _);

        Assert.Equal(world.Buildings.Count, reopened.Buildings.Count);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
    }
}
