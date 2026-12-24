using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Population.Trades;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Naming;

/// <summary>#61: com o bloco <c>EmergentNames</c>, a coisa ganha nome na hora em que nasce ou em que um povo a aprende
/// (<see cref="Denominating.AtBirth(WorldState, TickContext, string, int, long?)"/>). Esta passada mensal só acha quem a conheceu de outro jeito: quem
/// casou ou nasceu numa linhagem, e o mundo salvo de antes do bloco. O fato é canônico e não muda depois; culturas diferentes chamam a mesma
/// coisa por nomes diferentes. Coisa de tipo novo entra com uma linha em <see cref="Sources"/>.</summary>
[LivingCapability("EMERGENT_NAMES", Events = [WorldEventKind.ThingNamed], Consumers = ["invention.teaching", "timeline.names", "inspector.item"])]
[RunsAfter(typeof(InventionSystem))]
[RunsAfter(typeof(TechDiscoverySystem))]
[RunsAfter(typeof(TradeEmergenceSystem))]
public sealed class EmergentNamingSystem : ISimulationSystem
{
    public const string SystemName = "emergent-naming";

    /// <summary>Que cultura conhece que coisa agora, por quem; em ordem estável.</summary>
    private delegate IEnumerable<(string Entity, int Culture, long? By)> Source(WorldState world);

    private static readonly Source[] Sources = [Designs, Remedies, Technologies, Lineages, Cultures, Ideologies, Organizations];

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Monthly;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (world.EmergentNameRules is null) return;
        foreach (var source in Sources)
            foreach (var (entity, culture, by) in source(world).ToList())
                Denominating.AtBirth(world, ctx, entity, culture, by);
    }

    /// <summary>Quem sabe fazer, do que sabe há mais tempo ao que aprendeu por último: o nome é de quem descobriu.</summary>
    private static IEnumerable<(string, int, long?)> Designs(WorldState world) =>
        (world.Invention?.Known ?? []).OrderBy(k => k.SinceTick).ThenBy(k => k.NpcId).ThenBy(k => k.DesignId)
            .Select(k => (Known: k, Who: world.FindNpc(new NpcId(k.NpcId)))).Where(k => k.Who is { IsAlive: true })
            .Select(k => (Denominating.OfDesign(world, k.Known.DesignId), k.Who!.Culture.Id, (long?)k.Known.NpcId));

    /// <summary>O preparado (#177), também de quem o descobriu para quem o aprendeu por último.</summary>
    private static IEnumerable<(string, int, long?)> Remedies(WorldState world) =>
        (world.Invention?.Chemistry?.Known ?? []).OrderBy(k => k.SinceTick).ThenBy(k => k.NpcId).ThenBy(k => k.DesignId)
            .Select(k => (Known: k, Who: world.FindNpc(new NpcId(k.NpcId)))).Where(k => k.Who is { IsAlive: true })
            .Select(k => (Denominating.OfRemedy(k.Known.DesignId), k.Who!.Culture.Id, (long?)k.Known.NpcId));

    /// <summary>A técnica é da cultura que a descobriu; a variação leva o nome da original.</summary>
    private static IEnumerable<(string, int, long?)> Technologies(WorldState world) =>
        world.Technologies.Select(t => (Denominating.OfTechnology(t.Category, t.VariationOfKey ?? t.Vector.Key), t.Culture.Id, (long?)null));

    /// <summary>Quem é da linhagem, e cada povo com gente dela.</summary>
    private static IEnumerable<(string, int, long?)> Lineages(WorldState world) =>
        world.LineageBook is not { Lineages.Count: > 0 } ? []
            : world.AliveNpcIndex.Alive.Where(n => n.IsAlive && n.Lineage != 0).Select(n => (Denominating.OfLineage(n.Lineage), n.Culture.Id, (long?)n.Id.Value));

    /// <summary>O povo que se separou de outro (#115) dá nome a si mesmo; o que existe desde o começo já tem o do período.</summary>
    private static IEnumerable<(string, int, long?)> Cultures(WorldState world) =>
        (world.Cultures?.Cultures ?? []).Where(c => c.Parent is not null).Select(c => (Denominating.OfCulture(c.Id), c.Id, (long?)null));

    /// <summary>Cada povo com adeptos dela.</summary>
    private static IEnumerable<(string, int, long?)> Ideologies(WorldState world) =>
        (world.Cultures?.Ideologies ?? []).SelectMany(i => i.Followers.Select(f => (i.Id, Who: world.FindNpc(new NpcId(f.Npc)))))
            .Where(f => f.Who is { IsAlive: true }).Select(f => (Denominating.OfIdeology(f.Id), f.Who!.Culture.Id, (long?)f.Who.Id.Value));

    /// <summary>O povo de quem a lidera dá nome à organização (#116).</summary>
    private static IEnumerable<(string, int, long?)> Organizations(WorldState world) =>
        (world.Organizations?.All ?? []).Where(o => o.IsActive)
            .Select(o => (o.Id, Who: o.Leaders.Count == 0 ? null : world.FindNpc(new NpcId(o.Leaders[^1].Npc))))
            .Where(o => o.Who is not null).Select(o => (Denominating.OfOrganization(o.Id), o.Who!.Culture.Id, (long?)o.Who.Id.Value));
}
