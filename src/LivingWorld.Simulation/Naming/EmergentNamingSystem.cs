using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Population.Trades;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Naming;

/// <summary>#61: uma vez por mês, com o bloco <c>EmergentNames</c>, cada cultura dá nome ao que nasceu no mundo e ela já conhece: a que descobriu
/// primeiro, as outras quando alguém delas aprende ou quando uma cidade delas adota. O fato é canônico e não muda depois; culturas diferentes
/// chamam a mesma coisa por nomes diferentes. Coisa de tipo novo (cultura, organização, doença) entra com uma linha em <see cref="Sources"/>.</summary>
[LivingCapability("EMERGENT_NAMES", Events = [WorldEventKind.ThingNamed], Consumers = ["invention.teaching", "timeline.names", "inspector.item"])]
[RunsAfter(typeof(InventionSystem))]
[RunsAfter(typeof(TechDiscoverySystem))]
[RunsAfter(typeof(TradeEmergenceSystem))]
public sealed class EmergentNamingSystem : ISimulationSystem
{
    public const string SystemName = "emergent-naming";

    /// <summary>Que cultura conhece que coisa agora, por quem; em ordem estável.</summary>
    private delegate IEnumerable<(string Entity, int Culture, long? By)> Source(WorldState world);

    private static readonly Source[] Sources = [Designs, Technologies, Lineages];

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Monthly;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (world.EmergentNameRules is null) return;
        foreach (var source in Sources)
            foreach (var (entity, culture, by) in source(world).ToList())
                if (Denominating.Give(world, ctx, entity, culture, by) is { } given)
                    ctx.LogEvent(WorldEventKind.ThingNamed, FormattableString.Invariant($"{by ?? -1}|{given.Culture}|{given.Entity}|{given.Token}"), SystemName);
    }

    /// <summary>Quem sabe fazer, do que sabe há mais tempo ao que aprendeu por último: o nome é de quem descobriu.</summary>
    private static IEnumerable<(string, int, long?)> Designs(WorldState world) =>
        (world.Invention?.Known ?? []).OrderBy(k => k.SinceTick).ThenBy(k => k.NpcId).ThenBy(k => k.DesignId)
            .Select(k => (Known: k, Who: world.FindNpc(new NpcId(k.NpcId)))).Where(k => k.Who is { IsAlive: true })
            .Select(k => (Denominating.OfDesign(world, k.Known.DesignId), k.Who!.Culture.Id, (long?)k.Known.NpcId));

    /// <summary>A técnica é da cultura que a descobriu; a variação leva o nome da original.</summary>
    private static IEnumerable<(string, int, long?)> Technologies(WorldState world) =>
        world.Technologies.Select(t => (Denominating.OfTechnology(t.Category, t.VariationOfKey ?? t.Vector.Key), t.Culture.Id, (long?)null));

    /// <summary>Quem é da linhagem, e cada povo com gente dela.</summary>
    private static IEnumerable<(string, int, long?)> Lineages(WorldState world) =>
        world.LineageBook is not { Lineages.Count: > 0 } ? []
            : world.AliveNpcIndex.Alive.Where(n => n.IsAlive && n.Lineage != 0).Select(n => (Denominating.OfLineage(n.Lineage), n.Culture.Id, (long?)n.Id.Value));
}
