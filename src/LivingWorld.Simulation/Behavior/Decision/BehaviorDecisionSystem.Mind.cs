using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Behavior.Decision;

// Parte de BehaviorDecisionSystem — o plano do dia que se mantém ou é largado com motivo (#1428, PsycheRules.KeepsDayPlan).
public sealed partial class BehaviorDecisionSystem
{
    /// <summary>Só quem já tem idade de ofício tem plano do dia: a criança, e mais ainda o bebê, sente falta de alguém e chama na hora, de dia ou de noite.</summary>
    private static bool KeepsDayPlan(WorldState world, Npc npc) => Resolve.On(world) && npc.ControlledAction is null // a ordem do jogador não passa pelo plano
        && world.PopulationRules.IsTradeAge(npc.AgeYears(world.CurrentDate));

    private static bool BodyPresses(Npc npc, NeedsRules rules, long now) =>
        IsUrgent(npc.HungerAt(now), rules) || IsUrgent(npc.ThirstAt(now), rules) || IsUrgent(npc.SleepAt(now), rules);

    /// <summary>A falta de companhia é a única coisa que aperta e a hora é do turno ou da cama: espera a hora livre. Antes ela mandava a pessoa à
    /// utilidade, que não sabe que horas são: o trabalho vencia a conversa e a cama, e quem mora só emendava dias no posto sem dormir nem ver gente.</summary>
    internal static bool CompanyWaits(WorldState world, Npc npc, NeedsRules rules, ActionCatalog catalog, LifeStage stage, long now, ref ActionType? routineNow) =>
        KeepsDayPlan(world, npc) && !BodyPresses(npc, rules, now)
        && ((routineNow ??= RoutineWithCommuteLead(world, npc, catalog, stage)) == ActionType.Work
            || routineNow == ActionType.Sleep && npc.SleepAt(now) < LivingWorld.Simulation.Objects.ObjectUse.RestedLevel(world, npc)); // quem já descansou não fica na cama esperando o dia

    /// <summary>A rotina da hora, ou a conversa de quem larga o posto porque a solidão chegou ao fundo: vai pelo caminho da hora livre, com a despensa baixa e a água ainda à frente.
    /// No bairro com a própria conversa (<c>ObjectCatalog.Social</c>) ninguém larga o posto por isso: o comerciante que mora só saía sem comer e desmaiava (semente 277 de <c>HungryEmptyPantry404</c>).</summary>
    private static ActionType PlanNow(WorldState world, Npc npc, ActionType routine, bool waits, long now) =>
        waits && routine == ActionType.Work && world.ObjectCatalog?.Social is null && LeavesThePost(npc, now) ? ActionType.Socialize : routine;

    internal static bool LeavesThePost(Npc npc, long now) => npc.SocialAt(now) <= LeavesThePostAt - Resolve.Of(npc) * ByTemper;

    /// <summary>No posto, a falta de gente que já aperta (<see cref="SocialCriticalNeed"/>, 20 de 100) faz largar; quem é bem mais disciplinado que impulsivo aguenta até o fundo desta conta (15). Números do modelo.</summary>
    private const double LeavesThePostAt = 25, ByTemper = 10;

    /// <summary>Quem tem um poder pesa usá-lo a qualquer hora, mesmo quando a falta de gente espera: só a utilidade conhece essa escolha.</summary>
    private static bool MayUsePower(WorldState world, Npc npc) => world.Extraordinary.Enabled && world.CarrierOf(npc.Id) is not null;

    /// <summary>A utilidade escolheu trabalhar numa hora que não é do turno: com sono, a pessoa se deita; só com falta de gente, vai atrás dela.
    /// Com fome ou sede o trabalho fica (é de onde sai o pão).</summary>
    internal static ActionType WorkOutsideTheShift(WorldState world, Npc npc, NeedsRules rules, ActionCatalog catalog, LifeStage stage, long now, ref ActionType? routineNow)
    {
        if (!KeepsDayPlan(world, npc)) return ActionType.Work;
        bool tired = IsUrgent(npc.SleepAt(now), rules);
        if (!tired && BodyPresses(npc, rules, now)) return ActionType.Work;
        if ((routineNow ??= RoutineWithCommuteLead(world, npc, catalog, stage)) == ActionType.Work) return ActionType.Work;
        if (tired) return ActionType.Sleep;
        return npc.SocialAt(now) <= SocialCriticalNeed ? ConstrainByDevelopment(world, npc, ActionType.Socialize) : ActionType.Work;
    }

