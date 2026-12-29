using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Streets;

/// <summary>Uma vez por ano, quem descobre como calçar (<see cref="PavingTechnique"/>, AD-176) ou cavar poço (<see cref="LivingWorld.Simulation.Cities.Wells.WellTechnique"/>, #194) e para que cidades cada técnica passa: uma cidade
/// da mesma cultura a adota quando alguém dela tem vínculo forte com alguém de uma cidade que já a usa. #175: era carona do sistema de
/// tecnologia antigo, que saiu com o vetor de mobilidade.</summary>
[LivingCapability("STREETS", Events = [WorldEventKind.TechnologyDiscovered, WorldEventKind.TechnologyAdopted], Consumers = ["behavior.travel"])]
public sealed class PavingTechniqueSystem : ISimulationSystem
{
    public const string SystemName = "paving-technique";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Yearly;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (!world.PavingRules.Enabled) return;
        var residents = AliveResidentsByCity(world);
        PavingTechnique.Tick(world, ctx, residents, PendingCities(world), SystemName);
        LivingWorld.Simulation.Cities.Wells.WellTechnique.Tick(world, ctx, residents); // #194: e a de cavar poço
        Spread(world, ctx, residents);
    }

    public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt)
    {
        if (world.PavingRules.Enabled && evt.Payload?.StartsWith(PavingTechnique.PayloadPrefix, StringComparison.Ordinal) == true)
            PavingTechnique.Handle(world, ctx, evt.Payload);
    }

    private static Dictionary<CityId, List<Npc>> AliveResidentsByCity(WorldState world)
    {
        var byCity = new Dictionary<CityId, List<Npc>>();
        foreach (var npc in world.Npcs)
        {
            if (!npc.IsAlive) continue;
            if (!byCity.TryGetValue(npc.City, out var list)) byCity[npc.City] = list = [];
            list.Add(npc);
        }
        return byCity;
    }

    private static HashSet<string> PendingCities(WorldState world)
    {
        var cities = new HashSet<string>();
        foreach (var evt in world.Scheduler.Snapshot())
            if (evt.SystemName == SystemName && evt.Payload is { } payload && payload.StartsWith(PavingTechnique.PayloadPrefix, StringComparison.Ordinal))
                cities.Add(payload[PavingTechnique.PayloadPrefix.Length..].Split('|')[0]);
        return cities;
    }

    private static void Spread(WorldState world, TickContext ctx, Dictionary<CityId, List<Npc>> residents)
    {
        for (int index = 0; index < world.Technologies.Count; index++)
        {
            var tech = world.Technologies[index];
            if (tech.IsVariation) continue;

            var adopters = new HashSet<CityId>(tech.AdoptedBy);
            var newcomers = new List<CityId>();
            foreach (var city in world.ActiveCities().OrderBy(c => c.Id.Value))
            {
                if (adopters.Contains(city.Id) || !residents.TryGetValue(city.Id, out var people)) continue;
                if (!LivingWorld.Simulation.Cultures.CultureMechanic.Knows(world, tech,
                    LivingWorld.Simulation.Cultures.CultureMechanic.DominantOf(world, city.Id, people[0].Culture))) continue;
                if (HasTieTo(world, people, adopters, world.PavingRules.SpreadAffinity)) newcomers.Add(city.Id);
            }
            if (newcomers.Count == 0) continue;

            world.ReplaceTechnology(index, tech with { AdoptedBy = [.. tech.AdoptedBy, .. newcomers] });
            foreach (var city in newcomers)
                ctx.LogEvent(WorldEventKind.TechnologyAdopted, $"{city.Value}|{tech.Culture.Id}|{tech.Vector.Key}", sourceSystem: SystemName);
        }
    }

    private static bool HasTieTo(WorldState world, List<Npc> people, HashSet<CityId> adopters, double affinity)
    {
        foreach (var npc in people)
            foreach (var target in world.RelationshipTargetsOf(npc.Id))
            {
                if (world.FindNpc(target) is not { } other || !adopters.Contains(other.City)) continue;
                var tie = world.Relationships[new RelationshipKey(npc.Id, target)];
                if (tie.Trust + tie.Affection >= affinity) return true;
            }
        return false;
    }
}
