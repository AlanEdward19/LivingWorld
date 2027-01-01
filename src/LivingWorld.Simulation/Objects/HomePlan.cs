using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#277/#278 (AD-249, AD-250, AD-251, ADR-0054): o plano do dia de quem decide sozinho. Em vez de agir quando uma barra cruza uma linha, a pessoa tem hora de refeição (<see cref="NeedPlan.Habits"/>), olha o que vem a seguir
/// (<see cref="NeedPlan.Anticipate"/>) e compra com um motivo (<see cref="NeedPlan.Goals"/>). Tudo vem do dado (<c>DayPlan</c>, bloco próprio do catálogo de vida); o motor só lê a hora do mundo, o estado e a personalidade, e sorteia
/// só pelo RNG semeado. <b>Hábito e antecipação são fatores de urgência</b> (<see cref="Pressures"/>): o nível abaixo do qual a necessidade pesa agora. A utilidade do mundo (<c>DecisionContext</c>) e o cuidado do sandbox
/// (<c>CriticalNeeds.OnWake</c>) leem a mesma urgência; nenhum dos dois chama o plano por fora. Estado que alimenta decisão é canônico (o livro lembra "já almocei hoje" e "já comprei hoje"); a única memória fora do livro é a conta pura
/// das janelas (chave completa em tupla de valores). Só roda para quem tem catálogo de necessidades (o sandbox): o mundo grande não paga nada.</summary>
public static class HomePlan
{
    public const string NoticeKind = "plan";

    public static NeedPlan? Of(WorldState world) => HomeLife.Catalog(world)?.DayPlan;

    private static long DayMs(WorldState world) => world.Calendar.HoursPerDay * (long)WorldMillis.PerHour;

    private static long Min(long minutes) => minutes * 60_000L;

    /// <summary>A rotina <paramref name="action"/> deixa a pessoa em casa se cuidar (dado <c>careDuring</c>: a "rotina de trabalho" antes de sair para o turno não a prende parada)?</summary>
    public static bool CaresDuring(WorldState world, ActionType action) =>
        Of(world)?.CareDuring is { } list && list.Contains(action.ToString());

    // ---------------------------------------------------------------- janelas dos hábitos (conta pura)

    /// <summary>Memória só de conta pura (#278, ADR-0054 c): a janela de cada hábito por pessoa e dia depende só do plano, da personalidade, do emprego e do dia; a chave é a tupla desses valores (não uma referência nem um
    /// hash), então quem muda a personalidade (<c>ConcludeRearing</c>, <c>ImprintPersonality</c>), de carreira, de nível ou de empregador pede conta nova. Nada aqui entra no snapshot nem no hash: apagar tudo não muda o mundo.</summary>
    private readonly record struct WindowKey(NeedPlan Plan, Personality Personality, string Career, int Level, long Employer);

    private sealed class WindowMemory
    {
        public WindowKey Key;
        public bool Filled;
        public double[] Base = [];
        public readonly Dictionary<(long Day, long Shifts), (long From, long To)[]> Days = []; // pelo começo do dia da pessoa (o acordar) e pelos desvios aprendidos que valem nele
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Npc, WindowMemory> Memory = new();

    /// <summary>As janelas dos hábitos da pessoa no dia dela que está valendo em <paramref name="nowMs"/> (na ordem do plano), em ms do mundo (#281: não há hora do relógio; cada janela começa <c>AfterWakeMin</c> depois do acordar real da pessoa, mais o que os traços, o sorteio, a folga,
    /// o que ela aprendeu e o costume social deslocam). Conta pura do estado (o acordar e o aprendido são do livro e só mudam ao acordar), então a conta refeita depois de salvar e carregar dá o mesmo.</summary>
    private static (long From, long To)[] Windows(WorldState world, Npc npc, NeedPlan plan, long nowMs)
    {
        var job = world.Careers?.JobOf(npc.Id.Value);
        var key = new WindowKey(plan, npc.Personality, job?.Career ?? "", job?.Level ?? -1, job?.Employer ?? 0);
        var memory = Memory.GetOrCreateValue(npc);
        if (!memory.Filled || !memory.Key.Equals(key))
        {
            memory.Key = key;
            memory.Filled = true;
            memory.Days.Clear();
            memory.Base = new double[plan.Habits.Count];
            for (int i = 0; i < plan.Habits.Count; i++)
            {
                var habit = plan.Habits[i];
                double shiftMin = 0;
                if (habit.Traits is not null)
                    foreach (var (trait, weight) in habit.Traits) shiftMin += weight * (SocialInteractions.Trait(npc.Personality, trait) - 50) / 50.0 * habit.ShiftMin;
                if (plan.JitterMin > 0) shiftMin += (world.Rng.OneShot($"habit-{npc.Id.Value}-{habit.Id}").NextDouble() * 2 - 1) * plan.JitterMin;
                memory.Base[i] = shiftMin;
            }
        }

        long anchor = Rhythm.AnchorMs(world, npc, nowMs);
        long dayKey = anchor;
        if (anchor == nowMs && Rhythm.Rules(world) is { } rules) // sem acordar visto o dia parte do acordar ESPERADO de hoje (estado canônico), nunca de "agora": a conta é a mesma a cada olhada e depois de carregar o mundo
        {
            long today = nowMs / DayMs(world);
            anchor = Rhythm.ExpectedWakeMs(world, npc, rules, today);
            dayKey = long.MinValue + today;
        }

        var meals = world.Careers?.RhythmOf(npc.Id.Value)?.Meals;
        long shifts = (long)((world.Careers?.RhythmOf(npc.Id.Value)?.WakeShiftMin ?? 0) * 1000); // tudo o que a conta lê do livro entra na chave: o acordar lançado não muda a âncora, mas passa o desvio das refeições a valer
        if (meals is not null)
            foreach (var m in meals) shifts = unchecked(shifts * 1_000_003 + (long)(m.Min * 1000));
        var memoKey = (dayKey, shifts);
        if (memory.Days.TryGetValue(memoKey, out var cached)) return cached;
        if (memory.Days.Count > 6) memory.Days.Clear();
        var windows = new (long From, long To)[plan.Habits.Count];
        long day = anchor / DayMs(world);
        bool off = DayOff(world, npc, day);
        for (int i = 0; i < windows.Length; i++)
        {
            var habit = plan.Habits[i];
            double shiftMin = memory.Base[i];
            if (plan.JitterMin > 0) shiftMin += (world.Rng.OneShot($"habit-{npc.Id.Value}-{habit.Id}-{day}").NextDouble() * 2 - 1) * plan.JitterMin * plan.DayJitterShare;
            if (habit.DayOffMin > 0 && off) shiftMin += habit.DayOffMin;
            if (meals is not null)
                foreach (var m in meals)
                    if (m.Habit == habit.Id) { shiftMin += m.Min; break; }
            long from = anchor + (long)((habit.AfterWakeMin + shiftMin) * 60_000);
            if (habit.Custom is { } custom) // o costume social puxa a janela, de leve, para a hora que ele prefere (a ocorrência dela mais perto)
            {
                long near = from - from % DayMs(world) + (long)(custom.Hour * WorldMillis.PerHour), best = near;
                foreach (long cand in new[] { near - DayMs(world), near + DayMs(world) })
                    if (Math.Abs(cand - from) < Math.Abs(best - from)) best = cand;
                from += (long)((best - from) * custom.Pull);
            }

            windows[i] = (from, from + (long)(habit.SpanMin * 60_000));
        }

        return memory.Days[memoKey] = windows;
    }

    /// <summary>A janela do hábito para esta pessoa no dia dela que vale em <paramref name="nowMs"/>, em ms do mundo.</summary>
    public static (long From, long To) Window(WorldState world, Npc npc, NeedPlan plan, PlanHabit habit, long nowMs) => Windows(world, npc, plan, nowMs)[HabitIndex(plan, habit)];

    /// <summary>O dia do calendário em que a janela abre: a chave de "já almocei hoje" (e a que o cônjuge compara para comer junto).</summary>
    public static long WindowDay(WorldState world, (long From, long To) window) => window.From / DayMs(world);

    /// <summary>A janela de hoje do hábito <paramref name="habitId"/> para a pessoa (para os testes); nula sem plano ou sem o hábito.</summary>
    internal static (long From, long To)? WindowOf(WorldState world, Npc npc, string habitId, long nowMs) =>
        Of(world) is { } plan && plan.Habits.FirstOrDefault(h => h.Id == habitId) is { } habit ? Windows(world, npc, plan, nowMs)[HabitIndex(plan, habit)] : null;

    private static int HabitIndex(NeedPlan plan, PlanHabit habit)
    {
        for (int i = 0; i < plan.Habits.Count; i++)
            if (ReferenceEquals(plan.Habits[i], habit) || plan.Habits[i].Id == habit.Id) return i;
        return 0;
    }

    /// <summary>Folga: quem tem emprego e hoje não é dia de turno dele.</summary>
    private static bool DayOff(WorldState world, Npc npc, long day) =>
        world.Careers?.JobOf(npc.Id.Value) is { } job && CareerWork.CatalogOf(world) is { } catalog && catalog.Find(job.Career) is { } def
        && !CareerWork.IsWorkday(world, catalog, def.Levels[Math.Clamp(job.Level, 0, def.Levels.Count - 1)], day);

    // ---------------------------------------------------------------- "já almocei hoje" (canônico)

    /// <summary>Prefixo da chave, no livro de hábitos, dos passatempos <c>oncePerDay</c>.</summary>
    private const string PastimeKey = PlanPastime.DonePrefix;

    private static bool DoneOn(WorldState world, long npc, string habit, long day) => world.Careers?.HabitDoneOf(npc, habit) is { } d && d.Day == day;

    /// <summary>A pessoa atendeu <paramref name="need"/> no instante <paramref name="nowMs"/>: cada hábito dessa necessidade cuja janela (hoje) está aberta nesse instante fica cumprido hoje, a primeira vez do dia (o instante é o do começo da
    /// refeição: o cônjuge o vê para comer junto). É chamado no ponto onde a necessidade é de fato servida (o uso que sobe o nível, a refeição do mundo, a pausa do turno), não onde o cuidado é enfileirado. Estado do livro (alimenta a decisão), não memória.</summary>
    public static void NoteServed(WorldState world, Npc npc, string need, long nowMs)
    {
        if (npc.ExtraNeeds is null) return;
        // #319: comer (a refeição ou o lanche da casa, a pausa do turno) cumpre o plano de comer do motor: quem jantou não segue "querendo comer" por dias (o plano aberto barrava o destino do passeio,
        // a atenção e o despertar). Só o de comer: a ida às compras (Buy) não se cumpre à mesa
        if (need == ObjectEffectTargets.Hunger && npc.IntentStatus == IntentStatus.Active && npc.CurrentIntent == ActionType.Eat) npc.CompleteIntent();
        if (Of(world) is not { } plan) return;
        if (plan.Habits.Count == 0 || RestedWake.NightWake(world, npc, nowMs)) return; // #361: o lanche da madrugada não é o café da manhã (o hábito fica para o acordar de verdade)
        var windows = Windows(world, npc, plan, nowMs);
        for (int hi = 0; hi < plan.Habits.Count; hi++)
        {
            var habit = plan.Habits[hi];
            var (from, to) = windows[hi];
            long day = WindowDay(world, windows[hi]);
            if (habit.Need != need || DoneOn(world, npc.Id.Value, habit.Id, day)) continue;
            long opens = OpenFrom(world, npc, plan, habit, from, day, nowMs);
            if (nowMs >= to || nowMs < opens && !EatsBeforeLeaving(world, npc, plan, from, nowMs)) continue;
            world.CareersLedger().MarkHabitDone(npc.Id.Value, habit.Id, day, nowMs);
            if (Rhythm.Rules(world) is { } rhythm) LearnMeal(world, npc, habit, nowMs - from, rhythm); // o hábito segue o que a pessoa de fato faz (vale desde o próximo acordar)
            world.CareersChanged();
            if (habit.Together > 0 && npc.Spouse is { } sp && world.FindNpc(sp) is { IsAlive: true } mate && mate.Household == npc.Household) LivingWorld.Simulation.Players.PlayerCommands.WakeNow(world, mate); // #279 (P2.8): o cônjuge vê que a mesa está posta: acorda para se juntar, não só na próxima olhada
        }
    }

    /// <summary>#288: quem come antes da janela abrir porque sai para o turno antes dela fechar (a antecipação, <c>anticipate.leadMin</c> antes da saída) fez a refeição dessa janela: o lanche das 05:50 de quem acordou às 05:35 e
    /// sai às 07:00 é o café da manhã dela (antes ficava "sem café", e a janela das 05:55 abria com a fome já cheia).</summary>
    private static bool EatsBeforeLeaving(WorldState world, Npc npc, NeedPlan plan, long from, long nowMs) =>
        plan.Anticipate is { } look && NextCommitment(world, npc, nowMs) is { } next && nowMs >= next.Leave - Min(look.LeadMin) && from < next.Leave;

