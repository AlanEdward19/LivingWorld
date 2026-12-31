using System.Globalization;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.History.Trajectory;

/// <summary>O que um evento é para uma cidade: o papel dela, a outra cidade da história e a pessoa que o começou (quem fundou, quem adoeceu
/// primeiro), se houver.</summary>
internal readonly record struct MilestoneRole(CityId City, string Kind, CityId? Other = null, NpcId? Person = null);

/// <summary>Um tipo de marco: como o evento vira papel de cidade. <see cref="Episode"/>: muitos eventos pequenos (mortes de fome, partidas)
/// formam um marco só, do primeiro ao último ano seguido em que acontecem.</summary>
internal sealed record MilestoneKind(bool Episode, Func<WorldState, WorldEvent, string[], IEnumerable<MilestoneRole>> Roles)
{
    /// <summary>Acontecimento do mundo inteiro: o evento não diz cidade nenhuma.</summary>
    public bool WorldWide { get; init; }
}

/// <summary>Os marcos da trajetória de uma sociedade (issue #125), num registro aberto: um sistema novo que transforma cidades (cultura,
/// organização, governo, tratado) acrescenta uma linha aqui e aparece na trajetória, sem mexer na consulta.</summary>
public static class SocietyMilestones
{
    public const string Founded = "founded", DaughterFounded = "daughter_founded", MergedInto = "merged_into", Absorbed = "absorbed",
        Famine = "famine", Thirst = "thirst", Emigration = "emigration", Arrival = "arrival",
        OutbreakStarted = "outbreak_started", OutbreakEnded = "outbreak_ended",
        TechnologyDiscovered = "technology_discovered", TechnologyAdopted = "technology_adopted",
        SkyImpact = "sky_impact", GridFailure = "grid_failure", WorldEnded = "world_ended";

    /// <summary>Os marcos que um cenário pode citar.</summary>
    public static IReadOnlyList<string> Names { get; } = [Founded, DaughterFounded, MergedInto, Absorbed, Famine, Thirst, Emigration, Arrival, OutbreakStarted, OutbreakEnded,
        TechnologyDiscovered, TechnologyAdopted, SkyImpact, GridFailure, WorldEnded];

    private static readonly SortedDictionary<WorldEventKind, MilestoneKind> Kinds = new()
    {
        [WorldEventKind.SettlementFounded] = Pair(Founded, DaughterFounded),
        [WorldEventKind.CityMerged] = Pair(MergedInto, Absorbed),
        [WorldEventKind.Starvation] = new(true, (world, _, p) => At(CityAt(p, 2) ?? HomeOf(world, p), Famine)),
        [WorldEventKind.Dehydration] = new(true, (world, _, p) => At(CityAt(p, 2) ?? HomeOf(world, p), Thirst)),
        [WorldEventKind.Emigrated] = new(true, Emigrants),
        [WorldEventKind.OutbreakStarted] = new(false, (_, _, p) => At(CityAt(p, 2), OutbreakStarted, PersonAt(p, 1))),
        [WorldEventKind.OutbreakEnded] = new(false, (_, _, p) => At(CityAt(p, 1), OutbreakEnded)),
        [WorldEventKind.TechnologyDiscovered] = new(false, (_, _, p) => At(CityAt(p, 0), TechnologyDiscovered)),
        [WorldEventKind.TechnologyAdopted] = new(false, (_, _, p) => At(CityAt(p, 0), TechnologyAdopted)),
        [WorldEventKind.AsteroidImpact] = Everywhere(SkyImpact),
        [WorldEventKind.GridFailure] = Everywhere(GridFailure),
        [WorldEventKind.WorldEnded] = Everywhere(WorldEnded),
    };

    /// <summary>Os tipos de evento que viram marco: quem lê um log grande pode filtrar por eles antes.</summary>
    public static IReadOnlyCollection<WorldEventKind> EventKinds => Kinds.Keys;

    /// <summary>O marco que este evento é, ou nulo. Bicho também nasce e morre de fome no mesmo log, e o id dele é igual ao de alguma
    /// pessoa: a fome dele não é da cidade.</summary>
    internal static MilestoneKind? Of(WorldEvent evt) =>
        evt.SourceSystem == Ecology.FaunaLifecycleSystem.SystemName ? null : Kinds.GetValueOrDefault(evt.Kind);

    /// <summary>O evento em que <paramref name="city"/> foi absorvida por outra, se está no log.</summary>
    internal static WorldEvent? AbsorptionOf(CityId city, IReadOnlyList<WorldEvent> events) =>
        events.FirstOrDefault(e => e.Kind == WorldEventKind.CityMerged && CityAt(e.Payload.Split('|'), 0) == city);

    /// <summary>As cidades cuja fundação está no log.</summary>
    internal static HashSet<CityId> FoundedIn(IReadOnlyList<WorldEvent> events) =>
        events.Where(e => e.Kind == WorldEventKind.SettlementFounded).Select(e => CityAt(e.Payload.Split('|'), 0)).OfType<CityId>().ToHashSet();

    private static MilestoneKind Pair(string first, string second) => new(false, (_, _, p) =>
        CityAt(p, 0) is { } a && CityAt(p, 1) is { } b ? [new MilestoneRole(a, first, b, PersonAt(p, 2)), new MilestoneRole(b, second, a)] : []);

    /// <summary>Marco de toda cidade já fundada; a consulta tira o que veio depois de a cidade ser absorvida.</summary>
    private static MilestoneKind Everywhere(string kind) => new(false, (world, evt, _) => world.Cities
        .Where(c => c.FoundedAtTick <= evt.Tick).OrderBy(c => c.Id.Value).Select(c => new MilestoneRole(c.Id, kind)))
    { WorldWide = true };

    /// <summary><c>pessoa|destino ou "fora"|origem</c>. Log de antes da #125 não traz a origem: quem saiu do mundo guarda a cidade em que
    /// vivia; de quem trocou de cidade só se sabe a chegada.</summary>
    private static IEnumerable<MilestoneRole> Emigrants(WorldState world, WorldEvent evt, string[] p)
    {
        var destination = CityAt(p, 1);
        var origin = CityAt(p, 2) ?? (destination is null ? HomeOf(world, p) : null);
        if (origin is { } from) yield return new MilestoneRole(from, Emigration, destination);
        if (destination is { } to) yield return new MilestoneRole(to, Arrival, origin);
    }

    private static IEnumerable<MilestoneRole> At(CityId? city, string kind, NpcId? person = null) =>
        city is { } id ? [new MilestoneRole(id, kind, Person: person)] : [];

    private static NpcId? PersonAt(string[] p, int index) =>
        index < p.Length && long.TryParse(p[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out long id) && id >= 0 ? new NpcId(id) : null;

    private static CityId? HomeOf(WorldState world, string[] p) =>
        p.Length > 0 && long.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long id)
        && world.FindNpc(new NpcId(id)) is { } npc && npc.City != default ? npc.City : null;

    private static CityId? CityAt(string[] p, int index) =>
        index < p.Length && Guid.TryParse(p[index], out var id) && id != Guid.Empty ? new CityId(id) : null;
}
