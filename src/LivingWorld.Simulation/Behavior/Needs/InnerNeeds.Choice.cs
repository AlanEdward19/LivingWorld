using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Behavior.Needs;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Behavior.Needs;

// #147: o que a necessidade baixa muda: a utilidade da ação, o tempo livre, o destino da saída, a despensa, com quem se conversa.
// Cada leitura começa pelos bits de quem está baixo: com tudo em dia (o caso comum) é uma comparação.
public static partial class InnerNeeds
{
    /// <summary>Pontos por ação de tudo o que está baixo, em <paramref name="into"/> (uma casa por ação); falso = nada baixo puxa ação.</summary>
    internal static bool FillPulls(WorldState world, Npc npc, double[] into)
    {
        if (npc.InnerNeeds is not { Low: not 0 } state || TablesOf(world.NeedsRules) is not { } tables) return false;
        int low = state.Low & tables.PullsMask;
        if (low == 0 || state.Level.Length != tables.Count) return false;
        Array.Clear(into);
        for (int i = 0; i < tables.Count; i++)
        {
            if ((low & 1 << i) == 0) continue;
            double lack = Lack(tables, state, i);
            int row = i * NeedTables.ActionCount;
            for (int a = 0; a < into.Length; a++) into[a] += lack * tables.Pull[row + a];
        }
        return true;
    }

    /// <summary>O puxão de uma ação só.</summary>
    private static double PullOf(NeedTables tables, NeedLevels state, int low, ActionType action)
    {
        double sum = 0;
        for (int i = 0; i < tables.Count; i++)
            if ((low & 1 << i) != 0) sum += Lack(tables, state, i) * tables.Pull[i * NeedTables.ActionCount + (int)action];
        return sum;
    }

    /// <summary>A rotina sem urgência: no tempo livre, entre ficar à toa e procurar gente, a necessidade baixa decide (cansado fica, só ou entediado
    /// sai); e quem está exausto pode deixar o turno do dia (um sorteio por pessoa e dia, como o luto). O corpo não passa por aqui: com fome, sede ou
    /// sono urgente a escolha é a da utilidade, onde o lazer tem teto (<see cref="PsycheRules.CriticalBodyOverridesLeisure"/>).</summary>
    internal static ActionType ShapeRoutine(WorldState world, NeedTables tables, TickContext ctx, Npc npc, ActionType routine, bool justCompleted, long now)
    {
        if (npc.InnerNeeds is not { Low: not 0 } state) return routine;
        if (routine is ActionType.Idle or ActionType.Socialize)
        {
            int low = state.Low & (tables.PullsMask | tables.VarietyMask);
            if (low == 0) return routine;
            double social = PullOf(tables, state, low, ActionType.Socialize), idle = PullOf(tables, state, low, ActionType.Idle);
            if (justCompleted && npc.CurrentAction is ActionType.Idle or ActionType.Socialize)
            {
                double bored = 0;
                for (int i = 0; i < tables.Count; i++)
                    if ((low & tables.VarietyMask & 1 << i) != 0) bored += Lack(tables, state, i) * tables.Inner[i].Variety;
                if (npc.CurrentAction == ActionType.Idle) idle -= bored; else social -= bored;
            }
            return social > idle ? ActionType.Socialize : idle > social ? ActionType.Idle : routine;
        }
        if (routine != ActionType.Work || (state.Low & tables.SkipMask) == 0) return routine;
        double skip = 0;
        for (int i = 0; i < tables.Count; i++)
            if ((state.Low & tables.SkipMask & 1 << i) != 0) skip = Math.Max(skip, tables.Inner[i].SkipsWork * Lack(tables, state, i));
        long day = now / world.Calendar.HoursPerDay;
        return ctx.DrawFor("need-workday", unchecked(npc.Id.Value * 1_000_003L + day)) < skip ? ActionType.Idle : routine;
    }

