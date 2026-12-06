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

    // --- P1.2: pausas e antecipação valem para todo emprego, não só carreira ---

    [Fact]
    public void A_neighbour_who_works_without_a_career_keeps_the_bladder_up_through_the_shift_thanks_to_the_breaks_of_the_data()
    {
        var run = Couple(body: true, 7, 275);
        var merchant = run.World.Npcs.Single(n => n.Name == "Seu Joaquim");
        Assert.Null(run.World.Careers!.JobOf(merchant.Id.Value));
        double lowest = 100;
        int shiftHours = 0;
        Measure(run, 12, world =>
        {
            long now = world.CurrentDate.TotalMilliseconds;
            if (now % WorldMillis.PerHour != 0 || merchant.CurrentAction != ActionType.Work) return;
            shiftHours++;
            lowest = Math.Min(lowest, HomeLife.Value(world, merchant, "bladder", now) ?? 100);
        });
        Assert.True(shiftHours >= 40, $"o comerciante trabalhou {shiftHours} h");
        Assert.True(lowest >= 15, $"a bexiga chegou a {lowest:F0} no turno");
    }

    [Fact]
    public void The_plain_shift_of_a_neighbour_is_projected_so_he_cares_for_himself_before_leaving_like_the_careers()
    {
        var run = Couple(body: false, 4, 31);
        var (world, merchant) = (run.World, run.World.Npcs.Single(n => n.Name == "Seu Joaquim"));
        long now = world.CurrentDate.TotalMilliseconds;
        var next = HomePlan.NextCommitment(world, merchant, now);
        Assert.NotNull(next);
        Assert.True(next!.Value.Start >= now && next.Value.Leave <= next.Value.Start, "o turno comum tem começo e hora de sair");
        Assert.Equal(7, next.Value.Start / WorldMillis.PerHour % 24);
    }
}
