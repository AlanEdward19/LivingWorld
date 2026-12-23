using System.Text.Json;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Performance;

/// <summary>#153: o que a decisão refazia a cada hora com a posição de todos os vivos (a ocupação do chão e a visão do mercado) sai do índice por célula. Cada resposta é
/// comparada com a varredura que substitui, depois de gente andar, nascer e morrer.</summary>
public class TickView153Tests
{
    private static HashSet<CellCoord> Everyone(WorldState world) => world.Npcs.Where(n => n.IsAlive).Select(n => n.CurrentLocation).ToHashSet();

    [Fact]
    public void The_marked_occupancy_is_the_one_a_scan_saw_even_after_people_move_and_die()
    {
        var (world, clock) = ScenarioRunner.Create(7);
        clock.Run(world, 60 * 24);
        var mark = world.AliveNpcIndex.MarketMark;
        world.AliveNpcIndex.Mark(mark);
        var before = Everyone(world);

        var people = world.Npcs.Where(n => n.IsAlive).ToList();
        for (int i = 0; i < people.Count; i++)
        {
            if (i % 11 == 0) people[i].Die(world.CurrentDate);
            else if (i % 3 != 0) people[i].MoveTo(new CellCoord(i % world.Map.Width, i * 7 % world.Map.Height), world.CurrentDate.TotalHours);
        }

        Assert.NotEqual(before.Count, before.Intersect(Everyone(world)).Count());
        for (int y = 0; y < world.Map.Height; y++)
            for (int x = 0; x < world.Map.Width; x++)
                Assert.Equal(before.Contains(new CellCoord(x, y)), world.AliveNpcIndex.OccupiedAt(mark, new CellCoord(x, y)));
    }

    [Fact]
    public void The_ground_of_a_tick_answers_like_the_set_it_replaced()
    {
        var (world, clock) = ScenarioRunner.Create(7);
        clock.Run(world, 30 * 24);
        var ground = new GroundOccupancy();
        ground.Restart(world.AliveNpcIndex);
        var set = Everyone(world);

        // a célula de onde alguém saiu conta como livre, com ou sem mais gente nela, como no conjunto de antes
        foreach (var npc in world.Npcs.Where(n => n.IsAlive).Take(25).ToList())
        {
            var to = new CellCoord((int)(npc.Id.Value * 5 % world.Map.Width), (int)(npc.Id.Value * 3 % world.Map.Height));
            set.Remove(npc.CurrentLocation);
            ground.Remove(npc.CurrentLocation);
            npc.MoveTo(to, world.CurrentDate.TotalHours);
            set.Add(to);
            ground.Add(to);
        }

        for (int y = 0; y < world.Map.Height; y++)
            for (int x = 0; x < world.Map.Width; x++)
                Assert.Equal(set.Contains(new CellCoord(x, y)), ground.Contains(new CellCoord(x, y)));
    }

    /// <summary>No passo fino, a pose de um viajante monta outra visão do mercado no meio da decisão: o chão dela continua o do começo do tick, com quem morreu e quem saiu depois dele.</summary>
    [Fact]
    public void A_traveller_seen_in_the_middle_of_the_decision_does_not_move_the_ground_of_the_tick()
    {
        var (world, clock) = ScenarioRunner.Create(7);
        clock.Run(world, 30 * 24);
        for (int i = 0; i < 2000 && !(world.FineTime && world.Npcs.Any(n => n.IsAlive && n.CurrentAction == ActionType.Travel)); i++) clock.Tick(world, 60_000);
        var traveller = world.Npcs.First(n => n.IsAlive && n.CurrentAction == ActionType.Travel);
        var cells = world.Npcs.Where(n => n.IsAlive).GroupBy(n => n.CurrentLocation).Where(g => !g.Contains(traveller)).OrderBy(g => g.Count()).Take(2).Select(g => g.ToList()).ToList();
        Assert.True(world.FineTime);
        Assert.Equal(2, cells.Count);
        var ground = new GroundOccupancy();
        ground.Restart(world.AliveNpcIndex);
        var atStart = Everyone(world);
        var (dead, left) = (cells[0][0].CurrentLocation, cells[1][0].CurrentLocation);

        var empty = Cells(world).First(c => !atStart.Contains(c));
        foreach (var npc in cells[0]) npc.Die(world.CurrentDate); // a célula fica vazia: morreram neste tick
        foreach (var npc in cells[1]) npc.MoveTo(empty, world.CurrentDate.TotalHours);
        TravelPose.CellAt(world, traveller, world.CurrentDate.TotalMilliseconds);

        Assert.True(ground.Contains(dead));
        Assert.True(ground.Contains(left));
        foreach (var cell in Cells(world)) Assert.Equal(atStart.Contains(cell), ground.Contains(cell));
    }

