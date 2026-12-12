using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

public class Pastimes297Tests(ITestOutputHelper output)
{
    internal static Dictionary<string, Dictionary<string, double>> Budget(ulong seed, Action<JsonObject>? edit, int days = 14)
    {
        var run = Couple(body: false, 7, seed, edit);
        var world = run.World;
        var adults = world.Npcs.Where(n => n.AgeYears(world.CurrentDate) >= 18).ToList();
        var table = adults.ToDictionary(n => n.Name, _ => new Dictionary<string, double>());
        long prev = world.CurrentDate.TotalMilliseconds;
        Live(run, days, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            double dt = (now - prev) / 3_600_000.0;
            prev = now;
            foreach (var n in adults)
            {
                if (!n.IsAlive) continue;
                string key;
                var visit = w.Careers?.Visits?.FirstOrDefault(v => v.Visitor == n.Id.Value);
                if (n.CurrentAction == ActionType.Sleep) key = "sleep";
                else if (CareerWork.OnSiteOf(w, n) is { Job.OnPost: true } || n.CurrentAction == ActionType.Work) key = "work";
                else if (visit is not null) key = "visit:" + visit.Stage;
                else if (n.BodyTask is { Partner: > 0, Use: { } s }) key = "social:" + s;
                else if (n.BodyTask is { Use: { } u }) key = "use:" + u;
                else if (n.BodyTask is { } t) key = "task:" + t.Action;
                else if (n.CurrentAction == ActionType.Travel) key = "travel:" + n.TravelPurpose;
                else if (n.CurrentAction == ActionType.Idle) key = CriticalNeeds.AtHomeNow(w, n) ? "idle-home" : "idle-out";
                else key = "act:" + n.CurrentAction;
                table[n.Name][key] = table[n.Name].GetValueOrDefault(key) + dt;
            }
        });
        return table;
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Probe()
    {
        foreach (var seed in new[] { 275UL, 11UL })
        {
            var t = Budget(seed, null);
            foreach (var (name, row) in t)
                output.WriteLine($"{seed} {name}: " + string.Join(", ", row.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value / 14:F2}")));
        }
    }
}
