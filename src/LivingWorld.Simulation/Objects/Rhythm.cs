using System.Runtime.CompilerServices;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#281 (ADR-0055, emenda do ADR-0054): o ritmo pessoal (acordar, comer, deitar, a tarde livre, visitar, olhar as compras) emerge do ESTADO da pessoa, não de um relógio global. O mundo tem horários (o turno de cada ofício, o horário de cada lugar,
/// <c>Careers.places</c>); a pessoa tem necessidade (fome, sono), cronotipo (um traço: madrugador ou noturno, em dado), hábito aprendido do próprio histórico (no livro, canônico), o próximo compromisso, o que o cônjuge faz e a luz do dia do motor.
/// O costume social ("janta-se à noite") entra como pressão SUAVE (<see cref="PlanCustom"/>), nunca como portão. Tudo aqui é conta pura do estado canônico e do dado; só <see cref="Sync"/> escreve, e só nas viradas (deitou, acordou).
/// Sem o bloco <c>DayPlan.rhythm</c> nada disto existe (o mundo grande segue como antes).</summary>
internal static class Rhythm
{
    public static PlanRhythm? Rules(WorldState world) => HomePlan.Of(world)?.Rhythm;

    /// <summary>Quem vive este ritmo: tem o catálogo de necessidades e o sono recupera dormindo (a casa simulada em detalhe).</summary>
    public static bool Applies(WorldState world, Npc npc) => npc.ExtraNeeds is not null && npc.SleepRecoverPerHour > 0 && Rules(world) is not null;

    private static long DayMs(WorldState world) => world.Calendar.HoursPerDay * (long)WorldMillis.PerHour;

    private static long Min(double minutes) => (long)(minutes * 60_000);

    // ---------------------------------------------------------------- cronotipo (conta pura, em memória)

    private sealed class ChronoMemory
    {
        public Personality? Personality;
        public PlanRhythm? Plan;
        public double Minutes;
    }

    private static readonly ConditionalWeakTable<Npc, ChronoMemory> Chrono = new();

    /// <summary>O cronotipo da pessoa em minutos (positivo: mais tarde, o noturno; negativo: o madrugador): o peso de cada traço da personalidade (dado) e um sorteio fixo da pessoa. Conta pura (chave: plano e personalidade); não entra no hash.</summary>
    public static double ChronoMin(WorldState world, Npc npc, PlanRhythm r)
    {
        var memory = Chrono.GetOrCreateValue(npc);
        if (ReferenceEquals(memory.Plan, r) && Equals(memory.Personality, npc.Personality)) return memory.Minutes;
        double total = 0;
        foreach (var (trait, weight) in r.ChronoTraits) total += weight * (SocialInteractions.Trait(npc.Personality, trait) - 50) / 50.0 * r.ChronoSpreadMin;
        if (r.ChronoDrawMin > 0) total += (world.Rng.OneShot($"chrono-{npc.Id.Value}").NextDouble() * 2 - 1) * r.ChronoDrawMin;
        memory.Plan = r;
        memory.Personality = npc.Personality;
        return memory.Minutes = total;
    }

    // ---------------------------------------------------------------- luz do dia e acordar esperado

    /// <summary>O nascer do sol do dia <paramref name="day"/> pela luz do motor (o dia de hoje vale para todos); sem o tempo, a hora de reserva do dado.</summary>
    public static long SunriseMs(WorldState world, PlanRhythm r, long day)
    {
        double hours = world.Weather is { Day: >= 0 } w ? (12 - w.DaylightMinutes / 120.0) * world.Calendar.HoursPerDay / 24.0 : r.FallbackSunriseHour;
        return day * DayMs(world) + (long)(hours * WorldMillis.PerHour);
    }

