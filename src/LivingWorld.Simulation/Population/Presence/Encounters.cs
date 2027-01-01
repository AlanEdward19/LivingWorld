using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Population.Presence;

/// <summary>O encontro pendente (#68): em vez de uma coisa mudar de dono à distância, alguém fica devendo uma ida. A ida disputa a hora com o
/// resto da vida (<c>BehaviorDecisionSystem</c> pergunta <see cref="WantsToGo"/>), anda pela rota de verdade, leva o peso nas mãos
/// (<c>InventionLedger.Carried</c>) e só no encontro (<see cref="OnArrived"/>, <see cref="Settle"/>) a coisa é entregue. Quem não vai, não
/// entrega: não há segunda via. Aqui fica o que é de toda ida; o que cada mecânica pede e entrega fica em arquivo próprio
/// (<see cref="WaterErrand"/>; #1022: <see cref="LivingWorld.Simulation.Crime.PrisonVisits"/>). Tudo por evento (despertar, chegada, morte), por índice de quem vai e de quem espera.</summary>
public static class Encounters
{
    /// <summary>A ida que esta pessoa deve fazer agora: a já começada, senão a urgente, senão a mais antiga; nulo = nenhuma.</summary>
    internal static Encounter? Current(WorldState world, long npcId)
    {
        if (world.Encounters is not { Items.Count: > 0 } ledger) return null;
        Encounter? best = null;
        var mine = ledger.Of(npcId);
        for (int i = 0; i < mine.Count; i++)
            if (best is null || Rank(mine[i]) > Rank(best)) best = mine[i];
        return best;
    }

    private static int Rank(Encounter e) => e.Stage != EncounterStage.Waiting ? 2 : e.Urgent ? 1 : 0;

    /// <summary>Onde a outra parte está agora: a casa que espera, ou a pessoa; nulo = não há mais a quem.</summary>
    internal static CellCoord? PlaceOf(WorldState world, Encounter e) =>
        e.Person >= 0
            ? world.FindNpc(new NpcId(e.Person)) is { IsAlive: true } person ? person.CurrentLocation : null
            : world.FindHousehold(new HouseholdId(e.House)) is { IsEmpty: false, IsHomeless: false } home ? home.Location : null;

    /// <summary>A decisão da hora: há uma ida a fazer e esta é a hora dela. Marca o começo (pega o que vai levar) e devolve verdadeiro para a
    /// escolha virar a viagem. <paramref name="urgentOnly"/>: em hora de trabalho, de sono ou de necessidade própria, só a urgente ou a já começada.</summary>
    internal static bool WantsToGo(WorldState world, Npc npc, long now, bool urgentOnly)
    {
        if (Cosmos.Landings.Heading(world, npc) is { } fallen && npc.ControlledAction is null) return fallen != npc.CurrentLocation; // #697: quem já decidiu ir ver o que caiu
        if (Due(world, npc, now, urgentOnly) is not { } e) return false;
        if (PlaceOf(world, e) is null || !StillNeeded(world, e)) { world.EncounterBook.Remove(e); return false; }
        if (e.Stage != EncounterStage.Carrying && !TakeLoad(world, npc, e, now)) return false;
        return Heading(world, npc, e) is { } to && to != npc.CurrentLocation;
    }

    /// <summary>#841: a resposta que <see cref="WantsToGo"/> daria agora, sem pegar a água, começar a ida nem encerrar a que perdeu o motivo.</summary>
    internal static bool WouldGo(WorldState world, Npc npc, long now, bool urgentOnly) =>
        Cosmos.Landings.Heading(world, npc) is { } fallen && npc.ControlledAction is null ? fallen != npc.CurrentLocation : // #697
        Due(world, npc, now, urgentOnly) is { } e && PlaceOf(world, e) is { } place && StillNeeded(world, e)
        && (e.Stage == EncounterStage.Carrying || IsVisit(e) ? place : WaterErrand.WouldHeadTo(world, npc, e)) is { } to && to != npc.CurrentLocation;

    private static bool IsVisit(Encounter e) => e.Kind == EncounterKind.PrisonVisit;

    private static bool StillNeeded(WorldState world, Encounter e) => IsVisit(e) ? LivingWorld.Simulation.Crime.PrisonVisits.StillNeeded(world, e) : WaterErrand.StillNeeded(world, e);

    private static bool TakeLoad(WorldState world, Npc npc, Encounter e, long now)
    {
        if (!IsVisit(e)) return WaterErrand.TakeLoad(world, npc, e, now);
        LivingWorld.Simulation.Crime.PrisonVisits.SetOut(world, npc, e, now);
        return true;
    }

    /// <summary>A ida cuja hora é esta; nulo = nenhuma. Só leitura.</summary>
    private static Encounter? Due(WorldState world, Npc npc, long now, bool urgentOnly) =>
        Current(world, npc.Id.Value) is { } e && npc.ControlledAction is null
        && !(e.Stage == EncounterStage.Waiting && (e.NotBeforeTick > now || (urgentOnly && !e.Urgent))) ? e : null;

    private static CellCoord? Heading(WorldState world, Npc npc, Encounter e) =>
        e.Stage == EncounterStage.Fetching ? new CellCoord(e.SourceX, e.SourceY)
        : e.Stage == EncounterStage.Carrying ? PlaceOf(world, e) : null;