    /// <summary>#281: a hora em que a pessoa de fato comeu, em relação ao começo da janela dela, move o hábito dela um pouco (média móvel, limitada): quem sempre almoça mais tarde passa a ter a janela mais tarde. Fica pendente até o próximo acordar.</summary>
    private static void LearnMeal(WorldState world, Npc npc, PlanHabit habit, long lateMs, PlanRhythm rhythm)
    {
        var pr = world.CareersLedger().RhythmFor(npc.Id.Value);
        var meals = pr.Meals ??= [];
        var entry = meals.Find(m => m.Habit == habit.Id);
        if (entry is null)
        {
            entry = new MealShift { Habit = habit.Id };
            int at = 0;
            while (at < meals.Count && string.CompareOrdinal(meals[at].Habit, habit.Id) < 0) at++;
            meals.Insert(at, entry);
        }

        entry.Pending = Math.Clamp(entry.Pending + rhythm.LearnShare * lateMs / 60_000.0, -rhythm.MaxLearnMin, rhythm.MaxLearnMin);
    }

    /// <summary>Uma vez por dia: tira do livro o hábito de quem morreu ou saiu do mundo e o de hábito que o plano não tem mais, e a compra de domicílio sem morador vivo.</summary>
    public static void Prune(WorldState world)
    {
        if (world.Careers is not { } ledger) return;
        var plan = Of(world);
        bool changed = false;
        if (ledger.HabitsDone is { } done)
        {
            int removed = done.RemoveAll(d => world.FindNpc(new NpcId(d.Npc)) is not { IsAlive: true } || plan is null || !(plan.Habits.Any(h => h.Id == d.Habit) || d.Habit.StartsWith(PastimeKey, StringComparison.Ordinal) && plan.Pastimes?.Items.Any(p => p.OncePerDay && PastimeKey + p.Id == d.Habit) == true));
            if (removed > 0) { if (done.Count == 0) ledger.HabitsDone = null; changed = true; }
        }

        if (ledger.Sessions is { } sessions)
        {
            long now = world.CurrentDate.TotalMilliseconds;
            int removed = sessions.RemoveAll(x => x.UntilMs <= now || world.FindNpc(new NpcId(x.Npc)) is not { IsAlive: true });
            if (removed > 0) { if (sessions.Count == 0) ledger.Sessions = null; changed = true; }
        }

        if (ledger.Outings is { } outings) // #297: a saída de quem morreu
        {
            int removed = outings.RemoveAll(x => world.FindNpc(new NpcId(x.Npc)) is not { IsAlive: true });
            if (removed > 0) { if (outings.Count == 0) ledger.Outings = null; changed = true; }
        }

        if (ledger.GoalsBought is { } bought)
        {
            int removed = bought.RemoveAll(g => world.FindHousehold(new HouseholdId(g.Household)) is not { } home || !home.Members.Any(m => world.FindNpc(m) is { IsAlive: true }));
            if (removed > 0) { if (bought.Count == 0) ledger.GoalsBought = null; changed = true; }
        }

        if (ledger.GoalSavings is { } savings)
        {
            int removed = savings.RemoveAll(g => world.FindHousehold(new HouseholdId(g.Household)) is not { } home || !home.Members.Any(m => world.FindNpc(m) is { IsAlive: true }) || plan?.Goals is null);
            if (removed > 0) { if (savings.Count == 0) ledger.GoalSavings = null; changed = true; }
        }

        if (ledger.PlainPaids is { } paid)
        {
            int removed = paid.RemoveAll(x => world.FindNpc(new NpcId(x.Npc)) is not { IsAlive: true });
            if (removed > 0) { if (paid.Count == 0) ledger.PlainPaids = null; changed = true; }
        }

        if (ledger.HomeMarks is { } marks)
        {
            int removed = marks.RemoveAll(m => world.FindBuilding(new BuildingId(m.Building)) is null || plan?.Marks is null || !plan.Marks.Any(x => x.Id == m.Id));
            if (removed > 0) { if (marks.Count == 0) ledger.HomeMarks = null; changed = true; }
        }

        if (changed) world.CareersChanged();
    }

    // ---------------------------------------------------------------- fatores de urgência

    /// <summary>A pressão do plano sobre uma necessidade: o nível abaixo do qual ela pesa agora (<see cref="Line"/>) e o hábito que a pede, se for ele.</summary>
    public readonly record struct Pressure(string Need, double Line, PlanHabit? Habit);

    private static readonly IReadOnlyList<Pressure> NoPressure = [];

    /// <summary>O estado de um hábito agora: janela aberta e não cumprida (<see cref="Open"/>), a linha a que pesa (a do dado mais o bônus de comer junto) e, se a pessoa espera o cônjuge, o instante em que a janela dele abre
    /// (<see cref="WaitUntilMs"/>, 0 = não espera). Um só cálculo para <see cref="Pressures"/> e <see cref="NextWakeMs"/>: o que acorda é o que pesa.</summary>
    private readonly record struct HabitView(bool Open, double Line, long WaitUntilMs);

    /// <summary>#279: quando a janela do hábito abre para esta pessoa agora (para quem o motor conduz e o corpo sob livre-arbítrio, #280; o corpo com ordem do jogador decide sozinho): a dela, ou até <c>JoinEarlyMin</c> antes dela se o cônjuge em casa acabou de começar a mesma refeição (os dois começam juntos, não um depois do outro).</summary>
    private static long OpenFrom(WorldState world, Npc npc, NeedPlan plan, PlanHabit habit, long from, long day, long nowMs)
    {
        if (habit.JoinEarlyMin <= 0 || nowMs >= from || npc.ControllerId is not null && !CriticalNeeds.FreeBody(world, npc) || MateAtHome(world, npc) is not { } mate) return from; // #280: o corpo sob livre-arbítrio (sem ordem) junta-se ao cônjuge como quem o motor conduz; o de ordem do jogador decide sozinho
        return world.Careers?.HabitDoneOf(mate.Id.Value, habit.Id) is { } done && done.Day == day && nowMs - done.AtMs <= Min(Math.Max(habit.WaitMin, plan.TogetherWindowMin)) ? from - Min(habit.JoinEarlyMin) : from;
    }

    private static HabitView ViewOf(WorldState world, Npc npc, NeedPlan plan, PlanHabit habit, (long From, long To) window, long day, long nowMs)
    {
        if (nowMs < OpenFrom(world, npc, plan, habit, window.From, day, nowMs) || nowMs >= window.To || DoneOn(world, npc.Id.Value, habit.Id, day)) return default;
        double line = habit.Below;
        if (habit.Together > 0 || habit.WaitMin > 0)
        {
            var mate = MateAtHome(world, npc);
            if (mate is not null)
            {
                if (habit.Together > 0 && world.Careers?.HabitDoneOf(mate.Id.Value, habit.Id) is { } done && done.Day == day && nowMs - done.AtMs <= Min(Math.Max(habit.WaitMin, plan.TogetherWindowMin))) line += habit.Together; // comer junto
                else if (habit.WaitMin > 0 && !DoneOn(world, mate.Id.Value, habit.Id, day) && WaitingUntil(world, mate, plan, habit, day, nowMs, npc, window.From) is > 0 and var until) return new HabitView(true, line, until); // esperar o outro
            }
        }

        return new HabitView(true, line, 0);
    }

    /// <summary>As necessidades que o plano pressiona agora (o hábito cuja janela está aberta e ainda não foi cumprida hoje; a antecipação do turno que vem), com o nível abaixo do qual elas pesam. É o único caminho do plano para a
    /// decisão: a utilidade do mundo e o <c>OnWake</c> do sandbox consomem a mesma lista (quem chama a guarda e usa índice: a lista não deve ser percorrida com foreach). Vazia sem plano ou sem catálogo de necessidades.
    /// <paramref name="awake"/> (#961): conta os hábitos também de quem ainda está na cama: é a pergunta de quem vai se levantar e sair.
    /// #1027: por isso conta também a refeição aberta em que a pessoa só espera o cônjuge (é em casa que se espera: fora dela, a fome a chamava de volta em 5 min) e olha as necessidades na queda da vigília.</summary>
    public static IReadOnlyList<Pressure> Pressures(WorldState world, Npc npc, long nowMs, bool awake = false)
    {
        if (npc.ExtraNeeds is null || Of(world) is not { } plan) return NoPressure;
        List<Pressure>? list = null;
        if (plan.Habits.Count > 0 && (awake || npc.CurrentAction != ActionType.Sleep) && !RestedWake.NightWake(world, npc, nowMs)) // #361: de pé na madrugada, antes da hora dela, o dia não começou: o hábito (o café da manhã) espera
        {
            var windows = Windows(world, npc, plan, nowMs);
            for (int hi = 0; hi < plan.Habits.Count; hi++)
            {
                var habit = plan.Habits[hi];
                var view = ViewOf(world, npc, plan, habit, windows[hi], WindowDay(world, windows[hi]), nowMs);
                if (view.Open && (view.WaitUntilMs == 0 || awake)) (list ??= []).Add(new Pressure(habit.Need, view.Line, habit));
            }
        }

        if (plan.Anticipate is { } look && NextCommitment(world, npc, nowMs) is { } next && nowMs >= next.Leave - Min(look.LeadMin) && nowMs < StillHomeUntil(world, npc, next, nowMs))
            foreach (var (need, margin) in look.Ordered)
                if ((nowMs < next.Leave || CriticalNeeds.RulesOf(world)?.Interrupt?.Away?.ContainsKey(need) == true) && ProjectedLine(world, npc, need, margin, next, nowMs, look.LeadMin, awake) is { } line) // #415: atrasada, só o vaso (interrupt.away)
                    (list ??= []).Add(new Pressure(need, line, null));

        if (list is null) return NoPressure;
        if (list.Count == 1) return list;
        // a mais pressionada de cada necessidade vale; ordem estável: pela necessidade, depois pelo hábito (sem LINQ: caminho quente)
        list.Sort(static (a, b) =>
        {
            int c = string.CompareOrdinal(a.Need, b.Need);
            return c != 0 ? c : b.Line.CompareTo(a.Line) is var l and not 0 ? l : string.CompareOrdinal(a.Habit?.Id ?? "", b.Habit?.Id ?? "");
        });
        int w = 0;
        for (int i = 0; i < list.Count; i++)
            if (i == 0 || list[i].Need != list[w - 1].Need) list[w++] = list[i];
        list.RemoveRange(w, list.Count - w);
        return list;
    }

    /// <summary>Quando a pessoa que está no trabalho volta (a volta marcada do cargo ou o fim do turno comum, #279); 0 se não está no trabalho.</summary>
    private static long AwayUntilMs(WorldState world, Npc npc) =>
        world.Careers?.JobOf(npc.Id.Value) is { ReturnMs: > 0 } away ? away.ReturnMs
        : world.Careers?.JobOf(npc.Id.Value) is { ArriveMs: > 0, ReturnMs: 0 } onSite ? onSite.WorkEndMs // #285: o turno no local acaba no fim do horário do cargo
        : world.Careers is { Searches.Count: > 0 } trips && trips.SearchOf(npc.Id.Value) is { Out: true } trip ? trip.BackMs
        : npc.Wardrobe is { Trip: { Out: true } shopping } ? shopping.BackMs // #316: na loja de roupa
        : npc.CurrentAction == ActionType.Work && npc.Employer is not null && world.Careers?.JobOf(npc.Id.Value) is null ? npc.ActionStartedAtMs + ObjectUse.DurationMs(world, npc, ActionType.Work, world.ActionCatalog) : 0;

    /// <summary>O cônjuge da casa, vivo e em casa (a refeição em dupla só vale com ele por perto).</summary>
    private static Npc? MateAtHome(WorldState world, Npc npc) =>
        npc.Spouse is { } sp && world.FindNpc(sp) is { IsAlive: true } mate && mate.Household == npc.Household && mate.CurrentAction != ActionType.Sleep && CriticalNeeds.AtHomeNow(world, mate) ? mate : null;

    /// <summary>A pessoa espera o cônjuge: a janela dele do mesmo hábito abre daqui a no máximo <c>WaitMin</c> minutos, ou ele está num uso que acaba nesse prazo (o banho de porta trancada, a lavagem: #325; só até <c>WaitMin</c> depois de a janela dela abrir, não se ele já come ou adia num passatempo e não se um sintoma impede um dos dois de comer), e ela ainda não tem fome de verdade (acima da linha de procura). Devolve o instante até o qual espera, ou 0 se não espera.</summary>
    private static long WaitingUntil(WorldState world, Npc mate, NeedPlan plan, PlanHabit habit, long day, long nowMs, Npc me, long myFrom)
    {
        long mateFrom = Windows(world, mate, plan, nowMs)[HabitIndex(plan, habit)].From;
        long until = mateFrom > nowMs && mateFrom - nowMs <= Min(habit.WaitMin) ? mateFrom : 0;
        if (nowMs - myFrom < Min(habit.WaitMin) && mate.BodyTask is { Action: ObjectUsage.Action, Doing: true, UntilMs: var busy } task && busy > nowMs && busy - nowMs <= Min(habit.WaitMin) && !Postponing(world, plan, task, mateFrom, habit.Need)
            && BodySymptoms.Refusing(world, me, habit.Need, nowMs) is null && BodySymptoms.Refusing(world, mate, habit.Need, nowMs) is null) until = Math.Max(until, busy); // #325: o outro está num uso que acaba logo (o banho de porta trancada, a máquina de lavar): espera ele sair para comer junto; se um sintoma impede um dos dois de comer (a náusea), ninguém espera
        if (until == 0) return 0;
        return (HomeLife.Value(world, me, habit.Need, nowMs) ?? 100) >= SeekLineOf(world, habit.Need) ? until : 0;
    }

