using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Behavior.Needs;

/// <summary>#282 (ADR-0065): a rotina de cada pessoa do mundo grande sai do estado dela, não de uma tabela global por hora. Mesma ideia do
/// ritmo do sandbox (<c>Objects.Rhythm</c>, ADR-0055), na hora cheia e sem o catálogo de necessidades da casa:
/// <list type="bullet">
/// <item>acordar: o nascer do sol do motor (<c>Weather</c>; sem tempo, o do dado) + <c>WakeAfterSunriseHours</c> + o cronotipo (traços da
/// personalidade, um sorteio fixo da pessoa, a fase da vida e o do cônjuge que mora com ela, puxando); no dia de trabalho, no máximo
/// <c>PrepHours</c> antes do turno (a ida sai antes pela conta de deslocamento de sempre); na folga, <c>RestDayLaterHours</c> mais tarde;</item>
/// <item>trabalho: o turno do LUGAR (<c>Rhythm.Shifts</c> pelo tipo do local do empregador; sem empregador, o do ofício), que o cronotipo
/// adianta ou atrasa dentro da folga do lugar; nos dias de folga do lugar, nada;</item>
/// <item>cama: as horas de sono da fase da vida antes do próximo acordar, ou mais cedo na noite longa (<c>BedAfterSunsetHours</c> depois do
/// pôr do sol, sem dormir mais que <c>MaxExtraSleepHours</c> a mais); com o sono abaixo de <c>TiredBelow</c>, até
/// <c>TiredPullHours</c> mais cedo;</item>
/// <item>companhia: as horas antes de deitar (mais para o extrovertido); na folga, desde <c>RestDaySocialAfterWakeHours</c> depois de acordar.</item>
/// </list>
/// Tudo conta pura do estado canônico e do dado (o sorteio é por pessoa, sem stream guardado). A memória de um plano vale só para a
/// mesma chave completa (pessoa, hora, empregador, cônjuge, ofício, fase, sono, luz do dia), então não muda o resultado.</summary>
internal static class PersonalRhythm
{
    private const int Days = 4; // dia anterior, o de agora e dois à frente: cobre "horas até mudar" de um dia inteiro

    private sealed class Plan
    {
        public WorldState? World;
        public long Npc, Now, BaseDay, Employer, Spouse;
        public int Profession, Sleep, Daylight;
        public LifeStage Stage;
        public long SleepStart, PullMax;
        public bool Asleep;
        public ActionType Default;
        public readonly long[] Wake = new long[Days + 1];
        public readonly long[] Bed = new long[Days];
        public readonly long[] BedUnpulled = new long[Days];
        public readonly long[] WorkStart = new long[Days];
        public readonly long[] WorkEnd = new long[Days];
        public readonly long[] SocialStart = new long[Days];
        public readonly long[] SocialEnd = new long[Days];
    }

    [ThreadStatic] private static Plan? _memo;

    /// <summary>A ação de rotina da pessoa na hora absoluta <paramref name="absHour"/>.</summary>
    public static ActionType At(WorldState world, Npc npc, LivingRhythmRules r, ProfessionType? profession, LifeStage stage, long absHour) =>
        Classify(PlanOf(world, npc, r, profession, stage, absHour), absHour);

    /// <summary>Horas até a ação de rotina mudar (1..horas do dia).</summary>
    public static int HoursUntilChange(WorldState world, Npc npc, LivingRhythmRules r, ProfessionType? profession, LifeStage stage, long absHour)
    {
        int hpd = world.Calendar.HoursPerDay;
        var plan = PlanOf(world, npc, r, profession, stage, absHour);
        var now = Classify(plan, absHour);
        for (int ahead = 1; ahead < hpd; ahead++)
            if (Classify(plan, absHour + ahead) != now) return ahead;
        return hpd;
    }

