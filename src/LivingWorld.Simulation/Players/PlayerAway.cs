using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>#63 (AD-366, decisão do dono 1): o personagem próprio (criado pelo jogador, <see cref="Npc.PlayerCharacterOf"/>) sai do
/// mundo quando o jogador sai do jogo, e volta exatamente onde estava quando ele volta. Fora, nenhum sistema o vê
/// (<see cref="Npc.IsAlive"/> falso, fora do índice de vivos): ele não envelhece, as necessidades não andam, a gestação espera. O
/// mundo, sim, anda: quem tem vínculo dá pela falta pelo mesmo caminho do sumiço do motor (lembrança, luto na medida do vínculo,
/// procura, rotina recolhida, AD-138) e o cenário pode dá-lo por morto (herança, dívida no espólio, viuvez, luto). Ele perde o
/// emprego (não aparece), mas segue morador da casa até ser dado por morto. A volta é crença (<see cref="ReturnNews"/>).</summary>
public static class PlayerAway
{
    /// <summary>O personagem próprio de quem sai do jogo? (Sem o subsistema do jogador, <c>LW_AD196=off</c>, vale o sumiço de antes.)</summary>
    public static bool IsOwnCharacter(WorldState world, Npc npc, string playerId) =>
        world.Players.Enabled && npc.PlayerCharacterOf == playerId;

    public static void Leave(WorldState world, TickContext ctx, Npc npc)
    {
        var rules = world.Players;
        Impacts.CutShort(world, ctx, npc);
        if (!npc.IsAlive) return; // a queda o matou: é a morte de sempre, com quem responde por ela, e não um sumiço
        PlayerService.PutAway(world, npc); // #1452
        var bonds = Disappearance.CloseBonds(world, npc, rules);
        PlayerCommands.StopOnPossession(world, npc); // para o que fazia, como no sumiço
        PossessionContest.End(world, npc, ctx.CurrentTick);
        LivingWorld.Simulation.Population.Family.ChildCare.HandOver(world, ctx, npc); // #201: sai do jogo ou atravessa: a pequena fica com alguém
        if (npc.CarriedBy is not null) LivingWorld.Simulation.Population.Family.ChildCare.Release(world, npc); // e a que atravessa já não pesa a quem a levava
        if (world.Stranded is not null) LivingWorld.Simulation.Population.Family.StrandedChildren.Forget(world, npc); // nem é procurada aqui
        Objects.DailyCar.Lose(world, ctx, npc); // #296: o carro fica onde ele o deixou
        npc.LeaveWorld(world.CurrentDate.TotalMilliseconds, ctx.CurrentTick);
        world.AliveNpcIndex.OnDied(npc);
        LivingWorld.Simulation.Behavior.Needs.Customs.CallOff(world, npc); // #149
        PowerAbsence.Leave(world, npc);
        LivingWorld.Simulation.Multiverse.Passages.Pause(world, npc.Id); // #1166: a etapa espera por ele, como o corpo
        Disappearance.ReleaseJob(world, ctx, npc);
        Orphans(world, ctx, npc);
        Disappearance.Notice(world, ctx, npc, bonds);
        PlayerSearchSystem.Begin(ctx, world, npc, bonds);
        PlayerSearchSystem.ScheduleAbandonment(ctx, world, npc);
        // o mesmo fato do sumiço (o mundo não sabe quem conduzia nem que ele "saiu do jogo")
        ctx.LogEvent(WorldEventKind.PlayerDisappeared, $"{npc.Id.Value}||{npc.City.Value}|{bonds.Count}", sourceSystem: Disappearance.SourceSystem);
    }

    /// <summary>Volta ao mundo no mesmo lugar, com o corpo de quando saiu (o relógio do corpo não andou). Quem chama segue o
    /// caminho da volta (<see cref="LateReturn"/>) e encarna. Devolve o tempo fora (ms).</summary>
    public static long Return(WorldState world, TickContext ctx, Npc npc)
    {
        long away = npc.ReturnToWorld(world.CurrentDate.TotalMilliseconds);
        world.AliveNpcIndex.OnBorn(npc);
        LivingWorld.Simulation.Population.Family.ServiceSystem.SkipAway(npc, ctx.CurrentTick, away); // #192
        PowerAbsence.Return(world, ctx, npc, away);
        Crime.JailBreak.Resumed(world, npc, away); // #1247
        LivingWorld.Simulation.Multiverse.Passages.Resume(world, ctx, npc);
        LivingWorld.Simulation.Multiverse.LostInTime.LiveADay(world, ctx, npc); // #1167: o dia que faltava viver aqui recomeça
        return away;
    }

    /// <summary>A casa sem nenhum adulto presente: as crianças vão para os parentes, como na morte (ele segue morador).</summary>
    private static void Orphans(WorldState world, TickContext ctx, Npc npc)
    {
        if (npc.Household is not { } id || world.FindHousehold(id) is not { } household) return;
        if (HouseholdRedistribution.HasLivingAdultOrElder(world, household, world.LifeStageRules, world.CurrentDate)) return;
        if (!household.Members.Any(m => m != npc.Id && world.FindNpc(m) is { IsAlive: true })) return;
        HouseholdRedistribution.HandleOrphaned(world, ctx, household, world.LifeStageRules, world.CurrentDate);
    }

    /// <summary>Dado por morto fora do mundo: deixa a casa, como na morte (a casa e o que ela tem seguem com quem fica).</summary>
    internal static void LeaveHome(WorldState world, TickContext ctx, Npc npc)
    {
        LivingWorld.Simulation.Multiverse.Passages.Drop(world, npc.Id);
        if (npc.Household is not { } id || world.FindHousehold(id) is not { } household) return;
        HouseholdHead.Leave(world, household, npc);
        ServiceSystem.AfterLeaving(world, ctx, household, EstateSystem.HeirsOf(world, npc).FirstOrDefault(), npc.City);
        npc.LeaveHousehold(world.CurrentDate);
        if (!household.IsEmpty && !HouseholdRedistribution.HasLivingAdultOrElder(world, household, world.LifeStageRules, world.CurrentDate))
            HouseholdRedistribution.HandleOrphaned(world, ctx, household, world.LifeStageRules, world.CurrentDate);
        else
            HouseholdCleanup.DissolveIfEmpty(world, ctx, household);
    }
}
