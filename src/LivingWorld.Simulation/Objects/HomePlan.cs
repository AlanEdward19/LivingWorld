using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#277/#278 (AD-249, AD-250, ADR-0054): o plano do dia de quem decide sozinho. Em vez de agir quando uma barra cruza uma linha, a pessoa tem hora de refeição (<see cref="NeedPlan.Habits"/>), olha o que vem a seguir
/// (<see cref="NeedPlan.Anticipate"/>) e compra com um motivo (<see cref="NeedPlan.Goals"/>). Tudo vem do dado (<c>DayPlan</c>, bloco próprio do catálogo de vida); o motor só lê a hora do mundo, o estado e a personalidade, e sorteia
/// só pelo RNG semeado. <b>Hábito e antecipação são fatores de urgência</b> (<see cref="Pressures"/>): o nível abaixo do qual a necessidade pesa agora. A utilidade do mundo (<c>DecisionContext</c>) e o cuidado do sandbox
/// (<c>CriticalNeeds.OnWake</c>) leem a mesma urgência; nenhum dos dois chama o plano por fora. Estado que alimenta decisão é canônico (o livro lembra "já almocei hoje"); a única memória fora do livro é a conta pura das janelas
/// (chave completa em tupla de valores). Só roda para quem tem catálogo de necessidades (o sandbox): o mundo grande não paga nada.</summary>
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
        public readonly Dictionary<long, (long From, long To)[]> Days = [];
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Npc, WindowMemory> Memory = new();

    private static (long From, long To)[] Windows(WorldState world, Npc npc, NeedPlan plan, long day)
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

        if (memory.Days.TryGetValue(day, out var cached)) return cached;
        if (memory.Days.Count > 6) memory.Days.Clear();
        var windows = new (long From, long To)[plan.Habits.Count];
        bool off = DayOff(world, npc, day);
        for (int i = 0; i < windows.Length; i++)
        {
            var habit = plan.Habits[i];
            double shiftMin = memory.Base[i];
            if (plan.JitterMin > 0) shiftMin += (world.Rng.OneShot($"habit-{npc.Id.Value}-{habit.Id}-{day}").NextDouble() * 2 - 1) * plan.JitterMin * plan.DayJitterShare;
            if (habit.DayOffMin > 0 && off) shiftMin += habit.DayOffMin;
            long shift = (long)(shiftMin * 60_000);
            windows[i] = (day * DayMs(world) + (long)(habit.From * WorldMillis.PerHour) + shift, day * DayMs(world) + (long)(habit.To * WorldMillis.PerHour) + shift);
        }

        return memory.Days[day] = windows;
    }

    /// <summary>A janela do hábito no dia <paramref name="day"/> para esta pessoa, em ms do mundo: o dado, deslocado pelo que a personalidade pesa, por um sorteio fixo da pessoa e do dia, e na folga.</summary>
    public static (long From, long To) Window(WorldState world, Npc npc, NeedPlan plan, PlanHabit habit, long day)
    {
        var windows = Windows(world, npc, plan, day);
        for (int i = 0; i < windows.Length; i++)
            if (ReferenceEquals(plan.Habits[i], habit) || plan.Habits[i].Id == habit.Id) return windows[i];
        return default;
    }

    /// <summary>Folga: quem tem emprego e hoje não é dia de turno dele.</summary>
    private static bool DayOff(WorldState world, Npc npc, long day) =>
        world.Careers?.JobOf(npc.Id.Value) is { } job && CareerWork.CatalogOf(world) is { } catalog && catalog.Find(job.Career) is { } def
        && !CareerWork.IsWorkday(world, catalog, def.Levels[Math.Clamp(job.Level, 0, def.Levels.Count - 1)], day);

    // ---------------------------------------------------------------- "já almocei hoje" (canônico)

    private static HabitDone? DoneEntry(WorldState world, long npc, string habit)
    {
        if (world.Careers?.HabitsDone is not { } list) return null;
        foreach (var d in list)
            if (d.Npc == npc && d.Habit == habit) return d;
        return null;
    }

    private static bool DoneOn(WorldState world, long npc, string habit, long day) => DoneEntry(world, npc, habit) is { } d && d.Day == day;

    /// <summary>A pessoa atendeu <paramref name="need"/> agora: cada hábito dessa necessidade cuja janela está aberta (hoje) fica cumprido hoje. Estado do livro (alimenta a decisão), não memória.</summary>
    public static void NoteServed(WorldState world, Npc npc, string need, long nowMs)
    {
        if (Of(world) is not { } plan) return;
        long day = nowMs / DayMs(world);
        for (int hi = 0; hi < plan.Habits.Count; hi++)
        {
            var habit = plan.Habits[hi];
            if (habit.Need != need) continue;
            var (from, to) = Window(world, npc, plan, habit, day);
            if (nowMs < from || nowMs >= to) continue;
            var entry = DoneEntry(world, npc.Id.Value, habit.Id);
            if (entry is null) (world.CareersLedger().HabitsDone ??= []).Add(new HabitDone { Npc = npc.Id.Value, Habit = habit.Id, Day = day, AtMs = nowMs });
            else { entry.Day = day; entry.AtMs = nowMs; }
            world.CareersChanged();
        }
    }

    // ---------------------------------------------------------------- fatores de urgência

    /// <summary>A pressão do plano sobre uma necessidade: o nível abaixo do qual ela pesa agora (<see cref="Line"/>) e o hábito que a pede, se for ele.</summary>
    public readonly record struct Pressure(string Need, double Line, PlanHabit? Habit);

    private static readonly IReadOnlyList<Pressure> NoPressure = [];

    /// <summary>As necessidades que o plano pressiona agora (o hábito cuja janela está aberta e ainda não foi cumprida hoje; a antecipação do turno que vem), com o nível abaixo do qual elas pesam. É o único caminho do plano para a
    /// decisão: a utilidade do mundo e o <c>OnWake</c> do sandbox consomem a mesma lista. Vazia sem plano ou sem catálogo de necessidades.</summary>
    public static IReadOnlyList<Pressure> Pressures(WorldState world, Npc npc, long nowMs)
    {
        if (npc.ExtraNeeds is null || Of(world) is not { } plan) return NoPressure;
        List<Pressure>? list = null;
        long day = nowMs / DayMs(world);
        for (int hi = 0; hi < plan.Habits.Count; hi++)
        {
            var habit = plan.Habits[hi];
            var (from, to) = Window(world, npc, plan, habit, day);
            if (nowMs < from || nowMs >= to || DoneOn(world, npc.Id.Value, habit.Id, day)) continue;
            double line = habit.Below;
            if (habit.Together > 0 || habit.WaitMin > 0)
            {
                var mate = MateAtHome(world, npc);
                if (mate is not null && habit.Together > 0 && DoneEntry(world, mate.Id.Value, habit.Id) is { } done && done.Day == day && nowMs - done.AtMs <= Min(Math.Max(habit.WaitMin, 15))) line += habit.Together; // comer junto
                else if (mate is not null && habit.WaitMin > 0 && !DoneOn(world, mate.Id.Value, habit.Id, day) && Waiting(world, mate, plan, habit, day, nowMs, npc)) continue; // esperar o outro
            }

            (list ??= []).Add(new Pressure(habit.Need, line, habit));
        }

        if (plan.Anticipate is { } look && NextCommitment(world, npc, nowMs) is { } next && nowMs >= next.Leave - Min(look.LeadMin) && nowMs < next.Leave)
            foreach (var (need, margin) in look.Ordered)
                if (ProjectedLine(world, npc, need, margin, next, nowMs) is { } line)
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

    /// <summary>O cônjuge da casa, vivo e em casa (a refeição em dupla só vale com ele por perto).</summary>
    private static Npc? MateAtHome(WorldState world, Npc npc) =>
        npc.Spouse is { } sp && world.FindNpc(sp) is { IsAlive: true } mate && mate.Household == npc.Household && mate.CurrentAction != ActionType.Sleep && CriticalNeeds.AtHomeNow(world, mate) ? mate : null;

    /// <summary>A pessoa espera o cônjuge: a janela dele do mesmo hábito abre daqui a no máximo <c>WaitMin</c> minutos e ela ainda não tem fome de verdade (acima da linha de procura).</summary>
    private static bool Waiting(WorldState world, Npc mate, NeedPlan plan, PlanHabit habit, long day, long nowMs, Npc me)
    {
        var (mateFrom, _) = Window(world, mate, plan, habit, day);
        if (mateFrom <= nowMs || mateFrom - nowMs > Min(habit.WaitMin)) return false;
        double seek = CriticalNeeds.RulesOf(world)?.Seek is { } s && s.TryGetValue(habit.Need, out var line) ? line : 0;
        return (HomeLife.Value(world, me, habit.Need, nowMs) ?? 100) >= seek;
    }

    /// <summary>Quanto o nível cai (negativo) ou sobe até a volta do turno <paramref name="next"/>: a queda da necessidade no tempo fora, o que o cargo dá por hora e as pausas do cargo.</summary>
    private static double ShiftNet(WorldState world, Npc npc, string need, (long Start, long Leave) next)
    {
        if (world.Careers?.JobOf(npc.Id.Value) is not { } job || CareerWork.CatalogOf(world) is not { } catalog || catalog.Find(job.Career) is not { } def) return 0;
        var level = def.Levels[Math.Clamp(job.Level, 0, def.Levels.Count - 1)];
        double awayH = (next.Start - next.Leave) / (double)WorldMillis.PerHour + level.Hours + def.CommuteMin / 60.0;
        double net = CriticalNeeds.LazyOf(npc, need) is { } lazy ? -lazy.DecayRatePerHour * awayH : 0;
        foreach (var e in level.AwayEffects)
            if (e.Need == need) net += e.PerHour * level.Hours;
        if (level.Breaks is { } breaks)
            foreach (var b in breaks)
                if (b.AfterHours <= level.Hours)
                    foreach (var g in b.Gains)
                        if (g.Need == need) net += g.Amount;
        return net;
    }

    /// <summary>"Vou ficar N horas fora: chego à volta com pelo menos a margem?": o nível de hoje abaixo do qual a resposta é não (<c>margem − o que o turno muda</c>), de 0 a 100; nulo se a necessidade não existe para a pessoa.</summary>
    private static double? ProjectedLine(WorldState world, Npc npc, string need, double margin, (long Start, long Leave) next, long nowMs) =>
        HomeLife.Value(world, npc, need, nowMs) is null ? null : Math.Clamp(margin - ShiftNet(world, npc, need, next), 0, 100);

    /// <summary>Os instantes do próximo compromisso (turno): o começo e a saída de casa. Nulo sem emprego ou sem turno nos próximos dias. É conta do momento (sem memória): quem a muda (emprego, empregador, hora) muda o resultado.</summary>
    internal static (long Start, long Leave)? NextCommitment(WorldState world, Npc npc, long nowMs) =>
        world.Careers?.JobOf(npc.Id.Value) is not { ReturnMs: 0 } job || CareerWork.CatalogOf(world) is not { } catalog ? null : CareerWork.NextShift(world, catalog, job, nowMs);

    /// <summary>A pressão do plano sobre <paramref name="need"/> agora, ou nula.</summary>
    public static Pressure? PressureOn(WorldState world, Npc npc, string need, long nowMs)
    {
        foreach (var p in Pressures(world, npc, nowMs))
            if (p.Need == need) return p;
        return null;
    }

    /// <summary>A hora do hábito ou a janela de antes do turno chegou e alguma necessidade pressionada está abaixo da linha: quem está fora de casa (passeio, largo) volta para ela, como quem olha o relógio e vai jantar.</summary>
    public static bool CallsHome(WorldState world, Npc npc, long nowMs)
    {
        foreach (var p in Pressures(world, npc, nowMs))
            if ((HomeLife.Value(world, npc, p.Need, nowMs) ?? 100) < p.Line) return true;
        return false;
    }

    /// <summary>Quando olhar de novo por causa do plano: o começo da próxima janela de hábito e, dentro dela, o instante em que a necessidade ainda cheia cruza o nível (já abaixo, de novo em <c>HabitRetryMin</c>); com turno a
    /// caminho, a abertura da janela de antes dele e o instante em que a necessidade cruza a linha projetada. Nunca antes de <paramref name="nowMs"/> + 1 min. <c>long.MaxValue</c>: sem plano.</summary>
    public static long NextWakeMs(WorldState world, Npc npc, long nowMs)
    {
        if (Of(world) is not { } plan || npc.ExtraNeeds is null) return long.MaxValue;
        long next = long.MaxValue, today = nowMs / DayMs(world);
        for (int hi = 0; hi < plan.Habits.Count; hi++)
        {
            var habit = plan.Habits[hi];
            for (long day = today - 1; day <= today + 1; day++)
            {
                var (from, to) = Window(world, npc, plan, habit, day);
                if (to <= nowMs || DoneOn(world, npc.Id.Value, habit.Id, day)) continue;
                long at = from;
                if (nowMs >= from)
                {
                    double v = HomeLife.Value(world, npc, habit.Need, nowMs) ?? 100;
                    if (v < habit.Below) at = nowMs + Min(plan.HabitRetryMin); // o hábito pede e ainda não deu (ocupado): tenta de novo
                    else if (CrossingMs(npc, habit.Need, v, habit.Below, nowMs) is { } cross) at = cross;
                    else continue;
                    if (at >= to) continue;
                }

                next = Math.Min(next, Math.Max(at, nowMs + 60_000L));
                break;
            }
        }

        if (plan.Anticipate is { } look && NextCommitment(world, npc, nowMs) is { } commit)
        {
            long open = commit.Leave - Min(look.LeadMin);
            if (nowMs < open) next = Math.Min(next, open);
            else if (nowMs < commit.Leave)
                foreach (var (need, margin) in look.Ordered)
                {
                    if (ProjectedLine(world, npc, need, margin, commit, nowMs) is not { } line || HomeLife.Value(world, npc, need, nowMs) is not { } v) continue;
                    long at = v < line ? nowMs + Min(plan.HabitRetryMin) : CrossingMs(npc, need, v, line, nowMs) ?? long.MaxValue; // "chego à fome X?": acorda quando a projeção passa a dizer que não, não de 10 em 10 minutos
                    if (at < commit.Leave) next = Math.Min(next, Math.Max(at, nowMs + 60_000L));
                }
        }

        return next;
    }

    /// <summary>O instante em que a necessidade, hoje em <paramref name="value"/>, cai até <paramref name="line"/> (nulo se ela não cai).</summary>
    private static long? CrossingMs(Npc npc, string need, double value, double line, long nowMs) =>
        CriticalNeeds.LazyOf(npc, need) is { DecayRatePerHour: > 0 } lazy ? nowMs + (long)Math.Ceiling((value - line) / lazy.DecayRatePerHour * WorldMillis.PerHour) + 1 : null;

    // ---------------------------------------------------------------- metas de gasto

    private static string? Phrase(NeedPlan plan, string key, params (string Key, string Value)[] values)
    {
        if (plan.Texts is null || !plan.Texts.TryGetValue(key, out var text)) return null;
        foreach (var (k, v) in values) text = text.Replace("{" + k + "}", v);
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
        Of(world) is { } plan ? Phrase(plan, "anticipated", ("who", npc.GivenName), ("what", what)) : null;

    /// <summary>O texto do hábito cumprido (dado <c>texts.habit</c>); nulo sem o texto.</summary>
    public static string? SaidHabit(WorldState world, Npc npc, PlanHabit habit, string use) =>
        Of(world) is { } plan ? Phrase(plan, "habit", ("who", npc.GivenName), ("what", habit.Name), ("use", use)) : null;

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
        int n = home.Edit?.Parcels.Count(p => p.Id == objectId) ?? 0;
        foreach (var piece in HomeFurniture.Of(home, catalog))
            if (piece.Spot is not null && piece.Id == objectId) n++;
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
            "trait" => Band(SocialInteractions.Trait(npc.Personality, c.Id)),
            _ => false,
        };
    }

    /// <summary>A reserva da casa: as contas abertas (com a multa) e as que o livro emite nos próximos <c>BillsAheadDays</c> dias (o valor fixo mais o uso medido até agora), mais a folga do dado. Só o que passa disto vira desejo.</summary>
    public static long ReserveOf(WorldState world, Npc npc, PlanGoals goals, long nowMs)
    {
        double reserve = goals.Reserve;
        if (npc.Household is { } hid && world.Careers is { Bills.Count: > 0 } books && CareerWork.CatalogOf(world) is { } catalog)
        {
            long day = nowMs / DayMs(world);
            foreach (var state in books.Bills)
            {
                if (state.Household != hid.Value) continue;
                if (state.Open > 0) reserve += state.Open + state.Fee;
                else if (state.NextIssueDay - day <= goals.BillsAheadDays && catalog.FindBill(state.Bill) is { } def) reserve += def.Fixed + state.Usage * def.PerHour;
            }
        }

        return (long)Math.Ceiling(reserve);
    }

    /// <summary>A hora das compras (<c>CheckHour</c>, por <c>WindowHours</c> horas): quem é adulto (idade do dado), está em casa e ninguém conduz pesa os desejos do dado. Cada desejo vale se o <c>When</c> vale, o dinheiro passa da
    /// reserva (<see cref="ReserveOf"/>) mais o preço e o sorteio semeado do dia (um por casa, meta e dia; a chance do dado mais o que a personalidade pesa) deixa; compra pelo caminho do jogador (<c>buy</c>, <c>deliver</c>), marca o
    /// pedido com o comprador e diz o motivo. Um pedido por vez na casa. Também põe no lugar o que chegou ao depósito. Devolve verdadeiro se fez algo.</summary>
    public static bool Goals(WorldState world, TickContext ctx, Npc npc, long nowMs)
    {
        if (Of(world) is not { Goals: { } goals } plan || npc.ControllerId is not null || world.ObjectCatalog is not { Home: { } homeCatalog } catalog || HomeLife.HomeOf(world, npc) is not { } home) return false;
        if (!CriticalNeeds.AtHomeNow(world, npc)) return false; // quem não está em casa não faz o pedido nem põe a peça no lugar
        bool did = PlaceArrived(world, ctx, npc, home, catalog, homeCatalog, plan, nowMs);
        long day = nowMs / DayMs(world);
        int hour = (int)(nowMs % DayMs(world) / WorldMillis.PerHour);
        if (hour < goals.CheckHour || hour >= goals.CheckHour + goals.WindowHours || InFlight(home) >= goals.MaxPending || npc.Household is not { } hid) return did;
        if (npc.AgeYears(world.CurrentDate) < goals.MinAgeYears) return did;
        long reserve = ReserveOf(world, npc, goals, nowMs);
        foreach (var goal in goals.Items)
        {
            if (homeCatalog.Item(goal.Buy) is not { } item || goal.When.Any(c => !Holds(world, npc, home, catalog, c, nowMs))) continue;
            if (npc.Wallet.Amount < item.Price + reserve) continue;
            double chance = goal.Chance;
            if (goal.Traits is not null)
                foreach (var (trait, weight) in goal.Traits) chance += weight * (SocialInteractions.Trait(npc.Personality, trait) - 50) / 50.0 * goals.TraitScale;
            if (world.Rng.OneShot($"goal-{hid.Value}-{goal.Id}-{day}").NextDouble() * 100 >= chance) continue;
            if (goal.Replaces is null && HomeFit.Nearest(home, catalog, homeCatalog, goal.Buy, 0, null, 0, goal.Room) is null) continue; // sem lugar em casa, ninguém compra (a peça nova que substitui outra vale pela velha)
            var bought = HomeCommands.Apply(world, ctx, npc, home.Id.Value, $"buy:{goal.Buy}");
            if (!bought.IsSuccess) continue;
            var parcels = home.Edit!.Parcels;
            int at = parcels.FindLastIndex(p => p.Id == goal.Buy && !Mine(p));
            if (at < 0) continue;
            parcels[at] = parcels[at] with { Buyer = npc.Id.Value }; // o pedido é do plano: só ele o entrega e o põe no lugar
            world.CareersChanged();
            if (HomeCommands.Apply(world, ctx, npc, home.Id.Value, $"deliver:{parcels[at].Seq}") is { IsSuccess: false }) { } // sem entrega agora: fica na loja e a próxima olhada tenta de novo
            string name = catalog.Find(goal.Buy)?.Name ?? goal.Buy;
            string spouse = npc.Spouse is { } sp && world.FindNpc(sp) is { } mate ? mate.GivenName : "";
            string why = goal.Reason.Replace("{who}", npc.GivenName).Replace("{item}", name).Replace("{spouse}", spouse);
            Note(world, npc, nowMs, Phrase(plan, "bought", ("who", npc.GivenName), ("item", name), ("reason", why)));
            return true;
        }

        return did;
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
        foreach (var stuck in (home.Edit?.Parcels ?? []).Where(p => p.Where == "shop" && p.ReadyAtMs <= nowMs && Mine(p)).OrderBy(p => p.Seq).ToList())
            if (HomeCommands.Apply(world, ctx, npc, home.Id.Value, $"deliver:{stuck.Seq}") is { IsSuccess: true }) did = true; // a entrega que não coube no dia segue no dia seguinte
        foreach (var parcel in (home.Edit?.Parcels ?? []).Where(p => p.Where == "depot" && Mine(p)).OrderBy(p => p.Seq).ToList())
        {
            var goal = plan.Goals?.Items.FirstOrDefault(g => g.Buy == parcel.Id);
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
                if (HomeCommands.Apply(world, ctx, npc, home.Id.Value, $"sell:{at}") is not { IsSuccess: true }) continue;
                oldNote = Phrase(plan, "oldSold", ("old", catalog.Find(old)?.Name ?? old)) ?? "";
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
            Note(world, npc, nowMs, Phrase(plan, "placed", ("who", npc.GivenName), ("item", name), ("old", oldNote)));
            Gift(world, goal, parcel, nowMs);
        }

        return did;
    }

    /// <summary>Não coube: fica no depósito para quem o puser (o jogador), e o plano não o tenta mais a cada despertar (a marca do comprador sai).</summary>
    private static void Giveup(WorldState world, Npc npc, Building home, Parcel parcel, string name, NeedPlan plan, long nowMs)
    {
        ReleaseParcel(world, home, parcel);
        Note(world, npc, nowMs, Phrase(plan, "nowhere", ("who", npc.GivenName), ("item", name)));
    }

    private static void ReleaseParcel(WorldState world, Building home, Parcel parcel)
    {
        var parcels = home.Edit?.Parcels;
        int i = parcels?.FindIndex(p => p.Seq == parcel.Seq) ?? -1;
        if (i < 0) return;
        parcels![i] = parcels[i] with { Buyer = null };
        world.CareersChanged();
    }

    /// <summary>O presente vale na entrega: os efeitos da interação social do dado vão ao cônjuge de quem comprou.</summary>
    private static void Gift(WorldState world, PlanGoal? goal, Parcel parcel, long nowMs)
    {
        if (goal?.Gift is not { } gift || parcel.Buyer is not { } buyerId || world.FindNpc(new NpcId(buyerId)) is not { IsAlive: true } buyer || buyer.Spouse is not { } to
            || world.FindNpc(to) is not { IsAlive: true } receiver || SocialInteractions.CatalogOf(world) is not { } social || social.Find(gift) is not { } def) return;
        SocialInteractions.ApplyEffects(world, def.Effects, buyer, receiver, 1.0, nowMs, "gift");
        SocialInteractions.NotePair(world, gift, buyer, receiver, nowMs, accepted: true);
    }

    /// <summary>Quando olhar as compras: a hora do dado de hoje (ou de amanhã) e, com pedido a caminho, a chegada dele.</summary>
    public static long NextGoalsMs(WorldState world, Npc npc, long nowMs)
    {
        if (Of(world) is not { Goals: { } goals } || npc.ExtraNeeds is null || npc.ControllerId is not null || HomeLife.HomeOf(world, npc) is not { } home) return long.MaxValue;
        long next = long.MaxValue, day = nowMs / DayMs(world);
        for (long d = day; d <= day + 1 && next == long.MaxValue; d++)
            for (int k = 0; k < 2; k++) // a hora das compras e a olhada de novo (se não estava em casa na primeira)
            {
                long at = d * DayMs(world) + goals.CheckHour * (long)WorldMillis.PerHour + k * Min(goals.RecheckMin);
                if (at > nowMs) { next = at; break; }
            }

        foreach (var p in (home.Edit?.Parcels ?? []).Where(Mine))
            next = Math.Min(next, p.Where == "courier" ? Math.Max(p.DueMs + 60_000L, nowMs + 60_000L)
                : p.Where == "depot" ? nowMs + Min(DepotWait(world, home, goals, p))
                : p.Where == "shop" ? Math.Max(p.ReadyAtMs, nowMs) + Min(goals.ShopRecheckMin) : long.MaxValue);
        return next;
    }

    /// <summary>Minutos até olhar de novo um pedido no depósito: <c>PlaceMin</c>; se o móvel que ele substitui está em uso, <c>PlaceRetryMin</c> (sem despertar a cada minuto por horas).</summary>
    private static int DepotWait(WorldState world, Building home, PlanGoals goals, Parcel parcel)
    {
        if (goals.Items.FirstOrDefault(g => g.Buy == parcel.Id)?.Replaces is { } old && world.ObjectCatalog is { Home: { } hc } catalog && OldPiece(home, catalog, hc, old) is var at && at >= 0 && HomeCommands.Busy(world, home, at))
            return goals.PlaceRetryMin;
        return goals.PlaceMin;
    }
}
