using System.Globalization;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Observation;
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

    private sealed class Deaths : IWorldEventSink
    {
        public int Births, All, Hunger, Thirst;
        public void Record(WorldEvent evt)
        {
            if (evt.Kind == WorldEventKind.Birth && evt.SourceSystem == YearEventTally.BirthSource) Births++;
            if (evt.SourceSystem != YearEventTally.DeathSource) return; // o sistema que decidiu a morte também a registra: conta uma vez
            if (evt.Kind is WorldEventKind.Death or WorldEventKind.Starvation or WorldEventKind.Dehydration or WorldEventKind.Exhaustion or WorldEventKind.Disease
                or WorldEventKind.MaternalDeath or WorldEventKind.Accident or WorldEventKind.OldAge or WorldEventKind.Homicide or WorldEventKind.Executed) All++;
            if (evt.Kind == WorldEventKind.Starvation) Hunger++;
            if (evt.Kind == WorldEventKind.Dehydration) Thirst++;
        }
    }

    /// <summary>A medida (sem asserção): a mesma semente com o bloco e sem ele, no mapa de região (na vila todos moram a menos de
    /// <c>ContactM</c> e o bloco não age). Só roda com <c>LW_187_MEASURE=anos</c>, sementes em <c>LW_187_SEEDS</c>, saída em <c>LW_187_OUT</c>.</summary>
    [Fact]
    [Trait("Category", "Perf")]
    public void Measure_long_worlds()
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable("LW_187_MEASURE"), out int years)) return;
        foreach (ulong seed in (Environment.GetEnvironmentVariable("LW_187_SEEDS") ?? "1").Split(',').Select(ulong.Parse))
            foreach (var signals in new[] { SignalRules.Default, null })
            {
                var (world, clock) = ScenarioRunner.Create(seed, costWeights: ScenarioRunner.RegionalCostWeights,
                    inventionRules: ScenarioRunner.DefaultInventionRules with { Signals = signals });
                var deaths = new Deaths();
                clock = new WorldClock(clock.Systems, clock.MaxIterationsPerTick, deaths);
                double personYears = 0;
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int m = 0; m < years * world.Calendar.MonthsPerYear; m++)
                {
                    clock.Run(world, world.Calendar.HoursPerMonth);
                    personYears += world.AliveNpcIndex.Alive.Count / (double)world.Calendar.MonthsPerYear;
                }
                long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                string line = string.Create(CultureInfo.InvariantCulture, $"medida seed={seed} sinais={(signals is null ? 0 : 1)} pa={personYears:F1} pop={world.AliveNpcIndex.Alive.Count} "
                    + $"nasc={deaths.Births} mortes={deaths.All} fome={deaths.Hunger} sede={deaths.Thirst} bytes_pessoa_hora={bytes / (personYears * world.Calendar.HoursPerYear):F2} | {Show(world)}\n");
                output.WriteLine(line);
                if (Environment.GetEnvironmentVariable("LW_187_OUT") is { Length: > 0 } path) File.AppendAllText(path, line);
            }
    }

    /// <summary>Aceite: em mundo longo, sem nada montado, três invenções encadeadas com quem, a partir de quê e para quê; e o recado pela peça
    /// inventada corre no mundo. Conjunto fixo de sementes, e não uma só: quem inventa e em que ano é da vida de cada mundo.</summary>
    [Fact]
    public void Common_worlds_reach_a_traceable_chain_of_three_inventions()
    {
        const int Seeds = 20, Years = 20, MinWithChain = 3, MinWithPiece = 3; // medido em 1..20: 6 com a cadeia, 6 com recado pela peça
        var worlds = new WorldState[Seeds];
        Parallel.For(0, Seeds, i => worlds[i] = Live((ulong)i + 1, Years, SignalRules.Default));
        for (int i = 0; i < Seeds; i++) output.WriteLine($"seed {i + 1}: {Show(worlds[i])}");

        var chains = worlds.SelectMany(w => w.Invention?.Signals?.Designs.Select(id => (World: w, Links: DesignQuery.Of(w, id).Value?.Lineage)) ?? [])
            .Where(c => c.Links is { Count: >= 3 }).ToList();
        Assert.InRange(chains.Select(c => c.World).Distinct().Count(), MinWithChain, Seeds - 1);
        foreach (var (world, chain) in chains)
        {
            Assert.Equal("signal", chain![0].Function); // para quê
            for (int i = 0; i + 1 < chain.Count; i++)
            {
                Assert.Equal(chain[i + 1].Id, chain[i].ParentId); // a partir de quê
                Assert.True(chain[i].Tick >= chain[i + 1].Tick, "quem vem depois nasce depois");
            }

            Assert.All(chain, link => Assert.InRange(link.InventorId, 0, world.NextNpcId - 1)); // quem
        }

        Assert.True(worlds.Count(w => w.InventionTally.MessagesByDesign > 0) >= MinWithPiece, "o recado passa a correr pela peça");
    }
}
