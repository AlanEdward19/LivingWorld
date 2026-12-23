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
        var inhabited = Inhabited(world);
        if (!merged && inhabited.Contains(id)) return Result<SocietyLegacy?>.Ok(null);

        var heir = merged ? Survivor(world, inhabited, id) : null;
        var end = SocietyMilestones.AbsorptionOf(id, events);
        var daughters = world.Cities.Where(c => c.FoundedFromCityId == id).OrderBy(c => c.FoundedAtTick).ThenBy(c => c.Id.Value)
            .Select(c => new LegacyDaughter(c.Id.Value, c.FoundedAtTick, Survivor(world, inhabited, c.Id)?.Value)).ToList();
        return Result<SocietyLegacy?>.Ok(new SocietyLegacy(
            heir?.Value, end?.Tick, daughters, Technologies(world, inhabited, id, end, events), FounderDescendants(world, city.FounderId)));
    }

    /// <summary>As cidades com alguém, numa passada pela população: perguntar por cidade custaria pessoas × cidades × técnicas.</summary>
    private static HashSet<CityId> Inhabited(WorldState world)
    {
        var inhabited = world.Cities.Where(c => c.AggregatePool.Count > 0).Select(c => c.Id).ToHashSet();
        foreach (var npc in world.Npcs)
            if (npc.IsAlive) inhabited.Add(npc.City);
        return inhabited;
    }

    /// <summary>A cidade viva em que <paramref name="id"/> continua: ela mesma ou a última da fila de fusões; nulo se ninguém mora lá.</summary>
    private static CityId? Survivor(WorldState world, HashSet<CityId> inhabited, CityId id) =>
        world.FindActiveCity(id) is { } active && inhabited.Contains(active.Id) ? active.Id : null;

    private static List<LegacyTechnology> Technologies(
        WorldState world, HashSet<CityId> inhabited, CityId id, WorldEvent? end, IReadOnlyList<WorldEvent> events)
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
                tech.AdoptedBy.Where(c => c != id && inhabited.Contains(c)).Select(c => c.Value).Order().ToList()));
        }

        return result;
    }

    /// <summary>Quem nasceu e de quem, pelo registro do nascimento (<c>filho|mãe|pai|casa</c>); nulo no de bicho, que tem três ids de animal, e
    /// no de planta, dois. A lista de participantes do fato não serve: nela o pai vem antes do filho.</summary>
    internal static (long Child, long Mother, long Father)? BirthOf(Fact fact) =>
        fact.Payload.Split('|') is { Length: >= 4 } p && long.TryParse(p[0], out long child) && long.TryParse(p[1], out long mother) && long.TryParse(p[2], out long father)
            ? (child, mother, father) : null;

    /// <summary>Conta pelos nascimentos guardados na história (os mortos antigos já saíram do mundo e levariam o elo com eles) e, para quem
    /// nasceu antes de a história começar, pelos pais que a pessoa ainda traz.</summary>
    private static int? FounderDescendants(WorldState world, long? founder)
    {
        if (founder is not { } first) return null;
        var line = new HashSet<long> { first };
        foreach (var fact in world.Facts) // em ordem de tempo: os pais entram na linha antes dos filhos
            if (fact.Kind == WorldEventKind.Birth && BirthOf(fact) is var (child, mother, father) && (line.Contains(mother) || line.Contains(father))) line.Add(child);
        int alive = 0;
        foreach (var npc in world.Npcs.OrderBy(n => n.Id.Value))
        {
            if (npc.MotherId is { } m && line.Contains(m.Value) || npc.FatherId is { } f && line.Contains(f.Value)) line.Add(npc.Id.Value);
            if (npc.IsAlive && line.Contains(npc.Id.Value)) alive++;
        }

        return alive;
    }
}
