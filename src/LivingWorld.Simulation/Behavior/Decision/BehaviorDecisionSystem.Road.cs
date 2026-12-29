using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Behavior.Decision;

// Parte de BehaviorDecisionSystem — o que o caminho andado custa: na chegada e, para quem vira ou larga a ida no meio, ali mesmo.
public sealed partial class BehaviorDecisionSystem
{
    /// <summary>O trecho já andado da ida em curso: de onde o corpo partiu, onde está, o tempo dele e se a perna foi gravada de hora em hora (essa não cobra o poder, como na chegada).
    /// #178: e quando a ida começou e para onde ia, que é o que diz se ela é pelo ar.</summary>
    internal readonly record struct RoadSoFar(CellCoord From, CellCoord Here, long Ms, bool Hourly, long StartMs, CellCoord Heading);

    /// <summary>#872: o trecho que a pessoa já andou da ida em curso no passo fino; nulo para quem não está no caminho. Lê-se antes de mudar a ação, que apaga a ida.</summary>
    internal static RoadSoFar? RoadOf(WorldState world, Npc npc) => OnTheRoad(world, npc)
        ? new RoadSoFar(npc.TravelOrigin, TravelPose.CellAt(world, npc, world.CurrentDate.TotalMilliseconds),
            Math.Min(world.CurrentDate.TotalMilliseconds, npc.TravelLegEndMs) - npc.ActionStartedAtMs, TravelPose.HourlyLeg(npc), npc.ActionStartedAtMs, npc.TravelLegTo!.Value)
        : null;

    /// <summary>#872: quem vira ou larga a ida paga ali o trecho andado (a energia de quem corre por poder, o desgaste do veículo, o que derramou, o vau, o pisoteio). A chegada só conta de onde a pessoa
    /// virou: sem isto o começo do caminho saía de graça, e quem virasse sempre não pagava nada. O voo interrompido também: <see cref="PowerMobility.StopFlight"/> não cobra.</summary>
    internal static void PayRoad(WorldState world, TickContext? ctx, Npc npc, RoadSoFar? walked)
    {
        if (walked is not { } road || road.From == road.Here) return;
        ctx ??= new TickContext(world, world.Rng, world.Scheduler);
        if (!road.Hourly) PowerMobility.PayTrip(world, ctx, npc, road.Ms, (road.From, road.Here));
        PayGround(world, ctx, npc, road.From, road.Here, road.StartMs, road.Heading);
    }

    /// <summary>O que o chão entre os dois lugares cobra de quem o andou.</summary>
    private static void PayGround(WorldState world, TickContext ctx, Npc npc, CellCoord from, CellCoord to, long startMs, CellCoord heading)
    {
        // AD-141: quem atravessou água a pé sente o tempo perdido; quem foi na embarcação da casa, não
        if (world.InventionOn) LivingWorld.Simulation.Invention.InventionIntake.OnTravelArrived(world, npc, from, to, world.CurrentDate.TotalHours, ctx, startMs, heading);
        if (world.InventionOn && world.InventionRules!.Cargo is not null) LivingWorld.Simulation.Invention.Spill.OnArrived(world, ctx, npc, from, to); // #176: o que derramou no caminho
        LivingWorld.Simulation.Invention.Transport.OnArrived(world, npc, from, to); // #179: o veículo se gasta pelo uso
        if (world.StreetsOn) world.Ground!.RecordTrip(from, to); // AD-176: o pisoteio desta viagem
    }
}