    /// <summary>Horas até a pessoa deitar pela rotina dela (0 se já é hora); a saída de casa no tempo livre pesa a volta perto disto.</summary>
    public static long HoursToBed(WorldState world, Npc npc, LivingRhythmRules r, LifeStage stage, long absHour)
    {
        var profession = npc.Profession == ProfessionType.None ? (ProfessionType?)null : npc.Profession;
        var plan = PlanOf(world, npc, r, profession, stage, absHour);
        int d = DayIndexOf(plan, absHour);
        return d < 0 ? 0 : Math.Max(0, plan.Bed[d] - absHour);
    }

    /// <summary>É escuro na hora <paramref name="absHour"/> pela luz do motor (o dia de hoje); sem o tempo, pelo nascer e pôr do dado.</summary>
    public static bool IsDark(WorldState world, LivingRhythmRules r, long absHour)
    {
        int hpd = world.Calendar.HoursPerDay;
        double hour = absHour % hpd * 24.0 / hpd;
        if (world.Weather is { Day: >= 0 } ledger)
        {
            double half = ledger.DaylightMinutes / 120.0;
            return hour < 12 - half || hour >= 12 + half;
        }
        return hour < r.FallbackSunriseHour || hour >= r.FallbackSunsetHour;
    }

    private static int DayIndexOf(Plan plan, long absHour)
    {
        for (int i = 0; i < Days; i++)
            if (absHour >= plan.Wake[i] && absHour < plan.Wake[i + 1]) return i;
        return -1;
    }

    private static ActionType Classify(Plan plan, long h)
    {
        int d = DayIndexOf(plan, h);
        if (d < 0) return plan.Default;
        // quem já deitou na faixa da cama puxada pelo cansaço segue dormindo até o acordar (o sono que sobe não a levanta de volta)
        if (h >= plan.Bed[d] || plan.Asleep && h >= plan.SleepStart && plan.SleepStart >= plan.BedUnpulled[d] - plan.PullMax) return ActionType.Sleep;
        if (h >= plan.WorkStart[d] && h < plan.WorkEnd[d]) return ActionType.Work;
        if (h >= plan.SocialStart[d] && h < plan.SocialEnd[d]) return ActionType.Socialize;
        return plan.Default;
    }

    private static Plan PlanOf(WorldState world, Npc npc, LivingRhythmRules r, ProfessionType? profession, LifeStage stage, long absHour)
    {
        int hpd = world.Calendar.HoursPerDay;
        long now = world.CurrentDate.TotalHours;
        long baseDay = Math.DivRem(absHour, hpd, out long rem) - (rem < 0 ? 1 : 0);
        long employer = npc.Employer?.Value ?? -1;
        long spouse = npc.Spouse is { } sp && world.FindNpc(sp) is { IsAlive: true } mate && mate.Household == npc.Household ? sp.Value : -1;
        int sleep = npc.SleepAt(now);
        int daylight = world.Weather is { Day: >= 0 } w ? w.DaylightMinutes : -1;
        bool asleep = npc.CurrentAction == ActionType.Sleep;
        long sleepStart = asleep ? npc.ActionStartedAtTick : 0;
        var memo = _memo;
        if (memo is not null && ReferenceEquals(memo.World, world) && memo.Npc == npc.Id.Value && memo.Now == now && memo.BaseDay == baseDay
            && memo.Employer == employer && memo.Spouse == spouse && memo.Profession == (profession?.Id ?? -1) && memo.Stage == stage
            && memo.Sleep == sleep && memo.Daylight == daylight && memo.Asleep == asleep && memo.SleepStart == sleepStart)
            return memo;

        var plan = memo ?? new Plan();
        plan.World = world; plan.Npc = npc.Id.Value; plan.Now = now; plan.BaseDay = baseDay; plan.Employer = employer; plan.Spouse = spouse;
        plan.Profession = profession?.Id ?? -1; plan.Stage = stage; plan.Sleep = sleep; plan.Daylight = daylight; plan.Asleep = asleep;
        plan.SleepStart = sleepStart; plan.Default = world.ActionCatalog.DefaultAction; plan.PullMax = Round(r.TiredPullHours);
        Fill(world, npc, r, profession, stage, plan, spouse);
        _memo = plan;
        return plan;
    }