    /// <summary>#325: não vale esperar o uso do outro: ele já está comendo (junta-se a ele), ou está num passatempo do plano (a TV, o sofá; não o banho de porta trancada) que começou já com a janela dele da refeição aberta:
    /// ele também estava adiando a refeição, e esperar por ele fazia os dois se esperarem um ao outro até a fome apertar.</summary>
    private static bool Postponing(WorldState world, NeedPlan plan, BodyTask task, long mateFrom, string need)
    {
        if (task.Use is not { } use) return false;
        if (ObjectUsage.Resolve(world, task.Building, task.Piece, use) is { IsSuccess: true, Value: { } target })
            foreach (var effect in target.Use.Effects)
                if (effect.Need == need && effect.PerHour > 0) return true; // já está comendo: junta-se a ele, não espera
        if (task.StartedAtMs < mateFrom || plan.Pastimes is not { } pastimes || Doors.Rules(world)?.PrivateUses.Contains(use) == true) return false;
        foreach (var item in pastimes.Items)
            if (item.Use == use) return true;
        return false;
    }

    private static double SeekLineOf(WorldState world, string need) => CriticalNeeds.RulesOf(world)?.Seek is { } s && s.TryGetValue(need, out var line) ? line : 0;

    /// <summary>Quanto o nível cai (negativo) ou sobe até a volta do turno <paramref name="next"/>: a queda da necessidade no tempo fora, o que o cargo dá por hora e as pausas do cargo.</summary>
    internal static double ShiftNet(WorldState world, Npc npc, string need, (long Start, long Leave) next, bool awake = false)
    {
        if (world.Careers?.JobOf(npc.Id.Value) is not { } job || CareerWork.CatalogOf(world) is not { } catalog || catalog.Find(job.Career) is not { } def)
            return CareerWork.CatalogOf(world)?.Plain is { } plain ? PlainNet(world, npc, need, next, plain, awake) : 0; // #279: o turno comum (sem carreira) também é projetado, com os números do dado plainShift
        var level = def.Levels[Math.Clamp(job.Level, 0, def.Levels.Count - 1)];
        double awayH = (next.Start - next.Leave) / (double)WorldMillis.PerHour + level.Hours + def.CommuteMin / 60.0;
        double net = CriticalNeeds.LazyOf(npc, need) is { } lazy ? -UpRate(world, npc, need, lazy, awake) * awayH : 0; // #279: com a taxa de vigília (a de quem dorme agora vale menos)
        foreach (var e in level.AwayEffects)
            if (e.Need == need) net += e.PerHour * level.Hours;
        if (level.Breaks is { } breaks)
            foreach (var b in breaks)
                if (b.AfterHours <= level.Hours)
                    foreach (var g in b.Gains)
                        if (g.Need == need) net += g.Amount;
        return net;
    }

    /// <summary>A queda de vigília que a projeção usa; <paramref name="awake"/> (quem vai se levantar e sair) tira também o fator do sono da bexiga.</summary>
    private static double UpRate(WorldState world, Npc npc, string need, LazyNeed lazy, bool awake) =>
        awake ? HomeLife.AwakeRate(world, npc, need, lazy.DecayRatePerHour) : npc.AwakeDecayRate(need, lazy.DecayRatePerHour);

    /// <summary>#279: quanto o nível muda até a volta de um turno comum: a queda no tempo fora (a ida, as horas do trecho da rotina e a volta), os efeitos por hora e as pausas do dado <c>plainShift</c>.</summary>
    private static double PlainNet(WorldState world, Npc npc, string need, (long Start, long Leave) next, PlainShift plain, bool awake)
    {
        double hours = CareerWork.PlainShiftHours(world, npc, next.Start), lead = (next.Start - next.Leave) / (double)WorldMillis.PerHour;
        double net = CriticalNeeds.LazyOf(npc, need) is { } lazy ? -UpRate(world, npc, need, lazy, awake) * (lead + hours + lead) : 0;
        foreach (var e in plain.AwayEffects)
            if (e.Need == need) net += e.PerHour * hours;
        foreach (var b in plain.Breaks)
            if (b.AfterHours <= hours)
                foreach (var g in b.Gains)
                    if (g.Need == need) net += g.Amount;
        return net;
    }

    /// <summary>#415 (AD-327): até quando a antecipação do turno vale: a hora de sair; passada ela, enquanto a pessoa ainda está em casa, até o começo do turno: o que falta atender antes de sair pela
    /// porta (quem se atrasou no banho ainda passa no vaso): a necessidade projetada não caduca no relógio, só quando ela sai.</summary>
    private static long StillHomeUntil(WorldState world, Npc npc, (long Start, long Leave) next, long nowMs) =>
        nowMs < next.Leave || !world.FineTime || !CriticalNeeds.AtHomeNow(world, npc) ? next.Leave : next.Start; // no passo de uma hora não há o instante da porta: a saída é da carreira, na hora cheia

    /// <summary>"Vou ficar N horas fora: chego à volta com pelo menos a margem?": o nível de hoje abaixo do qual a resposta é não (<c>margem − o que o turno muda</c>), de 0 a 100; nulo se a necessidade não existe para a pessoa.</summary>
    /// #323: quando nem saindo cheia a pessoa volta acima da margem (a bexiga da gravidez numa manhã de turno longo), a linha é o nível que a necessidade cheia alcança em meia janela de antecipação: vai
    /// uma vez antes de sair (no máximo duas), em vez de voltar ao vaso a cada poucos minutos (a linha em 100 nunca se cumpria).
    private static double? ProjectedLine(WorldState world, Npc npc, string need, double margin, (long Start, long Leave) next, long nowMs, int leadMin, bool awake = false)
    {
        if (HomeLife.Value(world, npc, need, nowMs) is null) return null;
        double line = margin - ShiftNet(world, npc, need, next, awake);
        if (line < LazyNeed.Max) return Math.Max(line, 0);
        double rate = CriticalNeeds.LazyOf(npc, need) is { } lazy ? Math.Max(0, UpRate(world, npc, need, lazy, awake)) : 0;
        return Math.Clamp(LazyNeed.Max - rate * leadMin / 120.0, 0, LazyNeed.Max);
    }

    /// <summary>Os instantes do próximo compromisso (turno): o começo e a saída de casa. Nulo sem emprego ou sem turno nos próximos dias. É conta do momento (sem memória): quem a muda (emprego, empregador, hora) muda o resultado.
    /// O tempo de ida vem do emprego (canônico), então a conta é barata.</summary>
    internal static (long Start, long Leave)? NextCommitment(WorldState world, Npc npc, long nowMs) =>
        world.Careers?.JobOf(npc.Id.Value) is not { } job ? CareerWork.NextPlainShift(world, npc, nowMs) // #279: quem trabalha sem carreira também tem turno a antecipar
        : job.ReturnMs != 0 || CareerWork.CatalogOf(world) is not { } catalog ? null : CareerWork.NextShift(world, catalog, job, nowMs);

    /// <summary>A pressão do plano sobre <paramref name="need"/> agora, ou nula.</summary>
    public static Pressure? PressureOn(WorldState world, Npc npc, string need, long nowMs)
    {
        var list = Pressures(world, npc, nowMs);
        for (int i = 0; i < list.Count; i++)
            if (list[i].Need == need) return list[i];
        return null;
    }

    /// <summary>A hora do hábito ou a janela de antes do turno chegou e alguma necessidade pressionada está abaixo da linha: quem está fora de casa (passeio, largo) volta para ela, como quem olha o relógio e vai jantar.</summary>
    public static bool CallsHome(WorldState world, Npc npc, long nowMs, bool awake = false)
    {
        var list = Pressures(world, npc, nowMs, awake);
        for (int i = 0; i < list.Count; i++)
            if (((awake ? HomeLife.AwakeValue(world, npc, list[i].Need, nowMs) : HomeLife.Value(world, npc, list[i].Need, nowMs)) ?? 100) < list[i].Line && !HomeLife.HomeCannotServe(world, npc, list[i].Need)) return true; // #495: só o que a casa atende agora
        return false;
    }

    /// <summary>Quando olhar de novo por causa do plano: o começo da próxima janela de hábito e, dentro dela, o instante em que a necessidade ainda cheia cruza a linha que <see cref="Pressures"/> usaria (a mesma conta: com o bônus de
    /// comer junto; esperando o cônjuge, a abertura da janela dele); já abaixo, de novo em <c>HabitRetryMin</c> e, no trabalho, na volta. Com turno a caminho, a abertura da janela de antes dele e o instante em que a necessidade cruza
    /// a linha projetada. Nunca antes de <paramref name="nowMs"/> + 1 min. <c>long.MaxValue</c>: sem plano. As janelas cabem no dia (o carregador confere), então só hoje e amanhã importam.</summary>
    public static long NextWakeMs(WorldState world, Npc npc, long nowMs)
    {
        if (Of(world) is not { } plan || npc.ExtraNeeds is null) return long.MaxValue;
        long next = long.MaxValue;
        long awayUntil = AwayUntilMs(world, npc);
        var habitWindows = plan.Habits.Count > 0 && npc.CurrentAction != ActionType.Sleep ? Windows(world, npc, plan, nowMs) : null; // quem dorme não olha hábito: acordar é o evento que abre o dia (a janela vem do acordar)
        for (int hi = 0; habitWindows is not null && hi < plan.Habits.Count; hi++)
        {
            var habit = plan.Habits[hi];
            var window = habitWindows[hi];
            long day = WindowDay(world, window);
            if (window.To <= nowMs || DoneOn(world, npc.Id.Value, habit.Id, day)) continue;
            long at = window.From;
            if (nowMs >= window.From)
            {
                var view = ViewOf(world, npc, plan, habit, window, day, nowMs);
                double v = HomeLife.Value(world, npc, habit.Need, nowMs) ?? 100;
                if (awayUntil > nowMs) at = awayUntil; // no trabalho: nada a fazer em casa até a volta (não acorda a cada 20 min)
                else if (view.WaitUntilMs > 0) at = Math.Min(view.WaitUntilMs, CrossingMs(npc, habit.Need, v, SeekLineOf(world, habit.Need), nowMs) ?? long.MaxValue); // espera o cônjuge, até a fome apertar
                else if (v < view.Line) at = nowMs + Min(plan.HabitRetryMin); // o hábito pede e ainda não deu (ocupado): tenta de novo
                else if (CrossingMs(npc, habit.Need, v, view.Line, nowMs) is { } cross) at = cross;
                else continue;
                if (at >= window.To) continue;
            }

            next = Math.Min(next, Math.Max(at, nowMs + 60_000L));
        }

        if (plan.Anticipate is { } look && NextCommitment(world, npc, nowMs) is { } commit)
        {
            long open = commit.Leave - Min(look.LeadMin);
            if (nowMs < open) next = Math.Min(next, open);
            else if (nowMs < commit.Leave)
                foreach (var (need, margin) in look.Ordered)
                {
                    if (ProjectedLine(world, npc, need, margin, commit, nowMs, look.LeadMin) is not { } line || HomeLife.Value(world, npc, need, nowMs) is not { } v) continue;
                    long at = v < line ? nowMs + Min(plan.HabitRetryMin) : CrossingMs(npc, need, v, line, nowMs) ?? long.MaxValue; // "chego à fome X?": acorda quando a projeção passa a dizer que não, não de 10 em 10 minutos
                    if (at < commit.Leave) next = Math.Min(next, Math.Max(at, nowMs + 60_000L));
                }
        }

        if (plan.Pastimes is { } pastimes)
        {
            next = Math.Min(next, awayUntil > nowMs ? awayUntil : PastimeWakeMs(world, npc, pastimes, nowMs)); // #279: a tarde livre também acorda a pessoa (a abertura da janela e, em casa e à toa, a cada CheckMin)
            if (npc.ControllerId is null && awayUntil <= nowMs && npc.CurrentAction != ActionType.Sleep && Visits.RetryAtMs(world, npc, nowMs) is { } retryAt)
                next = Math.Min(next, Math.Max(retryAt, nowMs + Min(pastimes.CheckMin))); // a intenção de voltar à casa do vizinho acorda quando pode tentar (#281: sem hora do relógio; quem tem sono não visita), só de quem está em casa e acordado
        }

        return next;
    }

    // ---------------------------------------------------------------- tarde livre (#279)

