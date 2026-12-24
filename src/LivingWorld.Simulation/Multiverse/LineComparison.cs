using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History.Towns;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>Os números de um universo num instante; nascimentos e mortes contam desde que as duas linhas se separaram.</summary>
public sealed record LineFigures(long AtMs, long Population, long Births, long Deaths, long Wealth, int Cities, int Technologies);

/// <summary>Quem vive só de um lado. <paramref name="Elsewhere"/>: o que houve com a mesma pessoa no outro: dead, away ou neverBorn.</summary>
public sealed record OnlyHere(NpcId Id, string Name, int AgeYears, string Elsewhere);

/// <summary>O que uma comparação precisa de um mundo, copiado: lê-se o mundo aberto num instante e compara-se depois, sem segurá-lo.</summary>
public sealed class LineDigest
{
    private sealed record Person(string Name, WorldDate Birth, bool Alive, bool Dead, long? Mother);

    private readonly ulong _seed;
    private readonly UniverseLineage? _lineage;
    private readonly WorldDate _now;
    private readonly long _hoursPerYear;
    private readonly Dictionary<long, Person> _people;
    private readonly Dictionary<long, WorldDate> _archived;
    private readonly Dictionary<(long Mother, string Name), Person> _children = [];
    private readonly Fact[] _facts;
    private readonly long[] _births, _deaths;
    private readonly long _population, _wealth;
    private readonly int _cities, _technologies;

    public LineDigest(WorldState world)
    {
        (_seed, _lineage, _now, _hoursPerYear) = (world.Seed, world.Multiverse?.Lineage, world.CurrentDate, world.Calendar.HoursPerYear);
        _people = world.Npcs.ToDictionary(n => n.Id.Value, n => new Person(n.Name, n.BirthDate, n.IsAlive, n.DeathDate is not null, n.MotherId?.Value));
        foreach (var child in _people.Values.Where(p => p.Mother is not null)) _children[(child.Mother!.Value, child.Name)] = child;
        // o arquivo dos mortos é um só para a linha inteira: num instante antigo ele já traz quem ainda vai morrer
        var archive = world.ColdArchive.AllNpcSummaries.Where(e => e.Value.DeathDate is not { } death || death <= _now).ToArray();
        _archived = archive.ToDictionary(e => e.Key, e => e.Value.BirthDate);
        _facts = [.. world.Facts.Where(f => world.HistoryIndex.Reads(f.Id))];
        _births = [.. world.Npcs.Select(n => n.BirthDate.TotalMilliseconds), .. archive.Select(e => e.Value.BirthDate.TotalMilliseconds)];
        _deaths = [.. world.Npcs.Select(n => n.DeathDate).Concat(archive.Select(e => e.Value.DeathDate)).OfType<WorldDate>().Select(d => d.TotalMilliseconds)];
        _population = world.Npcs.Count(n => n.IsAlive) + world.Cities.Sum(c => (long)c.AggregatePool.Count);
        _wealth = world.ActiveCities().Sum(c => CityPopulationQuery.Wealth(world, c.Id));
        (_cities, _technologies) = (world.ActiveCities().Count(), world.Technologies.Count);
    }

    public long NowMs => _now.TotalMilliseconds;
    public int Alive => _people.Values.Count(p => p.Alive);

    /// <summary>Quem tem este id aqui é essa pessoa: casar pode trocar o nome, e viajar troca a data de nascimento, mas não os dois.</summary>
    public bool Has(long id, string name, WorldDate birth) => _people.TryGetValue(id, out var person) && Same((person.Name, person.Birth), (name, birth));

    public static bool Same((string Name, WorldDate Birth) one, (string Name, WorldDate Birth) other) => one.Name == other.Name || one.Birth == other.Birth;

    public static long? SharedUntilMs(LineDigest a, LineDigest b) =>
        UniverseLineage.SharedUntilMs(a._seed, a._lineage, b._seed, b._lineage) is { } until
            ? Math.Min(until, Math.Min(a.NowMs, b.NowMs)) : null; // a mesma linha em dois instantes: até o mais antigo deles a história é uma só

    public LineFigures Figures(long since) => new(NowMs, _population, _births.Count(ms => ms > since), _deaths.Count(ms => ms > since), _wealth, _cities, _technologies);

