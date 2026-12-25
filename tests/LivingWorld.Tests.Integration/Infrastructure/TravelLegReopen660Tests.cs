using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Tests.Integration.Infrastructure;

/// <summary>#660: o jogador salva e fecha com gente no meio do caminho. O arquivo reaberto tem o mesmo mundo, põe cada um na mesma célula da
/// rota e segue igual ao mundo que nunca fechou, no passo fino e de hora em hora.</summary>
public class TravelLegReopen660Tests
{
    private const int Fine = 2000, Minute = 60_000;

    private static WorldDbContext Open(string file)
    {
        var context = new WorldDbContext(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite($"Data Source={file};Pooling=False").Options);
        context.Database.Migrate();
        return context;
    }

    private static List<Npc> Midway(WorldState world, bool hourly) => world.AliveNpcIndex.Alive.Where(n =>
        n.CurrentAction == ActionType.Travel && n.TravelLegTo is { } to && to != n.CurrentLocation && TravelPose.HourlyLeg(n) == hourly
        && n.ActionStartedAtMs < world.CurrentDate.TotalMilliseconds && n.TravelLegEndMs > world.CurrentDate.TotalMilliseconds + 10 * Fine).ToList();

    [Theory]
    [InlineData(true, 3)] // a ida gravada de hora em hora
    [InlineData(false, 3)] // a do passo fino
    // #150: o "longe de casa?" guardado de hora em hora valia no passo fino do mundo que seguia, e o reaberto refazia a conta (15 de 60 mundos divergiam; a semente 3 passava por sorte)
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    [InlineData(true, 10)]
    [InlineData(false, 1)]
    [InlineData(false, 8)]
    [InlineData(false, 18)]
    public void A_world_saved_with_someone_on_the_way_reopens_from_the_file_with_the_same_hash_and_goes_on_the_same(bool hourly, ulong seed)
    {
        var (world, _) = ScenarioRunner.Create(seed, costWeights: ScenarioRunner.RegionalCostWeights);
        var clock = new WorldClock(ScenarioRunner.DefaultSystems(), sink: new BufferingWorldEventSink());
        clock.Run(world, 5);
        List<Npc> midway = [];
        for (int i = 0; i < 24 * 6 * (hourly ? 1 : 60) && midway.Count == 0; i++)
        {
            clock.Run(world, 1, hourly ? (int)WorldMillis.PerHour : Minute);
            midway = Midway(world, hourly);
        }
        Assert.NotEmpty(midway);

        string file = Path.Combine(Path.GetTempPath(), $"lw-660-{Guid.NewGuid():N}.db");
        try
        {
            using (var context = Open(file))
                new PersistentWorldRunner(new SqliteWorldRepository(context), BranchId.Root, 24).Snapshot(world, new BufferingWorldEventSink());
            using var again = Open(file);
            var reopened = new PersistentWorldRunner(new SqliteWorldRepository(again), BranchId.Root, 24).LoadLatest()!;
            Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));

            var resumed = new WorldClock(ScenarioRunner.DefaultSystems(), sink: new BufferingWorldEventSink());
            void SamePlaces(string when)
            {
                long now = world.CurrentDate.TotalMilliseconds;
                Assert.Equal(now, reopened.CurrentDate.TotalMilliseconds);
                foreach (var npc in midway.Where(n => n.IsAlive))
                {
                    var twin = reopened.FindNpc(npc.Id)!;
                    Assert.True((npc.TravelLegTo, npc.TravelLegEndMs, TravelPose.HourlyLeg(npc)) == (twin.TravelLegTo, twin.TravelLegEndMs, TravelPose.HourlyLeg(twin)), $"{when}: a perna de {npc.Id.Value} mudou");
                    Assert.True(TravelPose.CellAt(world, npc, now) == TravelPose.CellAt(reopened, twin, now), $"{when}: {npc.Id.Value} noutra célula");
                }
            }
            SamePlaces("ao abrir");
            foreach (var (ticks, delta) in new[] { (5, Fine), (59, Minute), (6, (int)WorldMillis.PerHour) })
            {
                clock.Run(world, ticks, delta);
                resumed.Run(reopened, ticks, delta);
                SamePlaces($"{ticks} passos de {delta} ms");
                Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
            }
        }
        finally
        {
            File.Delete(file);
        }
    }
}