    /// <summary>O acordar esperado da pessoa no dia <paramref name="day"/>: o nascer do sol, mais o tempo de quem não tem pressa (<c>afterSunriseMin</c>), o cronotipo e o desvio que ela aprendeu do próprio histórico.</summary>
    public static long ExpectedWakeMs(WorldState world, Npc npc, PlanRhythm r, long day)
    {
        double learned = world.Careers?.RhythmOf(npc.Id.Value)?.WakeShiftMin ?? 0;
        return SunriseMs(world, r, day) + Min(r.AfterSunriseMin + ChronoMin(world, npc, r) + learned);
    }

    /// <summary>Onde começa o dia de quem está acordado em <paramref name="nowMs"/>: o último acordar visto (estado do livro); sem ele (o mundo nasceu com a pessoa acordada), a hora esperada de hoje, ou agora se ela ainda não chegou.</summary>
    public static long AnchorMs(WorldState world, Npc npc, long nowMs)
    {
        if (Rules(world) is not { } r) return nowMs;
        var rec = world.Careers?.RhythmOf(npc.Id.Value);
        if (rec is { Asleep: false, WokeMs: > 0 } pr && nowMs - pr.WokeMs is >= 0 and var age && age <= (long)(r.MaxCycleHours * WorldMillis.PerHour)) return pr.WokeMs;
        if (rec is { Asleep: true, PendingWokeMs: > 0 } pend && nowMs - pend.PendingWokeMs is >= 0 and var pendAge && pendAge <= (long)(r.MaxCycleHours * WorldMillis.PerHour)) return pend.PendingWokeMs; // de pé depois de um sono longo, esperando só o tempo de confirmar: o dia dela já começou nesse acordar
        if (rec is { Asleep: true, SleptMs: > 0 } && nowMs - rec.SleptMs <= (long)(r.MaxCycleHours * WorldMillis.PerHour)) return WakeTargetMs(world, npc, rec.SleptMs); // dormindo, ou de pé numa ida ao banheiro que ainda não é o acordar do dia: o dia começa na hora esperada depois da cama (estável, não anda com o relógio)
        return Math.Min(ExpectedWakeMs(world, npc, r, nowMs / DayMs(world)), nowMs);
    }

    /// <summary>#289: desde quando a pessoa está de pé: o acordar do livro (<see cref="AnchorMs"/>) ou, se ela acaba de levantar do sono do dia e o livro ainda não a olhou (<see cref="Sync"/>), o fim desse sono.
    /// Sem isto o vigia que levantava às 13:45 contava, até a olhada, como de pé desde a madrugada, e a vizinha saía para a casa dele.</summary>
    internal static long UpSinceMs(WorldState world, Npc npc, long nowMs)
    {
        long anchor = AnchorMs(world, npc, nowMs);
        if (Rules(world) is not { } r || npc.CurrentAction == ActionType.Sleep || world.Careers?.RhythmOf(npc.Id.Value) is not { Asleep: true, PendingWokeMs: 0, SleptMs: > 0 } rec) return anchor;
        long up = Math.Min(npc.SleepNeed.MsOfLastEvent, nowMs);
        return up - rec.SleptMs >= Min(r.MinSleepHours * 60) ? Math.Max(anchor, up) : anchor;
    }

    /// <summary>O instante em que a pessoa que dorme (ou acabou de descansar) em <paramref name="atMs"/> costuma levantar: a hora esperada mais próxima depois de meio dia antes dela. Se já passou, levanta já. Substitui o fim do bloco de sono da rotina.</summary>
    public static long WakeTargetMs(WorldState world, Npc npc, long atMs)
    {
        if (Rules(world) is not { } r) return 0;
        long day = atMs / DayMs(world);
        for (long d = day - 1; d <= day + 1; d++)
        {
            long t = ExpectedWakeMs(world, npc, r, d);
            if (t > atMs - DayMs(world) / 2) return t; // a hora esperada mais próxima depois de meio dia antes dela
        }

        return 0;
    }

    // ---------------------------------------------------------------- hora de deitar

