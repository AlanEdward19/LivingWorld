using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>Dono da capacidade POSSESSION (AD-197f). A disputa de vontade roda quando o possuído desperta
/// (<see cref="PossessionContest.OnWake"/>, chamado pela decisão) e o estranhamento quando o controlador age
/// (<see cref="PossessionWitness"/>): nada por tick; sem posse, nada roda. O que se agenda é o ritual (#208,
/// <see cref="PossessionTreatment"/>), só onde o cenário o declara. No mais, este sistema declara a capacidade e seus eventos.</summary>
[LivingCapability("POSSESSION",
    Events = [WorldEventKind.PossessionExpelled, WorldEventKind.PossessionSuspected, WorldEventKind.PossessionConcluded, WorldEventKind.PossessionConfronted,
        WorldEventKind.HouseSold, WorldEventKind.ChildAbandoned, WorldEventKind.RiteSought, WorldEventKind.RiteHeld],
    Consumers = ["timeline.knowledge"])]
public sealed class PossessionSystem : ISimulationSystem
{
    public const string SystemName = "possession";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Yearly;

    public void Tick(WorldState world, TickContext ctx)
    {
    }

    public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt) => PossessionTreatment.OnEvent(world, ctx, evt.Payload);
}
