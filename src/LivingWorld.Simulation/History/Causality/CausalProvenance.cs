using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.History.Causality;

/// <summary>Resolução sob demanda de <c>RootCauseEventId</c> — percorre
/// <see cref="WorldEvent.CauseEventId"/> sem grafo persistido à parte.</summary>
public static class CausalProvenance
{
    public static long? ResolveRootCauseEventId(
        IReadOnlyList<WorldEvent> events, long eventId, int maxDepth)
    {
        if (maxDepth <= 0)
            throw new CausalChainTooDeepException(eventId, maxDepth);

        var byId = new Dictionary<long, WorldEvent>(events.Count);
        foreach (var evt in events)
            byId[evt.EventId] = evt;

        if (!byId.TryGetValue(eventId, out var current))
            return null;

        var visited = new HashSet<long> { current.EventId };
        int depth = 0;

        while (current.CauseEventId is long causeId)
        {
            depth++;
            if (depth > maxDepth || !visited.Add(causeId))
                throw new CausalChainTooDeepException(current.EventId, maxDepth);

            if (!byId.TryGetValue(causeId, out var cause))
                return causeId;

            current = cause;
        }

        return current.EventId;
    }

    public static long? ResolveRootCauseEventId(
        IReadOnlyList<WorldEvent> events, long eventId, CausalRules rules) =>
        ResolveRootCauseEventId(events, eventId, rules.MaxCauseChainDepth);

    /// <summary>As causas de <paramref name="evt"/>, da mais próxima até a raiz, sem ele. Para leitura: em vez de lançar, devolve o que
    /// há e <c>Complete</c> falso quando a causa não está no log, a cadeia se repete ou passa de <paramref name="maxDepth"/>.</summary>
    public static (IReadOnlyList<WorldEvent> Causes, bool Complete) ChainOf(
        IReadOnlyDictionary<long, WorldEvent> byId, WorldEvent evt, int maxDepth)
    {
        var causes = new List<WorldEvent>();
        var visited = new HashSet<long> { evt.EventId };
        while (evt.CauseEventId is long causeId)
        {
            if (causes.Count >= maxDepth || !visited.Add(causeId) || !byId.TryGetValue(causeId, out var cause)) return (causes, false);
            causes.Add(evt = cause);
        }

        return (causes, true);
    }
}
