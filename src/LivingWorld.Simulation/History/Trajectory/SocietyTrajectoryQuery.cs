using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History.Causality;
using LivingWorld.Simulation.History.Queries;
using LivingWorld.Simulation.Observation;

namespace LivingWorld.Simulation.History.Trajectory;

/// <summary>Um elo da cadeia "por que isso aconteceu?".</summary>
public sealed record MilestoneCause(long EventId, long Tick, string Kind, string SourceSystem);

/// <summary>Um marco: do primeiro ao último evento (iguais num acontecimento único), quantos eventos o formam, a outra cidade envolvida, a
/// cadeia de causas da mais próxima até a raiz e os indicadores da cidade antes e depois (nulos sem amostra daquele lado).
/// <see cref="ChainComplete"/> falso: a causa registrada não está mais no log, ou a cadeia passou do limite. <see cref="EventId"/> nulo: a
/// fundação que nenhum evento contou e que se sabe pela própria cidade; dela não há causa.</summary>
public sealed record SocietyMilestone(
    string Kind, long FirstTick, long LastTick, int Count, long? EventId, Guid? OtherCity, string Detail,
    IReadOnlyList<MilestoneCause> Causes, IReadOnlyList<string> Systems, bool ChainComplete,
    IReadOnlyDictionary<string, double>? Before, IReadOnlyDictionary<string, double>? After);

/// <summary>A trajetória de uma cidade como aconteceu (issue #125): só com <see cref="EngineScope"/>, como <c>/history/truth</c>. O que os
/// moradores contam é outra consulta e outro tipo: <see cref="SocietyTaleQuery"/>. Leitura pura: não sorteia, não emite evento e não
/// toca o estado. Os eventos vêm de quem os guarda (o log), porque o mundo em memória não os tem.</summary>
public static class SocietyTrajectoryQuery
{
    /// <param name="events">O log, em qualquer ordem. Precisa trazer também os eventos de causa, não só os de marco.</param>
    /// <param name="series">A série anual do observatório, se houver: dela saem o antes e o depois.</param>
    public static Result<IReadOnlyList<SocietyMilestone>> Of(
        WorldState world, CityId city, IReadOnlyList<WorldEvent> events, EngineScope? scope,
        IReadOnlyList<WorldYearSample>? series = null, CausalRules? rules = null)
    {
        if (scope is null) return Result<IReadOnlyList<SocietyMilestone>>.Fail(HistoryTruthGateway.ForbiddenError);
        if (world.FindCity(city) is not { } home) return Result<IReadOnlyList<SocietyMilestone>>.Fail("City: não existe");

        var byId = new Dictionary<long, WorldEvent>();
        var open = new Dictionary<(string Kind, CityId? Other), Draft>();
        var drafts = new List<Draft>();
        foreach (var evt in events)
            if (!byId.TryGetValue(evt.EventId, out var seen) || evt.Tick < seen.Tick) byId[evt.EventId] = evt; // o id 0 é do primeiro evento do mundo e também de quem não tem id
        long? absorbedAt = SocietyMilestones.AbsorptionOf(city, events)?.Tick;
        foreach (var evt in events.Where(e => SocietyMilestones.Of(e) is not null).OrderBy(e => e.Tick).ThenBy(e => e.EventId))
        {
            var kind = SocietyMilestones.Of(evt)!;
            // Do mundo inteiro, só o que ela viveu; absorvida sem a data no log, não dá para saber e não se afirma.
            if (kind.WorldWide && home.MergedIntoCityId is not null && !(evt.Tick <= absorbedAt)) continue;
            foreach (var role in kind.Roles(world, evt, evt.Payload.Split('|')))
            {
                if (role.City != city) continue;
                long year = evt.Tick / world.Calendar.HoursPerYear;
                if (kind.Episode && open.TryGetValue((role.Kind, role.Other), out var draft) && year - draft.LastYear <= 1)
                {
                    draft.Add(evt, year);
                    continue;
                }

                drafts.Add(draft = new Draft(role, evt, year));
                if (kind.Episode) open[(role.Kind, role.Other)] = draft;
            }
        }

        int maxDepth = (rules ?? CausalRules.Default).MaxCauseChainDepth;
        var samples = SamplesOf(city, series);
        return Result<IReadOnlyList<SocietyMilestone>>.Ok(UntoldFoundings(world, city, events, samples)
            .Concat(drafts.Select(d => Finish(d, byId, maxDepth, samples))).OrderBy(m => m.FirstTick).ToList());
    }

