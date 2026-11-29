using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#268: a necessidade crítica do corpo conduzido, tudo pelo dado <c>NeedCritical</c> (limiar por necessidade, de sempre ou do catálogo). Duas coisas: o aviso <c>need-critical</c> (um
/// tipo de aviso que o cenário põe em <c>stopKinds</c>, e então o tempo desce a 1×) e o livre-arbítrio, como no Sims: o corpo sem ordem do jogador, com a necessidade crítica, se cuida sozinho
/// (usa o móvel da casa que a atende) em vez de passar a noite com a bexiga a 4. O jogador liga e desliga no HUD; uma ordem dele (andar, usar, fila) sempre vence.</summary>
public static class CriticalNeeds
{
    public const string NoticeKind = "need-critical";
    public const string AutoKind = "need-auto";

    public static NeedCritical? RulesOf(WorldState world) => HomeLife.Catalog(world)?.Critical;

    /// <summary>O livre-arbítrio do corpo está ligado? O padrão é do dado; o livro guarda só quem inverteu o padrão.</summary>
    public static bool FreeWill(WorldState world, Npc npc) =>
        RulesOf(world) is { } rules && rules.FreeWillDefault != (world.Careers?.FreeWillSet.Contains(npc.Id.Value) == true);

    public static void SetFreeWill(WorldState world, Npc npc, bool on)
    {
        if (RulesOf(world) is not { } rules) return;
        var ledger = world.CareersLedger();
        bool flipped = rules.FreeWillDefault != on;
        ledger.FreeWillSet.Remove(npc.Id.Value);
        if (flipped)
        {
            int at = ledger.FreeWillSet.FindIndex(id => id > npc.Id.Value);
            if (at < 0) ledger.FreeWillSet.Add(npc.Id.Value); else ledger.FreeWillSet.Insert(at, npc.Id.Value);
        }

        world.CareersChanged();
    }

    private static LazyNeed? LazyOf(Npc npc, string id) => id switch
    {
        "hunger" => npc.HungerNeed,
        "thirst" => npc.ThirstNeed,
        "sleep" => npc.SleepNeed,
        "social" => npc.SocialNeed,
        _ => npc.ExtraNeeds is { } extra && extra.TryGetValue(id, out var need) ? need : null,
    };

    /// <summary>As necessidades críticas de agora, a mais abaixo do limiar primeiro (empate: id).</summary>
    public static IReadOnlyList<(string Id, double Value, double Line)> Now(WorldState world, Npc npc, long ms)
    {
        var list = new List<(string Id, double Value, double Line)>();
        if (RulesOf(world) is not { } rules) return list;
        foreach (var (id, line) in rules.Below)
            if (HomeLife.Value(world, npc, id, ms) is { } value && value < line) list.Add((id, value, line));
        list.Sort((a, b) =>
        {
            int by = (b.Line - b.Value).CompareTo(a.Line - a.Value);
            return by != 0 ? by : string.CompareOrdinal(a.Id, b.Id);
        });
        return list;
    }

    /// <summary>#270: a hora de deitar do dado (<c>Bedtime</c>) é agora? A janela pode virar a meia-noite.</summary>
    private static bool InBedtime(WorldState world, NeedBedtime bed, long ms)
    {
        int hod = (int)(ms / WorldMillis.PerHour % world.Calendar.HoursPerDay);
        return bed.FromHour <= bed.ToHour ? hod >= bed.FromHour && hod < bed.ToHour : hod >= bed.FromHour || hod < bed.ToHour;
    }

    /// <summary>Quando olhar de novo: o instante em que a necessidade que ainda cai cruza o limiar; já cruzou, de hora em hora (a autonomia tenta de novo se não achou como); a hora de deitar (#270) também
    /// acorda. <c>long.MaxValue</c>: nada.</summary>
    public static long NextCheckMs(WorldState world, Npc npc, long nowMs)
    {
        if (RulesOf(world) is not { } rules || npc.ControllerId is null) return long.MaxValue;
        long next = long.MaxValue;
        foreach (var (id, crit) in rules.Below)
        {
            double line = rules.Seek is { } sk && sk.TryGetValue(id, out var seekLine) ? seekLine : crit; // playtest 7: acorda quando cruza a faixa de procura (antes do crítico)
            if (LazyOf(npc, id) is not { DecayRatePerHour: > 0 } need) continue;
            double v = need.ValueAtMs(nowMs);
            long at = v < line ? nowMs + WorldMillis.PerHour : nowMs + Math.Max(1L, (long)Math.Ceiling((v - line) / need.DecayRatePerHour * WorldMillis.PerHour));
            if (at < next) next = at;
        }

        if (rules.Bedtime is { } bed)
        {
            long at = nowMs + WorldMillis.PerHour; // dentro da janela: de hora em hora; fora, na hora em que ela abre
            if (!InBedtime(world, bed, nowMs))
            {
                long dayMs = (long)world.Calendar.HoursPerDay * WorldMillis.PerHour;
                at = nowMs / dayMs * dayMs + bed.FromHour * (long)WorldMillis.PerHour;
                if (at <= nowMs) at += dayMs;
            }

            if (at < next) next = at;
        }

        return next;
    }

