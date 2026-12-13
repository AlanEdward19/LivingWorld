using LivingWorld.Simulation.Objects;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

public class Probe299(ITestOutputHelper output)
{
    [Theory]
    [InlineData(275UL)]
    [InlineData(11UL)]
    [InlineData(280UL)]
    public void Probe(ulong seed)
    {
        var run = Couple(body: false, 7, seed);
        var seen = new HashSet<long>();
        var lines = new List<string>();
        var world = run.World;
        int bought = 0, placed = 0, nowhere = 0;
        Live(run, 60, w =>
        {
            if (w.Careers?.Notices is not { } ns) return;
            foreach (var n in ns)
                if (n.Kind == HomePlan.NoticeKind && seen.Add(n.Id) && (n.Text.Contains("comprou") || n.Text.Contains("no lugar") || n.Text.Contains("onde pôr")))
                {
                    if (n.Text.Contains("comprou")) bought++;
                    if (n.Text.Contains("no lugar")) placed++;
                    if (n.Text.Contains("onde pôr")) nowhere++;
                    lines.Add($"d{n.Ms / 86_400_000} h{n.Household} {n.Text}");
                }
        });
        output.WriteLine($"SUMMARY seed {seed}: bought {bought} placed {placed} nowhere {nowhere}");
        foreach (var h in world.Households)
        {
            var names = string.Join(",", h.Members.Select(m => world.FindNpc(m)).Where(n => n is not null).Select(n => $"{n!.Name}:{n.Wallet.Amount}"));
            output.WriteLine($"house {h.Id.Value} dwelling {h.Dwelling?.Value} {names}");
        }
        foreach (var l in lines) output.WriteLine(l);
    }
}