    private static void Fill(WorldState world, Npc npc, LivingRhythmRules r, ProfessionType? profession, LifeStage stage, Plan plan, long spouseId)
    {
        int hpd = world.Calendar.HoursPerDay;
        var stageRule = r.StageOf(stage);
        double chrono = Chrono(world, npc, r, stage);
        if (spouseId >= 0 && r.SpouseShare > 0 && world.FindNpc(new NpcId(spouseId)) is { } mate)
            chrono += r.SpouseShare * (Chrono(world, mate, r, world.LifeStageRules.LifeStageOf(mate.AgeYears(world.CurrentDate))) - chrono);
        var shift = stage == LifeStage.Adult ? ShiftOf(world, npc, r, profession) : null;
        double sunrise = Sunrise(world, r), sunset = Sunset(world, r);
        double sleepHours = stageRule?.SleepHours ?? 8;
        double pull = r.TiredPullHours > 0 && r.TiredBelow > 0 && plan.Sleep < r.TiredBelow
            ? r.TiredPullHours * (r.TiredBelow - plan.Sleep) / r.TiredBelow : 0;
        double social = Math.Max(0, r.SocialHours + r.SocialExtroversionHours * (npc.Personality.Extroversion - 50) / 50.0);
        long first = plan.BaseDay - 1;

        Span<bool> works = stackalloc bool[Days + 1];
        for (int i = 0; i <= Days; i++)
        {
            long day = first + i;
            bool restDay = shift is not null && shift.RestWeekdays.Contains(world.Calendar.WeekdayOf(day)); // AD-293: o dia da semana é do calendário
            works[i] = shift is not null && !restDay;
            double wake = sunrise + r.WakeAfterSunriseHours + chrono + (restDay ? r.RestDayLaterHours : 0);
            if (works[i])
            {
                double start = ShiftStart(shift!, sunrise, chrono);
                wake = Math.Min(wake, start - r.PrepHours);
                if (i < Days)
                {
                    plan.WorkStart[i] = day * hpd + Round(start);
                    plan.WorkEnd[i] = plan.WorkStart[i] + shift!.Hours;
                }
            }
            else if (i < Days) plan.WorkStart[i] = plan.WorkEnd[i] = long.MinValue;
            plan.Wake[i] = day * hpd + Round(wake);
        }

        for (int i = 0; i < Days; i++)
        {
            long day = first + i;
            long earliest = Math.Max(plan.Wake[i] + hpd / 6, works[i] ? plan.WorkEnd[i] : long.MinValue);
            long natural = plan.Wake[i + 1] - Round(sleepHours);
            if (r.BedAfterSunsetHours > 0) // a noite longa chama cedo, sem passar de MaxExtraSleepHours a mais
                natural = Math.Max(plan.Wake[i + 1] - Round(sleepHours + r.MaxExtraSleepHours), Math.Min(natural, day * hpd + Round(sunset + r.BedAfterSunsetHours + chrono)));
            long unpulled = Math.Max(earliest, natural);
            plan.BedUnpulled[i] = unpulled;
            plan.Bed[i] = Math.Max(earliest, unpulled - Round(pull));
            if (stage != LifeStage.Adult || social <= 0) { plan.SocialStart[i] = plan.SocialEnd[i] = long.MinValue; continue; }
            long end = plan.Bed[i] - Round(r.SocialBeforeBedHours);
            long start = end - Round(social);
            bool restDay = shift is not null && !works[i];
            if (restDay && r.RestDaySocialAfterWakeHours > 0) start = Math.Min(start, plan.Wake[i] + Round(r.RestDaySocialAfterWakeHours));
            if (works[i]) start = Math.Max(start, plan.WorkEnd[i]);
            plan.SocialStart[i] = start;
            plan.SocialEnd[i] = Math.Max(start, end);
        }
    }

