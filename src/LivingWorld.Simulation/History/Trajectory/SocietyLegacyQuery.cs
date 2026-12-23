using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History.Queries;

namespace LivingWorld.Simulation.History.Trajectory;

/// <summary>Uma cidade que nasceu desta. <see cref="LivesOnIn"/>: ela mesma, a cidade que a absorveu, ou nulo se também acabou.</summary>
public sealed record LegacyDaughter(Guid City, long FoundedAtTick, Guid? LivesOnIn);

/// <summary>Uma técnica que a sociedade usou e as cidades vivas que ainda a usam. <see cref="FromHere"/>: foi descoberta aqui.
/// <see cref="PassedToHeir"/>: a herdeira só passou a usá-la por ter absorvido esta cidade.</summary>
public sealed record LegacyTechnology(string Key, string Category, int CultureId, bool FromHere, bool PassedToHeir, IReadOnlyList<Guid> UsedBy);

/// <summary>O que sobrou de uma sociedade extinta. <see cref="FounderDescendants"/>: gente viva da linhagem de quem a fundou, o próprio
/// fundador incluído; nulo quando a fundação não teve fundador conhecido.</summary>
public sealed record SocietyLegacy(
    Guid? Heir, long? EndedAtTick, IReadOnlyList<LegacyDaughter> Daughters, IReadOnlyList<LegacyTechnology> Technologies, int? FounderDescendants);

/// <summary>O legado de uma cidade que acabou, por fusão ou por ficar sem ninguém (issue #125, fatia D). É verdade do motor, como
/// <see cref="SocietyTrajectoryQuery"/>: exige o mesmo escopo. Cidade viva não tem legado (devolve nulo). Leitura pura.</summary>
public static class SocietyLegacyQuery
{
    public static Result<SocietyLegacy?> Of(WorldState world, CityId id, IReadOnlyList<WorldEvent> events, EngineScope? scope)
    {
        if (scope is null) return Result<SocietyLegacy?>.Fail(HistoryTruthGateway.ForbiddenError);
        if (world.FindCity(id) is not { } city) return Result<SocietyLegacy?>.Fail("City: não existe");
        bool merged = city.MergedIntoCityId is not null;
        if (!merged && Inhabited(world, id)) return Result<SocietyLegacy?>.Ok(null);

        var heir = merged ? Survivor(world, id) : null;
        var end = events.FirstOrDefault(e => e.Kind == WorldEventKind.CityMerged && e.Payload.StartsWith(id.Value + "|", StringComparison.Ordinal));
        var daughters = world.Cities.Where(c => c.FoundedFromCityId == id).OrderBy(c => c.FoundedAtTick).ThenBy(c => c.Id.Value)
            .Select(c => new LegacyDaughter(c.Id.Value, c.FoundedAtTick, Survivor(world, c.Id)?.Value)).ToList();
        return Result<SocietyLegacy?>.Ok(new SocietyLegacy(
            heir?.Value, end?.Tick, daughters, Technologies(world, id, end, events), FounderDescendants(world, city.FounderId)));
    }

    private static bool Inhabited(WorldState world, CityId id) =>
        world.FindCity(id)!.AggregatePool.Count > 0 || world.Npcs.Any(n => n.IsAlive && n.City == id);

    /// <summary>A cidade viva em que <paramref name="id"/> continua: ela mesma ou a última da fila de fusões; nulo se ninguém mora lá.</summary>
    private static CityId? Survivor(WorldState world, CityId id) =>
        world.FindActiveCity(id) is { } active && Inhabited(world, active.Id) ? active.Id : null;

    private static List<LegacyTechnology> Technologies(WorldState world, CityId id, WorldEvent? end, IReadOnlyList<WorldEvent> events)
    {
        var used = new HashSet<(int Culture, string Key)>();
        var passed = new HashSet<(int Culture, string Key)>();
        foreach (var evt in events)
        {
            if (evt.Kind != WorldEventKind.TechnologyAdopted || evt.Payload.Split('|') is not { Length: >= 3 } p || !int.TryParse(p[1], out int culture)) continue;
            if (Guid.TryParse(p[0], out var adopter) && adopter == id.Value) used.Add((culture, p[2]));
            if (end is not null && evt.CauseEventId == end.EventId) passed.Add((culture, p[2]));
        }

        var result = new List<LegacyTechnology>();
        foreach (var tech in world.Technologies)
        {
            var key = (tech.Culture.Id, tech.Vector.Key);
            if (tech.OriginCity != id && !used.Contains(key) && !passed.Contains(key) && !tech.AdoptedBy.Contains(id)) continue;
            result.Add(new LegacyTechnology(tech.Vector.Key, tech.Category, tech.Culture.Id, tech.OriginCity == id, passed.Contains(key),
                tech.AdoptedBy.Where(c => c != id && Inhabited(world, c)).Select(c => c.Value).Order().ToList()));
        }

        return result;
    }

    /// <summary>Conta pelos nascimentos guardados na história (os mortos antigos já saíram do mundo e levariam o elo com eles) e, para quem
    /// nasceu antes de a história começar, pelos pais que a pessoa ainda traz.</summary>
    private static int? FounderDescendants(WorldState world, long? founder)
    {
        if (founder is not { } first) return null;
        var line = new HashSet<long> { first };
        foreach (var factId in world.HistoryIndex.ByKind(WorldEventKind.Birth))
            if (world.FindFact(factId) is { Participants: [var child, .. var parents] } && parents.Any(p => line.Contains(p.Value))) line.Add(child.Value);
        int alive = 0;
        foreach (var npc in world.Npcs.OrderBy(n => n.Id.Value))
        {
            if (npc.MotherId is { } m && line.Contains(m.Value) || npc.FatherId is { } f && line.Contains(f.Value)) line.Add(npc.Id.Value);
            if (npc.IsAlive && line.Contains(npc.Id.Value)) alive++;
        }

        return alive;
    }
}
