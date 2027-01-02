using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>#908: o corpo que o jogador conduz, sem ordem nenhuma, atende a sede, a fome e o sono urgentes pela decisão de qualquer morador (a água da casa ou da
/// fonte, a despensa, a compra que paga, a cama). Nada o protege: sem água nem comida ele sofre como os outros. Uma ordem do jogador vence e para o cuidado na hora
/// (<see cref="Yield"/>). Onde o catálogo de necessidades cuida do corpo pelos móveis da casa (<see cref="CriticalNeeds"/>), a regra continua sendo a de lá; quem não tem
/// casa que o atenda, ou não consegue voltar a ela, segue o caminho de quem não tem casa. Numa luta ou numa forma que acaba (#958, <see cref="PlayerStance.Holds"/>) ele fica onde
/// está, com ou sem o catálogo, e só sai para o que o está matando (<see cref="PlayerStance.Deadly"/>). Sem estado novo: o
/// cuidado em curso é a própria ação do corpo com a ordem "à toa", e a última ordem fica no <see cref="Npc.StepReadyAtMs"/> que já existia.</summary>
public static class BodyCare
{
    /// <summary>Quanto tempo de mundo depois da última ordem o corpo ainda espera o jogador antes de ir se cuidar.</summary>
    public const long HandsOffMs = 10 * 60_000;

    /// <summary>#1442: o mesmo prazo no personagem próprio, que só se cuida porque o jogador ligou o cuidado: larga as teclas e ele já se vira.</summary>
    public const long OwnHandsOffMs = 20_000;

    private static long WaitMs(Npc npc) => IsOwn(npc) ? OwnHandsOffMs : HandsOffMs;

    /// <summary>#1442: o personagem próprio com o cuidado ligado ainda está nas mãos do jogador (a última ordem foi agora, ou ele anda)? Enquanto isso o corpo não começa nada.</summary>
    public static bool InHand(WorldState world, Npc npc)
    {
        if (!IsOwn(npc) || npc.BodyTask is { Auto: true }) return false;
        long now = world.CurrentDate.TotalMilliseconds;
        return now - npc.StepReadyAtMs < OwnHandsOffMs || Walking(world, npc, now);
    }

    /// <summary>#1442: quando <see cref="InHand"/> acaba, para o corpo olhar para si nesse instante; nulo se não espera.</summary>
    internal static long? FreeAtMs(WorldState world, Npc npc) =>
        IsOwn(npc) && OwnCareOn(world, npc) && npc.StepReadyAtMs + OwnHandsOffMs is var at && at > world.CurrentDate.TotalMilliseconds ? at : null;