    /// <summary>#279 (P1.3, P1-f): quando olhar de novo a tarde livre. Por evento, não por relógio: fora da janela, na abertura (uma vez por dia); dentro dela, só se há o que olhar (<see cref="CouldPastime"/>: em casa, à toa, com idade e sem
    /// turno perto) e então a cada <c>CheckMin</c>; com um uso em curso, quando ele acaba. Quem está fora de casa, ocupado, dormindo ou a caminho do turno não é acordado por isto: o fim do uso (<c>WakeNow</c>), a chegada em casa e o fim da conversa o acordam.</summary>
    private static long PastimeWakeMs(WorldState world, Npc npc, PlanPastimes pt, long nowMs)
    {
        if (npc is { BodyTask: { } task } && ObjectUsage.Active(npc)) return task.UntilMs > nowMs ? task.UntilMs + 1_000L : long.MaxValue;
        return CouldPastime(world, npc, pt, nowMs) ? Math.Max(nowMs + Min(pt.CheckMin), nowMs + 60_000L) : long.MaxValue; // #281: sem janela de relógio; vale a cada CheckMin enquanto a pessoa está desperta, à toa e em casa
    }

    /// <summary>As pré-condições baratas da tarde livre (sem sortear nem montar listas): a janela do dado, em casa, à toa, com a idade do dado, sem uso em curso nem fila e sem turno nas próximas <c>LeaveSlackMin</c>.</summary>
    /// <summary>#279 (15c): o uso <paramref name="useId"/> terminou por inteiro: liga ou desliga as marcas da casa em que o corpo está (a louça na pia), pelo dado. Uma pia só: quem lava limpa para todos.</summary>
    public static void OnUseDone(WorldState world, Npc npc, string useId)
    {
        if (Of(world) is not { Marks: { } marks } || LivingWorld.Simulation.Players.PlayerGround.InsideBuilding(world, npc) is not { } building) return;
        foreach (var m in marks)
        {
            bool set = m.SetOnUse.Contains(useId), clear = m.ClearOnUse.Contains(useId);
            if (!set && !clear) continue;
            if (world.CareersLedger().SetHomeMark(building, m.Id, set)) world.CareersChanged();
        }
    }

    private static bool CouldPastime(WorldState world, Npc npc, PlanPastimes pt, long nowMs)
    {
        if (npc.CurrentAction != ActionType.Idle || Rhythm.WantsBed(world, npc, nowMs) || RestedWake.StaysInBed(world, npc, nowMs) || ObjectUsage.Active(npc) || npc.UseQueue is { Count: > 0 } || npc.AgeYears(world.CurrentDate) < pt.MinAgeYears) return false;
        if (HomeLife.HomeOf(world, npc) is not { } home || LivingWorld.Simulation.Players.PlayerGround.InsideBuilding(world, npc) != home.Id.Value) return false; // a tarde livre é dentro de casa: quem está na rua volta pelo caminho de sempre
        return NextCommitment(world, npc, nowMs) is not { } next || next.Leave - nowMs >= Min(pt.LeaveSlackMin);
    }

    private readonly record struct PastimeOption(int Item, int Piece, double Weight, string? Use = null, bool Lonely = false);
    [ThreadStatic] private static List<PastimeOption>? pastimeBuffer;

    /// <summary>#279 (P1.3, P1-e): a tarde de quem não tem turno nem fome pedindo. Na janela do dado, em casa, à toa, com a idade do dado e sem turno nas próximas <c>LeaveSlackMin</c>, a pessoa pesa num <b>só ranking</b> o uso de um móvel da casa
    /// (TV, sofá, jornal de vagas, a louça) e puxar conversa com quem está ao alcance (<c>talk</c>: o cônjuge): cada item vale pelo peso mais o quanto falta à necessidade dele, se o
    /// <c>When</c> vale, e o sorteio é do RNG semeado do mundo. Devolve o nome do que começou, ou nulo. O jornal de vagas leva à candidatura (<see cref="AfterSearch"/>).</summary>
    public static string? Pastime(WorldState world, TickContext ctx, Npc npc, long nowMs)
    {
        if (Of(world) is not { Pastimes: { } pt } || world.ObjectCatalog is not { } catalog || HomeLife.HomeOf(world, npc) is not { } home || !CouldPastime(world, npc, pt, nowMs)) return null;
        if (npc.ControllerId is null && pt.Items.FirstOrDefault(i => i.Kind == "visit") is { } visit && Visits.RetryIsDue(world, npc, nowMs) && Visits.TryDecide(world, ctx, npc)) return visit.Name ?? visit.Id; // sem passatempo "visit" no dado não há intenção de visita a retomar; // a intenção já decidida de voltar à casa do vizinho vem antes do sorteio
        var pieces = HomeFurniture.Of(home, catalog);
        var session = OpenSession(world, npc, pt, home, catalog, pieces, nowMs, out var settled);
        var options = pastimeBuffer ??= [];
        options.Clear();
        var social = SocialInteractions.CatalogOf(world);
        for (int hi = 0; hi < pt.Items.Count; hi++)
        {
            var item = pt.Items[hi];
            if (session is not null && item.AfterSession) continue; // #295: o afazer espera o fim do programa (a louça fica para depois do filme)
            if (item.OncePerDay && DoneOn(world, npc.Id.Value, item.DoneKey, nowMs / DayMs(world))) continue; // já fez hoje (por pessoa, pelo dia do mundo)
            if (!AllHold(world, npc, home, catalog, item.When, nowMs)) continue;
            double weight = item.Weight + (item.Need is null ? 0 : item.PerDeficit * Math.Max(0, 100 - (HomeLife.Value(world, npc, item.Need, nowMs) ?? 100)));
            if (session is { } open && item.HasSession && item.Id != open.Item) continue; // #295: no meio da sessão (a TV) a pessoa não zapeia para outro lazer; conversa, visita e afazer seguem no sorteio
            if (item.AfterMeal && MealsOut.ChoresWait(world, npc)) continue; // #349: alguém da casa está cozinhando agora
            if (item.AfterMeal && (MealAtHand(world, npc, nowMs) || item.ReadyWithinMin > 0 && FoodSpoilage.ReadySince(world, npc, nowMs - item.ReadyWithinMin * 60_000L))) continue; // #397: e com a comida pronta feita há pouco (`readyWithinMin`) à espera da mesa; #289 (AD-321): com a refeição da casa para começar (a comida no fogão, o cônjuge chegando à mesa) a louça espera o fim dela: lava-se uma vez, depois de comer
            if (item.Taste is { } taste) weight += Taste(world, npc, taste); // #297: o caráter, a aspiração e a prática pesam o gosto (nunca portão)
            if (session?.Item == item.Id) weight += pt.SessionWeight; // continuar o programa pesa mais que levantar
            else if (settled == item.Id && (!pt.SettleDark || HomeTending.IsDarkAt(world, nowMs))) weight += pt.SettleWeight; // o programa acabou: mais um episódio pesa mais que pular para outro lazer; #297 (AD-327): de dia (settleDark), não: a aposentada que viu o programa da tarde vai fazer outra coisa
            if (weight <= 0) continue;
            if (item.Kind == "visit")
            {
                if (npc.ControllerId is not null) continue;
                double gap = LonelyGap(world, npc, item, home, nowMs);
                if (gap > 0) weight += item.Lonely!.PerDeficit * gap; // #357: sozinho em casa, a falta de companhia pesa a visita acima da TV sozinho
                options.Add(new PastimeOption(hi, -1, weight, Lonely: gap > 0));
                continue;
            }
            if (item.Kind == "outing")
            {
                if (PastimeOuting.Can(world, npc, item, pt.LeaveSlackMin, nowMs) && PastimeOuting.Belief(world, npc, item, nowMs) * weight is var believed && believed > 0)
                    options.Add(new PastimeOption(hi, -1, believed)); // #297: o largo pelo costume que ela lembra
                continue;
            }

            if (item.Kind == "talk")
            {
                if (social is not null && SocialInteractions.Pick(world, ctx, npc, social, nowMs) is not null) options.Add(new PastimeOption(hi, -1, weight));
                continue;
            }

            if (item.Kind == "laundry")
            {
                if (!MealAtHand(world, npc, nowMs) && LaundryPiece(world, npc, home, catalog, pieces) is { } wash) options.Add(new PastimeOption(hi, wash.Piece, weight, wash.Use));
                continue;
            }

            if (FreePiece(world, npc, home, catalog, pieces, item.Use) is { } free)
            {
                if (catalog.Needs?.AutoLight is { Dark: { } dark } light && item.Use is { } lightUse && dark.Uses.Contains(lightUse) && RoomLighting.DarkByBurntLight(world, home, free.Piece, catalog, light.DarkMarginMin))
                    weight *= dark.Weight; // #428: a luz do cômodo queimou: ler no escuro quase ninguém lê (vai para outro lazer, ou troca a lâmpada)
                if (weight > 0) options.Add(new PastimeOption(hi, free.Piece, weight));
            }
        }

        var rng = world.Rng.OneShot($"pastime-{npc.Id.Value}-{nowMs / Min(pt.CheckMin)}");
        while (options.Count > 0)
        {
            double total = 0;
            for (int i = 0; i < options.Count; i++) total += options[i].Weight;
            double roll = rng.NextDouble() * total;
            int pick = 0;
            for (; pick < options.Count - 1; pick++)
            {
                roll -= options[pick].Weight;
                if (roll < 0) break;
            }

            var chosen = options[pick];
            var item = pt.Items[chosen.Item];
            if (item.Kind == "visit")
            {
                if (Visits.TryDecide(world, ctx, npc, planned: chosen.Lonely)) return item.Name ?? item.Id; // #357: sozinho e com a companhia abaixo da linha, a escolha do plano é a decisão de ir
            }
            else if (item.Kind == "talk")
            {
                if (SocialInteractions.TryInitiate(world, ctx, npc, freeWillBody: true)) return item.Name ?? item.Id;
            }
            else if (item.Kind == "outing")
            {
                if (PastimeOuting.Start(world, ctx, npc, item, pt.LeaveSlackMin, rng, nowMs))
                {
                    if (item.OncePerDay) { world.CareersLedger().MarkHabitDone(npc.Id.Value, item.DoneKey, nowMs / DayMs(world), nowMs); world.CareersChanged(); }
                    return item.Name ?? item.Id;
                }
            }
            else if (item.Invite is { } invite && Together(world, ctx, npc, item, invite, session, social, rng, nowMs) is { } together) return together; // #300: a dois (recusado, segue sozinho abaixo)
            else if (item.Invite is not null && session?.Item == item.Id && world.Careers?.SessionOf(npc.Id.Value) is { With: > 0 } && MateAtHome(world, npc) is not null) { } // #300: a TV a dois espera o outro voltar (do banheiro, da cozinha); quem saiu ou foi dormir deixa a pessoa seguir sozinha
            else if (SessionStart(world, npc, home, pt, chosen.Piece, item, session, rng, nowMs) is var (planned, sessionUntil)
                && ObjectUsage.Begin(world, ctx, npc, home.Id.Value, chosen.Piece, chosen.Use ?? item.Use, planned).IsSuccess)
            {
                if (npc.BodyTask is { } started) npc.SetBodyTask(started with { Auto = true }); // por vontade dela: o jogador a interrompe com um comando
                if (item.OncePerDay) { world.CareersLedger().MarkHabitDone(npc.Id.Value, item.DoneKey, nowMs / DayMs(world), nowMs); world.CareersChanged(); }
                if (sessionUntil > 0) { world.CareersLedger().SetSession(npc.Id.Value, item.Id, sessionUntil); world.CareersChanged(); }
                return NameOfUse(catalog.Find(pieces[chosen.Piece].Id)?.Uses, chosen.Use ?? item.Use) ?? item.Id;
            }

            options.RemoveAt(pick);
        }

        return null;
    }

    /// <summary>#297 (AD-326): o gosto da pessoa pelo passatempo: os traços (peso × (traço − 50)/50), a aspiração que ela tem (<see cref="MoodMechanic.AspirationOf"/>) e a prática (os pontos da habilidade × <c>perSkill</c>).
    /// Pode ser negativo (quem não tem o traço gosta menos); soma ao peso, que abaixo de zero tira o item do sorteio.</summary>
    private static double Taste(WorldState world, Npc npc, PlanTaste taste)
    {
        double w = 0;
        if (taste.Traits is { } traits)
            foreach (var (trait, weight) in traits) w += weight * (SocialInteractions.Trait(npc.Personality, trait) - 50) / 50.0;
        if (taste.Aspirations is { Count: > 0 } aspirations && MoodMechanic.AspirationOf(world, npc) is { } mine && aspirations.TryGetValue(mine.Id, out var bonus)) w += bonus;
        if (taste.Faith != 0 && FaithMechanic.LevelOf(world, npc, world.CurrentDate.TotalMilliseconds) is { } faith) w += taste.Faith * (faith - 50) / 50.0; // #305
        if (taste.PerSkill > 0) w += taste.PerSkill * npc.Skills.Get(new LivingWorld.Domain.Population.Skills.SkillType(taste.Skill));
        return w;
    }