    /// <summary>O turno de quem trabalha: o do tipo de local do empregador; sem empregador, o do ofício; sem ofício com turno, o do diarista
    /// (<c>DayLabour</c>), se o dado tem.</summary>
    private static RhythmShift? ShiftOf(WorldState world, Npc npc, LivingRhythmRules r, ProfessionType? profession)
    {
        if (npc.Employer is { } e && world.FindWorkplace(e) is { } workplace)
        {
            for (int i = 0; i < r.Shifts.Count; i++) if (r.Shifts[i].LocationTypeId == workplace.LocationType.Id) return r.Shifts[i];
            return r.DayLabour;
        }
        if (profession is { } p) // índice, não foreach: a interface encaixotaria o enumerador a cada plano
            for (int i = 0; i < r.Shifts.Count; i++) if (r.Shifts[i].ProfessionId == p.Id) return r.Shifts[i];
        return r.DayLabour;
    }

    private static double ShiftStart(RhythmShift shift, double sunrise, double chrono) =>
        (shift.FromSunrise ? sunrise + shift.StartHour : shift.StartHour) + Math.Clamp(chrono, -shift.FlexHours, shift.FlexHours);

    /// <summary>O cronotipo da pessoa em horas (positivo: mais tarde): o peso de cada traço (dado), um sorteio fixo da pessoa e a fase da vida.</summary>
    private static double Chrono(WorldState world, Npc npc, LivingRhythmRules r, LifeStage stage)
    {
        var stageRule = r.StageOf(stage);
        double total = 0;
        foreach (var (trait, weight) in TraitsOf(r))
            total += weight * (LivingWorld.Simulation.Objects.SocialInteractions.TraitOf(npc.Personality, trait) - 50) / 50.0 * r.ChronoSpreadHours;
        if (r.ChronoDrawHours > 0) total += (world.Rng.DrawFor("rhythm-chrono", npc.Id.Value) * 2 - 1) * r.ChronoDrawHours;
        return total * (stageRule?.ChronoScale ?? 1) + (stageRule?.ShiftHours ?? 0);
    }

    [ThreadStatic] private static LivingRhythmRules? _traitsRules;
    [ThreadStatic] private static KeyValuePair<string, double>[]? _traits;

    /// <summary>Os pesos de traço do dado num vetor (por thread, pela referência das regras): percorrer o dicionário pela interface
    /// encaixotaria o enumerador a cada plano. A ordem é a do dicionário, a mesma de antes.</summary>
    private static KeyValuePair<string, double>[] TraitsOf(LivingRhythmRules r)
    {
        if (!ReferenceEquals(_traitsRules, r) || _traits is null)
        {
            _traits = [.. r.ChronoTraits];
            _traitsRules = r;
        }
        return _traits;
    }

    /// <summary>O nascer do sol de hoje pela luz do motor, em horas do dia do mundo; sem o tempo, o do dado.</summary>
    private static double Sunrise(WorldState world, LivingRhythmRules r) =>
        world.Weather is { Day: >= 0 } w ? (12 - w.DaylightMinutes / 120.0) * world.Calendar.HoursPerDay / 24.0 : r.FallbackSunriseHour;

    /// <summary>O pôr do sol de hoje pela luz do motor; sem o tempo, o do dado.</summary>
    private static double Sunset(WorldState world, LivingRhythmRules r) =>
        world.Weather is { Day: >= 0 } w ? (12 + w.DaylightMinutes / 120.0) * world.Calendar.HoursPerDay / 24.0 : r.FallbackSunsetHour;

    /// <summary>Arredonda para a hora cheia mais próxima (meia hora sobe): o mundo grande anda de hora em hora.</summary>
    private static long Round(double hours) => (long)Math.Floor(hours + 0.5);
}
