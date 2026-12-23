using System.Text.Json;
using LivingWorld.Domain.Invention;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Observation;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Invention;

/// <summary>#196: a taxa de invenção com o protótipo preso à presença, na mesma corrida "ansiosa" do AD-141 (mapa de região, 6 sementes por
/// 6 anos), pareada com a regra desligada. A faixa gravada diz se uma mudança na bancada, na rotina ou no caminho parou (ou disparou)
/// a invenção.</summary>
[Trait("Category", "Scenario")]
public class PrototypeBenchRateTests(ITestOutputHelper output)
{
    private sealed record Baseline(int Issue, ulong[] Seeds, int Years, double MinInventionsPer100PersonYears, double MaxInventionsPer100PersonYears);
    private sealed record Arm(double PersonYears, InventionTally Tally, int Open)
    {
        public long Inventions => Tally.Inventions + Tally.CarryInventions;
        public long Attempts => Tally.Attempts + Tally.CarryAttempts;
        public double Rate => 100 * Inventions / PersonYears;
    }

    private static Arm Run(ulong seed, int years, bool presence)
    {
        var rules = InventionWorldTests.Eager with { PantryNeedsPresence = true, PrototypeNeedsPresence = presence };
        var (world, clock) = ScenarioRunner.Create(seed, inventionRules: rules, costWeights: ScenarioRunner.RegionalCostWeights);
        double personYears = 0;
        for (int m = 0; m < years * world.Calendar.MonthsPerYear; m++)
        {
            clock.Run(world, world.Calendar.HoursPerMonth);
            personYears += world.Npcs.Count(n => n.IsAlive) / (double)world.Calendar.MonthsPerYear;
        }
        return new Arm(personYears, world.InventionTally, world.Invention!.Prototypes?.Count ?? 0);
    }

    [Fact]
    public void With_the_maker_at_the_bench_the_village_still_invents_inside_the_recorded_band()
    {
        var b = JsonSerializer.Deserialize<Baseline>(File.ReadAllText(Path.Combine(ObservatoryFixture.RepoRoot(), "tests", "baselines", "prototype-bench.json")))!;
        var on = new Arm[b.Seeds.Length];
        var off = new Arm[b.Seeds.Length];
        Parallel.For(0, 2 * b.Seeds.Length, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, i =>
        {
            if (i % 2 == 0) on[i / 2] = Run(b.Seeds[i / 2], b.Years, true); else off[i / 2] = Run(b.Seeds[i / 2], b.Years, false);
        });
        for (int i = 0; i < on.Length; i++)
            output.WriteLine($"semente {b.Seeds[i]}: presença {on[i].Inventions} invenções / {on[i].Attempts} protótipos ({on[i].Rate:F2} por 100 pessoas-ano, {on[i].Tally.BenchHours} h de bancada, "
                + $"{on[i].Tally.BenchesAbandoned} largados, {on[i].Open} abertos, {on[i].Tally.BenchSightings} viram); prazo {off[i].Inventions} / {off[i].Attempts} ({off[i].Rate:F2})");
        double rate = 100.0 * on.Sum(a => a.Inventions) / on.Sum(a => a.PersonYears), before = 100.0 * off.Sum(a => a.Inventions) / off.Sum(a => a.PersonYears);
        output.WriteLine($"invenções por 100 pessoas-ano: presença {rate:F2}, prazo {before:F2}");

        Assert.All(off, a => Assert.Equal(0, a.Tally.BenchHours)); // controle: sem a regra, ninguém precisa ir à bancada
        Assert.All(on.Where(a => a.Inventions > 0), a => Assert.True(a.Tally.BenchHours > 0));
        Assert.InRange(rate, b.MinInventionsPer100PersonYears, b.MaxInventionsPer100PersonYears);
    }
}