    /// <summary>A rampa de um costume em <paramref name="ms"/>: 0 longe, sobe até 1 na hora dele (<paramref name="hour"/>) em <paramref name="spanMin"/> minutos e fica 1 por um quarto do dia depois.</summary>
    internal static double Ramp(WorldState world, long ms, double hour, double spanMin)
    {
        double minuteOfDay = ms % DayMs(world) / 60_000.0, perDay = world.Calendar.HoursPerDay * 60.0;
        double diff = minuteOfDay - hour * 60.0;
        diff -= Math.Floor(diff / perDay + 0.5) * perDay; // [-meio dia, meio dia)
        if (diff < -spanMin || diff > perDay / 4) return 0; // fica 1 por um quarto do dia depois da hora do costume
        return diff >= 0 ? 1 : (diff + spanMin) / spanMin;
    }

    private static double RestedLevel(WorldState world, Npc npc) => ObjectUse.RestedLevel(world, npc);

    /// <summary>O nível de sono abaixo do qual a pessoa vai à cama agora: a base do dado, mais o escuro (luz do motor), o cronotipo, o cônjuge que já dorme, a hora que ela costuma deitar (aprendida) e o costume social; 100 se deitando agora não descansaria
    /// antes do próximo compromisso (conta fechada: o que falta recuperar a taxa que a cama dá). Tudo pressão que soma, nenhuma hora que proíbe.</summary>
    public static double BedLine(WorldState world, Npc npc, long ms, PlanRhythm r, double sleep)
    {
        var b = r.Bed;
        double line = b.Line;
        if (HomeTending.IsDarkAt(world, ms)) line += b.DarkPts;
        if (r.ChronoSpreadMin > 0) line -= b.ChronoPts * ChronoMin(world, npc, r) / r.ChronoSpreadMin;
        if (npc.Spouse is { } sp && world.FindNpc(sp) is { IsAlive: true } mate && mate.Household == npc.Household && mate.CurrentAction == ActionType.Sleep) line += b.SpousePts;
        if (world.Careers?.RhythmOf(npc.Id.Value) is { BedKnown: true } pr && b.HabitPts > 0) line += b.HabitPts * Ramp(world, ms, pr.BedMin / 60.0, b.HabitRampMin);
        if (b.CustomPts > 0) line += b.CustomPts * Ramp(world, ms, b.Custom.Hour, b.Custom.SpanMin);
        if (b.AwakePts > 0 && npc.CurrentAction != ActionType.Sleep) line += b.AwakePts * Math.Clamp(((ms - AnchorMs(world, npc, ms)) / 60_000.0 - b.AwakeFromMin) / b.AwakeRampMin, 0, 1);
        if (b.MissedNightPts > 0 && npc.CurrentAction != ActionType.Sleep && MissedNight(world, npc, ms, r)) line += b.MissedNightPts;
        return ShiftNeedsBed(world, npc, ms, b, sleep) ? 100 : line;
    }

    /// <summary>Deitando agora, a pessoa mal descansa antes de sair para o próximo turno: a cama já é obrigação.</summary>
    internal static bool ShiftNeedsBed(WorldState world, Npc npc, long ms) =>
        Rules(world) is { } r && ShiftNeedsBed(world, npc, ms, r.Bed, HomeLife.Value(world, npc, "sleep", ms) ?? 100);

    /// <summary>#1534: quem dorme de dia: o próximo turno começa nas doze horas antes da hora de deitar de todos (<c>bed.custom.hour</c>), e a cama já é obrigação.</summary>
    internal static bool NightShiftNeedsBed(WorldState world, Npc npc, long ms) =>
        Rules(world) is { } r && HomePlan.NextCommitment(world, npc, ms) is { } next && (r.Bed.Custom.Hour * (long)WorldMillis.PerHour - next.Leave % DayMs(world) + DayMs(world)) % DayMs(world) < DayMs(world) / 2 && ShiftNeedsBed(world, npc, ms);