    /// <summary>O destino da ida em curso; nulo para quem viaja por outro motivo (o motivo próprio fica em <c>TravelPurpose</c>).</summary>
    internal static CellCoord? ErrandDestination(WorldState world, Npc npc) =>
        npc.TravelPurpose is null && Cosmos.Landings.Heading(world, npc) is { } fallen ? fallen : // #697
        world.Encounters is { Items.Count: > 0 } && npc.TravelPurpose is null && Current(world, npc.Id.Value) is { } e ? Heading(world, npc, e) : null;

    /// <summary>A outra parte da ida em curso, para a intenção que o cliente mostra: a pessoa ou a casa; na ida à fonte, nulo.</summary>
    internal static Encounter? Bound(WorldState world, Npc npc) =>
        ErrandDestination(world, npc) is not null && Current(world, npc.Id.Value) is { Stage: EncounterStage.Carrying } e ? e : null;

    /// <summary>Está andando nesta ida agora.</summary>
    internal static bool OnTheWay(WorldState world, Npc npc) =>
        npc.CurrentAction == ActionType.Travel && ErrandDestination(world, npc) is { } to && to != npc.CurrentLocation;

    /// <summary>Leva nas mãos o que é de outra casa: não desarruma na própria despensa ao passar por ela.</summary>
    internal static bool Carries(WorldState world, long npcId) => Current(world, npcId) is { Stage: EncounterStage.Carrying };

    /// <summary>Chegou a uma célula: na fonte pega o que leva; onde está a outra parte, o encontro acontece.</summary>
    internal static void OnArrived(WorldState world, TickContext ctx, Npc npc, CellCoord cell)
    {
        if (Current(world, npc.Id.Value) is not { } e)
        {
            Cosmos.Landings.Settle(world, ctx, npc); // #697
            return;
        }
        if (e.Stage == EncounterStage.Fetching && cell.X == e.SourceX && cell.Y == e.SourceY)
            WaterErrand.TakeLoad(world, npc, e, ctx.CurrentTick);
        Settle(world, ctx, npc);
    }

    /// <summary>A cada despertar de quem leva algo: se a outra parte está aqui, entrega.</summary>
    internal static void Settle(WorldState world, TickContext ctx, Npc npc)
    {
        Cosmos.Landings.Settle(world, ctx, npc); // #697
        if (Current(world, npc.Id.Value) is not { Stage: EncounterStage.Carrying } e) return;
        if (PlaceOf(world, e) is not { } place) { world.EncounterBook.Remove(e); return; }
        if (place != npc.CurrentLocation) return;
        if (IsVisit(e))
        {
            LivingWorld.Simulation.Crime.PrisonVisits.Deliver(world, ctx, npc, e);
            world.EncounterBook.Remove(e);
            return;
        }
        if (WaterErrand.Deliver(world, ctx, npc, e)) { world.EncounterBook.Remove(e); return; }
        // ninguém para receber: volta com o que trouxe e tenta mais tarde
        e.Stage = EncounterStage.Waiting;
        e.DueTick = WaterErrand.WaitsUntil(world, e);
        e.NotBeforeTick = ctx.CurrentTick + RetryHours;
    }

    private const int RetryHours = 3;

    /// <summary>O rastro da decisão (#68): as idas pendentes de quem decide, da que vem primeiro à última, com o que as segura agora. Só lê;
    /// vazio num mundo sem nenhuma.</summary>
    internal static string Explain(WorldState world, Npc npc, long now)
    {
        if (world.Encounters is not { Items.Count: > 0 } ledger || ledger.Of(npc.Id.Value) is not { Count: > 0 } mine) return "";
        return " encontros=[" + string.Join("; ", mine.OrderByDescending(Rank).ThenBy(e => e.Id).Select(e =>
            $"{e.Kind}#{e.Id}->{(e.Person >= 0 ? $"npc:{e.Person}" : $"household:{e.House}")} {e.Units} {e.Stage}{(e.Urgent ? " urgente" : "")}"
            + (e.Stage == EncounterStage.Waiting && e.NotBeforeTick > now ? $" espera={e.NotBeforeTick - now}h" : "") + $" prazo={e.DueTick - now}h")) + "]";
    }

    /// <summary>Quem morreu ou saiu do mundo não vai a encontro nenhum, e ninguém mais vai a ele (o que levava segue o caminho do espólio).</summary>
    internal static void Forget(WorldState world, long npcId)
    {
        if (world.Encounters is not { Items.Count: > 0 } ledger) return;
        for (int i = ledger.Items.Count - 1; i >= 0; i--)
            if (ledger.Items[i] is var e && (e.Actor == npcId || e.Person == npcId)) ledger.Remove(e);
    }

    /// <summary>A ida acabou para quem ia: passou do prazo, morreu, caiu de cama ou o jogador o mandou fazer outra coisa. O que levava fica com ele.</summary>
    internal static bool Lapsed(WorldState world, Encounter e, long now) =>
        now >= e.DueTick || world.FindNpc(new NpcId(e.Actor)) is not { IsAlive: true } actor
        || !(IsVisit(e) ? LivingWorld.Simulation.Crime.PrisonVisits.Able(world, actor) : WaterErrand.Able(world, actor));

    /// <summary>Uma vez por dia: o que passou do prazo ou perdeu uma das partes acaba.</summary>
    internal static void Prune(WorldState world, long now)
    {
        if (world.Encounters is not { Items.Count: > 0 } ledger) return;
        for (int i = ledger.Items.Count - 1; i >= 0; i--)
        {
            var e = ledger.Items[i];
            if (Lapsed(world, e, now) || PlaceOf(world, e) is null) ledger.Remove(e);
        }
    }
}
