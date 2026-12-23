using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Behavior.Needs;

/// <summary>Fila de despertar dedicada (AD-129, #152): um despertar por NPC, lote em ordem declarada, fora do
/// <see cref="EventScheduler"/>.</summary>
public class NpcWakeQueueTests
{
    private static readonly WorldCalendar Calendar = new(24, 30, 12);
    private static readonly Personality Neutral =
        Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!;

    private static (WorldState World, TickContext Ctx) Build(params long[] npcIds)
    {
        var world = new WorldState(
            Calendar, 3, ScenarioRunner.DefaultMap(3),
            ScenarioRunner.DefaultPopulationCatalog, ScenarioRunner.DefaultPopulationRules,
            ScenarioRunner.DefaultNeedsRules, ScenarioRunner.DefaultActionCatalog,
            ScenarioRunner.DefaultLifeStageRules);
        foreach (var id in npcIds)
        {
            var loc = new CellCoord(0, 0);
            world.AddNpc(new Npc(
                new NpcId(id), $"n{id}", Sex.Male, WorldDate.Epoch(Calendar).AddYears(-25),
                new CultureId(1), loc, null, null, null, 100, Neutral, ProfessionType.None, loc));
        }
        return (world, new TickContext(world, world.Rng, world.Scheduler));
    }

    /// <summary>#525 (custo): a fila guarda o despertar em páginas pelo id; contra o dicionário de antes, com ids esparsos, reagendados e colhidos.</summary>
    [Fact]
    public void Queue_matches_a_dictionary_with_sparse_ids()
    {
        var queue = new NpcWakeQueue();
        var expected = new SortedDictionary<long, (long Ms, long Sequence)>();
        long[] ids = [0, 1, 255, 256, 257, 5_000, 1_000_003];
        var draw = new Random(7);
        var due = new List<long>();
        for (long hour = 1, sequence = 0; hour <= 60; hour++)
        {
            for (int k = 0; k < 5; k++, sequence++)
            {
                long id = ids[draw.Next(ids.Length)], ms = (hour + draw.Next(1, 4)) * WorldMillis.PerHour;
                queue.Schedule(id, ms, sequence);
                expected[id] = (ms, sequence);
            }
            queue.TakeDue(hour * WorldMillis.PerHour, due);
            var taken = expected.Where(e => e.Value.Ms == hour * WorldMillis.PerHour).OrderByDescending(e => e.Value.Sequence).Select(e => e.Key).ToList();
            Assert.Equal(taken, due);
            foreach (long id in taken) expected.Remove(id);
            Assert.Equal(expected.Count, queue.Count);
            Assert.Equal(expected.Select(e => new PendingNpcWake(e.Key, e.Value.Ms, e.Value.Sequence)), queue.Snapshot());
            Assert.All(ids, id => Assert.Equal(expected.TryGetValue(id, out var e) ? e.Ms : null, queue.MsOf(id)));
        }
    }

    [Fact]
    public void Rescheduling_moves_the_wake_so_the_old_tick_no_longer_wakes_the_npc()
    {
        var (world, ctx) = Build(1);
        NpcWakeScheduler.ScheduleWake(world, ctx, 1, 5);
        NpcWakeScheduler.ScheduleWake(world, ctx, 1, 7);

        Assert.Equal(("", "1"), (string.Join(',', world.PeekDueNpcWakes(5)), string.Join(',', world.PeekDueNpcWakes(7))));
    }

    [Fact]
    public void Rescheduling_to_the_same_tick_wakes_the_npc_once()
    {
        var (world, ctx) = Build(1);
        NpcWakeScheduler.ScheduleWake(world, ctx, 1, 5);
        NpcWakeScheduler.ScheduleWake(world, ctx, 1, 5);

        NpcWakeScheduler.PrepareWakeBatch(world, 5 * 3_600_000L);

        Assert.Equal([1L], world.NpcWakeBatch.Select(n => n.Id.Value));
    }

