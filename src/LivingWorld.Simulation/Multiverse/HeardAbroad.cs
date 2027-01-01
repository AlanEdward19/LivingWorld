using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>#1282: o que a pessoa ouviu dizer (#144) atravessa com ela. O número de um fato só vale na história em que ele aconteceu: o que não é daqui passa a um
/// número negativo, sempre o mesmo para o mesmo fato, que não se confunde com nenhum daqui nem impede que ela aprenda os daqui.</summary>
internal static class HeardAbroad
{
    /// <summary>Acerta os relatos de <paramref name="body"/>, com os instantes já andados <paramref name="hours"/>, para <paramref name="world"/>. O que <paramref name="own"/>
    /// (o corpo que ela deixou aqui) já sabia volta a falar de quem falava.</summary>
    internal static void Relate(WorldState world, TravelerCapsule capsule, JsonObject body, NpcId id, Npc? own, Func<long, long?> samePerson, bool sameMap, long hours)
    {
        if (body["Psyche"] is not JsonObject psyche || Read(psyche) is not { Count: > 0 } heard) return;
        var asLeft = Read((JsonObject)capsule.Body["Psyche"]!)!; // na mesma ordem, com os instantes de lá: é por eles que se sabe se um fato é de antes da separação
        var mine = new Dictionary<long, HeardFact>();
        foreach (var known in own?.Psyche?.Heard ?? []) mine[known.Fact < 0 ? known.Fact : KeyOf(LineHere(known.Fact), known.Fact)] = known;

        var here = new List<HeardFact>(heard.Count);
        for (int i = 0; i < heard.Count; i++)
        {
            var told = heard[i];
            ulong line = LineOf(capsule.FromSeed, capsule.FromLineage, told.Fact, asLeft[i].Tick);
            long key = told.Fact < 0 ? told.Fact : KeyOf(line, told.Fact);
            if (mine.TryGetValue(key, out var known))
            {
                here.Add(told with { Fact = known.Fact, Kind = known.Kind, Who = known.Who, Whom = known.Whom, When = known.When, From = known.From, Place = known.Place });
                continue;
            }
            long who = Who(told.Who);
            here.Add(told with
            {
                Fact = told.Fact >= 0 && told.Fact < world.NextFactId && LineHere(told.Fact) == line ? told.Fact : key,
                Kind = TravelerBody.MeansTheSame(told.Kind, sameMap, told.Who < 0 || who >= 0) ? told.Kind : KnowledgeKind.None,
                Who = who,
                Whom = Who(told.Whom),
                From = Who(told.From),
                When = told.When + hours,
                Place = sameMap ? told.Place : null,
            });
        }
        psyche["Heard"] = JsonSerializer.SerializeToNode(here, WorldSnapshot.SnapshotJsonOptions);

        long Who(long person) => person < 0 ? Knowledge.Nobody : person == capsule.FromBody.Value ? id.Value : samePerson(person) ?? Knowledge.Nobody;
        ulong LineHere(long fact) => LineOf(world.Seed, world.Multiverse?.Lineage, fact, world.FindFact(new FactId(fact))?.Tick ?? long.MaxValue / WorldMillis.PerHour);
    }

    private static List<HeardFact>? Read(JsonObject psyche) => psyche["Heard"]?.Deserialize<List<HeardFact>>(WorldSnapshot.SnapshotJsonOptions);

    /// <summary>A linha em que o fato aconteceu. Numa aberta antes de o degrau guardar o número, vale a data.</summary>
    private static ulong LineOf(ulong seed, UniverseLineage? lineage, long fact, long tick) =>
        UniverseLineage.LineOf(seed, lineage, step => step.FirstFact is { } first ? fact < first : tick * WorldMillis.PerHour < step.DivergeMs);

    private static long KeyOf(ulong line, long fact) => (long)(StableHash.Mix(fact ^ (long)StableHash.Mix(unchecked((long)line))) >> 1) | long.MinValue;
}
