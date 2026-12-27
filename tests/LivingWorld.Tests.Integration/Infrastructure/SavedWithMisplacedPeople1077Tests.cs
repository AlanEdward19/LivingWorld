using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Behavior;
using LivingWorld.Tests.Shared.Cities;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Tests.Integration.Infrastructure;

/// <summary>#1077: o mundo gravado com a célula da planta no lugar da célula do mapa abre pelo caminho do jogo com cada um no lugar e passa da
/// virada do dia, onde ele parava. O índice de regiões segue acusando quem está fora do mapa: o reparo é na abertura, não nele.</summary>
public class SavedWithMisplacedPeople1077Tests
{
    [Fact]
    public void A_world_saved_with_people_off_the_map_opens_with_everyone_in_place_and_goes_on()
    {
        var (world, clock) = MenuWorlds.Load("vila-pequena", 2);
        // a hora antes da virada do dia, com quase todos em casa: gravado mais cedo, quem sai volta ao mapa sozinho e o controle abaixo só parava por um atrasado
        clock.Run(world, 2 * world.Calendar.HoursPerDay);
        clock.Run(world, world.Calendar.HoursPerDay - 1 - (world.CurrentDate.TotalHours % world.Calendar.HoursPerDay));
        var right = world.Npcs.Where(n => n.IsAlive && n.Interior is not null).ToDictionary(n => n.Id, n => n.CurrentLocation);
        Assert.True(right.Count > 10, $"só {right.Count} dentro de prédio");
        foreach (var npc in world.Npcs.Where(n => right.ContainsKey(n.Id))) npc.MoveTo(npc.Interior!.LocalCell, 0);
        world.Npcs.First(n => right.ContainsKey(n.Id)).MoveTo(new CellCoord(-18, 0), 0);

        var stuck = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)); // sem a abertura do jogo: para
        Assert.Throws<KeyNotFoundException>(() => clock.Run(stuck, world.Calendar.HoursPerDay));

        var opened = SaveAndOpen(world);

        Assert.All(opened.Npcs.Where(n => right.ContainsKey(n.Id)), n => Assert.Equal(right[n.Id], n.CurrentLocation));
        Assert.Empty(MisplacedPeople.Find(opened));
        Assert.Equal(WorldSnapshot.CanonicalHash(opened), WorldSnapshot.CanonicalHash(SaveAndOpen(world)));
        MenuWorlds.Load("vila-pequena", 2).Clock.Run(opened, 2 * world.Calendar.HoursPerDay);
    }

    /// <summary>Num mundo sadio ninguém é dado como fora do lugar, em nenhuma hora, e ele reabre com o mesmo hash.</summary>
    [Theory]
    [InlineData("vila-pequena", 6)]
    [InlineData("cidade-media", 4)]
    [InlineData("padrao", 6)]
    public void A_healthy_world_is_left_alone(string period, int days)
    {
        var (world, clock) = MenuWorlds.Load(period, 2);
        for (int hour = 0; hour < days * world.Calendar.HoursPerDay; hour++)
        {
            clock.Run(world, 1);
            Assert.True(MisplacedPeople.Find(world) is { Count: 0 }, $"hora {hour}: " + string.Join("; ", MisplacedPeople.Find(world)
                .Select(m => $"{m.Npc.Id} {m.Npc.CurrentAction} em {m.Npc.CurrentLocation} dentro {m.Npc.Interior} iria a {m.Cell}")));
        }
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(SaveAndOpen(world)));
    }

    private static WorldState SaveAndOpen(WorldState world)
    {
        using var context = new WorldDbContext(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite("Data Source=:memory:").Options);
        context.Database.OpenConnection();
        context.Database.Migrate();
        var runner = new PersistentWorldRunner(new SqliteWorldRepository(context), BranchId.Root, snapshotIntervalTicks: 1);
        runner.Snapshot(world, new BufferingWorldEventSink());
        return runner.LoadLatest()!;
    }
}
