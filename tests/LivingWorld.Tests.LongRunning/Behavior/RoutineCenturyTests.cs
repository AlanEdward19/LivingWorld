using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Observation;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.LongRunning.Behavior;

/// <summary>#149: a vila de código com o calendário e o turno que segue a luz, 20 seeds × 100 anos: nenhuma some, e a fome mata até uma pessoa em mil por ano. Quase uma hora em 4 núcleos: fora dos
/// gates, rode à mão: <c>bash scripts/test.sh --project longrunning --heavy --filter RoutineCenturyTests</c>. <c>LW_CENTURY_OFF=1</c> corre o controle, sem o bloco;
/// <c>LW_CENTURY_OUT=arquivo</c> grava uma linha por seed.</summary>
[Trait("Category", "Heavy")]
[Trait("Baseline", "ByHand")] // a noite não o roda (scripts/verify.sh): são três séculos destes, de quase uma hora cada um
public class RoutineCenturyTests
{
    private sealed class Tally : IWorldEventSink
    {
        public int Deaths, Starved, Births;

        public void Record(WorldEvent evt)
        {
            if (evt.Kind == WorldEventKind.Birth && evt.SourceSystem == YearEventTally.BirthSource) Births++; // bicho e planta também nascem
            if (evt.SourceSystem != YearEventTally.DeathSource) return;
            Deaths++;
            if (evt.Kind is WorldEventKind.Starvation or WorldEventKind.Dehydration) Starved++;
        }
    }

    [Fact]
    public void No_village_dies_out_in_a_century()
    {
        bool off = Environment.GetEnvironmentVariable("LW_CENTURY_OFF") == "1";
        string? path = Environment.GetEnvironmentVariable("LW_CENTURY_OUT");
        object gate = new();
        var rows = new (int Alive, int Low, Tally Tally, double PersonYears)[20];
        Parallel.For(0, rows.Length, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, i =>
        {
            var (world, _) = off ? ScenarioRunner.Create((ulong)i + 1) : ScenarioRunner.Create((ulong)i + 1, actionCatalog: ScenarioRunner.DefaultActionCatalog with { Rhythm = ScenarioRunner.OfTheYear(ScenarioRunner.DefaultLivingRhythm) });
            var tally = new Tally();
            var clock = new WorldClock(ScenarioRunner.DefaultSystems(), sink: tally);
            int low = int.MaxValue;
            double personYears = 0;
            for (int y = 0; y < 100; y++)
            {
                clock.Run(world, world.Calendar.HoursPerYear);
                low = Math.Min(low, world.AliveNpcIndex.Alive.Count);
                personYears += world.AliveNpcIndex.Alive.Count;
            }
            rows[i] = (world.AliveNpcIndex.Alive.Count, low, tally, personYears);
            if (path is not null)
                lock (gate) File.AppendAllText(path, $"{i + 1} vivos {rows[i].Alive} mínimo {low} nascimentos {tally.Births} mortes {tally.Deaths} fome e sede {tally.Starved} pessoas-ano {personYears}\n");
        });
        Assert.All(rows, r => Assert.True(r.Low > 0));
        Assert.True(rows.Sum(r => r.Tally.Starved) * 1000.0 / rows.Sum(r => r.PersonYears) <= 1, $"{rows.Sum(r => r.Tally.Starved)} mortes de fome e sede");
    }
}