    /// <summary>#300: o lazer com <c>invite</c>: antes de ligar a TV sozinha, a pessoa chama o cônjuge em casa e livre (não está num móvel nem ocupado, fora da pausa do par) para a atividade conjunta
    /// do catálogo social (ver TV junto no sofá); ele aceita ou recusa pelo mesmo sorteio do jogador. Ninguém é tirado do programa que já via, e ninguém liga a TV com a refeição da casa chegando (<see cref="MealAtHand"/>). Nulo se não há quem chamar.</summary>
    private static Npc? InviteTarget(WorldState world, Npc npc, SocialCatalog? social, string invite, long nowMs, bool continuing = false) =>
        social?.Find(invite) is { Joint: not null } def && !MealAtHand(world, npc, nowMs) && MateAtHome(world, npc) is { } mate && (!SocialInteractions.Sitting(world, mate, nowMs) || !continuing && SocialInteractions.Joins(def, mate))
        && (continuing || !SocialInteractions.CoolingDown(world, social, npc, mate, nowMs) && (!InProgram(world, mate, nowMs) || SocialInteractions.Joins(def, mate))) // #361: quem liga a TV chama o cônjuge que descansa no sofá (o lazer por vontade que a atividade junta, `joins`)
        && !CriticalNeeds.SeeksCare(world, mate, nowMs) // #363: entre um trecho e outro a necessidade do cônjuge também vem antes (a bexiga abaixo da faixa de procura vai ao vaso, e quem chamou espera); a hora cheia o tirava do sofá
        && SocialInteractions.Unavailable(world, social, def, npc, mate, nowMs) is null ? mate : null;

    /// <summary>#357 (AD-307): quantos pontos a necessidade do passatempo de visita está abaixo da linha <see cref="PlanLonely.Below"/> de quem está sem companhia em casa (<see cref="CompanyAtHome"/>); 0 com companhia, acima da linha ou sem o bloco.</summary>
    private static double LonelyGap(WorldState world, Npc npc, PlanPastime item, Building home, long nowMs)
    {
        if (item.Lonely is not { } lo || item.Need is not { } need) return 0;
        double gap = lo.Below - (HomeLife.Value(world, npc, need, nowMs) ?? 100);
        return gap > 0 && !CompanyAtHome(world, npc, home) ? gap : 0;
    }

    /// <summary>#357 (AD-307): a pessoa, em casa, está só e com a companhia abaixo da linha do passatempo de visita do dado: a ida à casa do vizinho que ela escolher é decisão (a do plano e a da procura de companhia da utilidade, a mesma regra).</summary>
    public static bool Lonely(WorldState world, Npc npc, long nowMs)
    {
        if (Of(world)?.Pastimes is not { } pt || HomeLife.HomeOf(world, npc) is not { } home || LivingWorld.Simulation.Players.PlayerGround.InsideBuilding(world, npc) != home.Id.Value) return false;
        foreach (var item in pt.Items)
            if (item.Kind == "visit" && LonelyGap(world, npc, item, home, nowMs) > 0) return true;
        return false;
    }

    /// <summary>#357: há alguém da casa acordado dentro de casa (com quem conversar sem sair). Quem mora só, ou ficou só (o cônjuge no turno, fora, dormindo), está sem companhia.</summary>
    private static bool CompanyAtHome(WorldState world, Npc npc, Building home)
    {
        if (npc.Household is not { } hid || world.FindHousehold(hid) is not { } household) return false;
        foreach (var id in household.Members)
            if (id != npc.Id && world.FindNpc(id) is { IsAlive: true } m && m.CurrentAction != ActionType.Sleep && LivingWorld.Simulation.Players.PlayerGround.InsideBuilding(world, m) == home.Id.Value) return true;
        return false;
    }

    /// <summary>#300: o cônjuge está no meio do próprio lazer (a sessão aberta do sofá, da estante): entre um trecho e outro o corpo fica livre por um passo, mas a sessão segue; o convite não o tira dela.</summary>
    private static bool InProgram(WorldState world, Npc mate, long nowMs) => world.Careers?.SessionOf(mate.Id.Value) is { } s && s.UntilMs - nowMs >= MinSegmentMs;

    /// <summary>#300: o lazer a dois. Sem sessão aberta deste lazer, a pessoa chama o cônjuge livre (<see cref="InviteTarget"/>); aceito, os dois abrem a mesma sessão (o tempo sorteado do lazer, <c>sessionMin</c>) marcada com o
    /// outro, e a atividade conjunta anda em trechos do catálogo (30 min): entre um trecho e outro a necessidade, a refeição e a cama vêm antes, como no lazer sozinho, e quem chega primeiro ao próximo trecho
    /// retoma os dois juntos sem novo convite (<see cref="SocialInteractions.Continue"/>). O cônjuge que não está livre no trecho deixa a pessoa seguir sozinha. Devolve o nome da atividade, ou nulo.</summary>
    private static string? Together(WorldState world, TickContext ctx, Npc npc, PlanPastime item, string invite, (string Item, long Left)? session, SocialCatalog? social, WorldRng rng, long nowMs)
    {
        if (social?.Find(invite) is not { } def) return null;
        bool continuing = session?.Item == item.Id;
        long with = continuing ? world.Careers?.SessionOf(npc.Id.Value)?.With ?? 0 : 0;
        if (continuing && with == 0) return null; // a sessão sozinha segue sozinha
        if (InviteTarget(world, npc, social, invite, nowMs, continuing) is not { } mate || continuing && mate.Id.Value != with) return null;
        if (continuing) return SocialInteractions.Continue(world, ctx, npc, mate, invite).IsSuccess ? def.Name : null;
        if (SocialInteractions.Start(world, ctx, npc, mate, invite) is not { IsSuccess: true, Value.Accepted: true }) return null;
        if (item.HasSession)
        {
            int minutes = item.SessionMinMin + (int)Math.Min(item.SessionMaxMin - item.SessionMinMin, Math.Floor(rng.NextDouble() * (item.SessionMaxMin - item.SessionMinMin + 1)));
            long until = nowMs + minutes * 60_000L;
            var ledger = world.CareersLedger();
            ledger.SetSession(npc.Id.Value, item.Id, until, mate.Id.Value);
            ledger.SetSession(mate.Id.Value, item.Id, until, npc.Id.Value);
            world.CareersChanged();
        }

        return def.Name;
    }

    /// <summary>#295: o trecho mais curto que ainda vale continuar a sessão (menos que isto, a sessão acaba e a pessoa escolhe outra coisa).</summary>
    private const long MinSegmentMs = 5 * 60_000L;

    /// <summary>#316: a refeição da casa está para começar: a janela de um hábito de comer junto (dela ou do cônjuge em casa) abre em até <c>waitMin</c> ou está aberta e ainda não cumprida, ou o cônjuge acabou de
    /// sentar à mesa (<c>joinEarlyMin</c>). Ninguém põe roupa para lavar com a comida indo para a mesa: o afazer fica para depois da refeição, e quem ia comer junto não se atrasa.</summary>
    internal static bool MealAtHand(WorldState world, Npc npc, long nowMs)
    {
        if (Of(world) is not { Habits.Count: > 0 } plan) return false;
        return MealOpen(world, npc, plan, nowMs) || MateAtHome(world, npc) is { } mate && MealOpen(world, mate, plan, nowMs);
    }

    private static bool MealOpen(WorldState world, Npc who, NeedPlan plan, long nowMs)
    {
        var windows = Windows(world, who, plan, nowMs);
        for (int hi = 0; hi < plan.Habits.Count; hi++)
        {
            var habit = plan.Habits[hi];
            if (habit.Together <= 0) continue;
            var (from, to) = windows[hi];
            long day = WindowDay(world, windows[hi]);
            if (nowMs >= to || DoneOn(world, who.Id.Value, habit.Id, day)) continue;
            if (nowMs >= OpenFrom(world, who, plan, habit, from, day, nowMs) - Min(habit.WaitMin)) return true;
        }

        return false;
    }

    /// <summary>#316: o passatempo <c>laundry</c>: a peça livre do uso de lavar que leva mais roupa (a máquina antes do tanque), do bloco <c>Clothes.laundry.loads</c>.</summary>
    internal static (int Piece, string Use)? LaundryPiece(WorldState world, Npc npc, Building home, ObjectCatalog catalog, IReadOnlyList<HomePiece> pieces)
    {
        if (Wardrobe.Rules(world) is not { } rules) return null;
        foreach (var (use, _) in rules.Laundry.Loads.OrderByDescending(l => l.Value).ThenBy(l => l.Key, StringComparer.Ordinal))
            if (FreePiece(world, npc, home, catalog, pieces, use) is { } free) return (free.Piece, use);
        return null;
    }

    /// <summary>A primeira peça da casa com o uso <paramref name="use"/>, no lugar, livre e com o que gastar.</summary>
    private static (int Piece, UseTarget Target)? FreePiece(WorldState world, Npc npc, Building home, ObjectCatalog catalog, IReadOnlyList<HomePiece> pieces, string use)
    {
        for (int i = 0; i < pieces.Count; i++)
        {
            if (pieces[i].Spot is null || catalog.Find(pieces[i].Id) is not { Uses: { } uses } || !HasUse(uses, use)) continue;
            if (ObjectUsage.Resolve(world, home.Id.Value, i, use).Value is not { } target || target.Use.Occupies && ObjectUsage.OccupiedBy(world, home.Id.Value, i, npc) is not null || ObjectUsage.Shortage(world, npc, target.Use, home) is not null) continue;
            if (FurnitureWear.Refusal(world, home.Id.Value, i, use) is not null) continue; // #428: a peça quebrada que recusa o uso (a máquina parada: lava-se à mão; a TV queimada) não é oferecida
            return (i, target);
        }

        return null;
    }

    /// <summary>#295: o trecho da sessão: o tempo do catálogo (não "até encher": quem está no programa continua com a diversão cheia), no máximo um <c>CheckMin</c> (a pessoa reconsidera tão
    /// seguido quanto à toa: a visita e a conversa não perdem a vez por causa da TV) e sem passar do fim da sessão.</summary>
    private static long Segment(ObjectUseDef use, PlanPastimes pt, long leftMs) => Math.Min(Math.Min(Math.Max(1, use.DurationMin), Math.Max(1, pt.CheckMin)) * 60_000L, leftMs);

    /// <summary>#295: o primeiro trecho do passatempo e o fim da sessão. O item da sessão aberta continua (o trecho do que falta, sem sortear de novo); outro item de sessão sorteia (RNG semeado do mundo) quanto a pessoa vai ficar nele;
    /// sem sessão, (0, 0): o uso de sempre.</summary>
    private static (long Planned, long Until) SessionStart(WorldState world, Npc npc, Building home, PlanPastimes pt, int piece, PlanPastime item, (string Item, long Left)? open, WorldRng rng, long nowMs)
    {
        if (!item.HasSession || ObjectUsage.Resolve(world, home.Id.Value, piece, item.Use).Value is not { } target) return (0, 0);
        if (open is { } o && o.Item == item.Id) return (Segment(target.Use, pt, o.Left), 0);
        int minutes = item.SessionMinMin + (int)Math.Min(item.SessionMaxMin - item.SessionMinMin, Math.Floor(rng.NextDouble() * (item.SessionMaxMin - item.SessionMinMin + 1)));
        long until = nowMs + minutes * 60_000L;
        return (Segment(target.Use, pt, until - nowMs), until);
    }

    /// <summary>#295: a sessão de passatempo aberta da pessoa (a TV que ela via), se ainda dá para continuar: o item existe no dado, vale agora, falta ao menos um trecho mínimo e a peça está livre. A que não dá sai do livro.
    /// Refeição, cama, turno e necessidade já foram vistos antes do passatempo (quem os tem não chega aqui): entre um trecho e outro, eles cortam a sessão. <paramref name="settled"/>: a sessão que acabou de acabar (até um <c>CheckMin</c>) e
    /// ainda daria para continuar; o sorteio lhe dá <c>SettleWeight</c> (a pessoa se acomoda num lazer pela noite em vez de pular de um para outro).</summary>
    private static (string Item, long Left)? OpenSession(WorldState world, Npc npc, PlanPastimes pt, Building home, ObjectCatalog catalog, IReadOnlyList<HomePiece> pieces, long nowMs, out string? settled)
    {
        settled = null;
        if (world.Careers?.SessionOf(npc.Id.Value) is not { } session) return null;
        long left = session.UntilMs - nowMs;
        PlanPastime? item = null;
        for (int i = 0; i < pt.Items.Count; i++)
            if (pt.Items[i].Id == session.Item) item = pt.Items[i];
        if (item is { Kind: "use", HasSession: true } && AllHold(world, npc, home, catalog, item.When, nowMs) && FreePiece(world, npc, home, catalog, pieces, item.Use) is not null)
        {
            if (left >= MinSegmentMs) return (item.Id, left);
            if (pt.SettleWeight > 0 && left > -Min(pt.CheckMin)) settled = item.Id;
        }

        if (world.Careers.ClearSession(npc.Id.Value)) world.CareersChanged();
        return null;
    }

    private static bool HasUse(IReadOnlyList<ObjectUseDef> uses, string id)
    {
        for (int i = 0; i < uses.Count; i++)
            if (uses[i].Id == id) return true;
        return false;
    }

