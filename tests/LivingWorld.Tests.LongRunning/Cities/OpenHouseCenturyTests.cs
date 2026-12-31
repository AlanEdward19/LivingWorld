using LivingWorld.Domain.History;
using LivingWorld.Simulation.Cities.Houses;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.LongRunning.Cities;

/// <summary>#186: em cem anos cada vila chega a um conjunto próprio de prédios com função, e cada casa que abriu se explica: a abertura vem de
/// uma obra pronta, a obra pronta vem de uma obra começada, e a começada diz a falta que alguém viu.</summary>
[Trait("Category", "Century")] // três vilas × 100 anos: roda no --full diário
public class OpenHouseCenturyTests
{
    private sealed class Works : IWorldEventSink
    {
        public Dictionary<long, WorldEvent> ById { get; } = [];
        public List<WorldEvent> Opened { get; } = [];
        public int Closed { get; private set; }

        public void Record(WorldEvent evt)
        {
            if (evt.Kind is WorldEventKind.BuildWorkStarted or WorldEventKind.BuildWorkDone) ById[evt.EventId] = evt;
            else if (evt.Kind == WorldEventKind.HouseOpened) Opened.Add(evt);
            else if (evt.Kind == WorldEventKind.HouseClosed) Closed++;
        }
    }

    private static (string Set, Works Seen, int Alive) Live(ulong seed)
    {
        var (world, clock) = MenuWorlds.Load("vila-pequena", seed);
        var seen = new Works();
        clock = new WorldClock(clock.Systems, clock.MaxIterationsPerTick, seen);
        for (int y = 0; y < 100 && world.AliveNpcIndex.Alive.Count > 0; y++) clock.Run(world, world.Calendar.HoursPerYear);
        // quantas de cada função (a descrição sai do que rende em cada prédio), sem os nomes, que mudariam de semente para semente de qualquer jeito
        var set = world.Buildings.Where(b => b.Open is not null).GroupBy(b => HouseNaming.Describe(world, b)).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => $"{g.Count()} {g.Key}");
        return (string.Join(", ", set), seen, world.AliveNpcIndex.Alive.Count);
    }

    [Fact]
    public void Villages_of_different_seeds_end_a_century_with_different_houses_and_every_opening_is_explained()
    {
        var runs = new (string Set, Works Seen, int Alive)[3];
        Parallel.For(0, runs.Length, i => runs[i] = Live((ulong)i + 1));
        string all = string.Join(" | ", runs.Select((r, i) => $"semente {i + 1}: {r.Set}; abriram {r.Seen.Opened.Count}, fecharam {r.Seen.Closed}, {r.Alive} vivos"));
        Console.WriteLine(all);

        Assert.All(runs, r =>
        {
            Assert.True(r.Alive > 0 && r.Seen.Opened.Count > 0, all);
            Assert.All(r.Seen.Opened, opened =>
            {
                Assert.True(opened.CauseEventId is { } d && r.Seen.ById.TryGetValue(d, out var done) && done.Kind == WorldEventKind.BuildWorkDone
                    && done.CauseEventId is { } s && r.Seen.ById.TryGetValue(s, out var started) && started.Kind == WorldEventKind.BuildWorkStarted, "sem a obra que a abriu: " + opened.Payload);
                Assert.Matches("(companhia|cama):", opened.Payload); // a falta que levou a isso
            });
        });
        Assert.True(runs.Select(r => r.Set).Distinct().Count() > 1, "todas as vilas acabaram iguais: " + all);
    }
}
