using LivingWorld.Domain.History;
using LivingWorld.Domain.History.Distortion;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History.Books;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.History.Distortion;

/// <summary>Converte fato em relato hop-0 quando a última testemunha morre — via
/// <see cref="EventScheduler"/>, nunca varredura por tick.</summary>
[LivingCapability("HISTORY_FACT", Events = [WorldEventKind.FactRecorded, WorldEventKind.ReportConverted, WorldEventKind.CompensatingCorrection], Consumers = ["timeline.knowledge"])]
public sealed class FactToReportConversionScheduler : ISimulationSystem
{
    public const string SystemName = "history-fact-to-report";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Hourly;

    public void Tick(WorldState world, TickContext ctx)
    {
    }

    public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt)
    {
        if (!world.HistoryRules.Enabled) return;

        var parts = evt.Payload!.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2) return;

        var factId = new FactId(long.Parse(parts[0]));
        var communityId = new CityId(Guid.Parse(parts[1]));
        Convert(world, ctx, factId, communityId);
    }

    public static void OnWitnessDied(NpcId witnessId, WorldState world, TickContext ctx)
    {
        if (!world.HistoryRules.Enabled) return;

        foreach (var factId in world.HistoryIndex.ByEntity(witnessId))
        {
            if (world.FindFact(factId) is not { } fact) continue;
            if (LivingMemoryWindow.HasLivingWitness(fact, world)) continue;

            foreach (var communityId in ResolveCommunities(fact, world))
            {
                if (world.HistoryRules.Towns is not null && IsTold(world, communityId, factId)) continue; // #827: o que é da cidade ela já conta
                Schedule(world, ctx, factId, communityId);
            }
        }
        SkyWitnesses.OnDied(witnessId, world, ctx); // #991: o que veio do céu é de todos
    }

    /// <summary>Agenda o relato de um fato numa cidade, para a próxima hora: o que acontece fora da passada da hora (o jogador, o passo fino)
    /// cairia numa hora já despachada e se perderia. Mundo salvo antes da #827 segue agendando para a hora de agora.</summary>
    internal static void Schedule(WorldState world, TickContext ctx, FactId fact, CityId community) =>
        ctx.ScheduleEvent(ctx.CurrentTick + (world.HistoryRules.Towns is null ? 0 : 1), SystemName, $"{fact.Value}|{community.Value}");

    internal static bool IsTold(WorldState world, CityId community, FactId fact)
    {
        if (world.FindCity(community) is not { } city) return false;
        foreach (var slot in city.CanonSlots)
            if (slot.OriginFactId == fact) return true;
        return false;
    }

    internal static void Convert(WorldState world, TickContext ctx, FactId factId, CityId communityId)
    {
        var fact = world.FindFact(factId);
        var city = world.FindCity(communityId);
        if (fact is null || city is null) return;
        if (world.HistoryRules.Towns is not null && IsTold(world, communityId, factId)) return; // #827: agendado duas vezes na mesma hora, pela cidade e por quem morreu

        var report = new ReportState(
            world.NextReportIdAndAdvance(),
            factId,
            communityId,
            TransmissionMediumType.OralTradition,
            HopCount: 0,
            Weight: fact.Significance,
            CreatedAtTick: ctx.CurrentTick,
            LastHopTick: ctx.CurrentTick);

        CanonSlotManager.Admit(city, report, world.HistoryRules, ctx.CurrentTick);
        world.RegisterReport(report);
        ctx.LogEvent(
            WorldEventKind.ReportConverted,
            $"{report.Id.Value}|{factId.Value}|{communityId.Value}", sourceSystem: "FactToReportConversionScheduler");
    }

    private static IEnumerable<CityId> ResolveCommunities(Fact fact, WorldState world)
    {
        var communities = new SortedSet<CityId>(
            Comparer<CityId>.Create((left, right) => left.Value.CompareTo(right.Value)));
        if (fact.Location is { } location)
            communities.Add(location);

        foreach (var participant in fact.Participants.OrderBy(p => p.Value))
        {
            if (world.FindNpc(participant) is { } npc && npc.City != default)
                communities.Add(npc.City);
        }

        return communities;
    }
}
