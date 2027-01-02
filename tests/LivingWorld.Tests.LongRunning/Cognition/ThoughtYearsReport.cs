using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Observation;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.LongRunning.Cognition;

/// <summary>#1428: anos dos mundos do menu com e sem o plano do dia, sem asserção: gente, nascimentos, mortes, fome, emprego e trabalho.
/// <c>LW_YEARS_OUT=arquivo bash scripts/test.sh --project longrunning --filter ThoughtYearsReport</c>; <c>LW_YEARS_SEEDS</c> (quantas, 12), <c>LW_YEARS</c> (10), <c>LW_YEARS_PERIODS</c>.</summary>
[Trait("Category", "Report")]
public class ThoughtYearsReport
{
    private sealed class Births : IWorldEventSink
    {
        public int Born, Died;

        public void Record(WorldEvent evt)
        {
            if (evt.Kind == WorldEventKind.Birth && evt.SourceSystem == YearEventTally.BirthSource) Born++;
            if (evt.SourceSystem == YearEventTally.DeathSource) Died++;
        }
    }

    private sealed class Both(IWorldEventSink a, IWorldEventSink b) : IWorldEventSink
    {
        public void Record(WorldEvent evt)
        {
            a.Record(evt);
            b.Record(evt);
        }
    }

    [Fact]
    public void Thought_years_writes_what_the_day_plan_does_to_the_town()
    {
        if (Environment.GetEnvironmentVariable("LW_YEARS_OUT") is not { Length: > 0 } path) return;
        int seeds = int.Parse(Environment.GetEnvironmentVariable("LW_YEARS_SEEDS") ?? "12"), years = int.Parse(Environment.GetEnvironmentVariable("LW_YEARS") ?? "10");
        var runs = (from p in (Environment.GetEnvironmentVariable("LW_YEARS_PERIODS") ?? "padrao,vila-pequena,cidade-media").Split(',') from s in Enumerable.Range(1, seeds) from plan in new[] { false, true } select (p, s, plan)).ToArray();
        var lines = new string[runs.Length];
        Parallel.For(0, runs.Length, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, i => lines[i] = Line(runs[i].p, runs[i].s, runs[i].plan, years));
        File.WriteAllLines(path, lines);
    }

    private static string Line(string period, int seed, bool on, int years)
    {
        var (world, menu) = MenuWorlds.Load(period, (ulong)seed);
        if (!on) world.NeedsRules = world.NeedsRules with { Psyche = world.NeedsRules.Psyche with { KeepsDayPlan = null } };
        var births = new Births();
        var needs = new NeedDistressTally(world);
        var clock = new WorldClock(menu.Systems, menu.MaxIterationsPerTick, new Both(births, needs));
        long hours = (long)world.Calendar.HoursPerYear * years, adults = 0, employed = 0;
        double skill = 0;
        for (long h = 0; h < hours; h++)
        {
            clock.Run(world, 1);
            needs.SampleHour();
            if (h % (30L * world.Calendar.HoursPerDay) != 0) continue;
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                if (npc.AgeYears(world.CurrentDate) is < 16 or > 64) continue;
                adults++;
                if (npc.Employer is not null) employed++;
                skill += npc.Skills.Best();
            }
        }

        double personYears = needs.PersonHours / world.Calendar.HoursPerYear;
        return FormattableString.Invariant($"{period} seed={seed} {(on ? "com" : "sem")} vivos={world.AliveNpcIndex.Alive.Count} nascimentos-mil={1000 * births.Born / personYears:F2} mortes-mil={1000 * births.Died / personYears:F2} fome-morte={needs.Starved + needs.Dehydrated} fome-critica-mil-horas={1000.0 * needs.HungerCrit / needs.PersonHours:F3} emprego={(double)employed / adults:F4} trabalho-h-ano={needs.AdultWorkHours / needs.AdultHours * world.Calendar.HoursPerYear:F0} habilidade={skill / adults:F2} furtos-mil={1000 * needs.Thefts / personYears:F2}");
    }
}