    private static bool ShiftNeedsBed(WorldState world, Npc npc, long ms, PlanBed b, double sleep)
    {
        if (HomePlan.NextCommitment(world, npc, ms) is not { } next) return false;
        double hoursLeft = (next.Leave - Min(b.PrepMin) - ms) / (double)WorldMillis.PerHour;
        return hoursLeft > 0 && hoursLeft <= ObjectUse.SleepHours(world, npc, RestedLevel(world, npc) - sleep) + b.NeedMarginMin / 60.0; // #288: as horas da curva da noite
    }

    /// <summary>#393: a folga (horas) até o próximo compromisso depois de uma noite inteira deitando agora: o tempo até sair (menos o preparo do dado) menos as horas que a curva da noite pede para
    /// descansar e a margem do dado (a mesma conta de <see cref="BedLine"/>); nulo sem compromisso à frente ou sem o bloco de ritmo.</summary>
    public static double? SlackHours(WorldState world, Npc npc, long ms)
    {
        if (Rules(world) is not { } r || HomePlan.NextCommitment(world, npc, ms) is not { } next) return null;
        var b = r.Bed;
        double sleep = HomeLife.Value(world, npc, "sleep", ms) ?? 100;
        return (next.Leave - Min(b.PrepMin) - ms) / (double)WorldMillis.PerHour - ObjectUse.SleepHours(world, npc, RestedLevel(world, npc) - sleep) - b.NeedMarginMin / 60.0;
    }

    /// <summary>#387: a pessoa passou acordada pelo vale do próprio relógio do corpo (<c>missedNightBeforeWakeMin</c> antes do acordar esperado dela) e já estava de pé havia <c>missedNightAwakeMin</c> nesse vale: perdeu a noite
    /// (o turno da noite, a madrugada em claro). Vale até ela dormir de verdade (o acordar do livro, <see cref="AnchorMs"/>, ignora o cochilo). Quem só madrugou (acordou pouco antes do vale) ou deitou antes dele não perdeu a noite.</summary>
    public static bool MissedNight(WorldState world, Npc npc, long ms, PlanRhythm r)
    {
        var b = r.Bed;
        long anchor = AnchorMs(world, npc, ms), day = ms / DayMs(world);
        for (long d = day; d >= day - 1; d--)
        {
            long nadir = ExpectedWakeMs(world, npc, r, d) - Min(b.MissedNightBeforeWakeMin);
            if (nadir <= ms && nadir > anchor) return nadir - anchor >= Min(b.MissedNightAwakeMin);
        }

        return false;
    }

    /// <summary>A pessoa vai (ou continua) para a cama em <paramref name="ms"/>: o sono está abaixo da linha de agora e não está cheio. O estado manda; nenhum relógio.</summary>
    public static bool WantsBed(WorldState world, Npc npc, long ms, long tiredMs = 0)
    {
        if (!Applies(world, npc) || Rules(world) is not { } r) return false;
        double sleep = HomeLife.Value(world, npc, "sleep", ms + tiredMs) ?? 100; // tiredMs: a conta de quem se cansa mais que o previsto (a folga da lavagem, #384)
        return sleep < r.Bed.NeverAbove && sleep < BedLine(world, npc, ms, r, sleep) && !CommitmentTooSoon(world, npc, ms, r);
    }

    /// <summary>#399 (AD-318): de dia (luz do motor), o próximo compromisso (a saída menos o preparo do dado) chega antes de um ciclo de sono útil (<c>bed.napCycleMin</c>): a pessoa não deita, o cochilo não caberia.
    /// No escuro a noite segue as regras dela (dormitar até a hora, a linha que vira 100). Sem o dado (0) nada muda.</summary>
    public static bool CommitmentTooSoon(WorldState world, Npc npc, long ms, PlanRhythm r) =>
        r.Bed.NapCycleMin > 0 && !HomeTending.IsDarkAt(world, ms) && HomePlan.NextCommitment(world, npc, ms) is { } next && next.Leave - Min(r.Bed.PrepMin) - ms < Min(r.Bed.NapCycleMin);

