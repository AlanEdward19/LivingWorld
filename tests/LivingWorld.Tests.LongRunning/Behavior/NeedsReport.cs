using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Tests.Shared.Behavior;
using LivingWorld.Tests.Shared.Cities;
using Xunit.Abstractions;

namespace LivingWorld.Tests.LongRunning.Behavior;

/// <summary>#147: a régua das necessidades por seed, com o catálogo, sem ele e sem uma de cada vez (<c>LW_NEEDS_SEEDS</c>, <c>LW_NEEDS_DAYS</c>,
/// <c>LW_NEEDS_PERIOD</c>, <c>LW_NEEDS_ARMS</c> separados por vírgula: <c>on</c>, <c>off</c> ou o id da que sai).</summary>
[Trait("Category", "Report")] // sem asserção: fora do gate
public class NeedsReport(ITestOutputHelper output)
{
    [Fact]
    public void Needs_day_report()
    {
        string period = Environment.GetEnvironmentVariable("LW_NEEDS_PERIOD") ?? "cidade-media";
        int seeds = int.Parse(Environment.GetEnvironmentVariable("LW_NEEDS_SEEDS") ?? "3");
        int days = int.Parse(Environment.GetEnvironmentVariable("LW_NEEDS_DAYS") ?? "30");
        string[] arms = (Environment.GetEnvironmentVariable("LW_NEEDS_ARMS") ?? "off,on").Split(',');
        var tables = InnerNeeds.TablesOf(MenuWorlds.Load(period, 1).World.NeedsRules);
        var lines = new string[seeds * arms.Length];
        Parallel.For(0, lines.Length, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, i =>
        {
            string arm = arms[i % arms.Length];
            ulong seed = (ulong)(i / arms.Length + 1);
            var probe = NeedsProbe.Run(period, seed, days, arm == "on" ? null : arm == "off" ? NeedsProbe.Without() : NeedsProbe.Without(arm));
            lines[i] = $"seed {seed} {arm,-9} {probe.Line(arm == "on" ? tables : null)}";
        });
        foreach (var line in lines) output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("LW_MEASURE_OUT") is { Length: > 0 } path) File.WriteAllLines(path, lines);
    }
}
