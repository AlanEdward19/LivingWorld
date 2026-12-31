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
        var (world, clock) = ScenarioRunner.Create(1, familyRules: ScenarioRunner.LateMarriageFamilyRules);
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

    /// <summary>#167: no frio morre mais gente que no calor, por qualquer causa, e adoece mais do que o frio favorece (diferença pareada por seed, 95%), e a vila não paga
    /// com fome.</summary>
    [Fact]
    public void Winter_kills_and_sickens_more_than_summer_and_almost_nobody_starves()
    {
        var runs = DefaultVillageCentury.Runs;
        long personYears = runs.Sum(r => r.Alive.Sum(a => (long)a));
        string all = $"mortes por mês {ByMonth(r => r.DeathsByMonth!)}; doentes do frio por mês {ByMonth(r => r.SickByMonth!)}; fome {runs.Sum(r => r.Mind.Starved)} em {personYears} pessoas-ano";
        Assert.True(Surplus(r => r.DeathsByMonth!) > 0, all);
        Assert.True(Surplus(r => r.SickByMonth!) > 0, all);
        Assert.All(runs, r => Assert.True(r.Alive.Min() > 0, all)); // nenhuma vila some
        Assert.True(runs.Sum(r => r.Mind.Starved) < personYears / 1000.0, all); // menos de uma morte de fome por mil pessoas-ano

        string ByMonth(Func<DefaultVillageCentury.Run, int[]> of) => string.Join(" ", Enumerable.Range(0, 12).Select(m => runs.Sum(r => of(r)[m])));
        // o piso do intervalo de 95% de (dezembro a fevereiro) − (junho a agosto), por seed
        double Surplus(Func<DefaultVillageCentury.Run, int[]> of)
        {
            double[] more = runs.Select(of).Select(m => (double)(m[11] + m[0] + m[1] - m[5] - m[6] - m[7])).ToArray();
            double mean = more.Average(), sd = Math.Sqrt(more.Sum(x => (x - mean) * (x - mean)) / (more.Length - 1));
            return mean - 1.73 * sd / Math.Sqrt(more.Length);
        }
    }
}
