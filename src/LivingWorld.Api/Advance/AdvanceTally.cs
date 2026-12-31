using System.Globalization;
using LivingWorld.Api.Visual.Catalogs;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History;
using LivingWorld.Simulation.Observation;

namespace LivingWorld.Api.Advance;

/// <summary>Uma linha do resumo. <paramref name="NpcId"/>, <paramref name="CityId"/> e a célula são o caminho para ver a coisa; <paramref name="Mine"/>: é de quem importa.</summary>
public sealed record AdvanceEntry(long AtMs, string Text, long? NpcId = null, string? CityId = null, int? X = null, int? Y = null, bool Mine = false);

public sealed record AdvanceSectionView(string Id, string Label, long Count, IReadOnlyList<AdvanceEntry> Entries);

/// <summary>Um ponto do gráfico: a gente do mundo no instante e quem nasceu e morreu desde o ponto anterior.</summary>
public sealed record AdvancePoint(long AtMs, long People, long Births, long Deaths);

public sealed record AdvanceSummary(long FromMs, long ToMs, long PeopleBefore, long PeopleAfter, long HomesBefore, long HomesAfter,
    IReadOnlyList<AdvanceSectionView> Sections, IReadOnlyList<AdvancePoint> Chart);

/// <summary>#1466: o que aconteceu durante um avanço, contado à medida que o motor o diz: o registro sai da memória a cada gravação e os mortos vão para o arquivo.
/// Só lê o mundo.</summary>
public sealed class AdvanceTally(WorldState world, AdvanceOptions options, Func<NpcId, string?> matters)
{
    private sealed class Section(AdvanceSection of)
    {
        public AdvanceSection Of => of;
        public long Count;
        public readonly Queue<AdvanceEntry> Mine = new(), Others = new();
    }

    private readonly List<Section> _sections = [.. options.Sections.Select(s => new Section(s))];
    private readonly Dictionary<WorldEventKind, List<Section>> _byKind = [];
    private readonly List<AdvancePoint> _chart = [];
    private readonly long _from = world.CurrentDate.TotalMilliseconds, _people = PeopleOf(world), _homes = HomesOf(world);
    private long _sinceBirths, _sinceDeaths, _skipped;
    private int _stride = 1;

    public long Births { get; private set; }
    public long Deaths { get; private set; }

    /// <summary>Os marcos antes do primeiro acontecimento.</summary>
    public AdvanceTally Begin()
    {
        foreach (var section in _sections)
            foreach (var kind in section.Of.Kinds)
            {
                if (!_byKind.TryGetValue(kind, out var list)) _byKind[kind] = list = [];
                list.Add(section);
            }
        _chart.Add(new AdvancePoint(_from, _people, 0, 0));
        return this;
    }

    public static long PeopleOf(WorldState world) => world.AliveNpcIndex.Alive.Count + world.Cities.Sum(c => (long)c.AggregatePool.Count);

    private static long HomesOf(WorldState world) => world.Households.Count(h => !h.IsEmpty);

    /// <summary>De gente? Bicho e planta também nascem e morrem, com outra origem.</summary>
    public static bool OfPeople(WorldEvent evt) =>
        evt.Kind == WorldEventKind.Birth ? evt.SourceSystem == YearEventTally.BirthSource
        : !AdvanceOptions.Deaths.Contains(evt.Kind) || evt.SourceSystem == YearEventTally.DeathSource;

    public void Hear(WorldEvent evt)
    {
        if (!_byKind.TryGetValue(evt.Kind, out var sections) || !OfPeople(evt)) return;
        bool death = AdvanceOptions.Deaths.Contains(evt.Kind);
        if (evt.Kind == WorldEventKind.Birth) { Births++; _sinceBirths++; }
        else if (death) { Deaths++; _sinceDeaths++; }
        var people = PeopleIn(world, evt);
        bool mine = people.Any(p => matters(p) is not null);
        AdvanceEntry? entry = null;
        foreach (var section in sections)
        {
            section.Count++;
            var list = mine ? section.Mine : section.Others;
            list.Enqueue(entry ??= Tell(evt, people, mine));
            if (list.Count > options.EntriesPerSection) list.Dequeue();
        }
    }

    private AdvanceEntry Tell(WorldEvent evt, IReadOnlyList<NpcId> people, bool mine)
    {
        var city = EventPeople.CityOf(evt) ?? (people.Count > 0 ? world.FindNpc(people[0])?.City : null);
        var cell = EventInvolvementReader.WorkCell(evt);
        return new AdvanceEntry(world.CurrentDate.TotalMilliseconds, TextOf(world, evt, people, city), people.Count > 0 ? people[0].Value : null,
            city?.Value.ToString(), cell?.X, cell?.Y, mine);
    }