    private static string? NameOfUse(IReadOnlyList<ObjectUseDef>? uses, string id)
    {
        if (uses is null) return null;
        for (int i = 0; i < uses.Count; i++)
            if (uses[i].Id == id) return uses[i].Name;
        return null;
    }

    /// <summary>A frase do passatempo (dado <c>texts.pastime</c>); nulo sem ela.</summary>
    public static string? SaidPastime(WorldState world, Npc npc, string use) =>
        Of(world) is { } plan ? Phrase(plan, "pastime", who: npc.GivenName, use: use) : null;

    /// <summary>#281 (17d): o aviso de quem o barulho acordou (dado <c>texts.noiseWoke</c>); nulo sem o texto.</summary>
    public static string? SaidNoise(WorldState world, Npc npc, string use, string? by = null) =>
        Of(world) is { } plan ? Phrase(plan, by is null ? "noiseWokeAnon" : "noiseWoke", who: npc.GivenName, use: use, by: by) : null; // playtest 15: o aviso diz DE QUEM foi o barulho (a Marina "acordou com o barulho: Lavar a louça" sem saber que era o Rafael)

    /// <summary>#325: o aviso da batida na porta trancada (dado <c>texts.knocked</c>: <c>{who}</c> bateu, <c>{by}</c> está lá dentro); nulo sem o texto.</summary>
    public static string? SaidKnock(WorldState world, Npc who, Npc inside) => Of(world) is { } plan ? Phrase(plan, "knocked", who: who.GivenName, by: inside.GivenName) : null;

    /// <summary>#279 (P1.3, P1-a): terminou de procurar vaga por passatempo (<paramref name="auto"/>: o corpo estava no jornal por vontade própria, não por ordem do jogador): quem decide sozinho se candidata, pelo mesmo caminho do jogador
    /// (<see cref="CareerWork.Pursue"/>: a vaga que mais lhe convém, a ida ao empregador e o horário dele). Leitura mandada pelo jogador só lista as vagas.</summary>
    internal static void AfterSearch(WorldState world, TickContext ctx, Npc npc, long nowMs, bool auto)
    {
        if (!auto || Of(world) is not { Pastimes: { ApplyAfterSearch: true } } || !CriticalNeeds.FreeWill(world, npc) || npc.ExtraNeeds is null) return;
        CareerWork.Pursue(world, ctx, npc, nowMs);
    }

    /// <summary>O instante em que a necessidade, hoje em <paramref name="value"/>, cai até <paramref name="line"/> (nulo se ela não cai).</summary>
    private static long? CrossingMs(Npc npc, string need, double value, double line, long nowMs) =>
        CriticalNeeds.LazyOf(npc, need) is { DecayRatePerHour: > 0 } lazy ? nowMs + (long)Math.Ceiling(Math.Max(0, value - line) / lazy.DecayRatePerHour * WorldMillis.PerHour) + 1 : null;

    // ---------------------------------------------------------------- metas de gasto

    /// <summary>A frase de <c>texts.&lt;key&gt;</c> do dado com os campos preenchidos (só os que vieram; sem alocar chaves a cada troca); nulo sem a frase.</summary>
    private static string? Phrase(NeedPlan plan, string key, string? who = null, string? item = null, string? what = null, string? use = null, string? reason = null, string? old = null, string? by = null)
    {
        if (plan.Texts is null || !plan.Texts.TryGetValue(key, out var text)) return null;
        if (who is not null) text = text.Replace("{who}", who);
        if (item is not null) text = text.Replace("{item}", item);
        if (what is not null) text = text.Replace("{what}", what);
        if (use is not null) text = text.Replace("{use}", use);
        if (reason is not null) text = text.Replace("{reason}", reason);
        if (old is not null) text = text.Replace("{old}", old);
        if (by is not null) text = text.Replace("{by}", by);
        return text;
    }

    internal static void Note(WorldState world, Npc npc, long nowMs, string? text)
    {
        if (text is null || CareerWork.CatalogOf(world) is not { } catalog) return;
        world.CareersLedger().Notify(nowMs, npc.Id.Value, npc.Household?.Value ?? 0, NoticeKind, text, 0, null, catalog.Rules.NoticeKeep);
        world.CareersChanged();
    }

    /// <summary>O texto de aviso do que a pessoa fez por antecipação (dado <c>texts.anticipated</c>); nulo sem o texto.</summary>
    public static string? SaidAnticipated(WorldState world, Npc npc, string what) =>
        Of(world) is { } plan ? Phrase(plan, "anticipated", who: npc.GivenName, what: what) : null;

    /// <summary>O texto do hábito cumprido (dado <c>texts.habit</c>); nulo sem o texto.</summary>
    public static string? SaidHabit(WorldState world, Npc npc, PlanHabit habit, string use) =>
        Of(world) is { } plan ? Phrase(plan, "habit", who: npc.GivenName, what: habit.Name, use: use) : null;

    /// <summary>O pedido <paramref name="parcel"/> da casa é do plano do dia (comprado por um morador pelo plano, e não uma compra do jogador)?</summary>
    private static bool Mine(Parcel parcel) => parcel.Buyer is not null;

    /// <summary>Os pedidos da casa ainda a caminho (na loja, na mão, no carro, com o entregador) ou esperando no depósito.</summary>
    private static int InFlight(Building home)
    {
        int n = 0;
        if (home.Edit?.Parcels is { } list)
            for (int i = 0; i < list.Count; i++)
                if (Mine(list[i])) n++;
        return n;
    }

    private static int Owned(Building home, ObjectCatalog catalog, string objectId)
    {
        int n = 0;
        if (home.Edit?.Parcels is { } parcels)
            for (int i = 0; i < parcels.Count; i++)
                if (parcels[i].Id == objectId || catalog.Making is not null && catalog.Home?.Item(parcels[i].Id)?.Includes(objectId) == true) n++;
        var pieces = HomeFurniture.Of(home, catalog);
        for (int i = 0; i < pieces.Count; i++)
            if (pieces[i].Spot is not null && (pieces[i].Id == objectId || catalog.Making is not null && catalog.Home?.Item(pieces[i].Id)?.Includes(objectId) == true)) n++; // #304: a peça que leva a outra embutida conta
        return n;
    }

    private static bool Holds(WorldState world, Npc npc, Building home, ObjectCatalog catalog, PlanClause c, long nowMs)
    {
        bool Band(double v) => (c.Below is null || v < c.Below) && (c.Above is null || v > c.Above);
        return c.Kind switch
        {
            "need" => HomeLife.Value(world, npc, c.Id, nowMs) is { } v && Band(v),
            "owns" => Owned(home, catalog, c.Id) is var n && (c.Max is null || n <= c.Max) && (c.Min is null || n >= c.Min),
            "spouse" => npc.Spouse is { } sp && world.FindNpc(sp) is { IsAlive: true } mate && mate.Household == npc.Household,
            "mood" => SocialInteractions.CatalogOf(world) is { } social && Band(SocialInteractions.Mood(world, social, npc, nowMs).Score),
            "faith" => FaithMechanic.LevelOf(world, npc, nowMs) is { } faith && Band(faith), // #305
            "weekday" => world.Calendar.WeekdayOf(nowMs / DayMs(world)) is var weekday && (c.Max is null || weekday <= c.Max) && (c.Min is null || weekday >= c.Min),
            "hour" => nowMs % DayMs(world) / (double)WorldMillis.PerHour is var hour && (c.Below is null || hour < c.Below) && (c.Above is null || hour >= c.Above),
            "trait" => Band(SocialInteractions.Trait(npc.Personality, c.Id)),
            "mark" => (world.Careers?.HomeMarked(home.Id.Value, c.Id) ?? false) is var on && (c.Max is null || (on ? 1 : 0) <= c.Max) && (c.Min is null || (on ? 1 : 0) >= c.Min), // #279 (15c): a marca da casa (a louça na pia): da cozinha, não de quem a sujou
            "moment" => MoodMechanic.HasMoment(world, npc, c.Id, nowMs) is var has && (c.Max is null || (has ? 1 : 0) <= c.Max) && (c.Min is null || (has ? 1 : 0) >= c.Min), // #279: o momento do humor vivo (1) ou não (0): quem acabou de lavar a louça não a lava de novo
            "workingAge" => CareerWork.WorkingAge(world, npc), // #279: o jornal de vagas é para quem está na idade de trabalhar (dado de Careers.rules)
            "unemployed" => !world.HasWork(npc), // #279: sem emprego (livro de carreiras e vínculo do mundo)
            "employed" => world.HasWork(npc),
            "laundry" => Wardrobe.HamperCount(world, npc) is var n && (c.Max is null || n <= c.Max) && (c.Min is null || n >= c.Min), // #316: as peças no cesto da casa
            "stock" => int.TryParse(c.Id, out var resource) && npc.Household is { } hid && world.FindHousehold(hid) is { } household && FoodSpoilage.UsableStock(world, household, resource, nowMs) is var units
                && (c.Max is null || units <= c.Max) && (c.Min is null || units >= c.Min), // #297: o que a casa tem de bom do recurso (cozinhar com capricho pede a comida crua e a falta da pronta)
            "outerDue" => Wardrobe.OuterDue(world, npc, nowMs) is var n && (c.Max is null || n <= c.Max) && (c.Min is null || n >= c.Min), // #359: o agasalho sujo de vez no cesto, com a lavagem cabendo antes de o dono precisar
            "needed" => (PregnancyBody.LeavesToPartner(world, npc, nowMs) ? 0 : Wardrobe.Needed(world, npc, nowMs)) is var n && (c.Max is null || n <= c.Max) && (c.Min is null || n >= c.Min), // #389: a peça de que alguém da casa precisa está no cesto (o único agasalho no frio, a roupa do turno), com a lavagem cabendo; #323: a gestante poupada a deixa ao marido em casa
            "spared" => (PregnancyBody.Spared(world, npc, nowMs) ? 1 : 0) is var sp && (c.Max is null || sp <= c.Max) && (c.Min is null || sp >= c.Min), // #323: a gestante poupada dos afazeres (fim da gravidez, enjoo forte): fica com o parceiro
            "broken" or "beauty" or "aspiration" or "worn" or FurnitureLack.Burnt => FurnitureLack.Holds(world, npc, home, catalog, c), // #299: a peça quebrada, o cômodo sem graça, a aspiração; #424: a peça gasta
            "walked" => Band(Making.WalkedHours(world, npc, nowMs)), // #304: as horas que a casa andou na semana, ao trabalho e às lojas
            "cramped" => npc.Household is { } hid && Making.Cramped(world, hid.Value, c.Id, nowMs), // #304: a peça que a casa quis e não coube
            _ => false,
        };
    }

    private static bool AllHold(WorldState world, Npc npc, Building home, ObjectCatalog catalog, IReadOnlyList<PlanClause> when, long nowMs, bool structuralOnly = false)
    {
        for (int i = 0; i < when.Count; i++)
        {
            if (structuralOnly && when[i].Kind is "need" or "mood" or "moment") continue; // #279: a experiência que deu o desejo passa; o desejo guardado fica
            if (!Holds(world, npc, home, catalog, when[i], nowMs)) return false;
        }
        return true;
    }

    private static PlanGoal? GoalFor(PlanGoals goals, string buy)
    {
        for (int i = 0; i < goals.Items.Count; i++)
            if (goals.Items[i].Buy == buy) return goals.Items[i];
        return null;
    }

    /// <summary>A reserva da casa: as contas abertas (com a multa) e as que o livro emite nos próximos <c>BillsAheadDays</c> dias (o valor fixo mais o uso medido até agora), mais a folga do dado. Só o que passa disto vira desejo
    /// (#350: os desejos guardam também a comida até a renda, <see cref="IncomeBudget.SpendingReserve"/>). <paramref name="aheadDays"/>: outra janela das contas (a de quem vive de renda fixa vai até o próximo pagamento).</summary>
    public static long ReserveOf(WorldState world, Npc npc, PlanGoals goals, long nowMs, int? aheadDays = null)
    {
        double reserve = goals.Reserve;
        if (npc.Household is { } hid && world.Careers is { Bills.Count: > 0 } books && CareerWork.CatalogOf(world) is { } catalog)
        {
            long day = nowMs / DayMs(world);
            foreach (var state in books.Bills)
            {
                if (state.Household != hid.Value) continue;
                if (state.Open > 0) reserve += state.Open + state.Fee;
                else if (state.NextIssueDay - day <= (aheadDays ?? goals.BillsAheadDays) && catalog.FindBill(state.Bill) is { } def) reserve += def.Fixed + state.Usage * def.PerHour;
            }
        }

        return (long)Math.Ceiling(reserve);
    }

    /// <summary>#362 (AD-299): o dinheiro da casa, as carteiras dos moradores vivos (ao menos a de <paramref name="npc"/>). A reserva (<see cref="ReserveOf"/>) é guardada uma vez pela casa, não uma em cada carteira.</summary>
    public static long HouseMoney(WorldState world, Npc npc)
    {
        long house = 0;
        if (npc.Household is { } hid && world.FindHousehold(hid) is { } household)
            foreach (var m in household.Members)
                if (world.FindNpc(m) is { IsAlive: true, Service: null } member) house += member.Wallet.Amount; // #192: sem a bolsa do criado
        return Math.Max(house, npc.Wallet.Amount);
    }

