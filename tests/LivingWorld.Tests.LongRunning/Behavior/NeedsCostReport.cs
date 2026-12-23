using System.Diagnostics;
using LivingWorld.Domain.Behavior;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared.Performance;
using Xunit.Abstractions;

namespace LivingWorld.Tests.LongRunning.Behavior;

/// <summary>#147: o custo do catálogo no mundo de escala, sem o ruído da máquina: os dois braços andam lado a lado no mesmo processo, cada tick vale o menor
/// tempo entre as repetições (o mundo é o mesmo em todas) e a soma dos mínimos é o custo.</summary>
[Trait("Category", "Report")] // sem asserção: fora do gate
[Collection("performance")]
public class NeedsCostReport(ITestOutputHelper output)
{
    [Fact]
    public void Needs_cost_report()
    {
        int repeats = int.Parse(Environment.GetEnvironmentVariable("LW_NEEDS_REPEATS") ?? "5");
        const int ticks = 720;
        var best = new[] { Fill(ticks), Fill(ticks) };
        var allocated = new long[2];
        for (int r = 0; r < repeats; r++)
        {
            var worlds = new[] { Create(false), Create(true) };
            for (int t = 0; t < ticks; t++)
                for (int k = 0; k < 2; k++)
                {
                    int arm = (t + r + k) % 2;
                    long bytes = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
                    worlds[arm].Clock.Tick(worlds[arm].World);
                    best[arm][t] = Math.Min(best[arm][t], Stopwatch.GetTimestamp() - start);
                    if (r == 0) allocated[arm] += GC.GetAllocatedBytesForCurrentThread() - bytes;
                }
        }
        double Micros(int arm) => best[arm].Sum() * 1e6 / Stopwatch.Frequency / ticks / 1000;
        string line = $"off {Micros(0):F4} µs/NPC-tick {allocated[0] / ticks} B/tick | on {Micros(1):F4} µs/NPC-tick {allocated[1] / ticks} B/tick | "
            + $"tempo {Micros(1) / Micros(0):P1} alocação {(double)allocated[1] / allocated[0]:P1}";
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("LW_MEASURE_OUT") is { Length: > 0 } path) File.WriteAllText(path, line + "\n");
    }

    private static long[] Fill(int n)
    {
        var values = new long[n];
        Array.Fill(values, long.MaxValue);
        return values;
    }

    private static (WorldState World, WorldClock Clock) Create(bool needs) => ScaleScenarioFixture.CreateWorld(42, 1000, needsRules: needs ? Rules() : ScenarioRunner.DefaultNeedsRules);

    /// <summary><c>LW_NEEDS_STRIP</c> tira uma parte do catálogo (<c>mood</c>, <c>places</c>, <c>actions</c>, <c>variety</c>, <c>state</c>), para achar de onde vem o custo.</summary>
    private static NeedsRules Rules()
    {
        var rules = DefaultNeeds.ApplyTo(ScenarioRunner.DefaultNeedsRules);
        string[] strip = (Environment.GetEnvironmentVariable("LW_NEEDS_STRIP") ?? "").Split(',');
        return rules with
        {
            Catalog = rules.Catalog! with
            {
                Needs = rules.Catalog!.Needs.Select(n => n with
                {
                    Mood = strip.Contains("mood") ? null : n.Mood,
                    Places = strip.Contains("places") ? null : n.Places,
                    Actions = strip.Contains("actions") ? null : n.Actions,
                    Variety = strip.Contains("variety") ? 0 : n.Variety,
                    SatisfiedBy = strip.Contains("state") ? n.SatisfiedBy.Where(s => s.State is null).ToArray() : n.SatisfiedBy,
                }).ToArray(),
            },
        };
    }
}