    /// <summary>A falta de gente aperta agora ou vai apertar antes da próxima hora livre (a noite e o turno vêm no meio): quem segue o plano do dia
    /// sai atrás de alguém enquanto pode, em vez de esperar a solidão chegar. O bairro com a própria conversa (<c>ObjectCatalog.Social</c>, #259) tem as próprias saídas.</summary>
    internal static bool LacksCompany(WorldState world, Npc npc, long now) => world.ObjectCatalog?.Social is null && KeepsDayPlan(world, npc)
        && 100 - (npc.SocialAt(now) - HoursToNextFreeTime * npc.SocialNeed.DecayRatePerHour) > world.NeedsRules.UrgencyThreshold;

    /// <summary>Uma noite e um turno, em horas, com que a pessoa conta ao pensar em companhia. Número do modelo.</summary>
    private const int HoursToNextFreeTime = 16;

    /// <summary>A companhia (0 a 100) acima da qual a pessoa acabou de ver gente. Número do modelo.</summary>
    private const int JustTalked = 85;

    /// <summary>A companhia (0 a 100) abaixo da qual ficar sem conversa ainda incomoda: a pessoa não se aquieta em casa, mesmo sem ninguém por perto. Com todos quietos, a vila ficava mais parada
    /// (<c>idle_unexplained</c>). Número do modelo.</summary>
    private const int WellAccompanied = 70;

    /// <summary>Em casa, sem ninguém ao alcance e sem falta de gente, ninguém passa a tarde "conversando": cuida das suas coisas, e volta à conversa
    /// quando alguém chega. Com falta de gente segue como antes (tenta, sente a solidão e sai atrás de alguém, AD-186).</summary>
    internal static ActionType TalksOnlyWithSomeone(WorldState world, Npc npc, ActionType routine, ActionType chosen, long now)
    {
        if (chosen is not (ActionType.Socialize or ActionType.Idle) || chosen == ActionType.Idle && routine != ActionType.Socialize) return chosen;
        var psyche = world.NeedsRules.Psyche;
        if (!KeepsDayPlan(world, npc) || !psyche.SocializeNeedsCompany || world.FamilyRules.Bonds is not { } bonds || psyche.GossipOrDefault.TalkWithoutPartner
            || world.ObjectCatalog?.Social is not null // o local de verdade tem a própria conversa (#259)
            || npc.CurrentAction == ActionType.Travel
            || npc.Household is not { } hh || world.FindHousehold(hh) is not { IsHomeless: false } home || home.Location != npc.CurrentLocation
            || LacksCompany(world, npc, now)) return chosen;
        bool justTalked = npc.CurrentAction == ActionType.Idle && npc.SocialAt(now) >= JustTalked; // acabou de conversar: não recomeça a cada um que entra
        if (!justTalked && (npc.SocialAt(now) < WellAccompanied || SomeoneWithin(world, npc, npc.CurrentLocation, bonds.SocializeRadius))) return ActionType.Socialize;
        if (chosen != ActionType.Socialize || !LivingWorld.Simulation.Behavior.Needs.InnerNeeds.CallsOutside(world, npc)) return ActionType.Idle;
        _restless = (world.CacheKey, npc.Id.Value, world.CurrentDate.TotalMilliseconds);
        return ActionType.Socialize;
    }

    /// <summary>Quem, neste instante, está só em casa com uma falta que se enche fora dela (tédio, estima, #147): o costume de ficar não a segura, e sem aonde ir ela se aquieta em vez de conversar sozinha.</summary>
    [ThreadStatic] private static (object? WorldKey, long Npc, long AtMs) _restless;

    private static bool IsRestless(WorldState world, Npc npc) =>
        _restless.Npc == npc.Id.Value && _restless.AtMs == world.CurrentDate.TotalMilliseconds && ReferenceEquals(_restless.WorldKey, world.CacheKey);
}
