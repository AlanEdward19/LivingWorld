using System.Runtime.CompilerServices;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cosmos;

/// <summary>#1156: a sombra da lua no lugar do mundo, instante a instante: quanto da estrela está coberto. Os mesmos eclipses que o céu mostra
/// (<see cref="CosmosEvents"/>), medidos uma vez por ano de céu e guardados fora do estado: tudo se refaz do dado.</summary>
internal static class EclipseShade
{
    /// <summary>De quanto em quanto tempo a fração coberta é medida durante o eclipse; o contato e a totalidade entram no instante deles.</summary>
    internal const long StepMs = 5 * 60_000;

    private const long WindowMs = 360L * 86_400_000;

    /// <summary>Um trecho do eclipse com a mesma fração coberta (de 0 a 1).</summary>
    internal readonly record struct Part(long FromMs, long ToMs, double Covered);

    private sealed class Year
    {
        public required long Index { get; init; }
        public required Part[] Parts { get; init; }
    }

    private static readonly ConditionalWeakTable<CosmosWorld, Year> Years = [];

    /// <summary>Quanto está coberto neste instante.</summary>
    internal static double At(WorldState world, long ms)
    {
        double covered = 0;
        foreach (var part in PartsOf(world, ms))
            if (part.FromMs <= ms && ms < part.ToMs) covered = Math.Max(covered, part.Covered);
        return covered;
    }

    /// <summary>Quanto esteve coberto, em média, no trecho.</summary>
    internal static double Mean(WorldState world, long from, long to)
    {
        double sum = 0;
        foreach (var part in PartsOf(world, from))
            sum += part.Covered * Math.Max(0, Math.Min(to, part.ToMs) - Math.Max(from, part.FromMs));
        return Math.Min(1, sum / (to - from));
    }

    /// <summary>Os instantes em que a fração muda, em (<paramref name="from"/>, <paramref name="to"/>], em ordem.</summary>
    internal static IEnumerable<long> Changes(WorldState world, long from, long to) =>
        PartsOf(world, from).SelectMany(part => (long[])[part.FromMs, part.ToMs]).Where(at => at > from && at <= to).Distinct().Order();

    private static Part[] PartsOf(WorldState world, long ms)
    {
        if (world.Cosmos is not { } cosmos) return [];
        long index = ms / WindowMs;
        return Years.TryGetValue(cosmos, out var had) && had.Index == index ? had.Parts : Build(world, cosmos, index); // à parte: a captura alocaria também na leitura
    }

    private static Part[] Build(WorldState world, CosmosWorld cosmos, long index)
    {
        // com folga: a hora que atravessa a virada lê os dois lados na mesma conta
        long from = index * WindowMs, to = from + WindowMs + WorldMillis.PerHour;
        var (lat, lon) = SkyDamage.Site(world);
        var parts = new List<Part>();
        foreach (var e in cosmos.Events.Window(from, to, kind => kind == CosmosEventKind.SolarEclipse))
            if (cosmos.Home.Find(e.Data.SourceId!) is { } moon) Measure(ms => Eclipses.CoveredAt(cosmos.Home, cosmos.World, moon, lat, lon, ms), e, parts);
        var year = new Year { Index = index, Parts = [.. parts] };
        Years.AddOrUpdate(cosmos, year);
        return year.Parts;
    }

    private static void Measure(Func<long, double> covered, CosmosEvent e, List<Part> into)
    {
        const long minute = 60_000;
        long peak = -1, first = -1, last = -1;
        double most = 0;
        for (long t = e.StartMs; t <= e.EndMs; t += minute)
        {
            double at = covered(t);
            if (at <= 0) continue;
            if (first < 0) first = t;
            last = t;
            if (at > most) (peak, most) = (t, at);
        }
        if (peak < 0) return; // dali não se vê
        long lo = Math.Max(first, peak - minute), hi = Math.Min(last, peak + minute);
        while (hi - lo > 2) // a totalidade pode durar segundos: acha o auge ao milésimo
        {
            long a = lo + (hi - lo) / 3, b = hi - (hi - lo) / 3;
            if (covered(a) < covered(b)) lo = a; else hi = b;
        }
        if (covered(lo) > most) peak = lo;

        long start = Edge(first - minute, first, 0), end = Edge(last + minute, last, 0);
        var cuts = new SortedSet<long> { start, end };
        for (long t = (start / StepMs + 1) * StepMs; t < end; t += StepMs) cuts.Add(t);
        long dark = long.MaxValue, light = long.MinValue;
        if (covered(peak) >= 1)
        {
            (dark, light) = (Edge(start, peak, 1), Edge(end, peak, 1));
            cuts.Add(dark);
            cuts.Add(light);
        }
        long previous = start;
        foreach (long cut in cuts.Skip(1))
        {
            into.Add(new Part(previous, cut, previous >= dark && cut <= light ? 1 : Math.Clamp(covered((previous + cut) / 2), 0, 1)));
            previous = cut;
        }

        // o primeiro instante, vindo de fora, em que mais que o limiar está coberto (na totalidade, tudo)
        long Edge(long outside, long inside, double limit)
        {
            while (Math.Abs(inside - outside) > 1)
            {
                long mid = (inside + outside) / 2;
                double at = covered(mid);
                if (limit > 0 ? at >= limit : at > 0) inside = mid; else outside = mid;
            }
            return inside;
        }
    }
}
