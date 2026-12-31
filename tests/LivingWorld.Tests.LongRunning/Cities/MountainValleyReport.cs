using System.Globalization;
using LivingWorld.Tests.Shared.Performance;

namespace LivingWorld.Tests.LongRunning.Cities;

/// <summary>#308: o "Vale da serra" com e sem relevo, semente a semente, sem asserção: população, mortes e fome por anos, e o custo de 30 dias
/// (tempo, alocação e os sistemas que mais mudam de alocação). <c>LW_MOUNTAIN_OUT=arquivo bash scripts/test.sh --project longrunning --filter
/// MountainValleyReport</c>; <c>LW_MOUNTAIN_SEEDS</c> (9,1,2,3,4,5) e <c>LW_MOUNTAIN_YEARS</c> (20; 0 = só o custo).</summary>
[Trait("Category", "Report")]
public class MountainValleyReport
{
    private const int CostTicks = 720;

    [Fact]
    public void MountainValleyReport_writes_the_table()
    {
        if (Environment.GetEnvironmentVariable("LW_MOUNTAIN_OUT") is not { Length: > 0 } path) return;
        var seeds = (Environment.GetEnvironmentVariable("LW_MOUNTAIN_SEEDS") ?? "9,1,2,3,4,5").Split(',').Select(ulong.Parse).ToArray();
        int years = int.TryParse(Environment.GetEnvironmentVariable("LW_MOUNTAIN_YEARS"), out int y) ? y : 20;
        var inv = CultureInfo.InvariantCulture;
        using var output = new StreamWriter(path) { AutoFlush = true };
        output.WriteLine("custo de 30 dias: semente; tempo com ÷ sem; bytes por NPC-tick com, sem e razão; sistemas (diferença em bytes por NPC-tick)");
        double timeSum = 0, allocSum = 0;
        foreach (ulong seed in seeds)
        {
            var with = Cost(seed, true);
            var without = Cost(seed, false);
            double time = with.MicrosPerAliveNpcTick / without.MicrosPerAliveNpcTick, alloc = with.BytesPerAliveNpcTick / without.BytesPerAliveNpcTick;
            timeSum += time;
            allocSum += alloc;
            var before = without.Systems.ToDictionary(s => s.Name, s => (double)s.AllocatedBytes / without.AliveNpcTicks);
            var changed = with.Systems.Select(s => (s.Name, Delta: (double)s.AllocatedBytes / with.AliveNpcTicks - before.GetValueOrDefault(s.Name)))
                .OrderByDescending(s => Math.Abs(s.Delta)).Take(6).Select(s => string.Create(inv, $"{s.Name} {s.Delta:+0.0;-0.0}"));
            output.WriteLine(string.Create(inv, $"{seed}; {time:F3}; {with.BytesPerAliveNpcTick:F1}; {without.BytesPerAliveNpcTick:F1}; {alloc:F3}; {string.Join(", ", changed)}"));
        }
        output.WriteLine(string.Create(inv, $"média; {timeSum / seeds.Length:F3}; ; ; {allocSum / seeds.Length:F3}"));
        if (years == 0) return;
        output.WriteLine($"{years} anos: semente; relevo; população no começo e no fim; pessoas-ano; mortes (por mil pessoas-ano); de fome (por mil); de sede; fome média (100 = saciado); parte do tempo com fome; minas");
        var runs = seeds.SelectMany(seed => new[] { (seed, relief: true), (seed, relief: false) }).AsParallel().AsOrdered().WithDegreeOfParallelism(4)
            .Select(r => (r.seed, r.relief, o: MountainValley.Live(r.seed, r.relief, years))).ToList();
        foreach (var (seed, relief, o) in runs)
            output.WriteLine(string.Create(inv, $"{seed}; {(relief ? "com" : "sem")}; {o.Start} -> {o.End}; {o.PersonYears:F0}; {o.Deaths} ({o.DeathsPerThousand:F1}); {o.Starved} ({o.StarvedPerThousand:F2}); {o.Dehydrated}; {o.MeanHunger:F1}; {o.HungryShare:P2}; {o.Mines}"));
    }

    /// <summary>O melhor tempo de três rodadas do mesmo mundo; a alocação é a mesma em todas.</summary>
    private static SystemProfiler.Report Cost(ulong seed, bool relief) => Enumerable.Range(0, 3).Select(_ =>
    {
        var (world, clock) = MountainValley.Load(seed, relief);
        GC.Collect();
        return SystemProfiler.Measure(world, clock, 0, CostTicks);
    }).MinBy(r => r.TotalMilliseconds)!;
}