    /// <summary>#362 (AD-299): o que <paramref name="npc"/> pode gastar sem tocar a reserva da casa: o dinheiro da casa acima de <paramref name="reserve"/>, até o que vai na carteira dele. Quem mora só:
    /// a carteira acima da reserva, como antes; o casal deixa de guardar a mesma conta duas vezes (a compra do mercado, a roupa, os desejos da casa).</summary>
    /// <param name="theirs">#694: o que outros da casa ainda vão passar à carteira dele: soma ao que ele leva, não ao dinheiro da casa.</param>
    public static long AboveReserve(WorldState world, Npc npc, long reserve, long theirs = 0) => Math.Max(0, Math.Min(npc.Wallet.Amount + theirs, HouseMoney(world, npc) - reserve));

    /// <summary>#279: o orçamento da casa vale para quem compra, seja o plano ou o jogador: o cônjuge em casa e da mesma casa completa o que falta (até <c>helpShare</c> da carteira dele; a moeda só muda de mãos). Devolve o que ele passou
    /// (0 se nada) e quem ajudou; <paramref name="commit"/> falso só diz quanto poderia ajudar.</summary>
    private static Npc? HelpingSpouse(WorldState world, Npc npc) =>
        npc.Spouse is { } helper && world.FindNpc(helper) is { IsAlive: true } mate && mate.Household == npc.Household && CriticalNeeds.AtHomeNow(world, mate) ? mate : null;

    public static (long Helped, Npc? Partner) HelpWith(WorldState world, Npc npc, long shortfall, bool commit)
    {
        if (shortfall <= 0 || Of(world) is not { Goals: { HelpShare: > 0 } goals } || HelpingSpouse(world, npc) is not { } mate) return (0, null);
        long can = (long)Math.Floor(mate.Wallet.Amount * goals.HelpShare);
        if (can < shortfall) return (0, null);
        if (!commit) return (shortfall, mate);
        if (!mate.TryDebitWallet(new Money(shortfall)).IsSuccess) return (0, null);
        npc.CreditWallet(new Money(shortfall));
        return (shortfall, mate);
    }

    /// <summary>Quem comprou (o jogador também) o que a casa guardava dinheiro para comprar encerra a poupança: o dinheiro já foi gasto naquilo.</summary>
    public static void NoteBoughtBy(WorldState world, Npc npc, string objectId)
    {
        if (Of(world) is not { Goals: { } goals } || npc.Household is not { } hid || world.CareersLedger() is not { } ledger || ledger.SavingOf(hid.Value) is not { } saving) return;
        if ((HomeLife.HomeOf(world, npc) is { } home ? FurnitureLack.Wishes(goals, home) : goals.Items).FirstOrDefault(g => g.Id == saving.Goal)?.Buy != objectId) return;
        ledger.ClearSaving(hid.Value);
        world.CareersChanged();
    }

    /// <summary>#281: a hora de rever os desejos é quando a pessoa já está desperta há <c>ReviewAfterAwakeMin</c>, sem sono pedindo cama nem compromisso em cima (a mesma folga da tarde livre). Estado, não relógio.</summary>
    private static bool ReviewTime(WorldState world, Npc npc, PlanGoals goals, long anchor, long nowMs)
    {
        if (Rhythm.Rules(world) is not { } r || nowMs - anchor < Min(r.ReviewAfterAwakeMin) || Rhythm.WantsBed(world, npc, nowMs)) return false;
        return NextCommitment(world, npc, nowMs) is not { } next || next.Leave - nowMs >= Min(goals.RecheckMin);
    }

    /// <summary>As compras (#281: sem hora do relógio, ver <c>ReviewTime</c>): quem é adulto (idade do dado), está em casa e ninguém conduz pesa os desejos do dado. Cada desejo vale se o <c>When</c> vale, o dinheiro passa da
    /// reserva (<see cref="ReserveOf"/>) mais o preço e o sorteio semeado do dia (um por casa, meta e dia; a chance do dado mais o que a personalidade pesa) deixa; compra pelo caminho do jogador (<c>buy</c>, <c>deliver</c>), marca o
    /// pedido com o comprador e diz o motivo. <b>Uma compra por domicílio por dia</b> (registro canônico no livro: o cônjuge não compra outra na segunda olhada) e um pedido por vez na casa. Também põe no lugar o que chegou ao depósito.
    /// Devolve verdadeiro se fez algo.</summary>
    public static bool Goals(WorldState world, TickContext ctx, Npc npc, long nowMs)
    {
        if (Of(world) is not { Goals: { } goals } plan || npc.ControllerId is not null || world.ObjectCatalog is not { Home: { } homeCatalog } catalog || HomeLife.HomeOf(world, npc) is not { } home) return false;
        if (CareerWork.IsAway(world, npc) || !CriticalNeeds.AtHomeNow(world, npc)) return false; // quem não está em casa não faz o pedido nem põe a peça no lugar
        bool did = PlaceArrived(world, ctx, npc, home, catalog, homeCatalog, plan, nowMs);
        long anchor = Rhythm.AnchorMs(world, npc, nowMs), day = anchor / DayMs(world); // #281: o "dia" das compras é o da pessoa (o do acordar), não o do relógio
        if (InFlight(home) >= goals.MaxPending || npc.Household is not { } hid || npc.AgeYears(world.CurrentDate) < goals.MinAgeYears || world.Careers?.GoalBoughtOn(hid.Value, day) == true) return did; // as saídas baratas (estado canônico) primeiro
        if (!ReviewTime(world, npc, goals, anchor, nowMs)) return did;
        long reserve = IncomeBudget.SpendingReserve(world, npc, goals, nowMs); // #350: a reserva dos desejos conta a comida até a renda e a poupança de quem vive de renda fixa
        var ledger = world.CareersLedger();
        var saving = ledger.SavingOf(hid.Value);
        var wishes = FurnitureLack.Wishes(goals, home); // #745: com o que o fogo levou
        if (saving is not null && (day - saving.SinceDay > goals.SaveDays || wishes.All(g => g.Id != saving.Goal))) { ledger.ClearSaving(hid.Value); saving = null; world.CareersChanged(); } // a meta venceu ou saiu do dado
        var partner = goals.HelpShare > 0 ? HelpingSpouse(world, npc) : null; // #279: o cônjuge em casa ajuda (o mesmo caminho do jogador: HelpWith)
        long helpAvailable = partner is null ? 0 : (long)Math.Floor(partner.Wallet.Amount * goals.HelpShare);
        long house = HouseMoney(world, npc); // #362: a reserva é da casa, guardada uma vez (não uma em cada carteira)
        for (int gi = 0; gi < wishes.Count; gi++)
        {
            var goal = wishes[gi];
            bool mine = saving?.Goal == goal.Id; // a meta que a casa guarda dinheiro para comprar
            if (homeCatalog.Item(goal.Buy) is not { } item || !AllHold(world, npc, home, catalog, goal.When, nowMs, structuralOnly: mine)) // o desejo nascido de um momento (necessidade, humor, momento) dura até saveDays; só o que mudou de verdade (já tem, sem cônjuge, outro emprego) o apaga
            {
                if (mine) { ledger.ClearSaving(hid.Value); saving = null; world.CareersChanged(); } // o motivo passou: para de guardar
                continue;
            }

            bool small = saving is not null && !mine && item.Price <= saving.Price * goals.SmallShare; // #298: a compra pequena não espera a meta grande (a estante de 20 com a cama de 140 guardada)
            long floor = reserve + (saving is not null && !mine && !small ? saving.Price : 0); // as outras compras respeitam o que se guarda para a meta
            double chance = goal.Chance;
            if (goal.Traits is not null)
                foreach (var (trait, weight) in goal.Traits) chance += weight * (SocialInteractions.Trait(npc.Personality, trait) - 50) / 50.0 * goals.TraitScale;
            bool wants = mine || !TooSoonToWish(world, goals, goal, hid.Value, day) && world.Rng.OneShot($"goal-{hid.Value}-{goal.Id}-{day}").NextDouble() * 100 < chance; // quem guardava já decidiu: não sorteia de novo
            if (house - floor < item.Price || npc.Wallet.Amount + helpAvailable < item.Price) // a casa paga acima da reserva; o comprador leva na carteira (com a ajuda do cônjuge em casa)
            {
                if (wants && goal.Save && saving is null && HasRoom(home, catalog, homeCatalog, goal))
                {
                    ledger.SetSaving(hid.Value, goal.Id, item.Price, day); // a casa passa a guardar para isto
                    saving = ledger.SavingOf(hid.Value);
                    world.CareersChanged();
                    Note(world, npc, nowMs, Phrase(plan, "saving", who: npc.GivenName, item: catalog.Find(goal.Buy)?.Name ?? goal.Buy));
                }

                continue;
            }

            if (!wants) continue;
            if (!HasRoom(home, catalog, homeCatalog, goal) && Making.NoRoom(world, hid.Value, goal.Buy, nowMs)) continue; // #304: a falta de lugar fica lembrada; sem lugar em casa, ninguém compra; #299: a peça que substitui outra precisa caber no lugar da velha (quem troca o fogão mede antes)
            long shortfall = item.Price - npc.Wallet.Amount; // #279: o cônjuge completa o que falta (a moeda só muda de mãos); #362: a reserva fica na casa, em qualquer carteira
            long helped = shortfall > 0 ? HelpWith(world, npc, shortfall, commit: true).Helped : 0;
            var bought = HomeCommands.Apply(world, ctx, npc, home.Id.Value, $"buy:{goal.Buy}");
            if (!bought.IsSuccess)
            {
                if (helped > 0 && npc.TryDebitWallet(new Money(helped)).IsSuccess) partner!.CreditWallet(new Money(helped)); // não comprou: devolve
                continue;
            }

            if (mine) { ledger.ClearSaving(hid.Value); world.CareersChanged(); }
            if (helped > 0) Note(world, partner!, nowMs, Phrase(plan, "helped", who: partner!.GivenName, item: catalog.Find(goal.Buy)?.Name ?? goal.Buy, what: npc.GivenName));
            var parcels = home.Edit!.Parcels;
            int at = parcels.Count - 1; // sem função anônima: ela alocaria uma captura por desejo do catálogo, comprado ou não (#304)
            while (at >= 0 && (parcels[at].Id != goal.Buy || Mine(parcels[at]))) at--;
            if (at < 0) continue;
            Retag(world, home, at, npc.Id.Value); // o pedido é do plano: só ele o entrega e o põe no lugar
            world.CareersLedger().MarkGoalBought(hid.Value, day);
            world.CareersChanged();
            HomeHaulTrip.Dispatch(world, ctx, npc, home, parcels[at], nowMs); // #422: buscar a pé, de carro, com quem trabalha na loja ou a entrega, pela regra do dado; sem dar agora, fica na loja e a próxima olhada tenta de novo
            string name = catalog.Find(goal.Buy)?.Name ?? goal.Buy;
            string spouse = npc.Spouse is { } sp && world.FindNpc(sp) is { } mate ? mate.GivenName : "";
            string why = goal.Reason.Replace("{who}", npc.GivenName).Replace("{item}", name).Replace("{spouse}", spouse);
            Note(world, npc, nowMs, Phrase(plan, "bought", who: npc.GivenName, item: name, reason: why));
            return true;
        }

        return did;
    }

    /// <summary>#289 (AD-321): o desejo sem falta sentida (o <c>when</c> sem necessidade, humor nem momento) espera <c>wishGapDays</c> dias desde a última compra do plano da casa. Uma pessoa compra por falta, não por rotina.</summary>
    private static bool TooSoonToWish(WorldState world, PlanGoals goals, PlanGoal goal, long household, long day)
    {
        if (goals.WishGapDays <= 0 || world.Careers?.LastGoalDay(household) is not { } last || day - last >= goals.WishGapDays) return false;
        foreach (var c in goal.When)
            if (FurnitureLack.Felt(c.Kind)) return false; // a falta sentida (a cama que não descansa, o tédio, #299: a geladeira quebrada) não espera
        return true;
    }

    private sealed class RoomMemory
    {
        public Cities.CachedBuildingLayout? Layout;
        public readonly Dictionary<string, bool> Fits = [];
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Building, RoomMemory> RoomCache = new();

    /// <summary>A casa tem onde pôr a peça do desejo (<c>HomeFit.Nearest</c> não nulo)? A que substitui outra (<c>replaces</c>) conta com a velha fora (#299: antes comprava sem medir, e o fogão novo que não
    /// cabia ficava no depósito com o dinheiro gasto). Conta pura da planta e das peças: a resposta só muda quando a planta de agora muda (obra nova, ou o lote que vira a casa: #154), então vale por casa, peça, cômodo e peça trocada até lá
    /// (#281: o olhar das compras agora vale por horas e a busca varre a casa inteira). Não entra no snapshot nem no hash.</summary>
    internal static bool HasRoom(Building home, ObjectCatalog catalog, HomeCatalog homeCatalog, PlanGoal goal)
    {
        var memory = RoomCache.GetOrCreateValue(home);
        var layout = Cities.BuildingLayoutCache.Of(home);
        if (!ReferenceEquals(memory.Layout, layout)) { memory.Fits.Clear(); memory.Layout = layout; }
        string key = goal.Buy + "|" + goal.Room + "|" + goal.Replaces;
        if (memory.Fits.TryGetValue(key, out bool fits)) return fits;
        int old = goal.Replaces is { } replaced ? OldPiece(home, catalog, homeCatalog, replaced) : -1;
        return memory.Fits[key] = HomeFit.Nearest(home, catalog, homeCatalog, goal.Buy, 0, null, 0, goal.Room, ignore: old) is not null;
    }

