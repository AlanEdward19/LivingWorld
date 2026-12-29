using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Tests.Shared.Behavior;

namespace LivingWorld.Tests.LongRunning.Behavior;

/// <summary>#149: um ano da mesma vila do menu, na mesma seed: como ela é, com todo mundo no mesmo relógio (cronotipo zero) e sem calendário nem turno que segue a luz.
/// <c>LW_ROUTINE_FIRST_SEED=21</c> confere em seeds que não serviram para acertar o dado. Regravar a faixa do ano:
/// <c>LW_RECORD_ROUTINE_YEAR=1 bash scripts/test.sh --project longrunning --filter RoutineYearTests</c>.</summary>
[Trait("Category", "Scenario")]
public class RoutineYearTests(RoutineYearTests.Year year) : IClassFixture<RoutineYearTests.Year>
{
    private const int Seeds = 20, Wins = 18;

    public sealed class Year
    {
        public readonly RoutineProbe[] Now = new RoutineProbe[Seeds], SameClock = new RoutineProbe[Seeds], Plain = new RoutineProbe[Seeds];

        public Year()
        {
            int first = int.TryParse(Environment.GetEnvironmentVariable("LW_ROUTINE_FIRST_SEED"), out int f) && f > 0 ? f : 1;
            Parallel.For(0, Seeds * 3, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, i =>
            {
                var (arm, edit) = (i % 3) switch
                {
                    0 => (Now, (Action<JsonObject>?)null),
                    1 => (SameClock, RoutineProbe.SameClockForAll),
                    _ => (Plain, root => { RoutineProbe.WithoutCalendar(root); RoutineProbe.WithoutSeason(root); }),
                };
                arm[i / 3] = RoutineProbe.Run("cidade-media", (ulong)(i / 3 + first), 360, edit);
            });
        }
    }

    private static bool Feast(RoutineProbe.DayRow d) => (d.Month, d.DateOfMonth) is (4, 10) or (6, 24) or (9, 29) or (12, 25);
    private static bool Ordinary(RoutineProbe.DayRow d) => d.Weekday != 6 && d.DateOfMonth != 15 && !Feast(d);

    private static void Wins20(IEnumerable<(double Low, double High)> pairs, int wins = Wins)
    {
        var all = pairs.ToList();
        int hits = all.Count(p => p.High > p.Low);
        Assert.True(hits >= wins, $"{hits}/{all.Count}: " + string.Join(" ", all.Select(p => $"{p.Low:F2}<{p.High:F2}")));
    }

    [Fact]
    public void People_do_not_all_leave_home_in_the_same_hour()
    {
        Wins20(year.Now.Zip(year.SameClock, (a, b) => (a.Days.Where(Ordinary).Average(d => (double)d.DeparturePeak), b.Days.Where(Ordinary).Average(d => (double)d.DeparturePeak))));
        Assert.All(year.Now, p => Assert.True(p.StartSpread() > 0));
    }

    /// <summary>O pico de despertares num tick, por pessoa: cai contra a mesma vila sem calendário nem turno que segue a luz, e é um terço menor do que com todos no mesmo relógio.
    /// Os despertares do dia são os mesmos: mudaram de hora, não de número.</summary>
    [Fact]
    public void The_busiest_tick_of_the_day_wakes_fewer_people()
    {
        static double Peak(RoutineProbe p) => p.Days.Skip(30).Average(d => d.WakePeak);
        static double All(RoutineProbe p) => p.Days.Skip(30).Average(d => d.Wakes);
        Wins20(year.Now.Zip(year.Plain, (a, b) => (Peak(a), Peak(b))));
        Wins20(year.Now.Zip(year.SameClock, (a, b) => (Peak(a), Peak(b))), wins: Seeds);
        string means = $"pico por pessoa: agora {year.Now.Average(Peak):F4}, sem a rotina do ano {year.Plain.Average(Peak):F4}, mesmo relógio {year.SameClock.Average(Peak):F4}; "
            + $"no dia {year.Now.Average(All):F3}, {year.Plain.Average(All):F3}, {year.SameClock.Average(All):F3}";
        Assert.True(year.Now.Average(Peak) <= year.SameClock.Average(Peak) * 0.75, means);
        Assert.True(year.Now.Average(Peak) < year.Plain.Average(Peak), means);
        Assert.True(year.Now.Average(All) <= year.Plain.Average(All) * 1.01, means);
    }

