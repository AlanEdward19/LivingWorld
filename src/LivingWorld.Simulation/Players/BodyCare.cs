using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Players;

/// <summary>#908: o corpo que o jogador conduz, sem ordem nenhuma, atende a sede, a fome e o sono urgentes pela decisão de qualquer morador (a água da casa ou da
/// fonte, a despensa, a compra que paga, a cama). Nada o protege: sem água nem comida ele sofre como os outros. Uma ordem do jogador vence e para o cuidado na hora
/// (<see cref="Yield"/>). Onde o catálogo de necessidades cuida do corpo pelos móveis da casa (<see cref="CriticalNeeds"/>), a regra continua sendo a de lá; quem não tem
/// casa que o atenda, ou não consegue voltar a ela, segue o caminho de quem não tem casa. Sem estado novo: o
/// cuidado em curso é a própria ação do corpo com a ordem "à toa", e a última ordem fica no <see cref="Npc.StepReadyAtMs"/> que já existia.</summary>
public static class BodyCare
{
    /// <summary>Quanto tempo de mundo depois da última ordem o corpo ainda espera o jogador antes de ir se cuidar.</summary>
    public const long HandsOffMs = 10 * 60_000;

    /// <summary>O corpo é conduzido, está sem ordem, e ninguém mais cuida dele (nem o catálogo, nem outra vontade por poder).</summary>
    public static bool Applies(WorldState world, Npc npc) =>
        npc.ControllerId is not null && npc.ControlledAction == ActionType.Idle && !CatalogCares(world, npc) && !ControlMechanic.IsPossessed(world, npc);

    /// <summary>O catálogo cuida deste corpo? O livre-arbítrio dele só usa os móveis da própria casa: sem casa, sem a peça que mata a sede e a fome (ou com ela cortada), ou longe
    /// dela com a sede ou a fome críticas e sem ir a lugar nenhum, ninguém o atendia e ele morria de sede. Com o livre-arbítrio desligado, quem decide é o jogador.</summary>
    private static bool CatalogCares(WorldState world, Npc npc)
    {
        if (npc.ExtraNeeds is null || CriticalNeeds.RulesOf(world) is not { } rules) return false;
        if (!CriticalNeeds.FreeWill(world, npc)) return true;
        return HomeLife.HomeServes(world, npc, "thirst") && HomeLife.HomeServes(world, npc, "hunger") && !Stranded(world, npc, rules);
    }

    private static bool Stranded(WorldState world, Npc npc, NeedCritical rules)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        return (LongBelow(npc.ThirstNeed, rules, "thirst", now) || LongBelow(npc.HungerNeed, rules, "hunger", now))
            && PlayerTasks.Of(world, npc) is null && !CriticalNeeds.AtHomeNow(world, npc);
    }

    /// <summary>A necessidade cruzou a linha crítica do catálogo há mais de uma hora: o cuidado dele já teve a vez e não a atendeu.</summary>
    private static bool LongBelow(LazyNeed need, NeedCritical rules, string id, long nowMs) =>
        rules.Below.TryGetValue(id, out var line) && need.ValueAtMs(nowMs) < line - need.DecayRatePerHour;

    /// <summary>O cuidado está em curso: sem ordem, o corpo faz (ou vai fazer) algo que só o cuidado começa.</summary>
    public static bool Underway(WorldState world, Npc npc) => IsCare(npc.CurrentAction) && Applies(world, npc);

    /// <summary>Neste despertar o corpo se cuida? O que já começou segue; para começar, a necessidade tem de ser urgente e o jogador ter soltado o corpo.</summary>
    internal static bool Due(WorldState world, Npc npc, bool bodyNeed, long nowMs) =>
        Applies(world, npc) && (IsCare(npc.CurrentAction) || (bodyNeed && HandsOff(world, npc, nowMs)));

    private static bool HandsOff(WorldState world, Npc npc, long nowMs)
    {
        if (nowMs - npc.StepReadyAtMs < HandsOffMs || PlayerTasks.Of(world, npc) is not null || PowerMobility.Aloft(world, npc)) return false;
        return npc.Fine is not { } pose || (pose.HeadingX == 0 && pose.HeadingY == 0) || nowMs - pose.CmdMs > world.Players.WalkIdleStop; // andando, o jogador está ali
    }

    /// <summary>Quem chegou de fora sem domicílio nenhum passa a ter o seu, de um só e sem teto, como o migrante do motor (<c>EmigrationSystem</c>): a água, a comida e a pensão
    /// do motor são da casa da pessoa, e sem ela nem quem decide pelo motor bebia (morria de sede com dinheiro no bolso).</summary>
    internal static void OnTheirOwn(WorldState world, Npc npc)
    {
        var household = new Household(world.NextHouseholdIdAndAdvance(), npc.CurrentLocation, npc.Id, [npc.Id], city: npc.City);
        household.Evict(world.CurrentDate.TotalHours);
        world.AddHousehold(household);
        npc.JoinHousehold(household.Id);
    }

    /// <summary>Sem nada urgente agora, o cuidado que já começou acaba: a água que busca chega em casa, a refeição e o sono terminam. Depois, à toa onde está.</summary>
    internal static ActionType Carry(WorldState world, Npc npc, bool justCompleted)
    {
        if (WaterFetch.HeadingHome(world, npc) || WaterFetch.OnTheWay(world, npc)) return ActionType.Travel;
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
        PlayerCommandKind.Incarnate or PlayerCommandKind.Switch or PlayerCommandKind.Act or PlayerCommandKind.Move or PlayerCommandKind.Go or PlayerCommandKind.Jump
            or PlayerCommandKind.Strike or PlayerCommandKind.Dodge or PlayerCommandKind.Block or PlayerCommandKind.Interact or PlayerCommandKind.Interrupt
            or PlayerCommandKind.UsePower or PlayerCommandKind.Charge or PlayerCommandKind.Form => true,
        _ => false,
    };

    /// <summary>O jogador agiu: o corpo larga o cuidado já e espera por ele (<see cref="HandsOffMs"/>).</summary>
    internal static void Yield(WorldState world, Npc? npc)
    {
        if (npc is not { IsAlive: true, ControllerId: not null } || CatalogCares(world, npc)) return;
        long now = world.CurrentDate.TotalMilliseconds;
        npc.Step(Math.Max(npc.StepReadyAtMs, now), 0, now);
        if (Underway(world, npc)) Stop(world, npc);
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
