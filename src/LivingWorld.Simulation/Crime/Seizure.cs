using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Crime;

/// <summary>#1264: a pessoa foi pega (presa, sequestrada, agarrada por um poder) no meio do que fazia: a ida, o turno, a visita e a carona acabam ali, e nada disso
/// move mais o corpo dela. Uma pergunta só (<see cref="Holds"/>) para toda ida: quem está preso não sai, e a volta não o põe em casa.</summary>
internal static class Seizure
{
    /// <summary>Alguém segura o corpo agora: a corte, um sequestrador ou um poder.</summary>
    internal static bool Holds(WorldState world, Npc npc) => world.IsHeld(npc.Id) || PowerCombat.IsHeld(world, npc);

    /// <summary>Encerra tudo o que levaria o corpo depois. Chame com a pessoa já presa e o corpo ainda onde estava. O turno paga as horas feitas; a compra já paga vai à despensa (a família
    /// a busca) e a casa deixa de esperar.</summary>
    internal static void Cut(WorldState world, TickContext ctx, Npc npc)
    {
        LetGo(world, ctx, npc);
        CareerWork.CutAway(world, ctx, npc);
        Illness.CutErrand(world, ctx, npc);
        Wardrobe.CutTrip(world, npc);
        Groceries.CutTrip(world, ctx, npc);
        HomeRepair.CutTrip(world, ctx, npc);
        PastimeOuting.Cut(world, ctx, npc);
        DailyCar.Lose(world, ctx, npc); // #296
    }

    /// <summary>Larga o que o corpo fazia no mapa. O desmaio e quem o acode seguem com o evento deles.</summary>
    private static void LetGo(WorldState world, TickContext ctx, Npc npc)
    {
        HomeHaulTrip.Cut(world, ctx, npc);
        Visits.Cut(world, npc);
        if (npc.BodyTask is null || Fainting.Holds(npc)) return;
        if (npc.BodyTask is { Action: SocialInteractions.Action }) SocialInteractions.Stop(world, ctx, npc);
        if (npc.BodyTask is { Action: PlayerGo.Action }) PlayerGo.Stop(world, npc);
        if (ObjectUsage.Active(npc)) ObjectUsage.Stop(world, ctx, npc);
        npc.SetBodyTask(null);
        npc.SetUseQueue(null);
    }

    /// <summary>Um poder agarrou quem ia pela rua: a ida que anda sozinha (o carro, a busca do móvel, a visita a caminho) acaba ali. O que não o move segue.</summary>
    internal static void Grabbed(WorldState world, TickContext ctx, Npc npc)
    {
        if (DailyCar.OnRoad(world, npc)) { Cut(world, ctx, npc); return; }
        HomeHaulTrip.Cut(world, ctx, npc);
        if (Visits.Of(world, npc.Id.Value) is { Stage: "walk" or "leave" }) Visits.Cut(world, npc);
    }

    /// <summary>Leva o corpo para <paramref name="cell"/> e cobra dele o trecho que já tinha andado (#872). <paramref name="walked"/>: o trecho, se quem chama
    /// já fez o corpo parar antes disto.</summary>
    internal static void Take(WorldState world, Npc npc, CellCoord cell, long tick, BehaviorDecisionSystem.RoadSoFar? walked = null)
    {
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        var road = walked ?? BehaviorDecisionSystem.RoadOf(world, npc);
        Cut(world, ctx, npc);
        Kidnapping.Put(npc, cell, tick); // #1050: levado de dentro de casa, sai do cômodo
        npc.SetCurrentAction(ActionType.Sleep, tick);
        BehaviorDecisionSystem.PayRoad(world, ctx, npc, road);
    }
}
