using System.Diagnostics;
using LivingWorld.Domain.Population.Trades;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Performance;

namespace LivingWorld.Tests.LongRunning.Performance;

/// <summary>Custo de um bloco opcional sem o ruído de comparar processos (#96): dois mundos da mesma seed no mesmo processo, um com o bloco, um sem,
/// avançam um dia cada, alternando quem vai primeiro. Cada dia dá uma razão; a mediana dos dias é a resposta e os pares do mesmo braço contra
/// ele mesmo (<c>controle</c>) dizem o quanto ela pode errar. Só roda com <c>LW_MEASURE_PAIR</c>=<c>trades</c> ou <c>names</c>; grava em <c>LW_MEASURE_OUT</c>.</summary>
[Trait("Category", "Scenario")]
[Trait("Category", "Measure")]
[Trait("Category", "Report")]
public class PairedMeasureHarness
{
    private const int Days = 60, WarmupDays = 10;

    private static readonly Dictionary<string, Action<WorldState>> Blocks = new()
    {
        ["trades"] = world => world.UseTrades(null, new EmergentTradeRules()),
        ["names"] = world => // #61: nomes por cultura, limiar de novidade e linhagens
        {
            world.UseEmergentNames(new LivingWorld.Domain.Naming.EmergentNameRules(), new LivingWorld.Domain.Invention.NoveltyRules());
            world.UseLineages(new LivingWorld.Domain.Population.Lineages.LineageRules());
        },
    };

    [Fact]
    public void Measure()
    {
        if (Environment.GetEnvironmentVariable("LW_MEASURE_PAIR") is not { Length: > 0 } name) return;
        int people = int.TryParse(Environment.GetEnvironmentVariable("LW_MEASURE_POP"), out int pop) ? pop : 1000;
        var lines = new List<string>();
        for (int pair = 0; pair < 8; pair++)
        {
            lines.Add($"{name} {Ratio(Blocks[name], people, (ulong)(42 + pair), flip: pair % 2 == 1)}");
            lines.Add($"controle {Ratio(_ => { }, people, (ulong)(42 + pair), flip: pair % 2 == 1)}");
        }
        File.WriteAllLines(Environment.GetEnvironmentVariable("LW_MEASURE_OUT") ?? "pair.txt", lines);
    }

    private static string Ratio(Action<WorldState> block, int people, ulong seed, bool flip)
    {
        var plain = ScaleScenarioFixture.CreateWorld(seed, people);
        var with = ScaleScenarioFixture.CreateWorld(seed, people);
        block(with.World);
        var ratios = new List<double>();
        double timeOff = 0, timeOn = 0, bytesOff = 0, bytesOn = 0;
        for (int day = 0; day < WarmupDays + Days; day++)
        {
            bool onFirst = (day % 2 == 1) ^ flip;
            var a = Day(onFirst ? with : plain);
            var b = Day(onFirst ? plain : with);
            var (on, off) = onFirst ? (a, b) : (b, a);
            if (day < WarmupDays) continue;
            ratios.Add(on.Micros / off.Micros);
            (timeOn, timeOff, bytesOn, bytesOff) = (timeOn + on.Micros, timeOff + off.Micros, bytesOn + on.Bytes, bytesOff + off.Bytes);
        }
        ratios.Sort();
        return FormattableString.Invariant($"seed={seed} dias={Days} mediana={(ratios[Days / 2] + ratios[Days / 2 - 1]) / 2:F4} soma={timeOn / timeOff:F4} aloc={bytesOn / bytesOff:F4} us/npc-tick={timeOff / (Days * 24.0):F3}");
    }

    /// <summary>Um dia do mundo: microssegundos e bytes por pessoa viva (os mundos podem divergir).</summary>
    private static (double Micros, double Bytes) Day((WorldState World, WorldClock Clock) arm)
    {
        int alive = Math.Max(1, arm.World.AliveNpcIndex.Alive.Count);
        long bytes = GC.GetTotalAllocatedBytes();
        long start = Stopwatch.GetTimestamp();
        arm.Clock.Run(arm.World, arm.World.Calendar.HoursPerDay);
        return (Stopwatch.GetElapsedTime(start).TotalMicroseconds / alive, (GC.GetTotalAllocatedBytes() - bytes) / (double)alive);
    }
}