    private static string TextOf(WorldState world, NeedCritical rules, string id)
    {
        if (rules.Texts is not null && rules.Texts.TryGetValue(id, out var text)) return text;
        return HomeLife.Catalog(world)?.Find(id) is { } def ? def.Alert ?? def.Name : id;
    }

    /// <summary>#270: os tipos de aviso que pedem tempo normal para este corpo: o dado do cenário, menos <c>need-critical</c> quando o livre-arbítrio está ligado (ele mesmo cuida) e o dado manda calar.</summary>
    public static IReadOnlyList<string>? StopKindsFor(WorldState world, Npc npc, IReadOnlyList<string>? kinds) =>
        kinds is not null && RulesOf(world) is { QuietWithFreeWill: true } && FreeWill(world, npc) ? kinds.Where(k => k != NoticeKind).ToList() : kinds;

    /// <summary>Na hora de decidir do corpo conduzido: avisa a necessidade crítica (uma vez por <c>RepeatHours</c>) e, com o livre-arbítrio e sem ordem do jogador, o corpo vai atendê-la. Verdadeiro se começou um uso.</summary>
    public static bool OnWake(WorldState world, TickContext ctx, Npc npc, long nowMs)
    {
        if (npc.ControllerId is null || RulesOf(world) is not { } rules || CareerWork.CatalogOf(world) is not { } catalog || CareerWork.IsAway(world, npc)) return false; // fora do mapa (no trabalho): nada a atender em casa
        var critical = Now(world, npc, nowMs);
        var ledger = world.CareersLedger();
        foreach (var (id, value, _) in critical)
        {
            string head = TextOf(world, rules, id);
            bool recent = false;
            foreach (var n in ledger.Notices)
                if (n.Npc == npc.Id.Value && n.Kind == NoticeKind && n.Text.StartsWith(head, StringComparison.Ordinal) && nowMs - n.Ms < rules.RepeatHours * (long)WorldMillis.PerHour) { recent = true; break; }
            if (recent) continue;
            ledger.Notify(nowMs, npc.Id.Value, npc.Household?.Value ?? 0, NoticeKind, $"{head} ({(int)Math.Round(value)}%)", (long)Math.Round(value), null, catalog.Rules.NoticeKeep);
            world.CareersChanged();
        }

        // playtest 7: quem dorme por ordem de Sono (a cama, o livre-arbítrio) acorda para uma necessidade crítica que não é o sono, se ainda não está exausto: a bexiga a 0 por 9 h dormindo não é sono, é descuido
        if (rules.WakeForCritical && FreeWill(world, npc) && npc.CurrentAction == ActionType.Sleep && npc.ControlledAction == ActionType.Sleep
            && critical.Any(c => c.Id != "sleep") && (HomeLife.Value(world, npc, "sleep", nowMs) ?? 0) > rules.Below.GetValueOrDefault("sleep", 0))
            npc.SetControlledAction(ActionType.Idle);
        if (!FreeWill(world, npc) || npc.ControlledAction is { } order && order != ActionType.Idle || PlayerTasks.Of(world, npc) is not null || npc.UseQueue is { Count: > 0 }) return false;
        // #270: várias necessidades críticas em fila num só despertar (até QueueMax), o sono por último: quem cuida do banho e do vaso antes de deitar
        int started = 0;
        foreach (var (id, _, _) in critical.Where(c => c.Id != "sleep").Concat(critical.Where(c => c.Id == "sleep")))
        {
            if (started >= rules.QueueMax) break;
            if (ObjectUsage.TryCritical(world, ctx, npc, id, queue: started > 0) is not { } use) continue;
            ledger.Notify(nowMs, npc.Id.Value, npc.Household?.Value ?? 0, AutoKind, $"{npc.GivenName} cuidou de si: {use}.", 0, null, catalog.Rules.NoticeKeep);
            world.CareersChanged();
            started++;
        }

        // playtest 7: sem crítica, o corpo livre já procura o que está abaixo da faixa "seek" (dado), antes do crítico: come, vai ao vaso, toma banho a tempo, não só no limite
        if (started == 0 && rules.Seek is { } seek && npc.CurrentAction != ActionType.Sleep)
            foreach (var (id, line) in seek.OrderByDescending(kv => kv.Value - (HomeLife.Value(world, npc, kv.Key, nowMs) ?? 100)).ThenBy(kv => kv.Key, StringComparer.Ordinal))
            {
                if ((HomeLife.Value(world, npc, id, nowMs) ?? 100) >= line || ObjectUsage.TryCritical(world, ctx, npc, id) is not { } seekUse) continue;
                ledger.Notify(nowMs, npc.Id.Value, npc.Household?.Value ?? 0, AutoKind, $"{npc.GivenName} cuidou de si: {seekUse}.", 0, null, catalog.Rules.NoticeKeep);
                world.CareersChanged();
                started++;
                break;
            }

        // #270: a hora de deitar (dado): o corpo livre vai à cama pela rotina da noite, sem esperar o sono ficar crítico
        // #271: antes de deitar passa pelo que o dado manda (bedtime.before: vaso, banho) se está abaixo do nível, na fila, e o sono por último
        if (started == 0 && rules.Bedtime is { } bed && InBedtime(world, bed, nowMs) && npc.CurrentAction != ActionType.Sleep
            && (HomeLife.Value(world, npc, "sleep", nowMs) ?? 100) < bed.SleepBelow)
        {
            int before = 0;
            if (bed.Before is { } beforeBed)
                foreach (var (id, level) in beforeBed.OrderBy(kv => (HomeLife.Value(world, npc, kv.Key, nowMs) ?? 100) - kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal))
                {
                    if ((HomeLife.Value(world, npc, id, nowMs) ?? 100) >= level || before >= rules.QueueMax - 1 || ObjectUsage.TryCritical(world, ctx, npc, id, queue: before > 0) is not { } beforeUse) continue;
                    ledger.Notify(nowMs, npc.Id.Value, npc.Household?.Value ?? 0, AutoKind, $"{npc.GivenName} cuidou de si antes de deitar: {beforeUse}.", 0, null, catalog.Rules.NoticeKeep);
                    before++;
                }

            if (ObjectUsage.TryCritical(world, ctx, npc, "sleep", queue: before > 0) is { } bedUse)
            {
                ledger.Notify(nowMs, npc.Id.Value, npc.Household?.Value ?? 0, AutoKind, $"{npc.GivenName} foi dormir: {bedUse}.", 0, null, catalog.Rules.NoticeKeep);
                before++;
            }

            if (before > 0) world.CareersChanged();
            started += before;
        }

        // #272: o corpo livre fora de casa (a vaga, a loja) com a necessidade crítica não tinha como atendê-la (o vaso é da casa): ficava horas na rua com a bexiga a 15. Volta para casa pelo "ir até"; ao chegar, a próxima olhada cuida.
        if (started == 0 && (critical.Count > 0 || BelowSeek(world, npc, rules, nowMs)) && GoHome(world, ctx, npc))
        {
            ledger.Notify(nowMs, npc.Id.Value, npc.Household?.Value ?? 0, AutoKind, $"{npc.GivenName} voltou para casa: precisa cuidar de si.", 0, null, catalog.Rules.NoticeKeep);
            world.CareersChanged();
            return true;
        }

        return started > 0;
    }

    private static bool BelowSeek(WorldState world, Npc npc, NeedCritical rules, long nowMs) =>
        rules.Seek is { } seek && seek.Any(kv => (HomeLife.Value(world, npc, kv.Key, nowMs) ?? 100) < kv.Value);

    /// <summary>Põe o corpo a caminho da própria casa se ele está fora dela e a rota existe; a própria soleira vira entrada ao chegar (<c>OwnDoorBuilding</c>).</summary>
    private static bool GoHome(WorldState world, TickContext ctx, Npc npc)
    {
        if (HomeLife.HomeOf(world, npc) is not { } home || world.FindHousehold(npc.Household!.Value) is not { } household) return false;
        if (npc.CurrentLocation == household.Location || PlayerGround.InsideBuilding(world, npc) == home.Id.Value) return false; // já em casa: TryCritical cuida
        if (PlayerGround.DoorOf(home) is not { } door) return false;
        return PlayerGo.Begin(world, ctx, npc, new PlayerGo.Target(door.Doorstep, null), "Casa").IsSuccess;
    }
}
