using System.Text.Json.Nodes;
using LivingWorld.Domain.Invention;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Observation;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Invention;

/// <summary>#177: com a química ligada, parte das sementes do cenário padrão inventa algum preparado, numa fração registrada em
/// <c>tests/baselines/chemistry-invention.json</c> e falseável dos dois lados (se toda semente inventar, ou nenhuma, o teste cai). São 120 sementes: em 20,
/// a parte medida dava 0 ou 1 vila por acaso. #1339: a faixa sai de 480 vilas de 12 anos, metade da main (23 de 240, 9,6%) e metade daqui (19 de 240, 7,9%): com
/// a taxa junta de 8,7%, 120 sementes dão de 4 a 19 em 99% das vezes. O piso de 12 estava acima da taxa das duas. Roda na suíte <c>chemistry</c> do verify.sh.</summary>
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