    /// <summary>O peso de um destino do tempo livre com o que a necessidade baixa soma (nunca abaixo de zero) e, com medo de quem lhe fez mal
    /// (<see cref="NeedKind.AvoidsHarmers"/>), o desconto de ir aonde essa pessoa está.</summary>
    internal static double Destination(WorldState world, Npc npc, NeedPlace place, CellCoord cell, double weight, double outside)
    {
        if (npc.InnerNeeds is not { Low: not 0 } state || TablesOf(world.NeedsRules) is not { } tables) return weight;
        int low = state.Low & tables.PlacesMask;
        double extra = 0;
        if (low != 0)
            for (int i = 0; i < tables.Count; i++)
                if ((low & 1 << i) != 0) extra += Lack(tables, state, i) * tables.PlaceWeightOf(i, place);
        weight = Math.Max(0, weight + extra * (place == NeedPlace.Home ? 1 : outside));
        int avoid = state.Low & tables.AvoidMask;
        if (avoid == 0 || weight == 0 || place is NeedPlace.Home or NeedPlace.Stroll || !HarmerAt(world, npc, cell)) return weight;
        for (int i = 0; i < tables.Count; i++)
            if ((avoid & 1 << i) != 0) weight *= Math.Max(0, 1 - tables.Inner[i].AvoidsHarmers * Lack(tables, state, i));
        return weight;
    }

    /// <summary>Quanto a pessoa quer sair de onde está (0..1): a necessidade baixa que outro lugar serve melhor que este. Tira o apego ao lugar em que já se está.</summary>
    internal static double Restless(WorldState world, Npc npc, NeedPlace here)
    {
        if (npc.InnerNeeds is not { Low: not 0 } state || TablesOf(world.NeedsRules) is not { } tables || (state.Low & tables.PlacesMask) == 0) return 0;
        double most = 0;
        for (int i = 0; i < tables.Count; i++)
            if ((state.Low & tables.PlacesMask & 1 << i) != 0 && tables.BestPlaceWeight[i] > tables.PlaceWeightOf(i, here))
                most = Math.Max(most, Lack(tables, state, i) * RestlessGain);
        return Math.Min(1, most);
    }

    /// <summary>Com um terço da necessidade faltando já não se fica por ficar.</summary>
    private const double RestlessGain = 3;

    /// <summary>Alguém que lhe fez mal (furto, traição, violência, abandono lembrados) está ali agora ou mora ali.</summary>
    private static bool HarmerAt(WorldState world, Npc npc, CellCoord cell)
    {
        if (npc.Psyche is not { Memories: { Count: > 0 } memories }) return false;
        for (int i = 0; i < memories.Count; i++)
        {
            var memory = memories[i];
            if (memory.Other == 0 || memory.Kind is not (LifeEventKind.Robbed or LifeEventKind.Betrayed or LifeEventKind.Violence or LifeEventKind.Abandoned)) continue;
            if (world.FindNpc(new NpcId(memory.Other)) is not { IsAlive: true } harmer) continue;
            if (Near(harmer.CurrentLocation, cell, PlaceRadiusCells) || harmer.Household is { } h && world.FindHousehold(h)?.Location == cell) return true;
        }
        return false;
    }

    /// <summary>Fração a mais na meta de despensa (0 = nada).</summary>
    internal static double Hoard(WorldState world, Npc npc)
    {
        if (npc.InnerNeeds is not { Low: not 0 } state || TablesOf(world.NeedsRules) is not { } tables || (state.Low & tables.HoardMask) == 0) return 0;
        double gain = 0;
        for (int i = 0; i < tables.Count; i++)
            if ((state.Low & tables.HoardMask & 1 << i) != 0) gain += tables.Inner[i].HoardGain * Lack(tables, state, i);
        return gain;
    }

    /// <summary>Apelo a mais de conversar com os seus (0 = nada).</summary>
    internal static double OwnAppeal(WorldState world, Npc npc)
    {
        if (npc.InnerNeeds is not { Low: not 0 } state || TablesOf(world.NeedsRules) is not { } tables || (state.Low & tables.OwnMask) == 0) return 0;
        double appeal = 0;
        for (int i = 0; i < tables.Count; i++)
            if ((state.Low & tables.OwnMask & 1 << i) != 0) appeal += tables.Inner[i].OwnAppeal * Lack(tables, state, i);
        return appeal;
    }
}
