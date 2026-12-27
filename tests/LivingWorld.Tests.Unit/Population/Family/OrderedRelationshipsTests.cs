using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Tests.Unit.Population.Family;

/// <summary>As relações enumeram na ordem em que foram criadas, com ou sem remoção, através dos blocos e da compactação.</summary>
public class OrderedRelationshipsTests
{
    [Fact]
    public void Enumeration_follows_creation_order_through_removals_blocks_and_compaction()
    {
        var order = new OrderedRelationships();
        var expected = new List<(RelationshipKey Key, Relationship Value)>();
        var rng = new WorldRngRegistry(5).StreamFor("order", 1);
        for (int step = 0; step < 6000; step++)
        {
            bool shrink = step / 1500 % 2 == 1; // cresce, encolhe, cresce, encolhe: passa pela compactação duas vezes
            if (expected.Count > 0 && rng.NextDouble() < (shrink ? 0.9 : 0.2))
            {
                int at = (int)(rng.NextDouble() * expected.Count);
                Assert.True(order.Remove(expected[at].Key));
                Assert.False(order.ContainsKey(expected[at].Key));
                expected.RemoveAt(at);
            }
            else
            {
                var key = new RelationshipKey(new NpcId(step % 40), new NpcId(step * 7919 % 6007));
                var value = Relationship.FromAxes(50, 50, 50, 0, step);
                Assert.True(order.TryAdd(key, value));
                Assert.False(order.TryAdd(key, value));
                expected.Add((key, value));
            }
            if (step % 250 != 0 && step != 5999) continue;
            Assert.Equal(expected.Select(e => e.Key), order.Keys);
            Assert.Equal(expected.Select(e => e.Value), order.Values);
            Assert.Equal(expected.Select(e => KeyValuePair.Create(e.Key, e.Value)), order);
            Assert.Equal(expected.Count, order.Count);
            Assert.All(expected, e => Assert.Same(e.Value, order[e.Key]));
            foreach (var owned in expected.GroupBy(e => e.Key.From))
            {
                Assert.Equal(owned.Select(e => e.Key.To).OrderBy(to => to.Value), order.TargetsOf(owned.Key));
                Assert.Equal(order.TargetsOf(owned.Key).Select(to => order[new RelationshipKey(owned.Key, to)]), order.ValuesOf(owned.Key)!);
            }
        }
    }
}
