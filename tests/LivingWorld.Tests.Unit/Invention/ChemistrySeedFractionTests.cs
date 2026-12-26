using System.Text.Json.Nodes;
using LivingWorld.Domain.Invention;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Observation;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Invention;

/// <summary>#177: com a química ligada, parte das sementes do cenário padrão inventa algum preparado, numa fração registrada em
/// <c>tests/baselines/chemistry-invention.json</c> e falseável dos dois lados (se toda semente inventar, ou nenhuma, o teste cai). São 120 sementes, com a mesma
/// proporção de quando eram 20 (de 10% a 50%): em 20, a parte medida, perto de 1 em 8, dava 0 ou 1 vila por acaso. Roda na suíte <c>chemistry</c> do verify.sh.</summary>
[Trait("Category", "Scenario")]
[Trait("Baseline", "ChemistrySeeds")]
public class ChemistrySeedFractionTests(ITestOutputHelper output)
{
    [Fact]
    public void Part_of_the_seeds_invents_a_preparation_within_the_recorded_band()
    {
        var baseline = JsonNode.Parse(File.ReadAllText(Path.Combine(ObservatoryFixture.RepoRoot(), "tests", "baselines", "chemistry-invention.json")))!;
        int seeds = baseline["Seeds"]!.GetValue<int>(), years = baseline["Years"]!.GetValue<int>();
        ulong first = baseline["FirstSeed"]!.GetValue<ulong>();
        var rules = ScenarioRunner.DefaultInventionRules with { Chemistry = new ChemistryRules() };
        var firstYear = new int?[seeds];
        Parallel.For(0, seeds, i =>
        {
            var (world, clock) = ScenarioRunner.Create(first + (ulong)i, inventionRules: rules);
            for (int year = 1; year <= years && firstYear[i] is null; year++)
            {
                clock.Run(world, world.Calendar.HoursPerYear);
                if (world.InventionTally.Chemistry.Inventions > 0) firstYear[i] = year;
            }
        });
        int inventing = firstYear.Count(y => y is not null);
        output.WriteLine($"{inventing} de {seeds} sementes em {years} anos; ano do primeiro preparado: {string.Join(' ', firstYear.Select(y => y?.ToString() ?? "-"))}");
        Assert.InRange(inventing, baseline["MinSeedsThatInvent"]!.GetValue<int>(), baseline["MaxSeedsThatInvent"]!.GetValue<int>());
    }
}
