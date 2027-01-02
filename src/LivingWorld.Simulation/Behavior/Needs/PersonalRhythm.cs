using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition.Aspirations;
using LivingWorld.Domain.Economy;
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
/// Tudo conta pura do estado canônico e do dado (o sorteio é por pessoa, sem stream guardado). #469 (AD-345): a memória é um plano por
/// pessoa, que vale enquanto tudo o que a conta lê é igual (dia, regras, fase, turno, personalidade, cônjuge que mora junto e a fase e a
/// personalidade dele, o sono só quando está abaixo de <c>TiredBelow</c>, a luz do dia), então não muda o resultado: o plano da pessoa
/// era refeito a cada hora em que ela acordava, igual ao da hora anterior. Só memória: fora do snapshot e do hash.</summary>
internal static class PersonalRhythm
{
    private const int Days = 4; // dia anterior, o de agora e dois à frente: cobre "horas até mudar" de um dia inteiro

    /// <summary>O plano de uma pessoa num dia. Vazio: <see cref="Owner"/> 0 (o id mais um).</summary>
    private struct Plan
    {
        public long Owner, BaseDay, Spouse, Now, Employer, SpouseRaw;
        public int Tired, Daylight, Profession, Dark, Early;
        public LazyNeed SleepNeed;
        /// <summary>#189: a casa dela e o número da luz do livro da lenha (<c>LightVersion</c>) quando <see cref="Dark"/> foi lido: enquanto os dois não mudam, a luz
        /// de hoje é a guardada, sem procurar a linha da casa a cada pergunta da decisão.</summary>
        public long Home;
        public int Light;
        public LifeStage Stage, MateStage;
        public LivingRhythmRules? Rules;
        public RhythmShift? Shift;
        public Personality? Personality, MatePersonality;
        public long SleepStart, BaseMs; // BaseMs: a meia-noite de BaseDay, de onde os minutos de Day contam
        public int PullMax;
        public bool Asleep, Fine, Reaping, Away; // Away (#204): de visita noutra cidade, fora da luz de casa; Reaping (#149): a roça dela está madura e a folga da semana não vale
        public ActionType Default;
        public bool Ordered; // #1428: o corpo a que um jogador deu uma ordem segue o turno do lugar, sem o temperamento
        public int Extra; // #148: as horas a mais no posto de quem aspira a algo
        public Invitation? Invitation; // #149: o costume a que foi chamada
        public int GatherStart, GatherEnd;
        public DayRows Day;
        public SleepBand? Band; // #978: a faixa de sono da idade dela

        /// <summary>Os minutos (cheios) da meia-noite do plano até <paramref name="atMs"/>.</summary>
        public readonly int MinuteOf(long atMs)
        {
            long ms = atMs - BaseMs;
            return (int)(ms >= 0 ? ms / MinuteMs : (ms - MinuteMs + 1) / MinuteMs);
        }

        public readonly long MsOf(int minute) => BaseMs + minute * MinuteMs;
    }

    /// <summary>#525 (custo): os instantes de um dia do plano, juntos e dentro do próprio plano: a leitura olha um dia, e sete arranjos por pessoa eram sete esperas de memória.
    /// #147: em minutos desde a meia-noite do plano (todo instante do plano é minuto cheio, <see cref="Span"/>): metade do tamanho, menos uma espera.</summary>
    private struct DayRow
    {
        public int Wake, Bed, BedUnpulled, WorkStart, WorkEnd, SocialStart, SocialEnd;
    }

    /// <summary>Nada naquele dia: antes de tudo.</summary>
    private const int Never = int.MinValue;

    /// <summary>Os <see cref="Days"/> dias do plano e o acordar do seguinte.</summary>
    [System.Runtime.CompilerServices.InlineArray(Days + 1)]
    private struct DayRows
    {
        private DayRow _first;
    }

    private const int NotTired = int.MinValue, PagePlans = 32, MaxPages = 1 << 11;

    /// <summary>#525 (custo): os planos do mundo da vez, em páginas na ordem do id. A hora visita as pessoas nessa ordem: planos vizinhos na
    /// memória chegam antes de serem pedidos, e um objeto solto por pessoa atrás de um dicionário era a maior parte da diferença entre
    /// 5 e 10 mil pessoas.</summary>
    private sealed class Memo
    {
        public object? WorldKey;
        /// <summary>#189: o livro da lenha de que veio a luz guardada; trocado (regra ligada ou desligada no meio), nada do que se guardou vale.</summary>
        public LivingWorld.Simulation.Hearth.HearthLedger? Hearth;
        public Plan[]?[] Pages = new Plan[]?[64];
        public int Used;
        private readonly Stack<Plan[]> _spare = new();

        /// <summary>Esvazia; as páginas voltam ao estoque.</summary>
        public void Reset(WorldState world)
        {
            foreach (var page in Pages)
            {
                if (page is null) continue;
                Array.Clear(page);
                if (_spare.Count < 128) _spare.Push(page);
            }
            Array.Clear(Pages);
            (WorldKey, Hearth, Used) = (world.CacheKey, world.Hearth, 0);
            _reapHour = long.MinValue;
        }

        private long _reapHour = long.MinValue;
        private bool _reapMonth;
        private AgricultureRules? _reapRules;

        /// <summary>O mês é de ceifa (<c>SocialDays.Reaping</c>): uma conta por hora do mundo, e não uma por pergunta. Fora dele ninguém ceifa.</summary>
        public bool ReapMonth(WorldState world, long now)
        {
            if (_reapHour == now && ReferenceEquals(_reapRules, world.AgricultureRules)) return _reapMonth;
            (_reapHour, _reapRules, _reapMonth) = (now, world.AgricultureRules, SocialDays.ReapMonth(world));
            return _reapMonth;
        }