    /// <summary>As fundações que o log não conta (nem todo sistema que funda cidade grava o evento), tiradas do que a cidade-filha guarda.</summary>
    private static IEnumerable<SocietyMilestone> UntoldFoundings(
        WorldState world, CityId city, IReadOnlyList<WorldEvent> events, List<(long Tick, IReadOnlyDictionary<string, double> Metrics)> samples)
    {
        var told = SocietyMilestones.FoundedIn(events);
        foreach (var daughter in world.Cities.OrderBy(c => c.FoundedAtTick).ThenBy(c => c.Id.Value))
        {
            if (daughter.FoundedFromCityId is not { } mother || (daughter.Id != city && mother != city) || told.Contains(daughter.Id)) continue;
            bool born = daughter.Id == city;
            var (before, after) = Around(samples, daughter.FoundedAtTick, daughter.FoundedAtTick);
            yield return new SocietyMilestone(born ? SocietyMilestones.Founded : SocietyMilestones.DaughterFounded,
                daughter.FoundedAtTick, daughter.FoundedAtTick, 1, null, (born ? mother : daughter.Id).Value, "", [], [], false, before, after);
        }
    }

    private sealed class Draft(MilestoneRole role, WorldEvent first, long year)
    {
        public MilestoneRole Role { get; } = role;
        public WorldEvent First { get; } = first;
        public long LastTick { get; private set; } = first.Tick;
        public long LastYear { get; private set; } = year;
        public int Count { get; private set; } = 1;

        /// <summary>O evento que explica o marco: o primeiro dele com causa registrada; sem nenhum, o primeiro.</summary>
        public WorldEvent Anchor { get; private set; } = first;

        public void Add(WorldEvent evt, long year)
        {
            Count++;
            LastTick = evt.Tick;
            LastYear = year;
            if (Anchor.CauseEventId is null && evt.CauseEventId is not null) Anchor = evt;
        }
    }

    private static SocietyMilestone Finish(
        Draft d, Dictionary<long, WorldEvent> byId, int maxDepth, List<(long Tick, IReadOnlyDictionary<string, double> Metrics)> samples)
    {
        var (chain, complete) = CausalProvenance.ChainOf(byId, d.Anchor, maxDepth);
        var (before, after) = Around(samples, d.First.Tick, d.LastTick);
        return new SocietyMilestone(
            d.Role.Kind, d.First.Tick, d.LastTick, d.Count, d.Anchor.EventId, d.Role.Other?.Value, d.Anchor.Payload,
            chain.Select(e => new MilestoneCause(e.EventId, e.Tick, e.Kind.ToString(), e.SourceSystem)).ToList(),
            chain.Select(e => e.SourceSystem).Prepend(d.Anchor.SourceSystem).Distinct().Order(StringComparer.Ordinal).ToList(),
            complete, before, after);
    }

    /// <summary>A última amostra antes de <paramref name="first"/> e a primeira a partir de <paramref name="last"/>.</summary>
    private static (IReadOnlyDictionary<string, double>? Before, IReadOnlyDictionary<string, double>? After) Around(
        List<(long Tick, IReadOnlyDictionary<string, double> Metrics)> samples, long first, long last)
    {
        IReadOnlyDictionary<string, double>? before = null;
        foreach (var (tick, metrics) in samples)
        {
            if (tick < first) before = metrics;
            else if (tick >= last) return (before, metrics);
        }

        return (before, null);
    }

    private static List<(long, IReadOnlyDictionary<string, double>)> SamplesOf(CityId city, IReadOnlyList<WorldYearSample>? series)
    {
        string id = city.ToString();
        var samples = new List<(long, IReadOnlyDictionary<string, double>)>();
        foreach (var year in series ?? [])
            if (year.Cities.FirstOrDefault(c => c.Id == id) is { } sample) samples.Add((year.Tick, sample.Metrics));
        return samples;
    }
}