    /// <summary>#1442: o botão mudou. Ligado, o corpo olha para si já, sem esperar o prazo da última ordem; desligado, larga na hora o que fazia por conta própria (o que o jogador mandou segue).</summary>
    internal static void Switched(WorldState world, TickContext ctx, Npc npc, bool on, bool caring)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        if (on)
        {
            if (PlayerTasks.Of(world, npc) is null && npc.StepReadyAtMs <= now) npc.Step(now - WaitMs(npc), 0, now);
        }
        else
        {
            Drop(world, ctx, npc);
            if (caring) Stop(world, npc);
        }
        PlayerCommands.WakeNow(world, npc);
    }

    /// <summary>#1442: larga a tarefa que o corpo começou por vontade própria (e a fila dela).</summary>
    internal static void Drop(WorldState world, TickContext ctx, Npc npc)
    {
        ObjectUsage.YieldAuto(world, ctx, npc);
        if (npc.BodyTask is { Action: PlayerGo.Action, Auto: true }) PlayerGo.Stop(world, npc);
    }

    /// <summary>O corpo pode se cuidar agora? Parado numa luta ou numa forma (#958), só do que o está matando; o cuidado que isso começou vai até o fim (<see cref="Halt"/> para o que não era isso).</summary>
    public static bool Applies(WorldState world, Npc npc) =>
        LeftAlone(world, npc) && (IsCare(npc.CurrentAction) || !PlayerStance.Holds(world, npc) || PlayerStance.Deadly(world, npc).Count > 0);

    /// <summary>#1187: o corpo é o personagem próprio de quem o conduz: toda decisão é do jogador. Quem possui a vida de outra pessoa segue a regra da posse.</summary>
    public static bool IsOwn(Npc npc) => npc.ControllerId is { } player && npc.PlayerCharacterOf == player;

    /// <summary>O personagem próprio se cuida sozinho? Só se o jogador escolheu (ou o mundo diz que sim enquanto ele não escolhe).</summary>
    public static bool OwnCareOn(WorldState world, Npc npc) => npc.CareChoice ?? world.Players.OwnCharacterCare ?? false;

    /// <summary>#1187: sem ordem, este corpo espera o jogador onde está: nem o cuidado, nem o livre-arbítrio o movem.</summary>
    public static bool Waits(WorldState world, Npc npc) => IsOwn(npc) && !OwnCareOn(world, npc);

    /// <summary>O corpo é conduzido, está sem ordem, e ninguém mais cuida dele (nem o catálogo, nem outra vontade por poder).</summary>
    private static bool LeftAlone(WorldState world, Npc npc) =>
        npc.ControllerId is not null && npc.ControlledAction == ActionType.Idle && !Waits(world, npc) && !CatalogCares(world, npc) && !ControlMechanic.IsPossessed(world, npc);

    /// <summary>O catálogo cuida deste corpo? O livre-arbítrio dele só usa os móveis da própria casa: sem casa, sem a peça que mata a sede e a fome (ou com ela cortada), ou longe
    /// dela com uma necessidade do corpo crítica e sem ir a lugar nenhum, ninguém o atendia e ele morria de sede (ou ficava dias na rua, sem dormir nem ir ao vaso, com a saúde em 0). Com o livre-arbítrio desligado, quem decide é o jogador
    /// (o botão, e não a pausa da luta ou da forma: quem não tem casa morria de sede numa forma longa).</summary>
    private static bool CatalogCares(WorldState world, Npc npc)
    {
        if (npc.ExtraNeeds is null || CriticalNeeds.RulesOf(world) is not { } rules) return false;
        if (!CriticalNeeds.FreeWillOn(world, npc)) return true;
        return HomeLife.HomeServes(world, npc, "thirst") && HomeLife.HomeServes(world, npc, "hunger") && !Stranded(world, npc, rules);
    }

    private static bool Stranded(WorldState world, Npc npc, NeedCritical rules)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        if (CriticalNeeds.AtHomeNow(world, npc) || PlayerTasks.Of(world, npc) is not null) return false;
        return LongBelow(npc.ThirstNeed, rules, "thirst", now) || LongBelow(npc.HungerNeed, rules, "hunger", now) || LongBelow(npc.SleepNeed, rules, "sleep", now)
            || HomeCalls(world, npc, rules, now);
    }

    /// <summary>A necessidade cruzou a linha crítica do catálogo há mais de uma hora (ou chegou a zero): o cuidado dele já teve a vez e não a atendeu.</summary>
    private static bool LongBelow(LazyNeed need, NeedCritical rules, string id, long nowMs) =>
        rules.Below.TryGetValue(id, out var line) && need.ValueAtMs(nowMs) <= Math.Max(0, line - Math.Max(0, need.DecayRatePerHour));

    /// <summary>Uma necessidade do catálogo que tira saúde (o vaso, o banho) está crítica e a casa da pessoa a atende: sem ordem, o corpo volta para ela, como o morador.</summary>
    private static bool HomeCalls(WorldState world, Npc npc, NeedCritical rules, long nowMs)
    {
        if (npc.ExtraNeeds is not { } extra || HomeLife.Catalog(world) is not { } catalog) return false;
        foreach (var def in catalog.Needs)
            if (extra.TryGetValue(def.Id, out var need) && LongBelow(need, rules, def.Id, nowMs) && def.Effects?.Any(NeedEffectTargets.Harms) == true
                && HomeLife.HomeServes(world, npc, def.Id)) return true;
        return false;
    }

    private static bool HomeCalls(WorldState world, Npc npc, long nowMs) =>
        CriticalNeeds.RulesOf(world) is { } rules && HomeCalls(world, npc, rules, nowMs) && !CriticalNeeds.AtHomeNow(world, npc);

    /// <summary>O cuidado está em curso: sem ordem, o corpo faz (ou vai fazer) algo que só o cuidado começa.</summary>
    public static bool Underway(WorldState world, Npc npc) => IsCare(npc.CurrentAction) && LeftAlone(world, npc);

    /// <summary>#958: a sede, a fome ou o sono urgentes tiram o corpo do lugar? Numa luta ou numa forma, só quando já o estão matando.</summary>
    internal static bool Presses(WorldState world, Npc npc) =>
        !PlayerStance.Holds(world, npc) || PlayerStance.Deadly(world, npc).Any(id => id is "thirst" or "hunger" or "sleep");

    /// <summary>#958: a luta ou a forma que começou para o cuidado em curso, onde o corpo está.</summary>
    internal static void Halt(WorldState world, Npc npc)
    {
        if (Underway(world, npc)) Stop(world, npc);
    }

    /// <summary>Neste despertar o corpo se cuida? O que já começou segue; para começar, a necessidade tem de ser urgente e o jogador ter soltado o corpo.</summary>
    internal static bool Due(WorldState world, Npc npc, bool bodyNeed, long nowMs) =>
        Applies(world, npc) && (IsCare(npc.CurrentAction) || ((bodyNeed || HomeCalls(world, npc, nowMs)) && HandsOff(world, npc, nowMs)));

    private static bool HandsOff(WorldState world, Npc npc, long nowMs)
    {
        if (nowMs - npc.StepReadyAtMs < WaitMs(npc) || PlayerTasks.Of(world, npc) is not null || PowerMobility.Aloft(world, npc)) return false;
        return !Walking(world, npc, nowMs);
    }

    /// <summary>Andando, o jogador está ali.</summary>
    private static bool Walking(WorldState world, Npc npc, long nowMs) =>
        npc.Fine is { } pose && (pose.HeadingX != 0 || pose.HeadingY != 0) && nowMs - pose.CmdMs <= world.Players.WalkIdleStop;

    /// <summary>Sem fome, sede nem sono urgentes: a casa que chama (<see cref="HomeCalls(WorldState, Npc, long)"/>) é o destino, pela cama, como o morador (<c>CareCallsHome</c>); senão o cuidado
    /// que já começou acaba: a água que busca chega em casa, a refeição e o sono terminam. Depois, à toa onde está.</summary>
    internal static ActionType Carry(WorldState world, Npc npc, bool justCompleted)
    {
        if (WaterFetch.HeadingHome(world, npc) || WaterFetch.OnTheWay(world, npc)) return ActionType.Travel;
        if (HomeCalls(world, npc, world.CurrentDate.TotalMilliseconds)) return ActionType.Sleep;
        if (justCompleted) return ActionType.Idle;
        return Limit(npc.CurrentAction == ActionType.Travel ? npc.TravelPurpose ?? ActionType.Idle : npc.CurrentAction ?? ActionType.Idle);
    }

    /// <summary>O cuidado só come, bebe, compra, dorme, chora (a criança pequena) e vai até lá: trabalho, conversa e poder são do jogador.</summary>
    internal static ActionType Limit(ActionType candidate) => IsCare(candidate) ? candidate : ActionType.Idle;

    internal static ActionEligibility Limit(ActionEligibility eligibility) =>
        eligibility with { BlockedMask = eligibility.BlockedMask | 1u << (int)ActionType.Work | 1u << (int)ActionType.Socialize | 1u << (int)ActionType.UsePower };

    private static bool IsCare(ActionType? action) =>
        action is ActionType.Eat or ActionType.Buy or ActionType.Sleep or ActionType.Cry or ActionType.Travel;

    /// <summary>O comando aceito é o jogador mexendo no corpo? Rumo zero (o cliente só pergunta a pose), o ritmo do tempo, convencer a pessoa e sair não são.</summary>
    internal static bool IsOrder(PlayerCommandKind kind, PlayerCommandRecord? with) => with is not { Refused: true } && kind switch
    {
        PlayerCommandKind.Walk => with is { } step && (step.Dx is not (null or 0) || step.Dy is not (null or 0)),
        PlayerCommandKind.Interact => with?.Interaction != PlayerInteractions.WillKind, // #1442: ligar o cuidado não é mexer no corpo: contava como ordem e o cuidado recém-ligado esperava 10 minutos
        PlayerCommandKind.Incarnate or PlayerCommandKind.Switch or PlayerCommandKind.Act or PlayerCommandKind.Move or PlayerCommandKind.Go or PlayerCommandKind.Jump
            or PlayerCommandKind.Strike or PlayerCommandKind.Dodge or PlayerCommandKind.Block or PlayerCommandKind.Interrupt
            or PlayerCommandKind.UsePower or PlayerCommandKind.Charge or PlayerCommandKind.Form or PlayerCommandKind.Hand => true,
        _ => false,
    };

    /// <summary>O jogador agiu: o corpo larga o cuidado já e espera por ele (<see cref="HandsOffMs"/>).</summary>
    internal static void Yield(WorldState world, Npc? npc)
    {
        if (npc is not { IsAlive: true, ControllerId: not null } || CatalogCares(world, npc) && !(IsOwn(npc) && OwnCareOn(world, npc))) return;
        long now = world.CurrentDate.TotalMilliseconds;
        npc.Step(Math.Max(npc.StepReadyAtMs, now), 0, now);
        if (Underway(world, npc)) Stop(world, npc);
        if (FreeAtMs(world, npc) is { } free) PlayerStance.LookBy(world, npc, free); // #1442
    }

    /// <summary>Para o cuidado onde o corpo está (no meio do caminho, a pose de agora) e o acorda para a ordem: quem dormia de hora em hora só acordaria descansado.</summary>
    internal static void Stop(WorldState world, Npc npc)
    {
        if (npc.CurrentAction == ActionType.Travel) PlayerCommands.TakeTheWheel(world, npc);
        else npc.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
        if (world.FineTime) PlayerCommands.WakeNow(world, npc);
        else world.ReplaceNpcWake(npc.Id.Value, world.CurrentDate.TotalHours + 1);
    }
}
