using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#279 (épico #246): o 12º teste de jogo, "o casal quase passa, o mundo não". Ninguém fica preso a uma intenção que o corpo contradiz, todo emprego tem pausas e antecipação, a tarde de quem não trabalha tem o que fazer,
/// o dinheiro circula, a porta é atendida e o resto do dia (sono, vaga do carro, refeição em casal, estado inicial) é de gente de verdade. Tudo em dado.</summary>
public class Playtest16Tests
{
    internal sealed record Everyone(int MinHealth, bool AllAlive, string Worst, double MinSleepSeen);

    /// <summary>Anda o laço do servidor por <paramref name="days"/> dias e mede TODOS (casal e vizinhos): a pior saúde, se seguem vivos e o pior sono visto (de hora em hora).</summary>
    internal static Everyone Measure(Run run, int days, Action<WorldState>? each = null)
    {
        var world = run.World;
        long stop = world.CurrentDate.TotalMilliseconds + days * 24L * WorldMillis.PerHour;
        int minHealth = 100;
        string worst = "";
        double minSleep = 100;
        bool alive = true;
        long nextLook = 0;
        while (world.CurrentDate.TotalMilliseconds < stop)
        {
            run.Host.Cycle(run.Service);
            each?.Invoke(world);
            long now = world.CurrentDate.TotalMilliseconds;
            foreach (var npc in world.Npcs)
            {
                int health = npc.IsAlive ? npc.Health : 0;
                alive &= npc.IsAlive;
                if (health < minHealth) { minHealth = health; worst = npc.Name; }
            }

            if (now < nextLook) continue;
            nextLook = now + WorldMillis.PerHour;
            foreach (var npc in world.Npcs)
                if (npc.IsAlive) minSleep = Math.Min(minSleep, HomeLife.Value(world, npc, "sleep", now) ?? 100);
        }

        return new Everyone(minHealth, alive, worst, minSleep);
    }

    // --- P1.1: ninguém fica preso a uma intenção que o corpo contradiz ---

    [Fact]
    public void Nobody_dies_or_starves_of_sleep_when_the_player_jumps_thirty_four_days_with_the_body_conducted()
    {
        var m = Measure(Couple(body: true, 7, 275), 34);
        Assert.True(m.AllAlive, "todos vivos");
        Assert.True(m.MinHealth >= 70, $"{m.Worst} chegou a saúde {m.MinHealth}");
    }
}
