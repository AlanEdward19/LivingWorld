using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Observation;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.LongRunning.Behavior;

/// <summary>A vila de código com uma regra a mais por muitos anos, uma corrida por seed: quanta gente houve, quem nasceu, quem morreu e de quê.
/// <c>LW_CENTURY_OFF=1</c> corre o controle, sem a regra; <c>LW_CENTURY_OUT=arquivo</c> grava uma linha por seed.</summary>
internal sealed class VillageSpan : IWorldEventSink
{
    public int Low = int.MaxValue, Births, Deaths, Starved, Left, Weddings, Customs, Wishes, Achieved;
    public double PersonYears;
    public WorldState World = null!;

    public static bool Off => Environment.GetEnvironmentVariable("LW_CENTURY_OFF") == "1";

    public void Record(WorldEvent evt)
    {
        switch (evt.Kind)
        {
            case WorldEventKind.Birth when evt.SourceSystem == YearEventTally.BirthSource: Births++; break; // bicho e planta também nascem
            case WorldEventKind.Emigrated: Left++; break;
            case WorldEventKind.Marriage: Weddings++; break;
            case WorldEventKind.CustomCalled: Customs++; break;
            case WorldEventKind.AspirationFormed: Wishes++; break;
            case WorldEventKind.AspirationEnded when evt.Payload.Split('|')[2] == "achieved": Achieved++; break;
        }

        if (evt.SourceSystem != YearEventTally.DeathSource) return;
        Deaths++;
        if (evt.Kind is WorldEventKind.Starvation or WorldEventKind.Dehydration) Starved++;
    }

    public static VillageSpan[] Run(int seeds, int years, Func<ulong, WorldState> withTheRule)
    {
        string? path = Environment.GetEnvironmentVariable("LW_CENTURY_OUT");
        object gate = new();
        var spans = new VillageSpan[seeds];
        Parallel.For(0, seeds, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, i =>
        {
            ulong seed = (ulong)i + 1;
            var span = spans[i] = new VillageSpan();
            var world = span.World = Off ? ScenarioRunner.Create(seed).World : withTheRule(seed);
            var clock = new WorldClock(ScenarioRunner.DefaultSystems(), sink: span);
            for (int y = 0; y < years; y++)
            {
                clock.Run(world, world.Calendar.HoursPerYear);
                span.Low = Math.Min(span.Low, world.AliveNpcIndex.Alive.Count);
                span.PersonYears += world.AliveNpcIndex.Alive.Count;
            }

            if (path is not null) lock (gate) File.AppendAllText(path, $"{seed} {span}\n");
        });
        return spans;
    }

    /// <summary>Nenhuma vila some, e a fome mata até uma pessoa em mil por ano.</summary>
    public static void Holds(VillageSpan[] spans)
    {
        string lines = string.Join("\n", spans.Select((s, i) => $"{i + 1} {s}"));
        Assert.True(spans.All(s => s.Low > 0) && spans.Sum(s => s.Starved) * 1000.0 / spans.Sum(s => s.PersonYears) <= 1, lines);
    }

    public override string ToString() =>
        $"vivos {World.AliveNpcIndex.Alive.Count} mínimo {Low} nascimentos {Births} mortes {Deaths} fome e sede {Starved} pessoas-ano {PersonYears} partiram {Left} casamentos {Weddings} costumes {Customs} vontades {Wishes} cumpridas {Achieved}";
}
