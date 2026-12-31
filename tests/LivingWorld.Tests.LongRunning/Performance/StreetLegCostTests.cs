using System.Diagnostics;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Tests.Shared.Performance;

namespace LivingWorld.Tests.LongRunning.Performance;

/// <summary>#197: o trecho pela rede de caminhos custa até 10 µs em média num mês frio a 5.000 pessoas, e a tabela dos marcos se refaz
/// em até 20 ms. O mês é o de verdade: os trechos que a simulação pediu, refeitos na mesma ordem com os guardados vazios.</summary>
[Trait("Category", "Timing")]
public class StreetLegCostTests
{
    private const double MaxLegMicros = 10, MaxTableMillis = 20;

    [Fact]
    public void A_cold_month_of_legs_fits_the_budget_at_a_thousand_people() => AssertBudget(ScaleScenarioFixture.PopulationSmall);

    [Fact]
    [Trait("Category", "Heavy")]
    public void A_cold_month_of_legs_fits_the_budget_at_five_thousand_people() => AssertBudget(ScaleScenarioFixture.PopulationLarge);

    private static void AssertBudget(int population)
    {
        var (world, clock) = ScaleScenarioFixture.CreateWorld(42, population);
        clock.Run(world, world.Calendar.HoursPerMonth);
        var state = StreetRoutes.StateOf(world);
        long[] asked = [.. state.Legs.Keys];
        Assert.True(asked.Length > population, $"só {asked.Length} trechos no mês");

        double leg = double.PositiveInfinity, table = double.PositiveInfinity;
        for (int round = 0; round < 5; round++) // a melhor de cinco: a máquina atrapalha para um lado só
        {
            state.LmGraph = -1;
            state.Legs.Clear();
            state.Fields.Clear();
            long start = Stopwatch.GetTimestamp();
            StreetRoutes.LandmarkTable(state);
            table = Math.Min(table, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            start = Stopwatch.GetTimestamp();
            foreach (long key in asked) StreetRoutes.LegCost(state, (int)(key >> 32), (int)(uint)key);
            leg = Math.Min(leg, Stopwatch.GetElapsedTime(start).TotalMicroseconds / asked.Length);
        }

        Assert.True(leg <= MaxLegMicros && table <= MaxTableMillis,
            $"{population} pessoas, {asked.Length} trechos: {leg:F1} µs por trecho (teto {MaxLegMicros}), tabela {table:F1} ms (teto {MaxTableMillis})");
    }
}