    [Fact]
    public void The_batch_of_a_tick_wakes_the_last_scheduled_first()
    {
        var (world, ctx) = Build(1, 2, 3);
        NpcWakeScheduler.ScheduleWake(world, ctx, 1, 5);
        NpcWakeScheduler.ScheduleWake(world, ctx, 2, 5);
        NpcWakeScheduler.ScheduleWake(world, ctx, 3, 5);
        NpcWakeScheduler.ScheduleWake(world, ctx, 1, 5);

        NpcWakeScheduler.PrepareWakeBatch(world, 5 * 3_600_000L);

        Assert.Equal([1L, 3L, 2L], world.NpcWakeBatch.Select(n => n.Id.Value));
    }

    [Fact]
    public void The_wake_of_a_dead_npc_is_consumed_without_waking_anyone()
    {
        var (world, ctx) = Build(1);
        NpcWakeScheduler.ScheduleWake(world, ctx, 1, 5);
        world.FindNpc(new NpcId(1))!.Die(world.CurrentDate);

        NpcWakeScheduler.PrepareWakeBatch(world, 5 * 3_600_000L);

        Assert.Equal((0, 0), (world.NpcWakeBatch.Count, world.PendingNpcWakes.Count));
    }

    [Fact]
    public void A_wake_takes_a_sequence_from_the_event_id_counter_and_no_scheduled_event()
    {
        var (world, ctx) = Build(1);
        long before = world.NextEventId;

        NpcWakeScheduler.ScheduleWake(world, ctx, 1, 5);

        Assert.Equal(
            (before + 1, 0, new PendingNpcWake(1, 5 * 3_600_000L, before)),
            (world.NextEventId, world.PendingEvents.Count, world.PendingNpcWakes.Single()));
    }

    [Fact]
    public void Pending_wakes_are_listed_one_per_npc_in_id_order()
    {
        var (world, ctx) = Build(1, 2, 3);
        NpcWakeScheduler.ScheduleWake(world, ctx, 3, 9);
        NpcWakeScheduler.ScheduleWake(world, ctx, 1, 6);
        NpcWakeScheduler.ScheduleWake(world, ctx, 2, 4);
        NpcWakeScheduler.ScheduleWake(world, ctx, 3, 8);

        Assert.Equal([(1L, 6L), (2L, 4L), (3L, 8L)], world.PendingNpcWakes.Select(w => (w.NpcId, w.TargetTick)));
    }

    [Fact]
    public void The_pending_wake_tick_is_part_of_the_canonical_hash()
    {
        var (early, earlyCtx) = Build(1);
        var (late, lateCtx) = Build(1);
        NpcWakeScheduler.ScheduleWake(early, earlyCtx, 1, 5);
        NpcWakeScheduler.ScheduleWake(late, lateCtx, 1, 6);

        Assert.NotEqual(WorldSnapshot.CanonicalHash(early), WorldSnapshot.CanonicalHash(late));
    }

    /// <summary>#525: a memória da fila acompanha quem tem despertar, não todo id já nascido: mil gerações de cem pessoas não deixam página para trás.</summary>
    [Fact]
    public void Pages_of_the_departed_are_given_back()
    {
        var queue = new NpcWakeQueue();
        var due = new List<long>();
        for (long hour = 1, id = 0, sequence = 0; hour <= 1_000; hour++)
        {
            for (int k = 0; k < 100; k++) queue.Schedule(id++, hour * WorldMillis.PerHour, sequence++);
            Assert.InRange(queue.PageCount, 1, 2);
            queue.TakeDue(hour * WorldMillis.PerHour, due);
            Assert.Equal(100, due.Count);
            Assert.Equal(0, queue.PageCount);
        }

        queue.Schedule(3, 2_000L * WorldMillis.PerHour, 200_000); // a página reaproveitada volta limpa
        Assert.Equal([new PendingNpcWake(3, 2_000L * WorldMillis.PerHour, 200_000)], queue.Snapshot());
    }
}
