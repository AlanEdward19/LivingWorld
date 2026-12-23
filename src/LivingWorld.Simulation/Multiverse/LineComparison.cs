using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>Os números de um universo num instante; nascimentos e mortes contam desde que as duas linhas se separaram.</summary>
public sealed record LineFigures(long AtMs, long Population, long Births, long Deaths, long Wealth, int Cities, int Technologies);

/// <summary>Quem vive só de um lado. <paramref name="Elsewhere"/>: o que houve com a mesma pessoa no outro: dead, away ou neverBorn.</summary>
public sealed record OnlyHere(NpcId Id, string Name, int AgeYears, string Elsewhere);

/// <summary>#690: duas linhas lado a lado. Só lê. Universos sem raiz comum não têm gente em comum: comparam-se os números.</summary>
public sealed record LineComparison(
    long? SharedUntilMs, LineFigures A, LineFigures B, Fact? FirstOnlyInA, Fact? FirstOnlyInB,
    IReadOnlyList<OnlyHere> OnlyInA, IReadOnlyList<OnlyHere> OnlyInB, int SameInBoth)
{
    public static LineComparison Between(WorldState a, WorldState b)
    {
        long? shared = UniverseLineage.SharedUntilMs(a.Seed, a.Multiverse?.Lineage, b.Seed, b.Multiverse?.Lineage);
        long nowA = a.CurrentDate.TotalMilliseconds, nowB = b.CurrentDate.TotalMilliseconds;
        // a mesma linha (ou mãe e filha antes da separação) em dois instantes: até o mais antigo deles a história é uma só
        if (shared is { } until) shared = Math.Min(until, Math.Min(nowA, nowB));
        long since = shared ?? 0;
        var (firstA, firstB) = shared is null ? (null, null) : (FirstOnlyIn(a, b, since), FirstOnlyIn(b, a, since));
        var onlyA = shared is null ? [] : Missing(a, b, since);
        var onlyB = shared is null ? [] : Missing(b, a, since);
        int same = shared is null ? 0 : a.Npcs.Count(n => n.IsAlive) - onlyA.Count;
        return new LineComparison(shared, Figures(a, since), Figures(b, since), firstA, firstB, onlyA, onlyB, same);
    }

    private static LineFigures Figures(WorldState world, long since)
    {
        var people = world.Npcs.Select(n => (n.BirthDate, n.DeathDate)).Concat(world.ColdArchive.AllNpcSummaries.Values.Select(n => (n.BirthDate, n.DeathDate))).ToArray();
        return new LineFigures(world.CurrentDate.TotalMilliseconds,
            world.Npcs.Count(n => n.IsAlive) + world.Cities.Sum(c => (long)c.AggregatePool.Count),
            people.Count(p => p.BirthDate.TotalMilliseconds > since), people.Count(p => p.DeathDate is { } death && death.TotalMilliseconds > since),
            world.ActiveCities().Sum(c => CityPopulationQuery.Wealth(world, c.Id)), world.ActiveCities().Count(), world.Technologies.Count);
    }

    /// <summary>O primeiro fato depois da separação que o outro lado não viveu igual (o que os dois viveram, na mesma hora, não separa).</summary>
    private static Fact? FirstOnlyIn(WorldState here, WorldState there, long since)
    {
        long horizon = Math.Min(here.CurrentDate.TotalMilliseconds, there.CurrentDate.TotalMilliseconds);
        var known = there.Facts.Where(f => f.Tick * WorldMillis.PerHour >= since).Select(Words).ToHashSet();
        return here.Facts.Where(f => f.Tick * WorldMillis.PerHour >= since && f.Tick * WorldMillis.PerHour <= horizon && !known.Contains(Words(f)))
            .OrderBy(f => f.Tick).ThenBy(f => f.Id.Value).FirstOrDefault();

        static (long, WorldEventKind, string) Words(Fact fact) => (fact.Tick, fact.Kind, fact.Payload);
    }

    /// <summary>A mesma pessoa é a de mesmo id nascida antes da separação; id igual de quem nasceu depois é coincidência de contagem.</summary>
    private static List<OnlyHere> Missing(WorldState here, WorldState there, long since)
    {
        var only = new List<OnlyHere>();
        foreach (var npc in here.Npcs.Where(n => n.IsAlive))
        {
            bool common = npc.BirthDate.TotalMilliseconds <= since;
            var other = common ? there.FindNpc(npc.Id) : null;
            if (other is not null && other.BirthDate != npc.BirthDate) other = null; // o viajante traz a idade de lá num id daqui
            if (other is { IsAlive: true }) continue;
            string elsewhere = other switch
            {
                { DeathDate: null } => "away",
                { } => "dead",
                null => common && there.ColdArchive.AllNpcSummaries.TryGetValue(npc.Id.Value, out var gone) && gone.BirthDate == npc.BirthDate ? "dead" : "neverBorn",
            };
            only.Add(new OnlyHere(npc.Id, npc.Name, npc.AgeYears(here.CurrentDate), elsewhere));
        }
        return only;
    }
}
