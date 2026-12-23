using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Tests.Unit.Snapshot;

/// <summary>#156: a gravação congelada num tick e codificada noutra thread, com o mundo já seguindo, dá o bloco e os hashes
/// daquele tick, nunca uma mistura.</summary>
public class FrozenSnapshotTests
{
    private const long Month = 30 * 24;

    private static (WorldState World, WorldClock Clock, SnapshotBase Base) Village(ulong seed)
    {
        var (world, clock) = ScenarioRunner.Create(seed: seed, initialPopulation: 12);
        clock.Run(world, 3 * Month);
        var snapshotBase = PositionalSnapshot.Write(world, null).NewBase!;
        clock.Run(world, Month);
        return (world, clock, snapshotBase);
    }

    private static void AssertSameWrite(SnapshotWrite expected, SnapshotWrite actual)
    {
        Assert.Equal((expected.CanonicalHash, expected.VolatileHash), (actual.CanonicalHash, actual.VolatileHash));
        Assert.Equal(expected.Block, actual.Block);
    }

    [Theory]
    [InlineData(21UL, true)]
    [InlineData(22UL, false)]
    public async Task A_write_frozen_before_a_month_of_ticks_is_the_write_of_the_frozen_tick(ulong seed, bool full)
    {
        var (still, _, stillBase) = Village(seed);
        var expected = PositionalSnapshot.Write(still, full ? null : stillBase);
        var (world, clock, snapshotBase) = Village(seed);

        using var frozen = PositionalSnapshot.Freeze(world, full ? null : snapshotBase);
        clock.Run(world, Month);
        var actual = await Task.Run(() => frozen.Encode());

        AssertSameWrite(expected, actual);
        Assert.NotEqual(actual.CanonicalHash, WorldSnapshot.CanonicalHash(world)); // o mundo seguiu de verdade
        Assert.Equal(still.CurrentDate.TotalHours, frozen.Tick);
    }

    [Theory]
    [InlineData(23UL)]
    [InlineData(24UL)]
    public async Task Writes_encoded_while_the_clock_runs_equal_the_writes_of_a_world_that_waits(ulong seed)
    {
        var (still, stillClock, stillBase) = Village(seed);
        var (world, clock, snapshotBase) = Village(seed);
        for (int day = 0; day < 20; day++)
        {
            bool full = day % 5 == 0;
            var expected = PositionalSnapshot.Write(still, full ? null : stillBase);
            stillClock.Run(still, 24);

            using var frozen = PositionalSnapshot.Freeze(world, full ? null : snapshotBase);
            var encoding = Task.Run(() => frozen.Encode());
            clock.Run(world, 24); // ao mesmo tempo que a codificação

            AssertSameWrite(expected, await encoding);
        }

        Assert.Equal(WorldSnapshot.CanonicalHash(still), WorldSnapshot.CanonicalHash(world));
    }

    [Fact]
    public void A_full_write_frozen_at_a_tick_gives_a_base_at_that_tick_for_the_moved_world()
    {
        var (world, clock, _) = Village(25);
        using var frozen = PositionalSnapshot.Freeze(world, null);
        long tick = world.CurrentDate.TotalHours;
        clock.Run(world, 48);

        var write = frozen.Encode();
        var delta = PositionalSnapshot.Write(world, write.NewBase);

        Assert.Equal(tick, write.NewBase!.Tick);
        Assert.Equal(delta.CanonicalHash, WorldSnapshot.CanonicalHash(PositionalSnapshot.DecodeDelta(delta.Block, write.Block)));
    }
}
