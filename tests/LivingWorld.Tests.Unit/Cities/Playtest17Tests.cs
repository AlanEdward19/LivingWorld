using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#279 (rodada 15, correções da revisão): cada teste daqui falha sem a correção que ele nomeia.</summary>
public class Playtest17Tests
{
    /// <summary>Por dia e refeição em que os dois cumpriram o hábito, a distância (minutos) entre o começo das duas.</summary>
    private static List<(string Habit, long Day, long Min)> MealGaps(ulong seed, int days)
    {
        var run = Couple(body: false, 7, seed);
        var gaps = new List<(string, long, long)>();
        var seen = new HashSet<(string, long)>();
        Playtest16Tests.Measure(run, days, w =>
        {
            long d = w.CurrentDate.TotalMilliseconds / (24L * WorldMillis.PerHour);
            foreach (var h in new[] { "breakfast", "lunch", "dinner" })
            {
                if (seen.Contains((h, d))) continue;
                var a = w.Careers!.HabitDoneOf(run.Marina.Id.Value, h);
                var b = w.Careers.HabitDoneOf(run.Rafael.Id.Value, h);
                if (a is { } x && b is { } y && x.Day == d && y.Day == d) { seen.Add((h, d)); gaps.Add((h, d, Math.Abs(x.AtMs - y.AtMs) / 60000)); }
            }
        });
        return gaps;
    }

    [Fact]
    public void The_couple_at_home_starts_each_meal_together_not_one_after_the_other_in_eight_days()
    {
        var gaps = MealGaps(275, 8);
        Assert.True(gaps.Count >= 12, $"só {gaps.Count} refeições em que os dois comeram");
        var worst = gaps.OrderByDescending(g => g.Min).First();
        Assert.True(worst.Min <= 30, $"{worst.Habit} do dia {worst.Day}: os dois começaram com {worst.Min} min de diferença (o caso da issue era 18:02 e 19:15)");
    }
}