    /// <summary>Quando olhar de novo por causa da cama (<c>long.MaxValue</c>: nunca por isto): quando o sono, que só cai, chega à linha MAIS ALTA que ela pode ter (o teto das pressões); dentro da faixa possível, de <c>pollMin</c> em <c>pollMin</c>
    /// minutos; e o instante em que o compromisso próximo passa a exigir a cama já (conta fechada).</summary>
    public static long NextBedCheckMs(WorldState world, Npc npc, long nowMs, int pollMin)
    {
        if (!Applies(world, npc) || Rules(world) is not { } r || npc.CurrentAction == ActionType.Sleep) return long.MaxValue;
        double sleep = HomeLife.Value(world, npc, "sleep", nowMs) ?? 100;
        var b = r.Bed;
        double rate = npc.SleepNeed.DecayRatePerHour;
        if (rate <= 0) return long.MaxValue;
        double ceiling = Math.Min(b.NeverAbove, b.Line + b.DarkPts + Math.Abs(b.ChronoPts) + b.SpousePts + b.HabitPts + b.CustomPts + b.AwakePts + b.MissedNightPts);
        long next = sleep >= ceiling ? nowMs + Math.Max(1L, (long)Math.Ceiling((sleep - ceiling) / rate * WorldMillis.PerHour)) : nowMs + Min(pollMin);
        if (HomePlan.NextCommitment(world, npc, nowMs) is { } commit)
        {
            double rec = ObjectUse.NightRate(world, npc, sleep); // #288: a taxa da noite pela curva (aproximada pela de agora: a conta só antecipa a olhada)
            double left = (commit.Leave - Min(b.PrepMin) - nowMs) / (double)WorldMillis.PerHour - ObjectUse.SleepHours(world, npc, RestedLevel(world, npc) - sleep) - b.NeedMarginMin / 60.0;
            double x = left / (1 + rate / rec); // horas até a cama virar obrigação
            if (x > 0) next = Math.Min(next, nowMs + Math.Max(60_000L, (long)(x * WorldMillis.PerHour)));
        }

        return next;
    }

    // ---------------------------------------------------------------- o que a pessoa fez (as viradas)

