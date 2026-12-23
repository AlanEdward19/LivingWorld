using System.Globalization;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Afterlife;

/// <summary>Dono da capacidade AFTERLIFE (#217, ADR-0079): a aparição do fantasma, a criança que reconhece a outra vida e o prazo de
/// quem ainda pode voltar. Só eventos agendados: nada por tick, e o mundo em que nenhum poder alcança a morte não agenda nada.</summary>
[LivingCapability("EXTRAORDINARY",
    Events = [WorldEventKind.DeadReturned, WorldEventKind.EstateReclaimed, WorldEventKind.GhostNoticed, WorldEventKind.HouseAbandoned,
        WorldEventKind.GhostDeparted, WorldEventKind.PastLifeRecalled],
    Consumers = ["timeline.knowledge"])]
public sealed class AfterlifeSystem : ISimulationSystem
{
    public const string SystemName = "afterlife";
    internal const string Haunt = "haunt", Recall = "recall", Forget = "forget", Retry = "retry";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Yearly;

    public void Tick(WorldState world, TickContext ctx)
    {
    }

    internal static string Payload(string kind, long id) => string.Create(CultureInfo.InvariantCulture, $"{kind}|{id}");

    public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt)
    {
        if (evt.Payload?.Split('|') is not [var kind, var text] || !long.TryParse(text, CultureInfo.InvariantCulture, out long id)) return;
        switch (kind)
        {
            case Haunt when world.Afterlife?.HauntingOf(id)?.NextEvent == evt.Id: Haunting.Appear(world, ctx, id); break;
            case Recall: PastLives.Check(world, ctx, id); break;
            // quem voltou e morreu de novo tem outro prazo: o evento antigo não o apaga
            case Forget when world.Afterlife?.FallenOf(id) is { } fallen
                && ctx.CurrentTick - fallen.Tick > Mechanics.SoulMechanic.RestoreWindow(world):
                Resurrection.Forget(world, id);
                break;
            case Retry: Resurrection.Rethink(world); break;
        }
    }
}