    /// <summary>Os fatos depois da separação que o outro lado não viveu igual, na ordem em que aconteceram (o que os dois viveram, na mesma hora, não separa).</summary>
    public List<Fact> FactsNotIn(LineDigest there, long since)
    {
        long horizon = Math.Min(NowMs, there.NowMs);
        var known = there._facts.Where(f => f.Tick * WorldMillis.PerHour >= since).Select(Words).ToHashSet();
        return [.. _facts.Where(f => f.Tick * WorldMillis.PerHour >= since && f.Tick * WorldMillis.PerHour <= horizon && !known.Contains(Words(f)) && Closed(f))
            .OrderBy(f => f.Tick).ThenBy(f => f.Id.Value)];

        // o fato que resume o ano (#827) só existe depois da virada, com a data do último caso: antes de os dois lados virarem o ano, não separa ninguém
        bool Closed(Fact fact) => TownHistory.SeriesOf(fact) is null || (fact.Tick / _hoursPerYear + 1) * _hoursPerYear * WorldMillis.PerHour < horizon;
        static (long, WorldEventKind, string) Words(Fact fact) => (fact.Tick, fact.Kind, fact.Payload);
    }

    /// <summary>Quem vive aqui e não lá. A mesma pessoa é a de mesmo id nascida antes da separação; depois dela, o id igual é
    /// coincidência de contagem, e a mesma criança é a de mesma mãe e mesmo nome (a gravidez já era das duas histórias). <paramref name="oneLine"/>: a mesma linha em dois instantes, o id basta: quem viajou e voltou envelheceu fora e traz outra data de
    /// nascimento, e quem chegou já nascido estava em outro lugar.</summary>
    public List<OnlyHere> PeopleNotIn(LineDigest there, long since, bool oneLine = false)
    {
        var only = new List<OnlyHere>();
        foreach (var (id, person) in _people.Where(p => p.Value.Alive))
        {
            bool common = oneLine || person.Birth.TotalMilliseconds <= since;
            var other = common ? there._people.GetValueOrDefault(id)
                : person.Mother is { } mother && there._children.GetValueOrDefault((mother, person.Name)) is { } child && child.Birth.TotalMilliseconds > since ? child : null;
            // quem viajou e voltou guarda o id e o nome, com outra data de nascimento; quem veio de fora usa um id que lá é de outra pessoa
            if (common && !oneLine && other is not null && other.Birth != person.Birth && other.Name != person.Name) other = null;
            if (other is { Alive: true }) continue;
            string elsewhere = other switch
            {
                { Dead: false } => "away",
                { } => "dead",
                null => common && there._archived.TryGetValue(id, out var born) && (oneLine || born == person.Birth) ? "dead"
                    : person.Birth.TotalMilliseconds <= (oneLine ? there.NowMs : since) ? "away" : "neverBorn", // já vivia: chegou de outra linha
            };
            only.Add(new OnlyHere(new NpcId(id), person.Name, (int)((_now.TotalHours - person.Birth.TotalHours) / _now.Calendar.HoursPerYear), elsewhere));
        }
        return only;
    }
}

/// <summary>#690: duas linhas lado a lado. Só lê. Universos sem raiz comum não têm gente em comum: comparam-se os números.</summary>
public sealed record LineComparison(
    long? SharedUntilMs, LineFigures A, LineFigures B, IReadOnlyList<Fact> FactsOnlyInA, IReadOnlyList<Fact> FactsOnlyInB,
    IReadOnlyList<OnlyHere> OnlyInA, IReadOnlyList<OnlyHere> OnlyInB, int SameInBoth)
{
    /// <param name="oneLine">Os dois são a mesma linha em dois instantes, mesmo que o mais antigo tenha sido gravado pela mãe dela.</param>
    public static LineComparison Between(LineDigest a, LineDigest b, bool oneLine = false)
    {
        if (LineDigest.SharedUntilMs(a, b) is not { } since) return new LineComparison(null, a.Figures(0), b.Figures(0), [], [], [], [], 0);
        var onlyA = a.PeopleNotIn(b, since, oneLine);
        return new LineComparison(since, a.Figures(since), b.Figures(since), a.FactsNotIn(b, since), b.FactsNotIn(a, since),
            onlyA, b.PeopleNotIn(a, since, oneLine), a.Alive - onlyA.Count);
    }
}
