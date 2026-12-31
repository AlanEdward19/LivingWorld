using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History;

namespace LivingWorld.Simulation.Narrative;

/// <summary>Agrega <see cref="Fact"/>s por `(local, período)` e ordena por significância antes
/// da renderização textual. Reusa <see cref="HistoryIndex.ByYear"/> para
/// não varrer <c>WorldState.Facts</c> por completo — mesma disciplina de custo aplicada em
/// outros pontos de consulta.</summary>
public static class WindowedHistoryAggregator
{
    /// <summary>Retorna os <paramref name="topK"/> fatos mais significativos de
    /// <paramref name="location"/> (ou de qualquer local, se <c>null</c>) dentro de
    /// <c>[periodStartTick, periodEndTick)</c>, ordenados por significância decrescente
    /// (desempate por <see cref="FactId"/> crescente, para determinismo).</summary>
    public static IReadOnlyList<Fact> TopFacts(
        WorldState world, CityId? location, long periodStartTick, long periodEndTick, int topK)
    {
        if (topK <= 0)
            return [];

        long startYear = periodStartTick / world.Calendar.HoursPerYear;
        long endYear = periodEndTick / world.Calendar.HoursPerYear;

        var candidates = new List<Fact>();
        foreach (int year in world.HistoryIndex.YearsBetween(startYear, endYear)) // só os anos com fato: a janela vem de fora e pode ser absurda
        {
            foreach (var factId in world.HistoryIndex.ByYear(year))
            {
                var fact = world.FindFact(factId);
                if (fact is null)
                    continue;
                if (fact.Tick < periodStartTick || fact.Tick >= periodEndTick)
                    continue;
                if (location is not null && fact.Location != location)
                    continue;
                candidates.Add(fact);
            }
        }

        return candidates
            .OrderByDescending(f => f.Significance)
            .ThenBy(f => f.Id.Value)
            .Take(topK)
            .ToList();
    }
}
