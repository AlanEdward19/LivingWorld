using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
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

    /// <summary>A hora de levantar DESTA pessoa (#281): o compromisso dela (a saída do próximo turno menos <c>prepMin</c>) quando vem antes do acordar esperado dela (<see cref="Rhythm.WakeTargetMs"/>: luz do dia, cronotipo e o ritmo que ela aprendeu); não há faixa de sono fixa da rotina.</summary>
    private static long? OwnWakeMs(WorldState world, Npc npc, long atMs, PlanWake wake)
    {
        long? slot = Rhythm.Applies(world, npc) ? Rhythm.WakeTargetMs(world, npc, atMs) : null;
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

    /// <summary>#361: a pessoa está de pé numa madrugada (<c>wake.night</c>): em casa, no escuro, já deitou esta noite (o último deitar leva ao mesmo acordar esperado de agora) e a hora de levantar dela
    /// (<see cref="OwnWakeMs"/>: o acordar esperado ou o compromisso) ainda não chegou, e ela vai dormitar ou voltar à cama (<see cref="StaysInBed"/> ou o sono abaixo de <c>reBedBelow</c>). O dia não começou:
    /// nem café da manhã nem troca de roupa; só o lanche ou o copo d'água se a necessidade aperta (<see cref="NightLine"/>). Falso sem o bloco <c>night</c>.</summary>
    public static bool NightWake(WorldState world, Npc npc, long nowMs)
    {
        if (Rules(world) is not { Night: not null } wake || npc.CurrentAction == ActionType.Sleep) return false;
        if (world.Careers?.RhythmOf(npc.Id.Value) is not { SleptMs: > 0 } pr || pr.SleptMs > nowMs) return false;
        if (wake.DozeInDark && !HomeTending.IsDarkAt(world, nowMs) || !CriticalNeeds.AtHomeNow(world, npc)) return false;
        if (OwnWakeMs(world, npc, nowMs, wake) is not { } usual || usual <= nowMs) return false; // a hora dela passou (ou o turno pede): o dia começou
        if (Rhythm.WakeTargetMs(world, npc, pr.SleptMs) != Rhythm.WakeTargetMs(world, npc, nowMs)) return false; // ainda não deitou esta noite: a noite antes da cama é do dia
        return StaysInBed(world, npc, nowMs) || (HomeLife.Value(world, npc, "sleep", nowMs) ?? 100) < wake.ReBedBelow;
    }

    /// <summary>#361: na madrugada (<see cref="NightWake"/>), a linha abaixo da qual a necessidade é atendida (o lanche, o copo d'água) e o uso mais longo aceito; nulo se a necessidade não é da madrugada (espera o dia).</summary>
    public static (double Line, int MaxMin)? NightLine(WorldState world, string need) =>
        Rules(world)?.Night is { } night && night.Lines.TryGetValue(need, out var line) ? (line, night.MaxMin) : null;

    /// <summary>Quem está acordada, no escuro e perto da hora de levantar fica na cama em vez de começar o dia: a rotina de sono vale mesmo com o sono cheio.</summary>
    public static bool StaysInBed(WorldState world, Npc npc, long nowMs) =>
        Rules(world) is { } any && LiesBackDown(world, npc, nowMs, any) || Rules(world) is { } rules && (!rules.DozeInDark || HomeTending.IsDarkAt(world, nowMs)) && CriticalNeeds.AtHomeNow(world, npc) && // a conta barata primeiro: de dia, ou fora de casa, ninguém dormita
        DozeUntilMs(world, npc, nowMs) > 0 && !(npc.Spouse is { } mate && world.FindNpc(mate) is { IsAlive: true } other && other.CurrentAction != ActionType.Sleep && other.Household == npc.Household && CriticalNeeds.AtHomeNow(world, other) && MateJustGotUp(world, other, nowMs)); // o cônjuge que acabou de se levantar em casa: ela também se levanta (quem está de pé há horas, o vigia na folga, não é um acordar)

    /// <summary>#281 (17d): o sono foi interrompido pelo barulho há pouco (<c>backToBedMin</c>), a pessoa ainda está cansada (abaixo de <c>reBedBelow</c>) e está em casa: deita de novo, de dia ou de noite. Quem acordou descansado se levanta.
    /// #284: só antes da hora de levantar dela (<see cref="OwnWakeMs"/>): a volta à cama acaba nessa hora (<see cref="BackToBedUntilMs"/>) e, passada ela, a pessoa começa o dia em vez de deitar de novo.</summary>
    private static bool LiesBackDown(WorldState world, Npc npc, long nowMs, PlanWake wake) =>
        npc.CurrentAction != ActionType.Sleep && world.Careers?.RhythmOf(npc.Id.Value) is { InterruptedMs: > 0 } pr && nowMs - pr.InterruptedMs <= wake.BackToBedMin * 60_000L
        && (HomeLife.Value(world, npc, "sleep", nowMs) ?? 100) < wake.ReBedBelow && CriticalNeeds.AtHomeNow(world, npc)
        && (OwnWakeMs(world, npc, pr.InterruptedMs, wake) is not { } usual || usual <= pr.InterruptedMs || nowMs < usual)
        && !(Rhythm.Rules(world) is { } rhythm && Rhythm.CommitmentTooSoon(world, npc, nowMs, rhythm)); // #399: de dia, com o turno a menos de um ciclo de sono, não volta à cama

    /// <summary>#284: o sono de quem voltou à cama depois do barulho (deitou até <c>backToBedMin</c> depois de ser acordada) termina na hora de levantar dela (<see cref="OwnWakeMs"/>: o compromisso ou o acordar esperado), descansada ou não:
    /// quem acorda dez minutos antes da hora com sono 85 cochila até a hora, não dorme 1,7 h além dela. 0 se não é o caso (ou a hora já passou ao deitar).</summary>
    public static long BackToBedUntilMs(WorldState world, Npc npc)
    {
        if (Rules(world) is not { } wake || npc.SleepRecoverPerHour <= 0 || npc.CurrentAction != ActionType.Sleep || npc.SleepNeed.DecayRatePerHour >= 0) return 0;
        if (world.Careers?.RhythmOf(npc.Id.Value) is not { InterruptedMs: > 0 } pr) return 0;
        long lay = npc.SleepNeed.MsOfLastEvent;
        if (lay < pr.InterruptedMs || lay - pr.InterruptedMs > wake.BackToBedMin * 60_000L) return 0;
        return OwnWakeMs(world, npc, lay, wake) is { } usual && usual > lay ? usual : 0;
    }

    /// <summary>O cônjuge começou o dia dele há menos que <c>mateUpWithinMin</c> (o acordar real dele, <see cref="Rhythm.AnchorMs"/>): quem se levantou agora puxa o outro; quem já está de pé há muito tempo (a noite dele é o dia) não.</summary>
    private static bool MateJustGotUp(WorldState world, Npc mate, long nowMs) =>
        Rules(world) is not { } wake || world.Careers?.RhythmOf(mate.Id.Value) is { Asleep: false } && nowMs - Rhythm.AnchorMs(world, mate, nowMs) <= wake.MateUpWithinMin * 60_000L; // só o acordar confirmado (de pé por `tripReturnMin`) puxa o outro: o banheiro de madrugada do cônjuge não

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