    /// <summary>De quem o acontecimento fala, com a pessoa principal na frente (no nascimento, quem nasceu; depois a mãe e o pai).</summary>
    public static IReadOnlyList<NpcId> PeopleIn(WorldState world, WorldEvent evt) => evt.Kind == WorldEventKind.Birth
        ? [.. evt.Payload.Split('|').Take(3).Select(f => long.TryParse(f, CultureInfo.InvariantCulture, out long id) ? id : -1).Where(id => id >= 0).Select(id => new NpcId(id))]
        : EventPeople.Of(evt, world);

    /// <summary>O acontecimento em uma frase, com o nome de quem o viveu.</summary>
    public static string TextOf(WorldState world, WorldEvent evt, IReadOnlyList<NpcId>? of = null, CityId? at = null)
    {
        var people = of ?? PeopleIn(world, evt);
        string? Name(int i) => i < people.Count ? world.FindNpc(people[i])?.Name : null;
        if (Name(0) is { } who)
        {
            if (evt.Kind == WorldEventKind.Birth) return Name(1) is { } mother ? $"Nasceu {who}, de {mother}" : $"Nasceu {who}";
            if (AdvanceOptions.Deaths.Contains(evt.Kind))
            {
                int age = world.FindNpc(people[0])!.AgeYears(world.CurrentDate);
                return string.Create(CultureInfo.InvariantCulture, $"Morreu {who}, com {age} {(age == 1 ? "ano" : "anos")}{CauseOf(evt.Kind)}");
            }
            if (evt.Kind == WorldEventKind.Marriage && Name(1) is { } spouse) return $"{who} e {spouse} se casaram";
        }
        string said = LivingEventPresentationCatalog.Describe(evt);
        string? where = (at ?? EventPeople.CityOf(evt)) is { } id ? world.Cities.FirstOrDefault(c => c.Id == id)?.Name : null;
        if (evt.Kind == WorldEventKind.PieceInvented && evt.Payload.Split('|') is { Length: > 2 } piece && piece[2].Length > 0) said = $"{said}: {piece[2]}";
        return where is null ? said : $"{said} ({where})";
    }

    private static string CauseOf(WorldEventKind kind) => kind switch
    {
        WorldEventKind.Starvation => ", de fome",
        WorldEventKind.Dehydration => ", de sede",
        WorldEventKind.Exhaustion => ", de exaustão",
        WorldEventKind.Disease => ", de doença",
        WorldEventKind.MaternalDeath => ", no parto",
        WorldEventKind.Accident => ", num acidente",
        WorldEventKind.OldAge => ", de velhice",
        WorldEventKind.Homicide => ", num homicídio",
        WorldEventKind.Executed => ", por execução",
        _ => "",
    };

    /// <summary>Uma virada de mês: mais um ponto do gráfico. Cheio, os pontos se juntam de dois em dois e os próximos vêm mais espaçados.</summary>
    public void Sample(bool last = false)
    {
        if (!last && ++_skipped < _stride) return;
        _skipped = 0;
        long now = world.CurrentDate.TotalMilliseconds;
        if (now == _chart[^1].AtMs) return;
        _chart.Add(new AdvancePoint(now, PeopleOf(world), _sinceBirths, _sinceDeaths));
        (_sinceBirths, _sinceDeaths) = (0, 0);
        if (last || _chart.Count <= options.ChartPoints) return;
        var merged = new List<AdvancePoint> { _chart[0] };
        for (int i = 2; i < _chart.Count; i += 2)
            merged.Add(_chart[i] with { Births = _chart[i].Births + _chart[i - 1].Births, Deaths = _chart[i].Deaths + _chart[i - 1].Deaths });
        if (_chart.Count % 2 == 0) merged.Add(_chart[^1]);
        _chart.Clear();
        _chart.AddRange(merged);
        _stride *= 2;
    }

    public AdvanceSummary Close()
    {
        Sample(last: true);
        return new AdvanceSummary(_from, world.CurrentDate.TotalMilliseconds, _people, PeopleOf(world), _homes, HomesOf(world),
            [.. _sections.Where(s => s.Count > 0).Select(s => new AdvanceSectionView(s.Of.Id, s.Of.Label, s.Count, [.. s.Mine.Reverse(), .. s.Others.Reverse()]))], [.. _chart]);
    }
}
