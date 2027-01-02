using System.Text.Json;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.LongRunning.Cities;

/// <summary>#169 (#205): o que a obra faz com o trabalho da vila em dez anos, contra a mesma semente sem ela, e a faixa registrada em
/// <c>tests/baselines/works-labour.json</c> (regravar: <c>LW_WORKS_BASELINE=1</c>, com o porquê no PR).</summary>
public class WorksLabourBaselineTests
{
    private const int Years = 10;
    private static readonly ulong[] Seeds = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];

    private static readonly string BaselinePath = Path.Combine(RepoRoot(), "tests", "baselines", "works-labour.json");

    /// <summary>Somas de um braço; as razões saem delas (nunca média de razões).</summary>
    private sealed class Tally
    {
        public long WorkDays, AdultYears, IdleAdultYears, PersonDays, HomelessDays, Starved;
        public SortedDictionary<string, List<double>> Took { get; } = [];
    }

    public sealed record Arm(double WorkDaysPerAdultYear, double IdleShare, double HomelessPerPersonYear, double StarvedPer1000PersonYears,
        SortedDictionary<string, double> MeanDaysByWork);

    public sealed record Baseline(Arm With, Arm Without205, Arm BeforeWorks, double TolerancePct);

    private sealed class Works(Tally tally, int hoursPerDay) : IWorldEventSink
    {
        private readonly Dictionary<string, long> _start = [];
        public void Record(WorldEvent evt)
        {
            if (evt.SourceSystem == LivingWorld.Simulation.Observation.YearEventTally.DeathSource && evt.Kind == WorldEventKind.Starvation) tally.Starved++; // de gente: bicho tem o mesmo evento (#856)
            if (evt.Kind is not (WorldEventKind.BuildWorkStarted or WorldEventKind.BuildWorkDone)) return;
            var f = evt.Payload.Split('|');
            if (evt.Kind == WorldEventKind.BuildWorkStarted) _start[f[0]] = evt.Tick;
            else if (_start.TryGetValue(f[0], out long at))
            {
                if (!tally.Took.TryGetValue(f[2], out var list)) tally.Took[f[2]] = list = [];
                list.Add((evt.Tick - at) / (double)hoursPerDay);
            }
        }
    }

    private static Tally Run(ulong seed, string? mode)
    {
        var (world, menu) = MenuWorlds.Load("vila-pequena", seed, streets: r => mode switch { null => r, "sem-obra" => r.With205Mode("off").WithoutAd184(), _ => r.With205Mode(mode) });
        var tally = new Tally();
        int day = world.Calendar.HoursPerDay;
        var clock = new WorldClock(menu.Systems, menu.MaxIterationsPerTick, new Works(tally, day));
        int daysPerYear = (int)(world.Calendar.HoursPerYear / day);
        for (int year = 0; year < Years; year++)
        {
            var worked = new Dictionary<NpcId, int>();
            var today = new HashSet<NpcId>();
            for (int d = 0; d < daysPerYear; d++)
            {
                today.Clear();
                for (int h = 0; h < day; h++)
                {
                    clock.Run(world, 1);
                    foreach (var npc in world.AliveNpcIndex.Alive)
                        if (npc.CurrentAction == ActionType.Work) today.Add(npc.Id);
                }
                foreach (var id in today) worked[id] = worked.GetValueOrDefault(id) + 1;
                tally.PersonDays += world.AliveNpcIndex.Alive.Count;
                foreach (var home in world.Households)
                    if (home.IsHomeless) tally.HomelessDays += home.Members.Count;
            }
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                if (npc.AgeYears(world.CurrentDate) is < 17 or > 60) continue; // adulto o ano inteiro
                tally.AdultYears++;
                int days = worked.GetValueOrDefault(npc.Id);
                tally.WorkDays += days;
                if (days == 0) tally.IdleAdultYears++;
            }
        }
        return tally;
    }

    private static Arm Sum(string? mode)
    {
        var runs = new Tally[Seeds.Length];
        Parallel.For(0, Seeds.Length, new ParallelOptions { MaxDegreeOfParallelism = 3 }, i => runs[i] = Run(Seeds[i], mode));
        double personYears = runs.Sum(r => r.PersonDays) / 360.0;
        var took = new SortedDictionary<string, double>();
        foreach (var kind in runs.SelectMany(r => r.Took.Keys).Distinct().Order(StringComparer.Ordinal))
            took[kind] = Math.Round(runs.SelectMany(r => r.Took.GetValueOrDefault(kind) ?? []).Average(), 1);
        return new Arm(Math.Round(runs.Sum(r => r.WorkDays) / (double)runs.Sum(r => r.AdultYears), 2),
            Math.Round(runs.Sum(r => r.IdleAdultYears) / (double)runs.Sum(r => r.AdultYears), 5),
            Math.Round(runs.Sum(r => r.HomelessDays) / 360.0 / personYears, 5), Math.Round(runs.Sum(r => r.Starved) * 1000 / personYears, 3), took);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Works_keep_days_of_work_homes_and_bread_in_the_recorded_range_and_record_how_long_each_takes()
    {
        Arm with = Sum(null), without = Sum("off"), before = Sum("sem-obra");
        string seen = $"com: {JsonSerializer.Serialize(with)}\nsem #205: {JsonSerializer.Serialize(without)}\nobra sem trabalho: {JsonSerializer.Serialize(before)}";
        if (Environment.GetEnvironmentVariable("LW_WORKS_BASELINE") == "1")
        {
            File.WriteAllText(BaselinePath, JsonSerializer.Serialize(new Baseline(with, without, before, 10), new JsonSerializerOptions { WriteIndented = true }).ReplaceLineEndings("\n") + "\n");
            return;
        }
        var baseline = JsonSerializer.Deserialize<Baseline>(File.ReadAllText(BaselinePath))!;
        double slack = baseline.TolerancePct / 100;
        // a vila já vive perto do pleno emprego (~347 dos 360 dias): a obra não tem folga para somar dias, e não pode tirar
        Assert.InRange(with.WorkDaysPerAdultYear, before.WorkDaysPerAdultYear * 0.97, 360);
        Assert.True(with.IdleShare <= baseline.With.IdleShare + 0.01, seen);
        Assert.InRange(with.WorkDaysPerAdultYear, baseline.With.WorkDaysPerAdultYear * (1 - slack), baseline.With.WorkDaysPerAdultYear * (1 + slack));
        Assert.True(with.HomelessPerPersonYear <= baseline.With.HomelessPerPersonYear * (1 + slack) + 0.001, seen);
        Assert.True(with.StarvedPer1000PersonYears <= baseline.With.StarvedPer1000PersonYears * (1 + slack) + 0.5, seen);
        foreach (var (kind, days) in baseline.With.MeanDaysByWork)
            Assert.True(with.MeanDaysByWork.TryGetValue(kind, out double now) && Math.Abs(now - days) <= Math.Max(3, days * 0.25), $"{kind}: {seen}");
    }

    private static string RepoRoot()
    {
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "LivingWorld.sln"))) root = Directory.GetParent(root)!.FullName;
        return root;
    }
}