        public Plan[] Page(int at)
        {
            if (at >= Pages.Length) Array.Resize(ref Pages, Math.Max(at + 1, Pages.Length * 2));
            if (Pages[at] is { } known) return known;
            Used++;
            return Pages[at] = _spare.Count > 0 ? _spare.Pop() : new Plan[PagePlans];
        }
    }

    // por thread (cada mundo roda numa): outro mundo na mesma thread esvazia
    [ThreadStatic] private static Memo? _memo;

    /// <summary>Só para o teste de equivalência: refaz o plano a cada pergunta nova (como antes da memória por pessoa).</summary>
    [ThreadStatic] internal static bool MemoOff;

    private const long H = WorldMillis.PerHour, MinuteMs = 60 * WorldMillis.PerSecond;
    private const int MinutesPerHour = 60;

    /// <summary>A ação de rotina da pessoa na hora absoluta <paramref name="absHour"/> (a hora cheia).</summary>
    public static ActionType At(WorldState world, Npc npc, LivingRhythmRules r, ProfessionType? profession, LifeStage stage, long absHour) =>
        Classify(PlanOf(world, npc, r, profession, stage, absHour), absHour * H);

    /// <summary>#594 (AD-403): a ação de rotina no instante <paramref name="atMs"/>. No passo fino o plano tem minutos (o turno que o
    /// cronotipo põe às 7h23 começa às 7h23, não às 7 h); de hora em hora é a de <see cref="At"/>.</summary>
    public static ActionType AtMs(WorldState world, Npc npc, LivingRhythmRules r, ProfessionType? profession, LifeStage stage, long atMs) =>
        Classify(PlanOf(world, npc, r, profession, stage, FloorHour(atMs)), atMs);

    /// <summary>#594 (AD-403): o primeiro instante depois de <paramref name="atMs"/> em que a rotina muda e a ação dali; nada muda num
    /// dia: <c>long.MaxValue</c> e a ação de agora.</summary>
    public static (long AtMs, ActionType Next) NextChangeMs(WorldState world, Npc npc, LivingRhythmRules r, ProfessionType? profession, LifeStage stage, long atMs)
    {
        long hour = FloorHour(atMs);
        ref var plan = ref PlanOf(world, npc, r, profession, stage, hour);
        var now = Classify(plan, atMs);
        long best = long.MaxValue;
        for (int i = 0; i < Days; i++)
        {
            Edge(plan, plan.Day[i].Wake, atMs, now, ref best);
            Edge(plan, plan.Day[i].Bed, atMs, now, ref best);
            Edge(plan, plan.Day[i].WorkStart, atMs, now, ref best);
            Edge(plan, plan.Day[i].WorkEnd, atMs, now, ref best);
            Edge(plan, plan.Day[i].SocialStart, atMs, now, ref best);
            Edge(plan, plan.Day[i].SocialEnd, atMs, now, ref best);
        }
        Edge(plan, plan.Day[Days].Wake, atMs, now, ref best);
        Edge(plan, plan.GatherStart, atMs, now, ref best);
        Edge(plan, plan.GatherEnd, atMs, now, ref best);
        // a cama puxada pelo cansaço e quem já dorme mudam a leitura sem borda própria: a hora cheia seguinte em que a leitura muda, se vem antes
        int hpd = world.Calendar.HoursPerDay;
        for (int ahead = 1; ahead <= hpd && (hour + ahead) * H < best; ahead++)
            if (Classify(plan, (hour + ahead) * H) != now) { best = (hour + ahead) * H; break; }
        if (best == long.MaxValue) return (long.MaxValue, now);
        return (best, FloorHour(best) == hour ? Classify(plan, best) : AtMs(world, npc, r, profession, stage, best));
    }

    /// <summary>#149: o turno da pessoa acompanha a luz do dia (<see cref="RhythmSeason"/>).</summary>
    public static bool FollowsTheLight(WorldState world, Npc npc) => world.ActionCatalog.Rhythm is { } r && ShiftOf(world, npc, r, npc.Profession) is { Season: not null };