    /// <summary>Muda a marca do comprador do pedido na posição <paramref name="index"/> (a marca é do prédio: o hash dos prédios e o cache da planta se renovam, como em qualquer mudança de pedido).</summary>
    internal static void Retag(WorldState world, Building home, int index, long? buyer)
    {
        var parcels = home.Edit!.Parcels;
        parcels[index] = parcels[index] with { Buyer = buyer };
        home.Edit.Touch();
        world.TouchBuildings();
    }

    /// <summary>O móvel velho que a peça nova substitui, a posição dele na casa (ou -1) e se está em uso.</summary>
    private static int OldPiece(Building home, ObjectCatalog catalog, HomeCatalog homeCatalog, string old)
    {
        var pieces = HomeFurniture.Of(home, catalog);
        for (int i = 0; i < pieces.Count; i++)
            if (pieces[i].Spot is not null && pieces[i].Id == old && homeCatalog.Item(old) is not null) return i;
        return -1;
    }

    /// <summary>O que o entregador deixou no depósito vai para onde cabe. A peça que substitui outra só vende a velha depois de saber que a nova cabe no lugar dela (ou em outro); se a velha está em uso, espera. O presente
    /// (<c>gift</c>) vale na entrega, para o cônjuge de quem comprou. Chamado também fora da hora das compras.</summary>
    private static bool PlaceArrived(WorldState world, TickContext ctx, Npc npc, Building home, ObjectCatalog catalog, HomeCatalog homeCatalog, NeedPlan plan, long nowMs)
    {
        if (InFlight(home) == 0) return false; // sem pedido do plano nesta casa não há o que entregar nem pôr no lugar (caminho quente)
        bool did = false;
        var parcels = home.Edit!.Parcels;
        List<int>? stuck = null;
        List<Parcel>? depot = null;
        List<int>? held = null, trunk = null;
        for (int i = 0; i < parcels.Count; i++)
        {
            var p = parcels[i];
            if (!Mine(p)) continue;
            if (p.Fetcher is not null) HomeHaulTrip.Heal(world, home, p); // #422: a ida que se perdeu solta o pedido
            if (p.Where == "shop" && p.ReadyAtMs <= nowMs) (stuck ??= []).Add(p.Seq);
            else if (p.Where == "depot") (depot ??= []).Add(p);
            else if (p.Where == "hands" && p.Carrier == npc.Id.Value) (held ??= []).Add(p.Seq); // #422: chegou em casa com o móvel nas mãos (a ida que não terminou no evento)
            else if (parcels[i] is { Where: "car", Fetcher: null }) (trunk ??= []).Add(p.Seq); // #503: ficou no porta-malas em casa (quem ajudava a tirar se perdeu na ida)
        }

        if (held is not null)
            foreach (int seq in held)
                if (HomeCommands.Apply(world, ctx, npc, home.Id.Value, $"drop:{seq}") is { IsSuccess: true } && HomeFreight.Find(home, seq) is { } dropped) { (depot ??= []).Add(dropped); did = true; }

        if (trunk is not null)
            foreach (int seq in trunk)
                if (HomeHaulTrip.UnloadAtHome(world, ctx, npc, home, seq) && HomeFreight.Find(home, seq) is { } unloaded) { (depot ??= []).Add(unloaded); did = true; }

        if (stuck is not null)
        {
            stuck.Sort();
            foreach (int seq in stuck)
            {
                if (HomeFreight.Find(home, seq) is not { } p) continue;
                if (HomeHaulTrip.Dispatch(world, ctx, npc, home, p, nowMs)) did = true; // #422: buscar ou pedir a entrega; a entrega que não coube no dia segue no dia seguinte
                if (HomeHaulTrip.IsAway(npc)) return did; // saiu para a loja: o resto espera a volta
            }
        }

        if (depot is null) return did;
        depot.Sort(static (a, b) => a.Seq.CompareTo(b.Seq));
        foreach (var parcel in depot)
        {
            var goal = plan.Goals is { } goals ? GoalFor(goals, parcel.Id) : null;
            string name = catalog.Find(parcel.Id)?.Name ?? parcel.Id;
            string oldNote = "";
            if (goal?.Replaces is { } old && OldPiece(home, catalog, homeCatalog, old) is var at && at >= 0)
            {
                // a peça nova toma o lugar da velha: antes de vender a velha, confere que a nova cabe com ela fora; em uso, espera a próxima olhada
                if (HomeFit.Nearest(home, catalog, homeCatalog, parcel.Id, 0, null, 0, goal.Room, ignore: at) is null)
                {
                    Giveup(world, npc, home, parcel, name, plan, nowMs);
                    did = true;
                    continue;
                }

                if (HomeCommands.Busy(world, home, at)) continue;
                bool broken = npc.Household is { } hid && FoodSpoilage.RepairCostOf(world, hid.Value, old) is not null; // #299: a loja não compra a peça quebrada: vai para o lixo
                bool rented = LivingWorld.Simulation.Phones.LeaseRules.IsFixture(home, catalog, at) && LivingWorld.Simulation.Phones.LeaseRules.BelongsToAnother(world, npc, home.Id.Value); // #1366: a do locador não rende nada
                if (HomeCommands.Apply(world, ctx, npc, home.Id.Value, broken || rented ? $"discard:{at}" : $"sell:{at}") is not { IsSuccess: true }) continue;
                oldNote = rented && !broken ? "" : Phrase(plan, broken ? "oldBroken" : "oldSold", old: catalog.Find(old)?.Name ?? old) ?? "";
                did = true;
            }

            string verb = goal?.Room is { Length: > 0 } room ? $"autoplace:{parcel.Seq}:{room}" : $"autoplace:{parcel.Seq}";
            if (HomeCommands.Apply(world, ctx, npc, home.Id.Value, verb) is not { IsSuccess: true })
            {
                Giveup(world, npc, home, parcel, name, plan, nowMs);
                did = true;
                continue;
            }

            did = true;
            ReleaseParcel(world, home, parcel);
            Note(world, npc, nowMs, Phrase(plan, "placed", who: npc.GivenName, item: name, old: oldNote));
            Gift(world, goal, parcel, nowMs);
        }

        return did;
    }

    /// <summary>#422: a casa já comprou pelo plano a peça que substitui <paramref name="obj"/> (na loja, a caminho ou no depósito): o conserto da velha não começa (quem troca a geladeira
    /// quebrada por uma nova não espera o técnico consertar a velha). Antes, só a entrega que chegava antes do técnico evitava pagar os dois.</summary>
    internal static bool ReplacementOrdered(WorldState world, LivingWorld.Domain.Population.Family.Household household, string obj)
    {
        if (Of(world) is not { Goals: { } goals } || household.Dwelling is not { } dwelling || world.FindBuilding(dwelling)?.Edit is not { Parcels.Count: > 0 } edit) return false;
        foreach (var p in edit.Parcels)
            if (Mine(p) && GoalFor(goals, p.Id)?.Replaces == obj) return true;
        return false;
    }

    /// <summary>#422: de volta da loja com o móvel (a pé ou de carro), quem o trouxe o põe no lugar agora, pela mesma regra do plano.</summary>
    internal static void PlaceNow(WorldState world, TickContext ctx, Npc npc, long nowMs)
    {
        if (Of(world) is not { } plan || npc.ControllerId is not null || world.ObjectCatalog is not { Home: { } homeCatalog } catalog || HomeLife.HomeOf(world, npc) is not { } home) return;
        PlaceArrived(world, ctx, npc, home, catalog, homeCatalog, plan, nowMs);
    }

    /// <summary>Não coube: fica no depósito para quem o puser (o jogador), e o plano não o tenta mais a cada despertar (a marca do comprador sai).</summary>
    private static void Giveup(WorldState world, Npc npc, Building home, Parcel parcel, string name, NeedPlan plan, long nowMs)
    {
        ReleaseParcel(world, home, parcel);
        Note(world, npc, nowMs, Phrase(plan, "nowhere", who: npc.GivenName, item: name));
    }

    private static void ReleaseParcel(WorldState world, Building home, Parcel parcel)
    {
        var parcels = home.Edit?.Parcels;
        int i = parcels?.FindIndex(p => p.Seq == parcel.Seq) ?? -1;
        if (i >= 0) Retag(world, home, i, null);
    }

    /// <summary>O presente vale na entrega: os efeitos da interação social do dado vão ao cônjuge de quem comprou.</summary>
    private static void Gift(WorldState world, PlanGoal? goal, Parcel parcel, long nowMs)
    {
        if (goal?.Gift is not { } gift || parcel.Buyer is not { } buyerId || world.FindNpc(new NpcId(buyerId)) is not { IsAlive: true } buyer || buyer.Spouse is not { } to
            || world.FindNpc(to) is not { IsAlive: true } receiver || SocialInteractions.CatalogOf(world) is not { } social || social.Find(gift) is not { } def) return;
        SocialInteractions.ApplyEffects(world, def.Effects, buyer, receiver, 1.0, nowMs, "gift");
        SocialInteractions.NotePair(world, gift, buyer, receiver, nowMs, accepted: true);
    }

    /// <summary>Quando a pessoa pode voltar a pôr algo no lugar: já em casa, agora; no trabalho, na volta do turno; fora, daqui a uma hora (a mesma regra de <see cref="Goals"/>, que não faz nada fora de casa).</summary>
    private static long HomeAgainMs(WorldState world, Npc npc, long nowMs)
    {
        if (world.Careers?.JobOf(npc.Id.Value) is { ReturnMs: > 0 } job && job.ReturnMs > nowMs) return job.ReturnMs;
        return CriticalNeeds.AtHomeNow(world, npc) ? nowMs : nowMs + WorldMillis.PerHour;
    }

    /// <summary>Quando olhar as compras: a hora do dado de hoje (ou de amanhã) e, com pedido a caminho, a chegada dele. Fora de casa nada se faz (<see cref="Goals"/> sai cedo): acorda na volta do turno ou na próxima hora, não a cada minuto.</summary>
    public static long NextGoalsMs(WorldState world, Npc npc, long nowMs)
    {
        if (Of(world) is not { Goals: { } goals } || npc.ExtraNeeds is null || npc.ControllerId is not null || HomeLife.HomeOf(world, npc) is not { } home) return long.MaxValue;
        long next = long.MaxValue;
        if (Rhythm.Rules(world) is { } r && npc.CurrentAction != ActionType.Sleep)
        {
            long anchor = Rhythm.AnchorMs(world, npc, nowMs);
            for (int k = 0; k < 2; k++) // a hora de rever (acordada há ReviewAfterAwakeMin) e a olhada de novo (se não estava em casa na primeira)
            {
                long at = anchor + Min(r.ReviewAfterAwakeMin) + k * Min(goals.RecheckMin);
                if (at > nowMs) { next = at; break; }
            }
        }

        if (home.Edit?.Parcels is not { Count: > 0 } parcels) return next;
        long homeAt = HomeAgainMs(world, npc, nowMs);
        for (int i = 0; i < parcels.Count; i++)
        {
            var p = parcels[i];
            if (!Mine(p)) continue;
            long at = p.Where switch
            {
                "courier" => Math.Max(p.DueMs + 60_000L, nowMs + 60_000L),
                "shop" when p.Fetcher is not null => long.MaxValue, // #422: alguém da casa já foi buscar
                "hands" when p.Carrier == npc.Id.Value => Math.Max(homeAt, nowMs + 60_000L), // #422: quem traz nas mãos o deixa ao chegar
                "depot" => Math.Max(homeAt, nowMs) + (homeAt <= nowMs ? Min(DepotWait(world, home, goals, p)) : 0),
                "shop" => Math.Max(Math.Max(p.ReadyAtMs, nowMs) + Min(goals.ShopRecheckMin), homeAt),
                _ => long.MaxValue,
            };
            next = Math.Min(next, at);
        }

        return next;
    }

    /// <summary>Minutos até olhar de novo um pedido no depósito: <c>PlaceMin</c>; se o móvel que ele substitui está em uso, <c>PlaceRetryMin</c> (sem despertar a cada minuto por horas).</summary>
    private static int DepotWait(WorldState world, Building home, PlanGoals goals, Parcel parcel)
    {
        if (GoalFor(goals, parcel.Id)?.Replaces is { } old && world.ObjectCatalog is { Home: { } hc } catalog && OldPiece(home, catalog, hc, old) is var at && at >= 0 && HomeCommands.Busy(world, home, at))
            return goals.PlaceRetryMin;
        return goals.PlaceMin;
    }
}
