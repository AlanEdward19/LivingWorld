using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Objects;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;
namespace LivingWorld.Tests.Unit.Cities;
public class TmpProbe
{
    private static void Log(string s) { lock (typeof(TmpProbe)) File.AppendAllText("/tmp/claude-0/s/924983971820/scratchpad/probe.txt", s + "\n"); }
    [Fact]
    public void Meals() => Parallel.ForEach(new ulong[] { 275, 1, 2, 3, 4, 5, 6, 7, 8, 9, 99, 11 }, new ParallelOptions { MaxDegreeOfParallelism = 4 }, seed =>
    {
        foreach (bool old in new[] { false, true })
        {
            var g = Playtest17Tests.MealGaps(seed, 8, old ? r => SandboxFixtures.RegionalWeather(r) : null);
            var m = g.Select(x => x.Min).OrderBy(x => x).ToList();
            Log($"M {seed,3} {(old ? "velho" : "novo ")} n={g.Count} juntas={m.Count(x => x <= 30)} med={(m.Count > 0 ? m[m.Count / 2] : -1)} :: {string.Join(" ", g.Select(x => $"{x.Day}{x.Habit[0]}{x.Min}"))}");
        }
    });
    [Fact]
    public void Snacks()
    {
        foreach (ulong seed in new ulong[] { 15 })
        {
            var run = Couple(false, 7, seed);
            var seen = new HashSet<(long, long)>();
            Live(run, 28, w =>
            {
                long now = w.CurrentDate.TotalMilliseconds;
                foreach (var n in w.Npcs)
                {
                    if (!n.IsAlive || n.Household is not { } h || w.FindHousehold(h) is not { Members.Count: 1 } house || n.BodyTask is not { Use: "snack" or "meal" or "toast" } t || !seen.Add((n.Id.Value, t.StartedAtMs))) continue;
                    Log($"S {seed} {n.Name} dia {now / 86400000} {now / 3600000 % 24:00}:{now / 60000 % 60:00} {t.Use} crua={house.Stock.GetValueOrDefault(new ResourceType(1))} sobra={FoodSpoilage.UsableStock(w, house, 3, now)} fome={HomeLife.Value(w, n, "hunger", now):F0} sono={HomeLife.Value(w, n, "sleep", now):F0} querCama={Rhythm.WantsBed(w, n, now)} madrugada={RestedWake.NightWake(w, n, now)} deitado={RestedWake.StaysInBed(w, n, now)} compromisso={(HomePlan.NextCommitment(w, n, now) is { } c ? (c.Leave - now) / 60000 : -1)}");
                }
            });
        }
    }

    [Fact]
    public void Why()
    {
        foreach (bool old in new[] { false, true })
        {
            var run = Couple(false, 7, 275, old ? r => SandboxFixtures.RegionalWeather(r) : null);
            string last = "";
            var seen = new HashSet<string>();
            Playtest16Tests.Measure(run, 8, w =>
            {
                long now = w.CurrentDate.TotalMilliseconds, d = now / 86400000;
                string T(long ms) => $"{ms / 86400000}d{ms / 3600000 % 24:00}:{ms / 60000 % 60:00}";
                bool hm = CriticalNeeds.AtHomeNow(w, run.Marina), hr = CriticalNeeds.AtHomeNow(w, run.Rafael);
                string st = $"{hm}{hr}";
                if (st != last) { last = st; Log($"W {(old ? "velho" : "novo")} {T(now)} casa: Marina={hm} {run.Marina.CurrentAction} Rafael={hr} {run.Rafael.CurrentAction}"); }
                foreach (var h in new[] { "breakfast", "lunch", "dinner" })
                    foreach (var n in new[] { run.Marina, run.Rafael })
                        if (w.Careers!.HabitDoneOf(n.Id.Value, h) is { } x && x.Day == d && seen.Add($"{n.Id}{h}{d}")) Log($"W {(old ? "velho" : "novo")} {T(now)} {h} {n.Name} em {T(x.AtMs)} fome={HomeLife.Value(w, n, "hunger", now):F0}");
            });
        }
    }
}
