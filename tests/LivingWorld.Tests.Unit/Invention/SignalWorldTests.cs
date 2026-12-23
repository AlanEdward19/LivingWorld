using System.Globalization;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Scenarios;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Invention;

/// <summary>#187 no mundo comum da região, sem nada montado à mão: os recados saem da vida das casas e a cadeia de invenções nasce deles.</summary>
[Trait("Category", "Scenario")]
[Trait("Speed", "Slow")]
public class SignalWorldTests(ITestOutputHelper output)
{
    private static WorldState Live(ulong seed, int years, SignalRules? signals)
    {
        var rules = ScenarioRunner.DefaultInventionRules with { Signals = signals };
        var (world, clock) = ScenarioRunner.Create(seed, inventionRules: rules, costWeights: ScenarioRunner.RegionalCostWeights);
        clock.Run(world, years * (long)world.Calendar.HoursPerYear);
        return world;
    }

    private static int LongestChain(WorldState world) =>
        world.Invention?.Signals?.Designs.Max(id => (int?)(DesignQuery.Of(world, id).Value?.Lineage?.Count ?? 1)) ?? 0;

    private static string Show(WorldState world)
    {
        var t = world.InventionTally;
        return string.Create(CultureInfo.InvariantCulture,
            $"vivos {world.AliveNpcIndex.Alive.Count} a pé {t.MessagesOnFoot} por peça {t.MessagesByDesign} protótipos {t.SignalAttempts} falhas {t.SignalFailures} invenções {t.SignalInventions} ensinadas {t.SignalTaught} sem oco {t.SignalNoBase} códigos {world.Invention?.Signals?.Codes.Count} cadeia {LongestChain(world)}");
    }

    /// <summary>A medida (sem asserção). Só roda com <c>LW_187_MEASURE=anos</c>, sementes em <c>LW_187_SEEDS</c>, saída em <c>LW_187_OUT</c>.</summary>
    [Fact]
    [Trait("Category", "Perf")]
    public void Measure_long_worlds()
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable("LW_187_MEASURE"), out int years)) return;
        foreach (ulong seed in (Environment.GetEnvironmentVariable("LW_187_SEEDS") ?? "1").Split(',').Select(ulong.Parse))
        {
            string line = $"semente {seed}, {years} anos: {Show(Live(seed, years, SignalRules.Default))}\n";
            output.WriteLine(line);
            if (Environment.GetEnvironmentVariable("LW_187_OUT") is { Length: > 0 } path) File.AppendAllText(path, line);
        }
    }

    /// <summary>Aceite: em mundo longo, sem nada montado, três invenções encadeadas com quem, a partir de quê e para quê; e o recado pela peça inventada corre no mundo.</summary>
    [Fact]
    public void A_long_common_world_reaches_a_traceable_chain_of_three_inventions()
    {
        var rules = ScenarioRunner.DefaultInventionRules with { Signals = SignalRules.Default };
        var (world, clock) = ScenarioRunner.Create(2, inventionRules: rules, costWeights: ScenarioRunner.RegionalCostWeights);
        for (int year = 0; year < 20 && LongestChain(world) < 3; year++) clock.Run(world, world.Calendar.HoursPerYear);
        output.WriteLine($"ano {world.CurrentDate.Year}: {Show(world)}");

        var ledger = world.Invention!;
        var chain = ledger.Signals!.Designs.Select(id => DesignQuery.Of(world, id).Value?.Lineage).Where(l => l is { Count: >= 3 }).MaxBy(l => l!.Count)!;
        Assert.Equal("signal", chain[0].Function);
        for (int i = 0; i + 1 < chain.Count; i++)
        {
            Assert.Equal(chain[i + 1].Id, chain[i].ParentId); // a partir de quê
            Assert.True(chain[i].Tick >= chain[i + 1].Tick, "quem vem depois nasce depois");
        }

        Assert.All(chain, link => Assert.InRange(link.InventorId, 0, world.NextNpcId - 1)); // quem
        Assert.True(world.InventionTally.MessagesByDesign > 0, "o recado passa a correr pela peça");
    }
}