    [Fact]
    public void The_conscientious_are_at_work_earlier() =>
        Wins20(year.Now.Select(p =>
        {
            var people = p.Starts.GroupBy(s => s.Npc).Where(g => g.Count() >= 60 && p.World.FindNpc(new(g.Key)) is not null)
                .Select(g => (Hour: g.Average(s => s.Hour), Trait: p.World.FindNpc(new(g.Key))!.Personality.Conscientiousness)).OrderBy(x => x.Trait).ToList();
            int third = people.Count / 3;
            return (people.TakeLast(third).Average(x => x.Hour), people.Take(third).Average(x => x.Hour));
        }));

    [Fact]
    public void A_feast_fills_the_square_and_empties_the_field()
    {
        Wins20(year.Now.Select(p => (p.PerAdult(Ordinary, d => d.SquareHours), p.PerAdult(Feast, d => d.SquareHours))), wins: Seeds);
        Wins20(year.Now.Select(p => (p.PerAdult(Feast, d => d.WorkHours), p.PerAdult(Ordinary, d => d.WorkHours))), wins: Seeds);
        Wins20(year.Now.Select(p => (p.PerAdult(Ordinary, d => d.SocialHours), p.PerAdult(Feast, d => d.SocialHours))), wins: Seeds);
    }

    [Fact]
    public void A_winter_day_of_work_is_shorter_than_a_summer_one()
    {
        Wins20(year.Now.Select(p => (Work(p, 12), Work(p, 6))), wins: Seeds);
        // o controle: com o turno fixo a diferença entre as estações é menor
        Wins20(year.Plain.Zip(year.Now, (plain, now) => (Work(plain, 6) - Work(plain, 12), Work(now, 6) - Work(now, 12))));

        static double Work(RoutineProbe p, int month) => p.PerAdult(d => d.Month == month && Ordinary(d), d => d.WorkHours);
    }

    /// <summary>Folga e festa custam trabalho, não o pão: a comida colhida no ano, contra a mesma vila sem calendário, fica na faixa gravada, e ninguém a mais morre de fome.</summary>
    [Fact]
    public void The_year_still_feeds_the_village()
    {
        var ratios = year.Now.Zip(year.Plain, (a, b) => a.Days.Sum(d => (double)d.Produced) / b.Days.Sum(d => (double)d.Produced)).ToArray();
        double mean = ratios.Average();
        string path = Path.Combine(RepoRoot(), "tests", "baselines", "routine-year.json");
        if (Environment.GetEnvironmentVariable("LW_RECORD_ROUTINE_YEAR") == "1")
        {
            double error = Math.Sqrt(ratios.Sum(v => (v - mean) * (v - mean)) / (Seeds - 1) / Seeds);
            var record = new JsonObject { ["FoodOfTheYear"] = new JsonObject { ["Min"] = Math.Round(mean - 3 * error, 3), ["Max"] = Math.Round(mean + 3 * error, 3) } };
            File.WriteAllText(path, record.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        }
        var range = JsonNode.Parse(File.ReadAllText(path))!["FoodOfTheYear"]!;
        Assert.InRange(mean, (double)range["Min"]!, (double)range["Max"]!);
        Assert.True(year.Now.Sum(p => p.Starved) <= year.Plain.Sum(p => p.Starved), $"fome e sede: {year.Plain.Sum(p => p.Starved)} sem, {year.Now.Sum(p => p.Starved)} com");
    }

    /// <summary>O casamento, o velório e o batizado reúnem gente: mais da metade dos chamados aparece no lugar, na hora marcada.</summary>
    [Fact]
    public void Who_is_called_to_a_wedding_a_wake_or_a_christening_shows_up()
    {
        Assert.All(year.Now, p => Assert.True(p.Customs > 0));
        Assert.True(year.Now.Sum(p => p.Came) > year.Now.Sum(p => p.Invited) / 2.0, $"{year.Now.Sum(p => p.Came)} de {year.Now.Sum(p => p.Invited)}");
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "tests", "baselines"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("tests/baselines não encontrado");
    }
}
