using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;

namespace LivingWorld.Simulation.Objects;

/// <summary>#378 (AD-317): a saída para ver gente (o largo, o mercado) pelo que a pessoa sabe, não pela verdade do mundo. De casa ela não vê o largo: vai pelo costume que aprendeu (o lugar que achou
/// vazio àquela hora pesa menos); chegando, olha em volta (<see cref="SocialInteractions.AnyoneInReach"/>: o mesmo alcance da conversa) e, sem ninguém por <c>aloneGiveUpMin</c>, desiste e volta para casa,
/// lembrando o lugar vazio. Mesma regra para jogador e NPC: vale para todo corpo que o motor decide. Sem <c>Social.rules.outing</c>, nada muda.</summary>
public static class SocialOuting
{
    public static OutingRules? RulesOf(WorldState world) => world.ObjectCatalog?.Social?.Rules.Outing;

    /// <summary>A célula é um lugar de ver gente: o largo da cidade da pessoa ou um mercado (o lugar, não a casa dela).</summary>
    internal static bool IsGatheringPlace(WorldState world, Npc npc, CellCoord cell, MarketIndex marketIndex)
    {
        if (world.FindCity(npc.City) is { } city && city.Location == cell) return true;
        return marketIndex.NearestTo(cell) is { } market && market.Location == cell;
    }

    /// <summary>O olhar em volta de quem o motor decide, a cada despertar (escreve; a escolha só lê): num lugar de ver gente, longe de casa, conta desde quando não há ninguém ao alcance e, passado
    /// <c>aloneGiveUpMin</c>, desiste (lembra o lugar vazio àquela hora); vendo alguém, esquece que estava vazio. Fora dele, o "desde quando" de antes se apaga.</summary>
    internal static void Look(WorldState world, Npc npc, long nowMs, MarketIndex marketIndex)
    {
        if (RulesOf(world) is not { } rules) return;
        var here = npc.CurrentLocation;
        bool atPlace = npc.CurrentAction != LivingWorld.Domain.Behavior.ActionType.Sleep && npc.CurrentAction != LivingWorld.Domain.Behavior.ActionType.Work
            && !(npc.Household is { } hh && world.FindHousehold(hh) is { IsHomeless: false } home && home.Location == here) && IsGatheringPlace(world, npc, here, marketIndex);
        var list = world.Careers?.OutingsSeen;
        bool changed = false;
        if (list is not null)
        {
            long forget = rules.EmptyMemoryHours * (long)WorldMillis.PerHour;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var seen = list[i];
                if (seen.Npc != npc.Id.Value) continue;
                if (seen.AloneSinceMs > 0 && (!atPlace || seen.X != here.X || seen.Y != here.Y)) { seen.AloneSinceMs = 0; changed = true; } // saiu de lá: a espera acabou
                if (seen.AloneSinceMs == 0 && (seen.GaveUpMs == 0 || nowMs - seen.GaveUpMs >= forget)) { list.RemoveAt(i); changed = true; }
            }
        }

        if (atPlace)
        {
            bool someone = SocialInteractions.AnyoneInReach(world, npc);
            var seen = Find(world.Careers?.OutingsSeen, npc.Id.Value, here);
            if (someone)
            {
                if (seen is not null) { seen.AloneSinceMs = 0; seen.GaveUpMs = 0; changed = true; } // viu gente: o lugar não é vazio a essa hora
            }
            else if (seen is null)
            {
                Insert(world.CareersLedger(), new OutingSeen { Npc = npc.Id.Value, X = here.X, Y = here.Y, AloneSinceMs = nowMs });
                changed = true;
            }
            else if (seen.AloneSinceMs == 0) { seen.AloneSinceMs = nowMs; changed = true; }
            else if (nowMs - seen.AloneSinceMs >= rules.AloneGiveUpMin * 60_000L && seen.GaveUpMs < seen.AloneSinceMs) { seen.GaveUpMs = nowMs; changed = true; } // desistiu
        }

        if (world.Careers?.OutingsSeen is { Count: 0 }) world.Careers.OutingsSeen = null;
        if (changed) world.CareersChanged();
    }

    /// <summary>Quem está no lugar de ver gente e já desistiu dele nesta espera: volta para casa (só lê).</summary>
    internal static bool GaveUpHere(WorldState world, Npc npc)
    {
        if (RulesOf(world) is null) return false;
        return Find(world.Careers?.OutingsSeen, npc.Id.Value, npc.CurrentLocation) is { AloneSinceMs: > 0 } seen && seen.GaveUpMs >= seen.AloneSinceMs;
    }

    /// <summary>O peso da vontade de ir a <paramref name="cell"/> agora pelo que a pessoa lembra: <c>emptyFactor</c> se ela achou o lugar vazio a até <c>emptyHourSpan</c> horas desta hora do dia,
    /// dentro de <c>emptyMemoryHours</c>; 1 sem lembrança (ou sem o dado). Só lê.</summary>
    internal static double Belief(WorldState world, Npc npc, CellCoord cell, long nowMs)
    {
        if (RulesOf(world) is not { } rules || Find(world.Careers?.OutingsSeen, npc.Id.Value, cell) is not { GaveUpMs: > 0 } seen) return 1;
        if (nowMs - seen.GaveUpMs >= rules.EmptyMemoryHours * (long)WorldMillis.PerHour) return 1;
        long day = world.Calendar.HoursPerDay;
        long a = nowMs / WorldMillis.PerHour % day, b = seen.GaveUpMs / WorldMillis.PerHour % day;
        long gap = Math.Abs(a - b);
        return Math.Min(gap, day - gap) <= rules.EmptyHourSpan ? rules.EmptyFactor : 1;
    }

    private static OutingSeen? Find(List<OutingSeen>? list, long npc, CellCoord cell)
    {
        if (list is null) return null;
        for (int i = 0; i < list.Count; i++)
            if (list[i].Npc == npc && list[i].X == cell.X && list[i].Y == cell.Y) return list[i];
        return null;
    }

    private static void Insert(CareerLedger ledger, OutingSeen seen)
    {
        var list = ledger.OutingsSeen ??= [];
        int at = 0;
        while (at < list.Count && (list[at].Npc < seen.Npc || list[at].Npc == seen.Npc && (list[at].X < seen.X || list[at].X == seen.X && list[at].Y < seen.Y))) at++;
        list.Insert(at, seen);
    }
}