    /// <summary>#148/#149: quanto dura (ms) o trabalho em curso de quem fica horas a mais ou tem o turno do tamanho do dia: até o fim do turno, já com as horas a mais. Nulo: vale
    /// a duração do catálogo. Sem isto, a ação de 8 h passava do turno curto (metade da turma seguia lavrando) e acabava antes do longo (um despertar a mais, só para continuar). O costume a que a pessoa foi chamada acaba o trabalho na hora dele: o turno espera, também o de duração fixa.</summary>
    public static long? WorkMs(WorldState world, Npc npc)
    {
        if (world.ActionCatalog.Rhythm is not { } r) return null;
        bool called = npc.Invitation is not null && npc.ControlledAction is null;
        bool lasts = ExtraOf(npc) > 0 || FollowsTheLight(world, npc) || LivingWorld.Simulation.Cognition.Resolve.ShiftHours(world, npc) != 0; // #1428
        if (!called && !lasts) return null;
        var profession = npc.Profession == ProfessionType.None ? (ProfessionType?)null : npc.Profession;
        ref var plan = ref PlanOf(world, npc, r, profession, world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)), world.CurrentDate.TotalHours);
        long start = world.FineTime ? npc.ActionStartedAtMs : npc.ActionStartedAtTick * H;
        long? shift = null;
        if (lasts)
            for (int i = 0; i < Days && shift is null; i++)
                if (plan.Day[i].WorkEnd != Never && start < plan.MsOf(plan.Day[i].WorkEnd) && start >= plan.MsOf(plan.Day[i].WorkStart) - 2 * H) shift = plan.MsOf(plan.Day[i].WorkEnd) - start;
        if (!called || plan.GatherStart == Never || plan.MsOf(plan.GatherStart) - start is not (> 0 and var until)) return shift;
        long ends = shift ?? (long)world.ActionCatalog.DurationOf(ActionType.Work) * H;
        return until < ends ? until : shift;
    }

    /// <summary>#149: quanto dura (ms) o ficar à toa em curso: até a virada da rotina, se ela vem até <see cref="LivingRhythmRules.IdleJoinHours"/> depois do fim dele. Quem está
    /// à toa e em uma hora entra no turno (ou na conversa, ou na cama) não decide outra coisa só para essa hora. Nulo: a duração do catálogo.</summary>
    public static long? IdleMs(WorldState world, Npc npc, long baseMs)
    {
        if (world.ActionCatalog.Rhythm is not { IdleJoinHours: > 0 and var join } r) return null;
        var profession = npc.Profession == ProfessionType.None ? (ProfessionType?)null : npc.Profession;
        ref var plan = ref PlanOf(world, npc, r, profession, world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)), world.CurrentDate.TotalHours);
        long end = (world.FineTime ? npc.ActionStartedAtMs : npc.ActionStartedAtTick * H) + baseMs;
        if (Classify(plan, end) != ActionType.Idle) return null;
        long best = long.MaxValue;
        for (int i = 0; i < Days; i++)
        {
            best = NextAfter(end, plan.MsOf(plan.Day[i].WorkStart), best);
            best = NextAfter(end, plan.MsOf(plan.Day[i].SocialStart), best);
            best = NextAfter(end, plan.MsOf(plan.Day[i].Bed), best);
        }
        return best <= end + join * H ? best - end + baseMs : null;

        static long NextAfter(long from, long edge, long best) => edge > from && edge < best ? edge : best;
    }

    private static void Edge(in Plan plan, int minute, long atMs, ActionType now, ref long best)
    {
        long edge = plan.MsOf(minute);
        if (edge <= atMs || edge >= best) return;
        if (Classify(plan, edge) != now) best = edge;
    }

    private static long FloorHour(long ms) => ms >= 0 ? ms / H : (ms - H + 1) / H;

    /// <summary>Horas até a ação de rotina mudar (1..horas do dia).</summary>
    public static int HoursUntilChange(WorldState world, Npc npc, LivingRhythmRules r, ProfessionType? profession, LifeStage stage, long absHour) =>
        NextChange(world, npc, r, profession, stage, absHour).Hours;

    /// <summary>#167 (custo): horas até a rotina mudar (1..horas do dia) e a ação dali. A ação só muda numa borda do plano: vai de borda em borda, na hora cheia de cada uma,
    /// em vez de perguntar por todas as horas do dia. O plano cobre o dia seguinte inteiro: a ação dali sai dele, sem outro plano.</summary>
    public static (int Hours, ActionType Next) NextChange(WorldState world, Npc npc, LivingRhythmRules r, ProfessionType? profession, LifeStage stage, long absHour)
    {
        int hpd = world.Calendar.HoursPerDay;
        ref var plan = ref PlanOf(world, npc, r, profession, stage, absHour);
        long from = absHour * H;
        int m = plan.MinuteOf(from);
        var now = Classify(plan, from);
        for (int ahead = 0; ;)
        {
            int edge = NextEdge(plan, m + ahead * MinutesPerHour);
            int next = edge == int.MaxValue ? hpd : Math.Max(ahead + 1, (edge - m + MinutesPerHour - 1) / MinutesPerHour);
            if (next >= hpd) return (hpd, Classify(plan, from + hpd * H));
            ahead = next;
            if (Classify(plan, from + ahead * H) is var then && then != now) return (ahead, then);
        }
    }

    /// <summary>A primeira borda do plano depois do minuto <paramref name="m"/>, no dia da pessoa em que ele cai: entre duas bordas a ação é a mesma.</summary>
    private static int NextEdge(in Plan plan, int m)
    {
        int d = DayIndexOf(plan, m), best = int.MaxValue;
        if (d < 0) return m + 1; // fora dos dias do plano: hora a hora
        ref readonly var day = ref plan.Day[d];
        After(plan.Day[d + 1].Wake); After(day.Bed); After(day.WorkStart); After(day.WorkEnd); After(day.SocialStart); After(day.SocialEnd);
        After(plan.GatherStart); After(plan.GatherEnd);
        return best;

        void After(int edge) { if (edge > m && edge < best) best = edge; }
    }

    /// <summary>#167 (custo): o plano da pessoa lido uma vez para várias horas da mesma decisão, da hora dada até um dia à frente (o plano cobre o dia seguinte inteiro). Se o lugar
    /// dele na memória foi para outro plano no meio, ou a hora é mais longe, pergunta de novo: a resposta é sempre a de <see cref="At"/>.</summary>
    internal readonly ref struct Reading
    {
        private readonly ref Plan _plan;
        private readonly WorldState _world;
        private readonly Npc _npc;
        private readonly LivingRhythmRules _rules;
        private readonly ProfessionType? _profession;
        private readonly LifeStage _stage;
        private readonly long _hour, _baseDay;

        public Reading(WorldState world, Npc npc, LivingRhythmRules rules, ProfessionType? profession, LifeStage stage, long absHour)
        {
            (_world, _npc, _rules, _profession, _stage, _hour) = (world, npc, rules, profession, stage, absHour);
            _plan = ref PlanOf(world, npc, rules, profession, stage, absHour);
            _baseDay = _plan.BaseDay;
        }

        public ActionType At(long absHour) =>
            absHour >= _hour && absHour - _hour <= _world.Calendar.HoursPerDay && _plan.Owner == _npc.Id.Value + 1 && _plan.BaseDay == _baseDay && _plan.Now == _world.CurrentDate.TotalMilliseconds
                ? Classify(_plan, absHour * H) : PersonalRhythm.At(_world, _npc, _rules, _profession, _stage, absHour);
    }

    /// <summary>Horas até a pessoa deitar pela rotina dela (0 se já é hora); a saída de casa no tempo livre pesa a volta perto disto.</summary>
    public static long HoursToBed(WorldState world, Npc npc, LivingRhythmRules r, LifeStage stage, long absHour)
    {
        var profession = npc.Profession == ProfessionType.None ? (ProfessionType?)null : npc.Profession;
        ref var plan = ref PlanOf(world, npc, r, profession, stage, absHour);
        int d = DayIndexOf(plan, plan.MinuteOf(absHour * H));
        return d < 0 ? 0 : Math.Max(0, (plan.MsOf(plan.Day[d].Bed) - absHour * H) / H);
    }

    /// <summary>#594: o tempo (ms) até a pessoa deitar pela rotina dela, no instante <paramref name="atMs"/> (0 se já é hora).</summary>
    public static long MsToBed(WorldState world, Npc npc, LivingRhythmRules r, LifeStage stage, long atMs)
    {
        var profession = npc.Profession == ProfessionType.None ? (ProfessionType?)null : npc.Profession;
        ref var plan = ref PlanOf(world, npc, r, profession, stage, FloorHour(atMs));
        int d = DayIndexOf(plan, plan.MinuteOf(atMs));
        return d < 0 ? 0 : Math.Max(0, plan.MsOf(plan.Day[d].Bed) - atMs);
    }

    /// <summary>É escuro na hora <paramref name="absHour"/> pela luz do motor (o dia de hoje); sem o tempo, pelo nascer e pôr do dado.</summary>
    public static bool IsDark(WorldState world, LivingRhythmRules r, long absHour) => IsDarkAt(world, r, absHour % world.Calendar.HoursPerDay * 24.0 / world.Calendar.HoursPerDay);

    /// <summary>#594: é escuro no instante <paramref name="atMs"/> (a hora do dia com os minutos: o sol nasce às 8h15, não às 9 h).</summary>
    public static bool IsDarkMs(WorldState world, LivingRhythmRules r, long atMs)
    {
        int hpd = world.Calendar.HoursPerDay;
        long dayMs = hpd * H;
        long into = ((atMs % dayMs) + dayMs) % dayMs;
        return IsDarkAt(world, r, into / (double)H * 24.0 / hpd);
    }

    /// <summary>#594: o instante (ms) em que clareia no dia de <paramref name="atMs"/> (a mesma luz de <see cref="IsDarkMs"/>).</summary>
    public static long LightFromMs(WorldState world, LivingRhythmRules r, long atMs)
    {
        int hpd = world.Calendar.HoursPerDay;
        long dayMs = hpd * H;
        long dayStart = atMs - (((atMs % dayMs) + dayMs) % dayMs);
        double sunrise = world.Weather is { Day: >= 0 } ledger ? 12 - ledger.DaylightMinutes / 120.0 : r.FallbackSunriseHour; // horas de 24 no dia
        return dayStart + (long)Math.Ceiling(sunrise / 24.0 * dayMs);
    }

    /// <summary>Há sol agora (a luz do dia de hoje; sem tempo no mundo, as horas do ritmo).</summary>
    internal static bool IsDaylight(WorldState world) =>
        world.ActionCatalog.Rhythm is not { } r || !IsDarkAt(world, r, world.CurrentDate.Hour * 24.0 / world.Calendar.HoursPerDay);

    private static bool IsDarkAt(WorldState world, LivingRhythmRules r, double hour)
    {
        if (world.Weather is { Day: >= 0 } ledger)
        {
            double half = ledger.DaylightMinutes / 120.0;
            return hour < 12 - half || hour >= 12 + half;
        }
        return hour < r.FallbackSunriseHour || hour >= r.FallbackSunsetHour;
    }

    private static int DayIndexOf(in Plan plan, int minute)
    {
        for (int i = 0; i < Days; i++)
            if (minute >= plan.Day[i].Wake && minute < plan.Day[i + 1].Wake) return i;
        return -1;
    }

    /// <summary>A ação do plano no instante <paramref name="atMs"/> (de hora em hora todo instante do plano cai na hora cheia).</summary>
    private static ActionType Classify(in Plan plan, long atMs)
    {
        int m = plan.MinuteOf(atMs);
        int d = DayIndexOf(plan, m);
        if (d < 0) return plan.Default;
        ref readonly var day = ref plan.Day[d];
        // quem já deitou na faixa da cama puxada pelo cansaço segue dormindo até o acordar (o sono que sobe não a levanta de volta)
        if (m >= day.Bed || plan.Asleep && atMs >= plan.SleepStart && plan.SleepStart >= plan.MsOf(day.BedUnpulled - plan.PullMax)) return ActionType.Sleep;
        if (m >= plan.GatherStart && m < plan.GatherEnd) return ActionType.Socialize; // #149: o casamento, o velório, o batizado
        if (m >= day.WorkStart && m < day.WorkEnd) return ActionType.Work;
        if (m >= day.SocialStart && m < day.SocialEnd) return ActionType.Socialize;
        return plan.Default;
    }

    /// <summary>#167 (custo): a pessoa <paramref name="npc"/> decide daqui a pouco: o plano dela de <paramref name="day"/> vem vindo da memória. Não o lê nem o cria.</summary>
    internal static void Expect(WorldState world, NpcId npc, long day)
    {
        if (_memo is not { } memo || !ReferenceEquals(memo.WorldKey, world.CacheKey)) return;
        long slot = npc.Value * 2 + (day & 1), page = slot / PagePlans;
        if (page < memo.Pages.Length && memo.Pages[page] is { } plans) MemoryHint.Fetch(ref plans[slot % PagePlans]);
    }

    private static ref Plan PlanOf(WorldState world, Npc npc, LivingRhythmRules r, ProfessionType? profession, LifeStage stage, long absHour)
    {
        int hpd = world.Calendar.HoursPerDay;
        long now = world.CurrentDate.TotalHours;
        long baseDay = Math.DivRem(absHour, hpd, out long rem) - (rem < 0 ? 1 : 0);
        long employer = npc.Employer?.Value ?? -1;
        long spouseRaw = npc.Spouse?.Value ?? -1;
        int daylight = world.Weather is { Day: >= 0 } w ? w.DaylightMinutes : -1;
        bool asleep = npc.CurrentAction == ActionType.Sleep;
        bool fine = world.FineTime; // #594: no passo fino o plano tem minutos; de hora em hora, horas cheias (os bytes de antes)
        long sleepStart = asleep ? (fine ? npc.ActionStartedAtMs : npc.ActionStartedAtTick * H) : 0;
        long id = npc.Id.Value;
        int job = profession?.Id ?? -1;
        long home = npc.Household?.Value ?? -1;
        int extra = ExtraOf(npc); // #148
        bool ordered = npc.ControlledAction is not null; // #1428
        long atMs = world.CurrentDate.TotalMilliseconds; // #1143: a chave é o instante: no passo fino a pessoa muda (um luto, um emprego) sem a hora virar
        // a mesma pessoa no mesmo instante (várias perguntas seguidas por decisão): a chave de sempre, lida do que a pessoa guarda (o cônjuge
        // achado nesta hora e a necessidade de sono como está), sem a tabela de pessoas nem a conta do sono
        int early = LivingWorld.Simulation.Cities.Streets.SiteWork.EarlyOf(world, npc); // #205: quem vai cortar na mata sai antes
        // #147 (custo): direto no lugar do plano dela para o dia pedido, não só no último pedido: a decisão alterna entre hoje e amanhã
        var memo = _memo ??= new Memo();
        if (!ReferenceEquals(memo.WorldKey, world.CacheKey) || !ReferenceEquals(memo.Hearth, world.Hearth)) memo.Reset(world);
        bool reaping = memo.ReapMonth(world, now) && SocialDays.Reaping(world, npc);
        int light = memo.Hearth?.LightVersion ?? 0;
        // #204, #1338: a luz é a de onde ela dorme; de visita noutra cidade, a de casa não vale (LivingWorld.Simulation.Hearth.HearthNow.FeltHouse)
        bool away = memo.Hearth is not null && LivingWorld.Simulation.Cities.Visits.CityVisits.Any(world) && LivingWorld.Simulation.Cities.Visits.CityVisits.There(world, npc);
        long slot = id * 2 + (baseDay & 1); // dois planos por pessoa (dia par e ímpar): um não desfaz o outro
        int pageAt = checked((int)(slot / PagePlans)), planAt = (int)(slot % PagePlans);
        if ((uint)pageAt < (uint)memo.Pages.Length && memo.Pages[pageAt] is { } seen)
        {
            ref var last = ref seen[planAt];
            if (last.Owner == id + 1 && last.Now == atMs && last.BaseDay == baseDay
                && last.Employer == employer && last.SpouseRaw == spouseRaw && last.Profession == job && last.Stage == stage
                && last.Early == early && last.Daylight == daylight && last.Home == home && last.Light == light && last.Away == away && last.Asleep == asleep && last.SleepStart == sleepStart && last.Fine == fine && ReferenceEquals(last.Rules, r)
                && last.Extra == extra && last.Ordered == ordered && last.Reaping == reaping && ReferenceEquals(last.Invitation, npc.Invitation)
                && last.SleepNeed.Equals(npc.SleepNeed)
                && last.Spouse == (npc.Spouse is { } partner && world.FindNpc(partner) is { IsAlive: true } same && same.Household == npc.Household ? spouseRaw : -1))
                return ref last;
        }

        var mateRef = npc.Spouse is { } sp ? world.FindNpc(sp) : null;
        var mate = mateRef is { IsAlive: true } && mateRef.Household == npc.Household ? mateRef : null;
        long spouse = mate?.Id.Value ?? -1;
        int sleep = npc.SleepAt(now);

        if (r.SpouseShare <= 0) mate = null; // o cônjuge só entra na conta quando puxa o cronotipo
        var mateStage = mate is null ? default : world.LifeStageRules.LifeStageOf(mate.AgeYears(world.CurrentDate));
        var shift = LivingWorld.Simulation.Population.Family.HouseholdCare.HasShift(world, npc, stage) ? ShiftOf(world, npc, r, profession) : null;
        int tired = r.TiredPullHours > 0 && r.TiredBelow > 0 && sleep < r.TiredBelow ? sleep : NotTired; // acima da linha o sono não entra na conta
        if (memo.Used >= MaxPages) memo.Reset(world);
        ref var plan = ref memo.Page(pageAt)[planAt];
        // #189: sem candeia nem fogo a noite acaba mais cedo
        int dark = !MemoOff && plan.Owner == id + 1 && plan.Home == home && plan.Light == light && plan.Away == away ? plan.Dark : LivingWorld.Simulation.Hearth.HearthNow.Darkness(world, npc);
        // o que só a leitura usa (quem já dormia segue dormindo; a ação padrão) e a chave da hora acompanham sem refazer o plano
        plan.Asleep = asleep; plan.SleepStart = sleepStart; plan.Default = world.ActionCatalog.DefaultAction;
        plan.Now = atMs; plan.Employer = employer; plan.Profession = job; plan.SleepNeed = npc.SleepNeed; plan.SpouseRaw = spouseRaw; plan.Home = home; plan.Light = light; plan.Away = away;
        var band = LivingWorld.Simulation.Behavior.Decision.SelfCare.SleepOf(world, npc, stage);
        if (!MemoOff && ReferenceEquals(plan.Band, band) && plan.Owner == id + 1 && plan.BaseDay == baseDay && ReferenceEquals(plan.Rules, r) && plan.Stage == stage && ReferenceEquals(plan.Shift, shift)
            && ReferenceEquals(plan.Personality, npc.Personality) && plan.Spouse == spouse && plan.MateStage == mateStage
            && ReferenceEquals(plan.MatePersonality, mate?.Personality) && plan.Tired == tired && plan.Early == early && plan.Daylight == daylight && plan.Dark == dark && plan.Fine == fine && plan.Extra == extra && plan.Ordered == ordered && plan.Reaping == reaping
            && ReferenceEquals(plan.Invitation, npc.Invitation))
            return ref plan;

        plan.Fine = fine; plan.Extra = extra; plan.Ordered = ordered; plan.Reaping = reaping; plan.Early = early; plan.Band = band;
        plan.Owner = id + 1; plan.BaseDay = baseDay; plan.Rules = r; plan.Stage = stage; plan.Shift = shift; plan.Personality = npc.Personality;
        plan.Spouse = spouse; plan.MateStage = mateStage; plan.MatePersonality = mate?.Personality; plan.Tired = tired; plan.Daylight = daylight; plan.Dark = dark;
        plan.BaseMs = baseDay * hpd * H;
        plan.PullMax = Span(plan, r.TiredPullHours);
        plan.Invitation = npc.Invitation;
        (plan.GatherStart, plan.GatherEnd) = npc.Invitation is { } invited ? (plan.MinuteOf(invited.FromTick * H), plan.MinuteOf(invited.ToTick * H)) : (Never, Never);
        Fill(world, npc, r, stage, ref plan, mate, mateStage, shift);
        return ref plan;
    }

    private static void Fill(WorldState world, Npc npc, LivingRhythmRules r, LifeStage stage, ref Plan plan, Npc? mate, LifeStage mateStage, RhythmShift? shift)
    {
        int hpd = world.Calendar.HoursPerDay;
        var stageRule = r.StageOf(stage);
        double chrono = Chrono(world, npc, r, stage);
        if (mate is not null)
            chrono += r.SpouseShare * (Chrono(world, mate, r, mateStage) - chrono);
        double sunrise = Sunrise(world, r), sunset = Sunset(world, r);
        double sleepHours = plan.Band?.Hours ?? stageRule?.SleepHours ?? 8;
        double pull = plan.Tired != NotTired ? r.TiredPullHours * (r.TiredBelow - plan.Tired) / r.TiredBelow : 0;
        double bedAfter = r.BedAfterSunsetHours, extraSleep = r.MaxExtraSleepHours;
        if (plan.Dark > 0 && world.HearthRules is { } hearth) // #189: à luz do fogo, ou no escuro, deita-se antes e a noite na cama é mais longa
        {
            bedAfter = Math.Min(bedAfter, plan.Dark == 1 ? hearth.FirelightBedAfterSunsetHours : hearth.DarkBedAfterSunsetHours);
            extraSleep += plan.Dark == 1 ? hearth.FirelightExtraSleepHours : hearth.DarkExtraSleepHours;
        }
        double social = Math.Max(0, r.SocialHours + r.SocialExtroversionHours * (npc.Personality.Extroversion - 50) / 50.0);
        long first = plan.BaseDay - 1;
        int dayMinutes = hpd * MinutesPerHour;
        var light = r.Light?.StageOf(stage);
        double leastSleep = plan.Band?.MinHours ?? light?.MinSleepHours ?? 0;
        double lateWake = r.WakeAfterSunriseHours;
        if (light is not null) // #606: a noite que sobra além do sono faz levantar com a luz
            lateWake *= 1 - Math.Clamp((hpd - (sunset - sunrise) - sleepHours) / r.Light!.LongNightHours, 0, 1);

        Span<bool> works = stackalloc bool[Days + 1];
        for (int i = 0; i <= Days; i++)
        {
            long day = first + i;
            int midnight = (i - 1) * dayMinutes;
            bool restDay = shift is not null && (shift.RestWeekdays.Contains(world.Calendar.WeekdayOf(day)) // AD-293: o dia da semana é do calendário
                || SocialDays.Closed(r.Calendar, world.Calendar, day, npc.Culture.Id, plan.Reaping)); // #149: a folga e a festa são de todos; a ceifa não espera a folga
            works[i] = shift is not null && !restDay;
            double wake = sunrise + lateWake + chrono + (restDay ? r.RestDayLaterHours : 0);
            if (works[i])
            {
                double start = ShiftStart(shift!, sunrise, chrono);
                if (plan.Early > 0) start = Math.Max(Math.Min(start, sunrise), start - plan.Early / 60.0); // com luz, mais cedo pela ida até lá
                wake = Math.Min(wake, start - r.PrepHours);
                if (i < Days)
                {
                    plan.Day[i].WorkStart = At(plan, midnight, start);
                    plan.Day[i].WorkEnd = plan.Day[i].WorkStart + plan.Extra * MinutesPerHour // #148: as horas a mais vêm depois do turno, curto ou longo
                        + (shift!.Season is null ? shift.Hours * MinutesPerHour : Span(plan, shift.HoursIn((sunset - sunrise) * 24.0 / hpd) * hpd / 24.0)) // #149: a jornada segue a luz
                        + Span(plan, LivingWorld.Simulation.Cognition.Resolve.ShiftHours(world, npc)); // #1428: o disciplinado fica até acabar, o indisciplinado larga antes
                }
            }
            else
            {
                if (i < Days) plan.Day[i].WorkStart = plan.Day[i].WorkEnd = Never;
                if (light is not null) // #606: sem turno que chame, quem ficou de pé na noite clara dorme o mínimo antes de levantar
                    wake = Math.Max(wake, sunset + light.BedAfterSunsetHours + chrono + leastSleep - hpd);
            }
            plan.Day[i].Wake = At(plan, midnight, wake);
        }

        for (int i = 0; i < Days; i++)
        {
            int midnight = (i - 1) * dayMinutes;
            int earliest = Math.Max(plan.Day[i].Wake + hpd / 6 * MinutesPerHour, works[i] ? plan.Day[i].WorkEnd : Never);
            int natural = plan.Day[i + 1].Wake - Span(plan, sleepHours);
            if (r.BedAfterSunsetHours > 0) // a noite longa chama cedo, sem passar de MaxExtraSleepHours a mais
                natural = Math.Max(plan.Day[i + 1].Wake - Span(plan, sleepHours + extraSleep), Math.Min(natural, At(plan, midnight, sunset + bedAfter + chrono)));
            if (light is not null) // #606: a noite clara segura a cama até o pôr do sol, sem comer o mínimo de sono
                natural = Math.Max(natural, Math.Min(plan.Day[i + 1].Wake - Span(plan, leastSleep), At(plan, midnight, sunset + light.BedAfterSunsetHours + chrono)));
            int unpulled = Math.Max(earliest, natural);
            plan.Day[i].BedUnpulled = unpulled;
            int pulled = unpulled - Span(plan, pull);
            if (light is not null) pulled = Math.Max(pulled, Math.Min(unpulled, At(plan, midnight, sunset))); // #606: o cansaço não vence a claridade (o sono crítico, sim: é da decisão)
            plan.Day[i].Bed = Math.Max(earliest, pulled);
            var gathering = SocialDays.Gathering(r.Calendar, world.Calendar, first + i, npc.Culture.Id); // #149
            // cada um sai na sua hora: com todos chamados às 10 h, a folga juntava num tick só os despertares que o resto da semana espalha
            if (gathering is not null && stage == LifeStage.Elder)
            {
                plan.Day[i].SocialStart = Math.Max(plan.Day[i].Wake, At(plan, midnight, gathering.Value.From * hpd / 24.0 + chrono));
                plan.Day[i].SocialEnd = Math.Max(plan.Day[i].SocialStart, Math.Min(plan.Day[i].Bed, At(plan, midnight, gathering.Value.To * hpd / 24.0)));
                continue;
            }
            if (stage != LifeStage.Adult || social <= 0) { plan.Day[i].SocialStart = plan.Day[i].SocialEnd = Never; continue; }
            int end = plan.Day[i].Bed - Span(plan, r.SocialBeforeBedHours);
            int start = end - Span(plan, social);
            bool restDay = shift is not null && !works[i];
            if (restDay && r.RestDaySocialAfterWakeHours > 0) start = Math.Min(start, plan.Day[i].Wake + Span(plan, r.RestDaySocialAfterWakeHours));
            if (gathering is { } feast) start = Math.Min(start, At(plan, midnight, feast.From * hpd / 24.0 + chrono));
            if (works[i]) // #1428: quem larga cedo é para viver a tarde: o convívio dele começa antes também, em vez de uma hora parado em casa
                start = Math.Max(start + Math.Min(0, Span(plan, LivingWorld.Simulation.Cognition.Resolve.ShiftHours(world, npc))), plan.Day[i].WorkEnd);
            plan.Day[i].SocialStart = start;
            plan.Day[i].SocialEnd = Math.Max(start, end);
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
        if (profession is { } p)
        {
            int root = LivingWorld.Simulation.Population.Trades.TradeWork.RootOf(world, p.Id); // #96: o ofício nascido tem a jornada do de origem
            for (int i = 0; i < r.Shifts.Count; i++) // índice, não foreach: a interface encaixotaria o enumerador a cada plano
                if (r.Shifts[i].ProfessionId == p.Id || r.Shifts[i].ProfessionId == root) return r.Shifts[i];
        }
        return r.DayLabour;
    }

    /// <summary>#148: as horas a mais que ela quer ficar no posto. O corpo conduzido não fica por vontade dela: a hora é de quem conduz.</summary>
    internal static int ExtraOf(Npc npc) => npc.ControllerId is null ? npc.Aspiration?.ExtraHours ?? 0 : 0;

    /// <summary>#148: conta o que ela já ficou no posto além do turno, no trabalho em curso (no despertar que ela já teria). Quem saiu na hora, faltou ou foi chamado à festa
    /// não conta nada.</summary>
    internal static void CountStay(WorldState world, Npc npc, LifeStage stage, long nowMs)
    {
        if (ExtraOf(npc) is not (> 0 and var extra) || npc.CurrentAction != ActionType.Work || npc.Employer is not { } post || world.ActionCatalog.Rhythm is not { } r
            || world.FindWorkplace(post) is not { } place || npc.CurrentLocation != place.Location) return;
        long start = world.FineTime ? npc.ActionStartedAtMs : npc.ActionStartedAtTick * H;
        ref var plan = ref PlanOf(world, npc, r, npc.Profession == ProfessionType.None ? null : npc.Profession, stage, FloorHour(start));
        long stayed = 0;
        for (int i = 0; i < Days && stayed == 0; i++)
        {
            if (plan.Day[i].WorkEnd == Never) continue;
            long end = plan.MsOf(plan.Day[i].WorkEnd);
            // #1428: quem larga cedo só faz hora a mais depois do fim do turno do lugar; a que o disciplinado fica por gosto não se paga
            long shiftEnd = plan.MsOf(plan.Day[i].WorkEnd - Math.Min(0, Span(plan, LivingWorld.Simulation.Cognition.Resolve.ShiftHours(world, npc)))) - extra * H;
            stayed = Math.Max(0, Math.Min(nowMs, end) - Math.Max(Math.Max(start, shiftEnd), npc.Aspiration!.Stay?.UntilMs ?? 0));
        }
        if (stayed == 0) return;
        long dayMs = world.Calendar.HoursPerDay * H;
        var had = npc.Aspiration!.Stay is { } known && known.Post == post.Value ? known : new ExtraStay(post.Value, 0, 0, 0);
        npc.SetAspiration(npc.Aspiration with { Stay = new ExtraStay(post.Value, nowMs, had.UnpaidMs + stayed, had.UntilMs / dayMs == nowMs / dayMs ? had.LastMs + stayed : stayed) });
    }

    /// <summary>#148: quanto o trabalho dela de hoje rende a mais que o turno do lugar, pelo que ela ficou no último dia de trabalho (1 = o turno).</summary>
    internal static double LongerDay(WorldState world, Npc npc)
    {
        if (npc.Aspiration?.Stay is not { } stay || stay.Post != npc.Employer?.Value || world.ActionCatalog.Rhythm is not { } r
            || ShiftOf(world, npc, r, npc.Profession) is not { Hours: > 0 } shift) return 1;
        long today = world.CurrentDate.TotalHours / world.Calendar.HoursPerDay, last = today - 1;
        while (last > today - 3 && Rests(world, npc, r, shift, last)) last--; // depois da folga vale a véspera dela
        return stay.UntilMs / (world.Calendar.HoursPerDay * H) >= last ? 1 + stay.LastMs / (double)(shift.Hours * H) : 1;
    }

    /// <summary>#148: quanto a folha deste mês sobe pelas horas a mais que ela fez: a hora vale o que vale a hora do turno (1 = nenhuma).</summary>
    internal static double PaidStay(WorldState world, Npc npc)
    {
        if (npc.Aspiration?.Stay is not { UnpaidMs: > 0 } stay || stay.Post != npc.Employer?.Value || world.ActionCatalog.Rhythm is not { } r
            || ShiftOf(world, npc, r, npc.Profession) is not { Hours: > 0 } shift) return 1;
        long today = world.CurrentDate.TotalHours / world.Calendar.HoursPerDay;
        int week = world.Calendar.DaysPerWeek, works = 0;
        for (int d = 0; d < week; d++) if (!Rests(world, npc, r, shift, today - d)) works++;
        return 1 + stay.UnpaidMs / (shift.Hours * H * Math.Max(1.0, world.Calendar.DaysPerMonth * works / (double)week));
    }

    private static bool Rests(WorldState world, Npc npc, LivingRhythmRules r, RhythmShift shift, long day) =>
        shift.RestWeekdays.Contains(world.Calendar.WeekdayOf(day)) || SocialDays.Closed(r.Calendar, world.Calendar, day, npc.Culture.Id, reaping: false);

    private static double ShiftStart(RhythmShift shift, double sunrise, double chrono) =>
        (shift.FromSunrise ? sunrise + shift.StartHour : shift.StartHour) + Math.Clamp(chrono, -shift.FlexHours, shift.FlexHours);

    /// <summary>O cronotipo da pessoa em horas (positivo: mais tarde): o peso de cada traço (dado), um sorteio fixo da pessoa e a fase da vida.</summary>
    private static double Chrono(WorldState world, Npc npc, LivingRhythmRules r, LifeStage stage)
    {
        var stageRule = r.StageOf(stage);
        double total = 0;
        // #150: as horas do dado foram medidas com os traços espalhados por igual; em sino a turma toda acordaria junto. O extremo segue o mesmo
        double scale = world.NeedsRules.Psyche.PersonalityOrDefault.GapScale / 50.0;
        foreach (var (trait, weight) in TraitsOf(r))
            total += weight * Math.Clamp((LivingWorld.Simulation.Objects.SocialInteractions.TraitOf(npc.Personality, trait) - 50) * scale, -1, 1) * r.ChronoSpreadHours;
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

    /// <summary>#594 (AD-403): uma duração do plano em minutos: de hora em hora, as horas cheias mais perto (a conta de antes, bit a bit); no
    /// passo fino, o minuto mais perto. Antes o plano era sempre de horas cheias, e no tempo real todo turno, toda volta e toda saída
    /// atrás de companhia caíam na virada da hora: a vila andava nos primeiros minutos e ficava parada no resto.</summary>
    private static int Span(in Plan plan, double hours) => (int)(plan.Fine ? Math.Floor(hours * MinutesPerHour + 0.5) : Math.Floor(hours + 0.5) * MinutesPerHour);

    /// <summary>O minuto do plano <paramref name="hours"/> horas depois da meia-noite <paramref name="midnight"/>, na granulação do plano.</summary>
    private static int At(in Plan plan, int midnight, double hours) => midnight + Span(plan, hours);
}
