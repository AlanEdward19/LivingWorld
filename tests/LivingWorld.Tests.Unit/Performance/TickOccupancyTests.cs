using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Performance;

/// <summary>#147: as células ocupadas lidas do índice respondem como o conjunto refeito a cada tick, também quando a mudança vem de fora da decisão.</summary>
public class TickOccupancyTests
{
    [Fact]
    public void It_answers_like_the_set_rebuilt_every_tick()
    {
        var (world, clock) = MenuWorlds.Load("vila-pequena", 3);
        clock.Run(world, 12);
        var people = world.AliveNpcIndex.Alive.OrderBy(n => n.Id.Value).ToList();
        var fast = new TickOccupancy();
        for (int tick = 0; tick < 3; tick++)
        {
            var slow = new HashSet<CellCoord>(people.Select(n => n.CurrentLocation));
            fast.Begin(world.AliveNpcIndex);
            for (int i = 0; i < 400; i++)
            {
                var npc = people[i * 7 % people.Count];
                var from = npc.CurrentLocation;
                // vizinhos, a célula de outra pessoa ou ficar onde está
                var to = (i % 3) switch { 0 => new CellCoord(from.X + 1, from.Y), 1 => people[i * 5 % people.Count].CurrentLocation, _ => from };
                if (i % 4 == 0) npc.MoveTo(to, world.CurrentDate.TotalHours); // por fora da decisão: a foto do tick não muda
                else
                {
                    slow.Remove(from);
                    fast.Remove(from);
                    npc.MoveTo(to, world.CurrentDate.TotalHours);
                    slow.Add(to);
                    fast.Add(to);
                }
                foreach (var cell in new[] { from, to, new CellCoord(to.X, to.Y + 1), people[i % people.Count].CurrentLocation })
                    Assert.Equal(slow.Contains(cell), fast.Contains(cell));
            }
            fast.End();
        }
        Assert.Null(world.AliveNpcIndex.OccupancyLog);
    }
}