    [Fact]
    public void The_market_view_still_covers_only_where_someone_was_when_the_hour_began()
    {
        var (world, clock) = ScenarioRunner.Create(7);
        clock.Run(world, 30 * 24);
        var index = MarketIndex.BuildForTick(world);
        var origins = Everyone(world).Concat(world.Workplaces.Select(w => w.Location)).ToHashSet();
        var npc = world.Npcs.First(n => n.IsAlive);
        var empty = Cells(world).First(c => !origins.Contains(c));
        npc.MoveTo(empty, world.CurrentDate.TotalHours);

        Assert.Null(index.NearestTo(empty)); // chegou depois de a hora começar
        Assert.NotNull(index.NearestFrom(empty));
        foreach (var origin in origins) Assert.Equal(index.NearestFrom(origin)?.Id, index.NearestTo(origin)?.Id);
        foreach (var cell in Cells(world).Where((_, i) => i % 5 == 0).Concat(origins))
            Assert.Equal(origins.Contains(cell) && index.NearestFrom(cell)?.Location == cell, index.IsMarketAt(cell));
        Assert.Contains(origins, index.IsMarketAt);
    }

    [Fact]
    public void A_skill_gain_gives_the_same_values_order_and_json_as_a_dictionary_copy()
    {
        var set = SkillSet.Empty;
        var reference = new Dictionary<int, double>();
        for (int step = 0; step < 400; step++)
        {
            int skill = step * 37 % 11 + 1;
            double delta = (step % 7 - 1) * 0.9;
            reference[skill] = Math.Clamp(reference.GetValueOrDefault(skill) + delta, 0, 10);
            var before = set;
            string kept = JsonSerializer.Serialize(before);
            set = step % 2 == 0 ? set.WithGain(new SkillType(skill), delta, 10) : set.WithGains([(new SkillType(skill), delta)], 10);
            Assert.Equal(kept, JsonSerializer.Serialize(before)); // o conjunto de antes não muda
        }

        Assert.Equal(reference.ToArray(), set.Values.ToArray());
        Assert.Equal(JsonSerializer.Serialize(new SkillSet(reference)), JsonSerializer.Serialize(set));
        Assert.Equal(0, set.Get(new SkillType(99)));
        Assert.False(set.Values.TryGetValue(99, out _));
        Assert.Throws<KeyNotFoundException>(() => set.Values[99]);
    }

    /// <summary>O ganho de todo dia, numa habilidade que a pessoa já tem, copia os valores e mais nada (o dicionário por ganho passava de 300 bytes).</summary>
    [Fact]
    public void A_daily_skill_gain_does_not_copy_a_dictionary()
    {
        var set = new SkillSet(Enumerable.Range(1, 5).ToDictionary(i => i, i => (double)i)).WithGain(new SkillType(1), 0.1, 10);
        set.WithGain(new SkillType(2), 0.1, 10);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) set = set.WithGain(new SkillType(3), 0.001, 10);

        Assert.InRange((GC.GetAllocatedBytesForCurrentThread() - before) / 100, 1, 160);
    }

    private static IEnumerable<CellCoord> Cells(WorldState world) =>
        from y in Enumerable.Range(0, world.Map.Height) from x in Enumerable.Range(0, world.Map.Width) select new CellCoord(x, y);
}
