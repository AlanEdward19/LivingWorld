using System.Text.Json.Nodes;
using LivingWorld.Domain.Cognition.Aspirations;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition.Aspirations;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Shared.Cognition;

/// <summary>#148: o que as aspirações fizeram num mundo: quem quis o quê, como acabou, e as trajetórias. A mesma régua serve ao mundo sem elas.</summary>
public sealed class AspirationProbe : IWorldEventSink
{
    public readonly List<WorldEvent> Events = [];
    public WorldState World = null!;
    public WorldClock Clock = null!;

    public void Record(WorldEvent evt)
    {
        if (evt.Kind is WorldEventKind.AspirationFormed or WorldEventKind.AspirationEnded or WorldEventKind.VentureFounded or WorldEventKind.Emigrated
            or WorldEventKind.Marriage or WorldEventKind.Birth or WorldEventKind.Death or WorldEventKind.Starvation or WorldEventKind.Dehydration) Events.Add(evt);
    }

    public static AspirationProbe Load(string period, ulong seed, Action<JsonObject>? edit = null)
    {
        var probe = new AspirationProbe();
        (probe.World, var clock) = MenuWorlds.Load(period, seed, edit);
        probe.Clock = new WorldClock(clock.Systems, sink: probe);
        return probe;
    }

    public AspirationProbe Years(int years)
    {
        for (int m = 0; m < years * World.Calendar.MonthsPerYear; m++) Clock.Run(World, World.Calendar.HoursPerMonth);
        return this;
    }

    public static Action<JsonObject> Without => root => root.Remove(DefaultAspirations.Block);

    public int Count(WorldEventKind kind) => Events.Count(e => e.Kind == kind);

    public IEnumerable<string[]> Of(WorldEventKind kind) => Events.Where(e => e.Kind == kind).Select(e => e.Payload.Split('|'));

    /// <summary>Desfechos por tipo: <c>tipo|desfecho</c> → quantos.</summary>
    public SortedDictionary<string, int> Outcomes()
    {
        var all = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var f in Of(WorldEventKind.AspirationFormed)) all[$"{f[1]}|formed"] = all.GetValueOrDefault($"{f[1]}|formed") + 1;
        foreach (var f in Of(WorldEventKind.AspirationEnded)) all[$"{f[1]}|{f[2]}:{f[3]}"] = all.GetValueOrDefault($"{f[1]}|{f[2]}:{f[3]}") + 1;
        return all;
    }
}
