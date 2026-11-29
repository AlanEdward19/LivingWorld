using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#277 (AD-249): o plano do dia de quem decide sozinho. Em vez de agir quando uma barra cruza uma linha, a pessoa tem hora de refeição (<see cref="NeedPlan.Habits"/>), olha o que vem a seguir
/// (<see cref="Anticipate"/>) e compra com um motivo (<see cref="Goals"/>). Tudo vem do dado <c>NeedCritical.plan</c>; o motor só lê a hora do mundo, o estado e a personalidade, e sorteia só pelo RNG semeado
/// (sem estado novo: o nível da necessidade diz se o hábito já foi cumprido; o sorteio do dia é a chave). Só roda para quem tem catálogo de necessidades (o sandbox): o mundo grande não paga nada.</summary>
public static class HomePlan
{
    public const string NoticeKind = "plan";

    public static NeedPlan? Of(WorldState world) => CriticalNeeds.RulesOf(world)?.Plan;

    private static long DayMs(WorldState world) => world.Calendar.HoursPerDay * (long)WorldMillis.PerHour;

    // ---------------------------------------------------------------- hábitos

    /// <summary>Memória do que é puro (a janela de cada hábito por pessoa e dia): derivada do dado, da personalidade e do emprego, nunca estado do mundo. O plano é lido a cada despertar de cada pessoa, então os sorteios
    /// semeados e as contas de traço saem uma vez por pessoa e por dia (sem isto o tick do sandbox custava 6 vezes mais).</summary>
    private sealed class WindowMemory
    {
        public NeedPlan? Plan;
        public int JobKey = -2;
        public double[] Base = [];
        public readonly Dictionary<long, (long From, long To)[]> Days = [];
        public long CommitKey;
        public bool CommitHas;
        public (long Start, long Leave)? Commit;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Npc, WindowMemory> Memory = new();

