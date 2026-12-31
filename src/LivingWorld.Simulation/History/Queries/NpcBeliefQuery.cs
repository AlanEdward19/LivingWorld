using System.Runtime.CompilerServices;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.History;
using LivingWorld.Domain.History.Distortion;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.History.Queries;

/// <summary>Consulta de crença agregada de um NPC para montar contexto de LLM
/// — mesma separação Verdade/Crença de <see cref="HistoryBeliefQuery"/>: só entra o
/// relato distorcido do cânone da cidade do NPC (<see
/// cref="DistortedReport.MoralizedNarrativeSeed"/>), nunca <see cref="HistoryTruthQuery"/> nem
/// <see cref="Fact.Payload"/> bruto. Um fato que nunca virou <see cref="ReportState"/> no cânone
/// da cidade do NPC (segredo conhecido só por outro NPC/outra comunidade) simplesmente não tem
/// slot pra iterar — fica fora do prompt sem checagem extra.</summary>
public static class NpcBeliefQuery
{
    private sealed record CachedCanon(IReadOnlyList<ReportState> Slots, int FactCount, IReadOnlyList<string> Beliefs, IReadOnlyList<Knowledge> Known);
    private static readonly ConditionalWeakTable<WorldState, Dictionary<CityId, CachedCanon>> Caches = new();

    private static readonly CachedCanon Nothing = new([], 0, Array.Empty<string>(), Array.Empty<Knowledge>());

    /// <summary>O texto das crenças: contexto da LLM e inspeção. O motor de decisão lê <see cref="KnowledgeOf"/>.</summary>
    public static IReadOnlyList<string> BeliefsOf(WorldState world, NpcId npcId) => CanonOf(world, npcId).Beliefs;

    /// <summary>#145: as mesmas crenças pelo tipo (só as que têm tipo), sem texto.</summary>
    public static IReadOnlyList<Knowledge> KnowledgeOf(WorldState world, NpcId npcId) => CanonOf(world, npcId).Known;

    private static CachedCanon CanonOf(WorldState world, NpcId npcId)
    {
        var npc = world.FindNpc(npcId);
        if (npc is null) return Nothing;

        var city = world.FindCity(npc.City);
        if (city is null) return Nothing;

        if (!world.HistoryRules.Enabled || city.CanonSlots.Count == 0) return Nothing;

        var cache = Caches.GetOrCreateValue(world);
        if (cache.TryGetValue(city.Id, out var cached)
            && ReferenceEquals(cached.Slots, city.CanonSlots) && cached.FactCount == world.Facts.Count)
            return cached;

        var beliefs = new List<string>();
        var known = new List<Knowledge>();
        foreach (var slot in city.CanonSlots)
        {
            var belief = HistoryBeliefQuery.BeliefOf(world, city.Id, slot.OriginFactId);
            if (!belief.IsSuccess) continue;
            var report = belief.Value!;
            if (!string.IsNullOrEmpty(report.MoralizedNarrativeSeed)) beliefs.Add(report.MoralizedNarrativeSeed);
            if (report.Kind != KnowledgeKind.None)
                known.Add(new Knowledge(report.Kind, Importance: (int)Math.Round(Math.Clamp(report.DistortedMagnitude, 0, 1) * 100), Tick: report.DistortedTick));
        }
        var result = new CachedCanon(city.CanonSlots, world.Facts.Count,
            beliefs.Count == 0 ? Array.Empty<string>() : beliefs, known.Count == 0 ? Array.Empty<Knowledge>() : known);
        // Hop-0 materialization is pure. Later hops consume distortion RNG, so keep their existing execution semantics.
        if (city.CanonSlots.All(slot => slot.HopCount == 0)) cache[city.Id] = result;
        return result;
    }
}
