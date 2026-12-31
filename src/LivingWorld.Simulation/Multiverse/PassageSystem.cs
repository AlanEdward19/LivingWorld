using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>#1166: dono dos eventos das travessias em etapas (<see cref="Passages"/>). Nada por tick: sem ninguém atravessando, nada roda; sem
/// <c>Multiverse.Passages</c>, nada é agendado.</summary>
[LivingCapability("PASSAGES",
    Events = [WorldEventKind.PassageStage, WorldEventKind.PassageBroken, WorldEventKind.PassageWitnessed, WorldEventKind.GuardianActed, WorldEventKind.PortalOpened, WorldEventKind.PortalClosed, WorldEventKind.SelfMet, WorldEventKind.SelfSeen],
    Consumers = ["timeline.multiverse", "map.passage"])]
public sealed class PassageSystem : ISimulationSystem
{
    public const string SystemName = "passages";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Yearly;

    public void Tick(WorldState world, TickContext ctx)
    {
    }

    public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt) => Passages.Handle(world, ctx, evt);
}