    private static (long From, long To)[] Windows(WorldState world, Npc npc, NeedPlan plan, long day)
    {
        int jobKey = world.Careers?.JobOf(npc.Id.Value) is { } job ? HashCode.Combine(job.Career, job.Level) : -1;
        var memory = Memory.GetOrCreateValue(npc);
        if (!ReferenceEquals(memory.Plan, plan) || memory.JobKey != jobKey)
        {
            memory.Plan = plan;
            memory.JobKey = jobKey;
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
            if (plan.JitterMin > 0) shiftMin += (world.Rng.OneShot($"habit-{npc.Id.Value}-{habit.Id}-{day}").NextDouble() * 2 - 1) * plan.JitterMin / 3.0;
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

    /// <summary>O hábito que a hora pede agora: dentro da janela e com a necessidade abaixo do nível; o de maior falta primeiro. Nulo se nenhum.</summary>
    public static PlanHabit? Due(WorldState world, Npc npc, long nowMs)
    {
        if (Of(world) is not { Habits.Count: > 0 } plan) return null;
        long day = nowMs / DayMs(world);
        PlanHabit? best = null;
        double gap = 0;
        foreach (var habit in plan.Habits)
        {
            var (from, to) = Window(world, npc, plan, habit, day);
            if (nowMs < from || nowMs >= to || HomeLife.Value(world, npc, habit.Need, nowMs) is not { } v) continue;
            double g = habit.Below - v;
            if (g > gap) (best, gap) = (habit, g);
        }

        return best;
    }

    /// <summary>Quando olhar de novo por causa dos hábitos: o começo da próxima janela; dentro dela, o instante em que a necessidade ainda cheia cruza o nível (ou o começo da próxima). Cumprido ou não, nunca antes de
    /// <paramref name="nowMs"/> + 1 min. <c>long.MaxValue</c>: sem plano.</summary>
    public static long NextWakeMs(WorldState world, Npc npc, long nowMs)
    {
        if (Of(world) is not { } plan || npc.ExtraNeeds is null) return long.MaxValue;
        long next = long.MaxValue, today = nowMs / DayMs(world);
        foreach (var habit in plan.Habits)
            for (long day = today - 1; day <= today + 1; day++)
            {
                var (from, to) = Window(world, npc, plan, habit, day);
                if (to <= nowMs) continue;
                long at = from;
                if (nowMs >= from)
                {
                    double v = HomeLife.Value(world, npc, habit.Need, nowMs) ?? 100;
                    if (v < habit.Below) at = nowMs + 20 * 60_000L; // o hábito pede e ainda não deu (ocupado): tenta de novo
                    else if (CriticalNeeds.LazyOf(npc, habit.Need) is { DecayRatePerHour: > 0 } need) at = nowMs + (long)Math.Ceiling((v - habit.Below) / need.DecayRatePerHour * WorldMillis.PerHour) + 1;
                    else continue;
                    if (at >= to) continue;
                }

                next = Math.Min(next, Math.Max(at, nowMs + 60_000L));
                break;
            }

        return next;
    }

    // ---------------------------------------------------------------- antecipação

    /// <summary>Os instantes do próximo compromisso (turno): o começo e a saída de casa. Nulo sem emprego ou sem turno nos próximos dias.</summary>
    private static (long Start, long Leave)? NextCommitment(WorldState world, Npc npc, long nowMs)
    {
        if (world.Careers?.JobOf(npc.Id.Value) is not { ReturnMs: 0 } job || CareerWork.CatalogOf(world) is not { } catalog) return null;
        var memory = Memory.GetOrCreateValue(npc); // o próximo turno só muda com o emprego, o último turno cumprido ou a hora: lembra por hora cheia
        long key = HashCode.Combine(job.ShiftDay, job.Career, job.Level, nowMs / WorldMillis.PerHour);
        if (memory.CommitKey == key && memory.CommitHas) return memory.Commit;
        memory.CommitKey = key;
        memory.CommitHas = true;
        return memory.Commit = CareerWork.NextShift(world, catalog, job, nowMs);
    }

    /// <summary>Faltam no máximo <c>LeadMin</c> minutos para sair para o turno: o que não aguenta até a volta (<c>Needs</c> abaixo do nível) é cuidado já, na fila, a mais baixa primeiro. Devolve quantos usos começaram.</summary>
    public static int Anticipate(WorldState world, TickContext ctx, Npc npc, long nowMs, int max)
    {
        if (Of(world)?.Anticipate is not { } look || NextCommitment(world, npc, nowMs) is not { } next) return 0;
        if (nowMs < next.Leave - look.LeadMin * 60_000L || nowMs >= next.Leave) return 0;
        int started = 0;
        foreach (var (id, level) in look.Needs.OrderBy(kv => (HomeLife.Value(world, npc, kv.Key, nowMs) ?? 100) - kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (started >= max) break;
            if ((HomeLife.Value(world, npc, id, nowMs) ?? 100) >= level || ObjectUsage.TryCritical(world, ctx, npc, id, queue: started > 0) is not { } use) continue;
            started++;
            if (npc.ControllerId is not null) Note(world, npc, nowMs, $"{npc.GivenName} se adiantou antes do turno: {use}.");
        }

        return started;
    }

    /// <summary>A hora do hábito ou a janela de antes do turno chegou e há com que se ocupar: quem está fora de casa (passeio, largo) volta para ela, como quem olha o relógio e vai jantar.</summary>
    public static bool CallsHome(WorldState world, Npc npc, long nowMs)
    {
        if (npc.ExtraNeeds is null || Of(world) is not { } plan) return false;
        if (Due(world, npc, nowMs) is not null) return true;
        return plan.Anticipate is { } look && NextCommitment(world, npc, nowMs) is { } next && nowMs >= next.Leave - look.LeadMin * 60_000L && nowMs < next.Leave
            && look.Needs.Any(kv => (HomeLife.Value(world, npc, kv.Key, nowMs) ?? 100) < kv.Value);
    }

    /// <summary>Quando acordar para olhar o próximo turno: <c>LeadMin</c> antes da saída (ou agora, dentro da janela, de 10 em 10 minutos até a saída).</summary>
    public static long NextAnticipationMs(WorldState world, Npc npc, long nowMs)
    {
        if (Of(world)?.Anticipate is not { } look || npc.ExtraNeeds is null || NextCommitment(world, npc, nowMs) is not { } next) return long.MaxValue;
        long open = next.Leave - look.LeadMin * 60_000L;
        if (nowMs < open) return open;
        return nowMs < next.Leave ? Math.Min(next.Leave, nowMs + 10 * 60_000L) : long.MaxValue;
    }

    // ---------------------------------------------------------------- metas de gasto

    private static void Note(WorldState world, Npc npc, long nowMs, string text)
    {
        if (CareerWork.CatalogOf(world) is not { } catalog) return;
        world.CareersLedger().Notify(nowMs, npc.Id.Value, npc.Household?.Value ?? 0, NoticeKind, text, 0, null, catalog.Rules.NoticeKeep);
        world.CareersChanged();
    }

    /// <summary>O pedido <paramref name="seq"/> da casa é do plano do dia (e não uma compra do jogador)?</summary>
    private static bool Mine(WorldState world, Building home, int seq) => world.Careers?.PlanParcels?.Contains($"{home.Id.Value}:{seq}") == true;

    /// <summary>Os pedidos da casa ainda a caminho (na loja, na mão, no carro, com o entregador) ou esperando no depósito.</summary>
    private static int InFlight(WorldState world, Building home) => home.Edit?.Parcels.Count(p => Mine(world, home, p.Seq)) ?? 0;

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

    /// <summary>A hora das compras (<c>CheckHour</c>): em casa, a pessoa pesa os desejos do dado. Cada desejo vale se o <c>When</c> vale, o dinheiro passa da reserva mais o preço e o sorteio semeado do dia (chance
    /// do dado mais o que a personalidade pesa) deixa; compra pelo caminho do jogador (<c>buy</c>, <c>deliver</c>) e diz o motivo. Um pedido por vez na casa. Também põe no lugar o que chegou ao depósito.
    /// Devolve verdadeiro se fez algo.</summary>
    public static bool Goals(WorldState world, TickContext ctx, Npc npc, long nowMs)
    {
        if (Of(world) is not { Goals: { } goals } || npc.ControllerId is not null || world.ObjectCatalog is not { Home: { } homeCatalog } catalog || HomeLife.HomeOf(world, npc) is not { } home) return false;
        bool did = PlaceArrived(world, ctx, npc, home, catalog, homeCatalog, nowMs);
        long day = nowMs / DayMs(world);
        int hour = (int)(nowMs % DayMs(world) / WorldMillis.PerHour);
        if (hour < goals.CheckHour || hour >= goals.CheckHour + 2 || InFlight(world, home) >= goals.MaxPending || npc.Household is not { } hid) return did;
        foreach (var goal in goals.Items)
        {
            if (homeCatalog.Item(goal.Buy) is not { } item || goal.When.Any(c => !Holds(world, npc, home, catalog, c, nowMs))) continue;
            if (npc.Wallet.Amount < item.Price + goals.Reserve) continue;
            double chance = goal.Chance;
            if (goal.Traits is not null)
                foreach (var (trait, weight) in goal.Traits) chance += weight * (SocialInteractions.Trait(npc.Personality, trait) - 50) / 50.0 * 100;
            if (world.Rng.OneShot($"goal-{npc.Id.Value}-{goal.Id}-{day}").NextDouble() * 100 >= chance) continue;
            if (goal.Replaces is null && HomeFit.Nearest(home, catalog, homeCatalog, goal.Buy, 0, null, 0, goal.Room) is null) continue; // sem lugar em casa, ninguém compra (a peça nova que substitui outra vale pela velha)
            var bought = HomeCommands.Apply(world, ctx, npc, home.Id.Value, $"buy:{goal.Buy}");
            if (!bought.IsSuccess) continue;
            var parcel = home.Edit?.Parcels.OrderByDescending(p => p.Seq).FirstOrDefault(p => p.Id == goal.Buy);
            if (parcel is not null) (world.CareersLedger().PlanParcels ??= []).Add($"{home.Id.Value}:{parcel.Seq}"); // o pedido é do plano: só ele o entrega e o põe no lugar
            if (parcel is not null && HomeCommands.Apply(world, ctx, npc, home.Id.Value, $"deliver:{parcel.Seq}") is { IsSuccess: false }) { } // sem entrega agora: fica na loja e a próxima olhada tenta de novo
            string name = catalog.Find(goal.Buy)?.Name ?? goal.Buy;
            string spouse = npc.Spouse is { } sp && world.FindNpc(sp) is { } mate ? mate.GivenName : "";
            Note(world, npc, nowMs, $"{npc.GivenName} comprou {name}: " + goal.Reason.Replace("{who}", npc.GivenName).Replace("{item}", name).Replace("{spouse}", spouse));
            if (goal.Gift is { } gift && npc.Spouse is { } to && world.FindNpc(to) is { IsAlive: true } receiver && SocialInteractions.CatalogOf(world) is { } social && social.Find(gift) is { } def)
            {
                SocialInteractions.ApplyEffects(world, def.Effects, npc, receiver, 1.0, nowMs, "gift");
                SocialInteractions.NotePair(world, gift, npc, receiver, nowMs, accepted: true);
            }

            return true;
        }

        return did;
    }

    /// <summary>O que o entregador deixou no depósito vai para onde cabe (e o móvel que ele substitui sai, vendido à loja). Chamado também fora da hora das compras.</summary>
    private static bool PlaceArrived(WorldState world, TickContext ctx, Npc npc, Building home, ObjectCatalog catalog, HomeCatalog homeCatalog, long nowMs)
    {
        bool did = false;
        foreach (var stuck in (home.Edit?.Parcels ?? []).Where(p => p.Where == "shop" && p.ReadyAtMs <= nowMs && Mine(world, home, p.Seq)).OrderBy(p => p.Seq).ToList())
            if (HomeCommands.Apply(world, ctx, npc, home.Id.Value, $"deliver:{stuck.Seq}") is { IsSuccess: true }) did = true; // a entrega que não coube no dia segue no dia seguinte
        foreach (var parcel in (home.Edit?.Parcels ?? []).Where(p => p.Where == "depot" && Mine(world, home, p.Seq)).OrderBy(p => p.Seq).ToList())
        {
            var goal = Of(world)?.Goals?.Items.FirstOrDefault(g => g.Buy == parcel.Id);
            string name = catalog.Find(parcel.Id)?.Name ?? parcel.Id;
            string text = "";
            if (goal?.Replaces is { } old)
            {
                // a peça nova toma o lugar da velha: a velha sai primeiro (vendida à loja); se alguém a usa agora, espera a próxima olhada (sem tentar pôr, que é a conta cara)
                var pieces = HomeFurniture.Of(home, catalog);
                int at = -1;
                for (int i = 0; i < pieces.Count && at < 0; i++)
                    if (pieces[i].Spot is not null && pieces[i].Id == old && homeCatalog.Item(old) is not null) at = i;
                if (at >= 0)
                {
                    if (HomeCommands.Busy(world, home, at) || HomeCommands.Apply(world, ctx, npc, home.Id.Value, $"sell:{at}") is not { IsSuccess: true }) continue;
                    text = $" {catalog.Find(old)?.Name ?? old} velho foi vendido à loja.";
                    did = true;
                }
            }

            string verb = goal?.Room is { Length: > 0 } room ? $"autoplace:{parcel.Seq}:{room}" : $"autoplace:{parcel.Seq}";
            if (HomeCommands.Apply(world, ctx, npc, home.Id.Value, verb) is not { IsSuccess: true })
            {
                world.Careers?.PlanParcels?.Remove($"{home.Id.Value}:{parcel.Seq}"); // não coube: fica no depósito para quem o puser (o jogador), e o plano não o tenta mais a cada despertar
                Note(world, npc, nowMs, $"{npc.GivenName} não achou onde pôr {name}: ficou no depósito.");
                did = true;
                continue;
            }

            did = true;
            world.Careers?.PlanParcels?.Remove($"{home.Id.Value}:{parcel.Seq}");
            Note(world, npc, nowMs, $"{npc.GivenName} pôs {name} no lugar.{text}");
        }

        return did;
    }

    /// <summary>Quando olhar as compras: a hora do dado de hoje (ou de amanhã) e, com pedido a caminho, a chegada dele.</summary>
    public static long NextGoalsMs(WorldState world, Npc npc, long nowMs)
    {
        if (Of(world)?.Goals is not { } goals || npc.ExtraNeeds is null || npc.ControllerId is not null || HomeLife.HomeOf(world, npc) is not { } home) return long.MaxValue;
        long next = long.MaxValue, day = nowMs / DayMs(world);
        for (long d = day; d <= day + 1 && next == long.MaxValue; d++)
            for (int k = 0; k < 2; k++) // a hora das compras e meia hora depois (se não estava em casa na primeira)
            {
                long at = d * DayMs(world) + goals.CheckHour * (long)WorldMillis.PerHour + k * 30 * 60_000L;
                if (at > nowMs) { next = at; break; }
            }

        foreach (var p in (home.Edit?.Parcels ?? []).Where(p => Mine(world, home, p.Seq)))
            next = Math.Min(next, p.Where == "courier" ? Math.Max(p.DueMs + 60_000L, nowMs + 60_000L) : p.Where == "depot" ? nowMs + 60_000L : p.Where == "shop" ? Math.Max(p.ReadyAtMs, nowMs) + WorldMillis.PerHour : long.MaxValue);
        return next;
    }
}
