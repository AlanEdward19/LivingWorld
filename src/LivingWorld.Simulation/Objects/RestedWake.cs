using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Objects;

/// <summary>#280: quem acorda descansado antes da hora de se levantar. Tudo é dado (<c>DayPlan.wake</c>, <see cref="PlanWake"/>): o motor só lê o sono, a faixa de sono da rotina, a luz do dia do motor e a personalidade. Sem o
/// bloco nada muda (o comportamento de antes). Duas decisões, ambas por estado: (1) <see cref="ReBedLevel"/>: acordada, a pessoa só volta à cama se o sono caiu de verdade (o 0,5 ponto abaixo do descansado virava
/// Dormir/Parado a cada 10 minutos); (2) <see cref="DozeFloorMs"/>: ao descansar no escuro, perto da hora de levantar, fica deitada dormitando até ela; longe da hora, ou de dia, se levanta.</summary>
internal static class RestedWake
{
    public static PlanWake? Rules(WorldState world) => HomePlan.Of(world)?.Wake;

    /// <summary>O nível de sono a partir do qual a rotina NÃO manda a pessoa à cama: histerese. Quem já dorme segue até descansar (o "descansado" do lugar); quem está acordado só volta à cama se o sono caiu abaixo do
    /// <c>reBedBelow</c> do dado (sem o bloco, o "descansado" de sempre nos dois casos).</summary>
    public static double ReBedLevel(WorldState world, Npc npc)
    {
        double rested = ObjectUse.RestedLevel(world, npc);
        return npc.CurrentAction != ActionType.Sleep && Rules(world) is { } wake ? Math.Min(rested, wake.ReBedBelow) : rested;
    }

    /// <summary>O instante (ms) em que a rotina tira a pessoa da faixa de sono que cobre <paramref name="atMs"/>: a hora de se levantar. Nulo se a rotina não é de sono nessa hora (ou é de sono o dia todo).</summary>
    public static long? UsualWakeMs(WorldState world, Npc npc, long atMs)
    {
        var date = world.CurrentDate;
        int hpd = date.Calendar.HoursPerDay;
        var stage = world.LifeStageRules.LifeStageOf(npc.AgeYears(date));
        var profession = npc.Profession == ProfessionType.None ? (ProfessionType?)null : npc.Profession;
        int hour = (int)(atMs / WorldMillis.PerHour % hpd);
        var catalog = world.ActionCatalog;
        if (RoutineBoundaries.RoutineAt(catalog, profession, stage, hour, hpd) != ActionType.Sleep) return null;
        int until = RoutineBoundaries.HoursUntilChange(catalog, profession, stage, hour, hpd);
        return until >= hpd ? null : (atMs / WorldMillis.PerHour + until) * WorldMillis.PerHour;
    }

    /// <summary>A hora de levantar DESTA pessoa: o compromisso dela (a saída do próximo turno menos <c>prepMin</c>) quando vem antes do fim da faixa de sono da rotina; a faixa é só o fallback suave de quem não tem compromisso.</summary>
    private static long? OwnWakeMs(WorldState world, Npc npc, long atMs, PlanWake wake)
    {
        long? slot = UsualWakeMs(world, npc, atMs);
        if (slot is null || wake.PrepMin <= 0 || HomePlan.NextCommitment(world, npc, atMs) is not { } shift) return slot;
        long own = shift.Leave - wake.PrepMin * 60_000L;
        return own < slot ? own : slot; // se a hora dela já passou (descansou depois), `own <= atMs`: levanta já, não volta para a faixa da rotina
    }

    /// <summary>A pessoa dormita (fica deitada) em vez de se levantar se estivesse em <paramref name="atMs"/>: a rotina é de sono, a hora de levantar está a menos que o tempo de cochilo dela (<c>dozeWithinMin</c> mais o desvio dos
    /// traços) e, com <c>dozeInDark</c>, ainda é escuro. Devolve a hora de levantar, ou 0 se se levanta. Conta pura do estado (o instante, a pessoa, o dado).</summary>
    public static long DozeUntilMs(WorldState world, Npc npc, long atMs)
    {
        if (Rules(world) is not { } wake || OwnWakeMs(world, npc, atMs, wake) is not { } usual) return 0;
        if (usual <= atMs) return 0; // a hora de levantar já passou: levanta já (e não é mandada de volta à cama)
        double shift = 0;
        if (wake.Traits is not null)
            foreach (var (trait, weight) in wake.Traits) shift += weight * (SocialInteractions.Trait(npc.Personality, trait) - 50) / 50.0 * wake.ShiftMin;
        double windowMin = Math.Max(0, wake.DozeWithinMin + shift);
        if (usual - atMs > (long)(windowMin * 60_000)) return 0; // longe da hora: levanta e começa o dia em silêncio
        if (wake.DozeInDark && !HomeTending.IsDarkAt(world, atMs)) return 0; // já tem luz: levanta
        return wake.DozeInDark && HomeTending.NextSunriseMs(world, atMs) is { } sunrise && sunrise < usual ? sunrise : usual; // o nascer do sol (a luz do motor) também acorda: sem polling, o fim da cama é o mais cedo dos dois
    }

    /// <summary>Quem está acordada, no escuro e perto da hora de levantar fica na cama em vez de começar o dia: a rotina de sono vale mesmo com o sono cheio.</summary>
    public static bool StaysInBed(WorldState world, Npc npc, long nowMs) =>
        DozeUntilMs(world, npc, nowMs) > 0 && !(npc.Spouse is { } mate && world.FindNpc(mate) is { IsAlive: true } other && other.CurrentAction != ActionType.Sleep && other.Household == npc.Household && CriticalNeeds.AtHomeNow(world, other)); // o cônjuge já de pé em casa: ela também se levanta

    /// <summary>O instante antes do qual quem dorme e já descansou fica deitada em vez de se levantar; 0 se se levanta ao descansar. A decisão é tomada no instante em que o sono encheu (conta do estado do sono, a mesma em qualquer chamada).</summary>
    public static long DozeFloorMs(WorldState world, Npc npc)
    {
        if (Rules(world) is null || npc.SleepRecoverPerHour <= 0 || npc.SleepNeed.DecayRatePerHour >= 0) return 0;
        double missing = ObjectUse.RestedLevel(world, npc) - npc.SleepNeed.ValueAtLastEvent;
        long restedAt = npc.SleepNeed.MsOfLastEvent + (missing <= 0 ? 0 : (long)Math.Ceiling(missing / -npc.SleepNeed.DecayRatePerHour * WorldMillis.PerHour));
        return DozeUntilMs(world, npc, restedAt);
    }

    /// <summary>Quem se deita já (quase) descansada (o sono acima do de "deitou descansada") e dormita: o fim é a hora de levantar, não os 10 h do máximo da ação. 0 se não é o caso.</summary>
    public static long LiesUntilMs(WorldState world, Npc npc)
    {
        if (Rules(world) is null || npc.SleepRecoverPerHour <= 0 || npc.CurrentAction != ActionType.Sleep || npc.SleepNeed.DecayRatePerHour >= 0) return 0;
        if (npc.SleepNeed.ValueAtLastEvent < Math.Min(ObjectUse.RestedLevel(world, npc), LivingWorld.Simulation.Players.SkipWatch.Rested)) return 0;
        return DozeUntilMs(world, npc, npc.SleepNeed.MsOfLastEvent);
    }
}
