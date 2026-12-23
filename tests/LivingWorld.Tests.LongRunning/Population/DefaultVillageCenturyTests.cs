using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.LongRunning.Population;

/// <summary>ADR-0044: a corrida compartilhada tem de ser a mesma simulação que cada teste fazia sozinho. O sink que conta trocas,
/// o braço de controle ao lado e a leitura anual não podem mudar o mundo: o hash canônico do ano 10 é igual ao de uma
/// corrida isolada, sem sink, com o relógio do próprio <c>ScenarioRunner.Create</c>.</summary>
[Trait("Category", "Century")] // 20 seeds × 100 anos: fora do gate de lote, roda no --full diário
public class DefaultVillageCenturyTests
{
    [Fact]
    [Trait("Category", "Scenario")]
    public void Shared_run_matches_an_isolated_run_of_the_same_seed_at_year_ten()
    {
        var (world, clock) = ScenarioRunner.Create(1);
        clock.Run(world, DefaultVillageCentury.GateYears * world.Calendar.HoursPerYear);

        var shared = DefaultVillageCentury.Runs[0];
        Assert.Equal(1UL, shared.Seed);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), shared.GateHash);
        Assert.Equal(world.Npcs.Count(n => n.IsAlive), shared.Alive[DefaultVillageCentury.GateYears]);
    }

    [Fact]
    public void Shared_run_covers_twenty_seeds_and_every_year_of_the_century()
    {
        Assert.Equal(Enumerable.Range(1, 20).Select(s => (ulong)s), DefaultVillageCentury.Runs.Select(r => r.Seed));
        Assert.All(DefaultVillageCentury.Runs, r => Assert.Equal(DefaultVillageCentury.CenturyYears + 1, r.Alive.Length));
    }

    /// <summary>#167: no frio morre mais gente que no calor, por qualquer causa (diferença pareada por seed, 95%), e a vila não paga com fome.</summary>
    [Fact]
    public void More_people_die_in_winter_than_in_summer_and_almost_nobody_starves()
    {
        var runs = DefaultVillageCentury.Runs;
        double[] more = runs.Select(r => (double)(r.DeathsByMonth![11] + r.DeathsByMonth[0] + r.DeathsByMonth[1] - r.DeathsByMonth[5] - r.DeathsByMonth[6] - r.DeathsByMonth[7])).ToArray();
        double mean = more.Average(), sd = Math.Sqrt(more.Sum(x => (x - mean) * (x - mean)) / (more.Length - 1));
        long personYears = runs.Sum(r => r.Alive.Sum(a => (long)a));
        string all = $"mortes por mês {string.Join(" ", Enumerable.Range(0, 12).Select(m => runs.Sum(r => r.DeathsByMonth![m])))}; fome {runs.Sum(r => r.Starved)} em {personYears} pessoas-ano";
        Assert.True(mean - 1.73 * sd / Math.Sqrt(more.Length) > 0, all);
        Assert.All(runs, r => Assert.True(r.Alive.Min() > 0, all)); // nenhuma vila some
        Assert.True(runs.Sum(r => r.Starved) < personYears / 1000.0, all); // menos de uma morte de fome por mil pessoas-ano
    }
}
