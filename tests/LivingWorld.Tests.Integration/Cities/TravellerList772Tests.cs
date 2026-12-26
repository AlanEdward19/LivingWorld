using LivingWorld.Domain.Behavior;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Integration.Cities;

/// <summary>#772 (custo): a lista pronta de quem viaja, que o passo fino percorre a cada tick, é sempre a dos vivos em viagem, em ordem de id.</summary>
public class TravellerList772Tests
{
    [Fact]
    public void The_ready_list_of_travellers_is_always_who_is_travelling()
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 4242);
        clock.Run(world, 24);
        while (world.CurrentDate.Hour != 7) clock.Run(world, 1);
        int changes = 0;
        long[] before = [];
        void Check(string when)
        {
            long[] listed = [.. world.AliveNpcIndex.Travellers().Select(n => n.Id.Value)];
            Assert.True(listed.SequenceEqual(world.AliveNpcIndex.Alive.Where(n => n.CurrentAction == ActionType.Travel).Select(n => n.Id.Value)), when);
            if (!listed.SequenceEqual(before)) changes++;
            before = listed;
        }

        for (int tick = 0; tick < 2 * 1800; tick++)
        {
            clock.Run(world, 1, 2000);
            Check($"tick {tick}");
        }

        Assert.True(changes > 40, $"só {changes} saídas e chegadas"); // sem gente saindo e chegando a lista não prova nada
        var dead = world.AliveNpcIndex.Alive.First(n => n.CurrentAction != ActionType.Travel);
        dead.SetCurrentActionAtMs(ActionType.Travel, world.CurrentDate.TotalMilliseconds);
        Check("saiu");
        dead.Die(world.CurrentDate);
        world.AliveNpcIndex.OnDied(dead);
        Check("morreu no caminho");
        Assert.DoesNotContain(dead, world.AliveNpcIndex.Travellers());
        clock.Run(world, 1); // de hora em hora o acompanhamento se desliga; na volta ao passo fino a lista é refeita
        clock.Run(world, 1, 2000);
        Check("de volta ao passo fino");
    }
}