    /// <summary>Anota no livro as viradas da pessoa: deitou ou acordou. O acordar real vira o começo do dia dela (as janelas dos hábitos o seguem) e ensina o ritmo (média móvel); o cônjuge de sono leve acorda quando ela levanta. O que se aprende só vale do próximo
    /// dia em diante (sem mudar o que já foi calculado hoje). Escreve só quando vira; idempotente.</summary>
    public static void Sync(WorldState world, TickContext ctx, Npc npc, long nowMs)
    {
        if (!Applies(world, npc) || Rules(world) is not { } r) return;
        bool sleeping = npc.CurrentAction == ActionType.Sleep && npc.SleepNeed.DecayRatePerHour < 0;
        var pr = world.Careers?.RhythmOf(npc.Id.Value);
        if (sleeping)
        {
            long slept = Math.Min(npc.SleepNeed.MsOfLastEvent, nowMs);
            if (pr is { Asleep: true, PendingWokeMs: > 0 } && nowMs - pr.PendingWokeMs >= Min(r.TripReturnMin) && slept - pr.PendingWokeMs >= Min(r.TripReturnMin)) CommitWake(world, npc, pr, r); // ficou de pé mais que `tripReturnMin` antes de deitar de novo: o acordar valeu, mesmo sem uma olhada entre os dois
            if (pr is { Asleep: true } && slept - pr.SleptMs < DayMs(world) * 3 / 4) { if (pr.PendingWokeMs != 0) { pr.PendingWokeMs = 0; world.CareersChanged(); } return; } // voltou à cama na mesma noite (a ida ao banheiro, o cochilo até a hora de levantar): é o mesmo sono; um sono três quartos de dia depois já é a noite seguinte
            pr = world.CareersLedger().RhythmFor(npc.Id.Value);
            pr.Asleep = true;
            pr.PendingWokeMs = 0;
            pr.SleptMs = slept;
            world.CareersChanged();
            if (npc.Spouse is { } sp && world.FindNpc(sp) is { IsAlive: true } mate && mate.Household == npc.Household && mate.CurrentAction != ActionType.Sleep && mate.ControllerId is null) LivingWorld.Simulation.Players.PlayerCommands.WakeNow(world, mate); // o cônjuge que fica acordado vê quem foi deitar: olha o próprio sono
            return;
        }

        if (pr is not { Asleep: true }) return;
        if (pr.PendingWokeMs == 0)
        {
            long up = Math.Min(npc.SleepNeed.MsOfLastEvent, nowMs);
            if (up - pr.SleptMs < Min(r.MinSleepHours * 60))
            {
                // um sono curto (o banheiro de madrugada, o cochilo da tarde) não é o acordar do dia: o dia dela segue do último acordar; sem um recente, segue "dormindo" para o livro
                if (pr.WokeMs > 0 && up - pr.WokeMs <= (long)(r.MaxCycleHours * WorldMillis.PerHour) && pr.SleptMs - pr.WokeMs < Min(r.Bed.AwakeFromMin)) { pr.Asleep = false; world.CareersChanged(); } // cochilo: deitou antes de passar o tempo de pé que pede a cama (`bed.awakeFromMin`); o banheiro de uma noite longa segue "dormindo"
                return;
            }

            pr.PendingWokeMs = up;
            world.CareersChanged();
        }

        if (nowMs - pr.PendingWokeMs < Min(r.TripReturnMin)) return; // só vale se ela fica de pé; volta à cama antes, era uma ida ao banheiro (cancelada acima, ao deitar de novo)
        CommitWake(world, npc, pr, r);
    }

    /// <summary>O acordar pendente vira o acordar do dia (de pé há <c>tripReturnMin</c>): aprende o desvio e a hora das refeições.</summary>
    private static void CommitWake(WorldState world, Npc npc, LivingWorld.Simulation.Careers.PersonRhythm pr, PlanRhythm r)
    {
        long woke = pr.PendingWokeMs;
        pr.PendingWokeMs = 0;
        pr.Asleep = false;
        pr.WokeMs = woke;
        double minute = pr.SleptMs % DayMs(world) / 60_000.0, perDay0 = world.Calendar.HoursPerDay * 60.0; // a hora de deitar só ensina quando o sono provou ser a noite (um sono longo de quem ficou de pé)
        if (!pr.BedKnown) { pr.BedMin = minute; pr.BedKnown = true; }
        else pr.BedMin = Wrap(pr.BedMin + r.LearnShare * Wrap(minute - pr.BedMin, perDay0), perDay0);
        long day = woke / DayMs(world);
        double perDayMin = world.Calendar.HoursPerDay * 60.0, baseMin = ExpectedWakeMs(world, npc, r, day) % DayMs(world) / 60_000.0 - pr.WakeShiftMin, actual = woke % DayMs(world) / 60_000.0;
        double diff = Wrap(actual - (baseMin + pr.WakeShiftMin), perDayMin); // o desvio pelo caminho curto, com o sinal certo (módulo o dia)
        if (Math.Abs(diff) <= r.MaxLearnMin) pr.WakeShiftMin = Math.Clamp(pr.WakeShiftMin + r.LearnShare * diff, -r.MaxLearnMin, r.MaxLearnMin); // um acordar longe do esperado (mais que maxLearnMin) é o turno ou um susto que o explica, não hábito: não ensina; o dia dela já parte do acordar real (AnchorMs), não do desvio
        if (pr.Meals is { } meals)
            foreach (var m in meals) m.Min = m.Pending; // o hábito aprendido ontem vale desde este acordar
        world.CareersChanged();
    }

    private static double Wrap(double minutes, double perDay) => minutes - Math.Floor(minutes / perDay + 0.5) * perDay;
}
