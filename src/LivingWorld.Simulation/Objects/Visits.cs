using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#272: vizinhos que visitam. Tudo é dado de <c>Social.rules.visits</c> (<see cref="VisitRules"/>): o código só tem o mecanismo. Quem ninguém conduz, em casa e com vontade de companhia
/// (<see cref="TryDecide"/>), anda de verdade, célula a célula, até a porta de um vizinho que está em casa e toca a campainha (<c>walk</c> → <c>ring</c>); o morador (o jogador, avisado, ou um NPC que sorteia pela
/// chance <c>welcome</c>) recebe ou manda embora; recebido, entra, é apresentado (primeira impressão), fica o tempo do dado, conversa (<c>inside</c>) e volta (<c>leave</c>). O jogador também visita:
/// <see cref="Ring"/> na porta de outra casa. O estado de cada visita mora no livro (<see cref="VisitState"/>); cada fase é um evento agendado (<see cref="BodyTaskSystem"/>, carga <c>id|seq|v</c>), nada por tick.</summary>
public static class Visits
{
    public const string Action = "visit";
    public const string DoorbellKind = "doorbell";
    public const string NoticeKind = "visit";
    private const long SecondMs = 1000, MinuteMs = 60_000;

    public static VisitRules? RulesOf(WorldState world) => world.ObjectCatalog?.Social?.Rules.Visits;

    public static VisitState? Of(WorldState world, long visitor)
    {
        if (world.Careers?.Visits is not { Count: > 0 } list) return null;
        foreach (var v in list)
            if (v.Visitor == visitor) return v;
        return null;
    }

    /// <summary>O corpo está numa visita (a caminho, à porta, dentro da casa de outro ou voltando): a decisão da hora o deixa em paz até acabar.</summary>
    public static bool Holds(WorldState world, Npc npc) => world.Careers?.Visits is { Count: > 0 } && Of(world, npc.Id.Value) is not null;

    private static string Text(VisitRules rules, string key, Npc actor, Npc? target, string fallback = "") =>
        SocialInteractions.Format(rules.Texts.GetValueOrDefault(key, fallback), actor.Name, target?.Name ?? "", 0, null);

    // ---------------- quem está em casa ----------------

    private static bool Awake(WorldState world, Npc npc, SocialCatalog catalog) =>
        npc.IsAlive && npc.CurrentAction != ActionType.Sleep && npc.ControlledAction != ActionType.Sleep && !CareerWork.IsAway(world, npc)
        && npc.AgeYears(world.CurrentDate) >= catalog.Rules.AdultYears && Of(world, npc.Id.Value) is null;

    private static bool InHome(WorldState world, Npc npc, BuildingId dwelling) => PlayerGround.InsideBuilding(world, npc) == dwelling.Value;

    /// <summary>#280: a pessoa está num uso em que não atende a porta (<c>cannotAnswer</c> do dado: o banho, o vaso). Conversar, ver TV, lavar a louça: interrompe e atende.</summary>
    private static bool CannotAnswer(Npc npc, VisitRules rules) =>
        rules.CannotAnswer is { Count: > 0 } list && npc.BodyTask is { Action: ObjectUsage.Action, Use: { } use } && list.Contains(use);

    /// <summary>#208: está à toa ou num uso que larga quando o chamam, pela mesma regra da campainha (larga a louça e a TV, não o banho).</summary>
    internal static bool DropsWhatItDoes(WorldState world, Npc npc) =>
        npc.BodyTask is null or { Auto: true } || npc.BodyTask is { Action: ObjectUsage.Action } && RulesOf(world) is { } rules && !CannotAnswer(npc, rules);

    /// <summary>Quem atende a porta de <paramref name="home"/> sem ser o jogador: o primeiro adulto acordado em casa que ninguém conduz, menor id).</summary>
    internal static Npc? Answerer(WorldState world, Household home)
    {
        if (home.Dwelling is not { } dwelling || SocialInteractions.CatalogOf(world) is not { } catalog || RulesOf(world) is not { } rules) return null;
        Npc? best = null;
        foreach (var id in home.Members)
            if (world.FindNpc(id) is { } m && m.ControllerId is null && Awake(world, m, catalog) && !CannotAnswer(m, rules) && InHome(world, m, dwelling) && (best is null || m.Id.Value < best.Id.Value)) best = m;
        return best;
    }

    /// <summary>#279: quem atende a porta da casa do visitante em <paramref name="state"/> sem ser o jogador, se há (o primeiro adulto acordado em casa que ninguém conduz).</summary>
    private static Npc? Partner(WorldState world, VisitState state) =>
        world.Households.FirstOrDefault(h => h.Dwelling?.Value == state.Building) is { } home ? Answerer(world, home) : null;

    /// <summary>O corpo que o jogador conduz nesta casa e que ouve a campainha: em casa ou a até <see cref="VisitRules.AnswerReachM"/> da porta, acordado.</summary>
    internal static Npc? PlayerHost(WorldState world, Household home, VisitRules rules)
    {
        if (home.Dwelling is not { } dwelling || world.FindBuilding(dwelling) is not { } building || PlayerGround.DoorOf(building) is not { } door || SocialInteractions.CatalogOf(world) is not { } catalog) return null;
        int reach = (int)Math.Ceiling(rules.AnswerReachM / Math.Max(0.1, world.Players.CellM));
        foreach (var id in home.Members)
            if (world.FindNpc(id) is { ControllerId: not null } m && Awake(world, m, catalog) && !CannotAnswer(m, rules)
                && (InHome(world, m, dwelling) || Math.Max(Math.Abs(PlayerGround.PoseOf(world, m).X - door.Doorstep.X), Math.Abs(PlayerGround.PoseOf(world, m).Y - door.Doorstep.Y)) <= reach)) return m;
        return null;
    }

    private static CellCoord Inner((CellCoord Door, CellCoord Doorstep) door) =>
        new(door.Door.X + (door.Door.X - door.Doorstep.X), door.Door.Y + (door.Door.Y - door.Doorstep.Y));

    // ---------------- decidir ----------------

    /// <summary>#297 (AD-327): o peso do escuro na visita: <c>darkFactor</c>; para a visita de quem está só (<paramref name="lonely"/>) a um vizinho a até <c>nearM</c> metros, no começo da noite, vai de 1 no pôr do sol
    /// a <c>darkFactor</c> em <c>duskHours</c> (o escuro pesa pela hora e pela distância). Jogador e NPC pela mesma conta.</summary>
    internal static double DarkFactorOf(WorldState world, VisitCustom custom, bool lonely, double distanceM, long nowMs)
    {
        if (!lonely || custom.DuskHours <= 0 || distanceM > custom.NearM || world.Weather is not { Day: >= 0 } ledger) return custom.DarkFactor;
        double hour = nowMs / (double)WorldMillis.PerHour % world.Calendar.HoursPerDay * 24.0 / world.Calendar.HoursPerDay;
        double since = hour - (12 + ledger.DaylightMinutes / 120.0); // horas desde o pôr do sol (negativo: madrugada, antes do nascer)
        if (since < 0 || since >= custom.DuskHours) return custom.DarkFactor;
        return 1 - (1 - custom.DarkFactor) * since / custom.DuskHours;
    }

    /// <summary>Quem ninguém conduz, à toa em casa, com a necessidade de companhia abaixo do limite do dado, sem sono pedindo cama, humor bom e sem ter visto o vizinho há <c>cooldownHours</c>, sorteia pela chance <c>want</c>
    /// de ir à casa do vizinho mais convidativo (o de maior chance) que tem alguém em casa. Só no passo fino (a caminhada é em ms). Verdadeiro se saiu. #357 (AD-307): <paramref name="planned"/> (só em casa, sem
    /// companhia, abaixo do <c>lonely.below</c> do plano: <see cref="HomePlan.Lonely"/>) dispensa o sorteio da vontade, que só escolhe a casa; o costume do escuro segue valendo.</summary>
    public static bool TryDecide(WorldState world, TickContext ctx, Npc npc, bool planned = false)
    {
        if (RulesOf(world) is not { } rules || !world.FineTime || npc.ControllerId is not null || npc.BodyTask is { Auto: false } || !npc.IsAlive || SocialInteractions.CatalogOf(world) is not { } catalog) return false;
        long now = world.CurrentDate.TotalMilliseconds;
        if (!Awake(world, npc, catalog) || npc.CurrentAction == ActionType.Travel || Rhythm.WantsBed(world, npc, now)) return false; // #281: sem janela de horas: quem tem sono pedindo cama não visita; o escuro só pesa na chance (costume, abaixo)
        if (npc.Household is not { } hid || world.FindHousehold(hid) is not { Dwelling: { } dwelling } mine || !InHome(world, npc, dwelling)) return false;
        if (world.FindBuilding(dwelling) is not { Position: not null } mineBuilding || PlayerGround.DoorOf(mineBuilding) is not { } mineDoor) return false;
        var retry = rules.Retry is { } rr ? RetryDue(world, npc, rr, now) : null; // #277: a intenção de ontem à tarde (ninguém atendeu) ainda vale: tenta de novo sem esperar a vontade voltar
        bool deferred = retry is { Why: WhyMeal }; // #297 (AD-327): a visita já decidida que esperou a refeição: vai depois de comer, sem sortear de novo
        if (retry is null && (HomeLife.Value(world, npc, rules.Need, now) ?? 100) >= rules.NeedBelow || SocialInteractions.Mood(world, catalog, npc, now).Score < rules.MinMood) return false;
        if (Illness.Unwell(world, npc, now)) return false; // #321: doente não sai visitando
        if (JustUp(world, rules, npc, now)) return false; // #289 (AD-320): quem acabou de levantar não sai visitando (o banho, o café vêm antes)

        Household? bestHome = null;
        Npc? bestHost = null;
        double bestChance = 0;
        int bestCells = 0;
        double perCellM = Math.Max(0.1, world.Players.CellM);
        long hours = world.CurrentDate.TotalHours;
        foreach (var home in world.Households)
        {
            if (home.Id == hid || home.City != mine.City || home.Dwelling is not { } d || world.FindBuilding(d) is not { Position: not null } hb || hb.CompletedAtTick > hours || PlayerGround.DoorOf(hb) is not { } door) continue;
            int cells = Math.Max(Math.Abs(door.Doorstep.X - mineDoor.Doorstep.X), Math.Abs(door.Doorstep.Y - mineDoor.Doorstep.Y));
            if (cells * perCellM > rules.MaxDistanceM) continue;
            var host = PlayerHost(world, home, rules) ?? Answerer(world, home);
            if (host is not null && !Fits(world, rules, npc, host, cells, now)) continue;
            if (host is not null && JustUp(world, rules, host, now)) continue; // #289 (AD-320): ninguém toca a campainha de quem acabou de acordar (a visita das 05:39)
            if (retry is not null ? host is null || home.Id.Value != retry.HomeId : host is null || Remembers(world, npc, host, rules, now) || SocialInteractions.SinceLastMs(world, npc, host, now) < rules.CooldownHours * (long)WorldMillis.PerHour) continue;
            if (Illness.KnownSickAt(world, npc, home, now)) continue; // #321: quem sabe que o vizinho está doente não vai lá
            double chance = SocialInteractions.EvaluateAccept(world, catalog, rules.Want, npc, host, now).Chance;
            if (chance > bestChance || chance == bestChance && bestHome is not null && home.Id.Value < bestHome.Id.Value) (bestChance, bestHome, bestHost, bestCells) = (chance, home, host, cells);
        }

        if ((planned || deferred) && bestChance > 0) bestChance = 100; // #297: a decidida antes da refeição também; #357 (AD-307): a falta de companhia de quem está só em casa já decidiu no plano (PlanLonely); a vontade escolhe só a casa, e o costume do escuro abaixo segue valendo
        if (rules.Custom is { } custom && !deferred && HomeTending.IsDarkAt(world, now)) bestChance *= DarkFactorOf(world, custom, planned, bestCells * perCellM, now); // #281: "não se visita de noite" é costume (pressão suave do dado), não portão: no escuro a TAXA de ir (chance por sondagem, o que se acumula ao longo das horas) cai a darkFactor da de dia; só soma, multiplicação (sem Pow: determinismo)
        if (bestHome is null || bestHost is null || bestChance <= 0) return false;
        if (bestChance < 100 && ctx.OneShot($"visit-go-{npc.Id.Value}-{now}").NextDouble() * 100.0 >= bestChance) return false;
        if (rules.Custom is { AfterMeal: true } && HomePlan.MealAtHand(world, npc, now)) { DeferForMeal(world, rules, npc, bestHost, now); return false; } // #297 (AD-327): decidiu ir, mas a refeição da casa está para começar: come primeiro e vai depois (a aposentada saía às 19h15 com a comida pronta e a fome em 47)
        if (npc.BodyTask is { Auto: true }) ObjectUsage.YieldAuto(world, ctx, npc); // #279: quem decide ir ver o vizinho larga o passatempo (a TV, o sofá) que fazia por vontade própria
        Depart(world, ctx, npc, mineBuilding, mineDoor, bestHome, bestHost, now);
        return true;
    }

    /// <summary>#305: <paramref name="npc"/> (em casa e livre: quem chama já viu) sai para a casa de <paramref name="host"/> por um motivo do catálogo (<paramref name="purpose"/>), a até <paramref name="maxM"/> metros porta a
    /// porta, pelas regras de toda visita: de dia, com os dois de pé há tempo, <paramref name="host"/> em casa e acordado, e com a ida inteira cabendo antes do compromisso dos dois. Verdadeiro se saiu.</summary>
    internal static bool SeekOut(WorldState world, TickContext ctx, Npc npc, Npc host, string purpose, double maxM, long now)
    {
        if (RulesOf(world) is not { } rules || !world.FineTime || SocialInteractions.CatalogOf(world) is not { } catalog || HomeTending.IsDarkAt(world, now)) return false;
        if (npc.Household is not { } hid || world.FindHousehold(hid) is not { Dwelling: { } dwelling } || world.FindBuilding(dwelling) is not { Position: not null } mine || PlayerGround.DoorOf(mine) is not { } mineDoor) return false;
        if (JustUp(world, rules, npc, now)) return false; // #289: nem pela bênção se sai de casa logo ao acordar
        if (host.Household is not { } theirs || world.FindHousehold(theirs) is not { Dwelling: { } there } home || world.FindBuilding(there) is not { Position: not null } house || PlayerGround.DoorOf(house) is not { } door) return false;
        int cells = Math.Max(Math.Abs(door.Doorstep.X - mineDoor.Doorstep.X), Math.Abs(door.Doorstep.Y - mineDoor.Doorstep.Y));
        if (cells * Math.Max(0.1, world.Players.CellM) > maxM || !Awake(world, host, catalog) || CannotAnswer(host, rules) || !InHome(world, host, there) || JustUp(world, rules, host, now) || !Fits(world, rules, npc, host, cells, now)) return false;
        if (npc.BodyTask is { Auto: true }) ObjectUsage.YieldAuto(world, ctx, npc);
        Depart(world, ctx, npc, mine, mineDoor, home, host, now, purpose);
        return true;
    }

    /// <summary>#336: a visita inteira (a ida pela rua, a espera na porta, o <c>stayMin</c> do dado, a volta e a folga <c>slackMin</c>) cabe antes do próximo compromisso de quem vai e de quem recebe — a regra da ida à loja
    /// (<see cref="ShopTrip"/>): ninguém sai para a casa do vizinho dez minutos antes de sair para o trabalho, nem é recebido por quem está de saída. A rua conta 1,4 × a reta, como na loja.</summary>
    private static bool Fits(WorldState world, VisitRules rules, Npc visitor, Npc host, int cells, long now)
    {
        long walk = Math.Max(MinuteMs, (long)(cells * 1.4 * Math.Max(0.1, world.Players.CellM) / Math.Max(0.3, world.Players.WalkMps) * 1000));
        long back = now + 2 * walk + (host.ControllerId is not null ? rules.RingWaitMin * MinuteMs : rules.AnswerSec * SecondMs) + (rules.StayMin + rules.SlackMin) * MinuteMs;
        return Free(world, visitor, now, back) && Free(world, host, now, back);
    }

    /// <summary>#289 (AD-320): a pessoa está de pé há menos de <c>custom.awakeMin</c> do dado (o acordar do ritmo dela): não visita nem é visitada. Sem o dado ou sem o ritmo, nada muda.</summary>
    internal static bool JustUp(WorldState world, VisitRules rules, Npc who, long now) =>
        rules.Custom is { AwakeMin: > 0 } custom && Rhythm.Applies(world, who) && now - Rhythm.UpSinceMs(world, who, now) < custom.AwakeMin * MinuteMs;

    private static bool Free(WorldState world, Npc who, long now, long untilMs) =>
        !CareerWork.ShiftLeavesBefore(world, who, now, untilMs) && (HomePlan.NextCommitment(world, who, now) is not { } next || next.Leave > untilMs);

    // ---------------- intenção persistente (#277) ----------------

    /// <summary>#279 (P1-f): quando a intenção ativa de visita da pessoa pode tentar de novo (nulo sem intenção): o acordar do plano, por evento.</summary>
    internal static long? RetryAtMs(WorldState world, Npc npc, long nowMs)
    {
        if (RulesOf(world) is not { Retry: { } rr } || world.Careers?.VisitIntents is not { Count: > 0 } list) return null;
        foreach (var i in list)
        {
            if (i.Visitor != npc.Id.Value || i.GaveUpMs != 0) continue;
            if (i.Tries >= rr.MaxTries || nowMs - i.FirstMs > rr.MaxAgeHours * (long)WorldMillis.PerHour) return null; // vencida: não acorda ninguém por ela (quem a larga é o RetryDue, quando alguém olhar)
            long at = Math.Max(i.LastMs + rr.AfterMin * 60_000L, nowMs);
            return at;
        }

        return null;
    }

    /// <summary>#279 (P1-e): a pessoa tem uma intenção de visita que já pode tentar de novo (passou <c>AfterMin</c>)? Uma intenção já decidida vale mais que um passatempo: o plano a atende antes de sortear.</summary>
    internal static bool RetryIsDue(WorldState world, Npc npc, long now) =>
        RulesOf(world) is { Retry: { } rr } && RetryDue(world, npc, rr, now) is not null;

    public static VisitIntent? IntentOf(WorldState world, long visitor, long homeId)
    {
        if (world.Careers?.VisitIntents is not { Count: > 0 } list) return null;
        foreach (var i in list)
            if (i.Visitor == visitor && i.HomeId == homeId) return i;
        return null;
    }

    /// <summary>Quem ainda lembra por que desistiu desse vizinho (dentro da memória do dado): a decisão geral não o escolhe de novo.</summary>
    private static bool Remembers(WorldState world, Npc npc, Npc host, VisitRules rules, long now) =>
        rules.Retry is { } r && host.Household is { } hh && IntentOf(world, npc.Id.Value, hh.Value) is { GaveUpMs: > 0 } i && now - i.GaveUpMs < r.MemoryHours * (long)WorldMillis.PerHour;

    /// <summary>A intenção ativa de <paramref name="npc"/> que já pode tentar de novo (passou <c>AfterMin</c> da última). Vencida (tentativas, hora, ou um dia) vira desistência com o motivo; o que desistiu há mais que a memória sai do livro.</summary>
    internal static VisitIntent? RetryDue(WorldState world, Npc npc, VisitRetry rule, long now)
    {
        Prune(world);
        if (world.Careers?.VisitIntents is not { Count: > 0 } list) return null;
        if (list.RemoveAll(i => i.Visitor == npc.Id.Value && i.GaveUpMs > 0 && now - i.GaveUpMs >= rule.MemoryHours * (long)WorldMillis.PerHour) > 0)
        {
            if (list.Count == 0) world.Careers!.VisitIntents = null;
            world.CareersChanged(); // #278: o hash em cache relê o livro
            if (world.Careers!.VisitIntents is null) return null;
        }

        foreach (var i in list)
        {
            if (i.Visitor != npc.Id.Value || i.GaveUpMs > 0) continue;
            if (i.Tries >= rule.MaxTries || now - i.FirstMs > rule.MaxAgeHours * (long)WorldMillis.PerHour) { GaveUpFor(world, npc, i, now); return null; }
            return now - i.LastMs >= rule.AfterMin * 60_000L ? i : null;
        }

        return null;
    }

    /// <summary>#278: tira do livro a intenção de quem morreu, de quem se mudou (o domicílio de hoje não é o da intenção) e de casa que não existe mais ou ficou sem moradores vivos. Uma vez por dia (<see cref="CareerSystem"/>).</summary>
    public static void Prune(WorldState world)
    {
        if (world.Careers?.VisitIntents is not { Count: > 0 } list) return;
        int removed = list.RemoveAll(i =>
            world.FindNpc(new NpcId(i.Visitor)) is not { IsAlive: true } who || (who.Household?.Value ?? 0) != i.FromHome
            || world.FindHousehold(new HouseholdId(i.HomeId)) is not { } home || !home.Members.Any(m => world.FindNpc(m) is { IsAlive: true }));
        if (removed == 0) return;
        if (list.Count == 0) world.Careers.VisitIntents = null;
        world.CareersChanged();
    }

    /// <summary>A tentativa falhou (ninguém atendeu, ou o morador recusou por um motivo): guarda ou renova a intenção, com quantas vezes e o porquê.</summary>
    /// <summary>#278: o porquê da intenção é um código (o texto sai do dado, <c>retryWhy.&lt;código&gt;</c>).</summary>
    internal const string WhyNoAnswer = "noAnswer", WhyRefused = "refused", WhyMeal = "meal";

    /// <summary>#297 (AD-327): a visita decidida com a refeição da casa para começar vira intenção (sem contar tentativa), já vencida: o plano a retoma no primeiro olhar depois de comer
    /// (<see cref="RetryIsDue"/>), e ela vai sem sortear de novo. A intenção que já existia para a casa (ninguém atendeu) fica como estava.</summary>
    private static void DeferForMeal(WorldState world, VisitRules rules, Npc visitor, Npc host, long now)
    {
        if (rules.Retry is not { } rr) return;
        long homeId = host.Household?.Value ?? 0;
        var list = world.CareersLedger().VisitIntents ??= [];
        if (list.Any(i => i.Visitor == visitor.Id.Value && i.GaveUpMs == 0)) return;
        list.Add(new VisitIntent { Visitor = visitor.Id.Value, Host = host.Id.Value, HomeId = homeId, FromHome = visitor.Household?.Value ?? 0, FirstMs = now, LastMs = now - rr.AfterMin * 60_000L, Why = WhyMeal });
        world.CareersChanged();
    }

    internal static void NoteIntent(WorldState world, VisitRules rules, Npc visitor, Npc host, string why, long now)
    {
        if (rules.Retry is null) return;
        var list = world.CareersLedger().VisitIntents ??= [];
        long homeId = host.Household?.Value ?? 0;
        var intent = list.FirstOrDefault(i => i.Visitor == visitor.Id.Value && i.HomeId == homeId && i.GaveUpMs == 0);
        if (intent is null) list.Add(intent = new VisitIntent { Visitor = visitor.Id.Value, Host = host.Id.Value, HomeId = homeId, FromHome = visitor.Household?.Value ?? 0, FirstMs = now });
        intent.Host = host.Id.Value;
        intent.Tries++;
        intent.LastMs = now;
        intent.Why = why;
        world.CareersChanged();
    }

    /// <summary>O texto do porquê de um código: o motivo dito do termo da aceitação (<c>welcome.terms[].reason</c>) quando o código é o <c>of</c> dele; senão <c>texts.retryWhy.&lt;código&gt;</c>, e por último <c>retryWhy.refused</c>.</summary>
    internal static string WhyText(VisitRules rules, string why)
    {
        foreach (var term in rules.Welcome.Terms)
            if (term.Of == why && term.Reason is not null) return term.Reason;
        return rules.Texts.TryGetValue("retryWhy." + why, out var text) ? text : rules.Texts.GetValueOrDefault("retryWhy." + WhyRefused, "");
    }

    private static void GaveUpFor(WorldState world, Npc visitor, VisitIntent intent, long now)
    {
        intent.GaveUpMs = now;
        if (world.FindNpc(new NpcId(intent.Host)) is { Household: { } hid } host && world.FindHousehold(hid) is { } home && RulesOf(world) is { } rules && PlayerHost(world, home, rules) is { } listener)
            Notify(world, listener, NoticeKind, SocialInteractions.Format(rules.Texts.GetValueOrDefault("retryGaveUp", "").Replace("{n}", intent.Tries.ToString()), visitor.Name, host.Name, 0, SocialInteractions.Format(WhyText(rules, intent.Why), visitor.Name, host.Name, 0, null)), null);
        world.CareersChanged();
    }

    private static void Fulfilled(WorldState world, Npc visitor, Npc host)
    {
        if (world.Careers?.VisitIntents is not { } list) return;
        if (list.RemoveAll(i => i.Visitor == visitor.Id.Value && i.HomeId == (host.Household?.Value ?? 0)) == 0) return;
        if (list.Count == 0) world.Careers.VisitIntents = null;
        world.CareersChanged();
    }

    private static void Depart(WorldState world, TickContext ctx, Npc npc, Building mine, (CellCoord Door, CellCoord Doorstep) door, Household home, Npc host, long now, string? purpose = null)
    {
        var ledger = world.CareersLedger();
        var state = new VisitState { Visitor = npc.Id.Value, Host = host.Id.Value, Building = home.Dwelling!.Value.Value, Home = mine.Id.Value, Stage = "walk", Seq = ++ledger.NextVisit, StartedMs = now, UntilMs = now, Purpose = purpose };
        (ledger.Visits ??= []).Add(state);
        // #316: quem vai ver o vizinho se veste para sair (no frio, o agasalho), pelo tempo que faz na porta (#324: não pelo da célula de antes). #360: ainda dentro de casa: depois de pôr o corpo
        // na soleira, a porta (#361) já não o via em casa e o agasalho ficava no armário (a visita das 7h no frio, semente 11)
        Wardrobe.Outing(world, npc, now, world.FindBuilding(home.Dwelling.Value) is { } target && PlayerGround.DoorOf(target) is { } there ? there.Doorstep : null); // #388: o frio da porta do vizinho também conta
        if (npc.Interior is not null) npc.ExitBuilding();
        npc.SetFine(null);
        npc.SetCurrentActionAtMs(ActionType.Idle, now);
        npc.MoveTo(door.Doorstep, ctx.CurrentTick);
        Hold(npc, state, now);
        Schedule(ctx, npc, state, now + HopMs(world));
        world.CareersChanged();
    }

    private static long HopMs(WorldState world) => Math.Max(200, (long)(Math.Max(0.1, world.Players.CellM) / Math.Max(0.3, world.Players.WalkMps) * 1000));

    private static void Hold(Npc npc, VisitState state, long now) =>
        npc.SetBodyTask(new BodyTask(Action, state.StartedMs, Math.Max(state.UntilMs, now + 60 * SecondMs)) { Use = state.Stage, Partner = state.Host, Building = state.Building, LastMs = now });

    private static void Schedule(TickContext ctx, Npc npc, VisitState state, long atMs) =>
        ctx.ScheduleEventAtMs(atMs, BodyTaskSystem.SystemName, $"{npc.Id.Value}|{state.Seq}|v");

    private static void NextPhase(WorldState world, TickContext ctx, Npc npc, VisitState state, string stage, long untilMs)
    {
        state.Stage = stage;
        state.Seq = ++world.CareersLedger().NextVisit;
        state.UntilMs = untilMs;
        world.CareersChanged();
    }

    // ---------------- as fases ----------------

    /// <summary>O evento da fase: dá um passo da caminhada, decide quem atende, encerra a estada. Fase velha (a visita já mudou) sai sem efeito.</summary>
    public static void Step(WorldState world, TickContext ctx, Npc npc, long seq)
    {
        if (Of(world, npc.Id.Value) is not { } state || state.Seq != seq || RulesOf(world) is not { } rules) return;
        long now = world.CurrentDate.TotalMilliseconds;
        if (!npc.IsAlive) { Forget(world, state); return; }
        var host = world.FindNpc(new NpcId(state.Host));
        switch (state.Stage)
        {
            case "walk":
                if (world.FindBuilding(new BuildingId(state.Building)) is not { } target || PlayerGround.DoorOf(target) is not { } door) { Finish(world, ctx, npc, state); return; }
                if (!Hop(world, ctx, npc, door.Doorstep, state.UntilMs)) { state.UntilMs = now; Hold(npc, state, now); Schedule(ctx, npc, state, now + HopMs(world)); return; }
                Arrived(world, ctx, npc, state, rules, door);
                return;
            case "ring":
                if (state.Asker is not null && rules.PartnerAnswers && Partner(world, state) is { } partner) // #279 (P2.5): o jogador não atendeu no prazo: quem está acordado em casa atende
                {
                    if (world.FindNpc(new NpcId(state.Asker.Value)) is { } player) Notify(world, player, NoticeKind, Text(rules, "partnerAnswered", npc, partner, "{target} atendeu a porta"), null);
                    state.Asker = null;
                    state.Host = partner.Id.Value;
                    Decide(world, ctx, npc, partner, state, rules);
                }
                else if (state.Asker is null && host is not null && !AtTheDoor(world, host, state)) // nos segundos da campainha ele saiu (de carro, para a rua): abre outro da casa, ou ninguém
                {
                    if (Partner(world, state) is not { } other) { GiveUp(world, ctx, npc, state, rules, host); return; }
                    state.Host = other.Id.Value;
                    Decide(world, ctx, npc, other, state, rules);
                }
                else if (state.Asker is not null || host is null) GiveUp(world, ctx, npc, state, rules, host);
                else Decide(world, ctx, npc, host, state, rules);
                return;
            case "inside":
                if (state.Purpose is null ? now < state.UntilMs && HostStays(world, host, state, rules) : StillAsking(world, npc, host, state, rules, now)) { Schedule(ctx, npc, state, NextCheck(rules, state, now)); return; }
                Leave(world, ctx, npc, state, rules); // #286: a estada acabou, ou quem recebeu saiu (o turno, a rua) ou foi dormir: a visita se despede e vai embora
                return;
            default: // leave
                if (world.FindBuilding(new BuildingId(state.Home)) is not { } home || PlayerGround.DoorOf(home) is not { } back || Hop(world, ctx, npc, back.Doorstep, state.UntilMs)) { Finish(world, ctx, npc, state); return; }
                state.UntilMs = now;
                Hold(npc, state, now);
                Schedule(ctx, npc, state, now + HopMs(world));
                return;
        }
    }

    /// <summary>O trecho da rota do chão até <paramref name="goal"/> que cabe no tempo desde o último passo (<paramref name="sinceMs"/>), uma célula a cada <see cref="HopMs"/>, ao menos uma;
    /// sem rota, chega (nunca fica preso). Verdadeiro ao chegar. #302: o passo acelerado (5 min) dava uma célula por passo: a visita de doze células levava uma hora de caminhada.</summary>
    private static bool Hop(WorldState world, TickContext ctx, Npc npc, CellCoord goal, long sinceMs)
    {
        var here = npc.CurrentLocation;
        if (here == goal) return true;
        var route = PlayerWalk.Route(world, npc, 0, here, goal, c => PlayerGround.At(world, c));
        if (route is not { Count: > 0 }) { npc.MoveTo(goal, ctx.CurrentTick); return true; }
        long cells = Math.Clamp((world.CurrentDate.TotalMilliseconds - sinceMs) / HopMs(world), 1, route.Count);
        npc.MoveTo(route[(int)cells - 1], ctx.CurrentTick);
        return cells == route.Count;
    }

    private static void Arrived(WorldState world, TickContext ctx, Npc npc, VisitState state, VisitRules rules, (CellCoord Door, CellCoord Doorstep) door)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        var home = world.Households.FirstOrDefault(h => h.Dwelling?.Value == state.Building);
        if (world.FindBuilding(new BuildingId(state.Building)) is { } house) // #283: a campainha toca dentro da casa: pode acordar quem dorme (e quem acorda pode atender); #325: na porta da rua aberta (o calor) a visita chama, sem a campainha
            Noise.AtDoor(world, ctx, house, npc.Id.Value, Doors.FrontIsOpen(world, house) ? Noise.EventCall : Noise.EventDoorbell, now);
        var asker = home is null ? null : PlayerHost(world, home, rules);
        var sought = state.Purpose is not null && asker is null && home is not null && home.Members.Contains(new NpcId(state.Host)) && world.FindNpc(new NpcId(state.Host)) is { ControllerId: null } s
            && SocialInteractions.CatalogOf(world) is { } social && Awake(world, s, social) && !CannotAnswer(s, rules) && InHome(world, s, home.Dwelling!.Value) ? s : null; // #305: quem ela veio procurar atende
        var answerer = asker ?? sought ?? (home is null ? null : Answerer(world, home));
        if (answerer is null)
        {
            var absent = world.FindNpc(new NpcId(state.Host));
            if (absent is not null) NoteIntent(world, rules, npc, absent, WhyNoAnswer, now); // #277: não havia ninguém acordado em casa: tenta mais tarde
            GiveUp(world, ctx, npc, state, rules, absent);
            return;
        }
        state.Host = answerer.Id.Value;
        state.Asker = asker?.Id.Value;
        NextPhase(world, ctx, npc, state, "ring", now + (asker is not null ? rules.RingWaitMin * MinuteMs : rules.AnswerSec * SecondMs));
        npc.SetFine(new FinePose(door.Doorstep.X * FinePose.PerCell + 500, door.Doorstep.Y * FinePose.PerCell + 500, 0, 0, now));
        Hold(npc, state, now);
        Schedule(ctx, npc, state, state.UntilMs);
        if (asker is not null)
        {
            world.SlowRequested = true; // a 300× os minutos de espera passam antes de o jogador ver o aviso: o hospedeiro volta o tempo a 1×
            string why = state.Purpose is { } p && SocialInteractions.CatalogOf(world)?.Find(p) is { } def ? $" ({def.Name.ToLower(System.Globalization.CultureInfo.InvariantCulture)})" : ""; // #305: a que veio
            Notify(world, asker, DoorbellKind, Text(rules, "doorbell", npc, asker, "{actor} está à porta") + why, "answer");
        }
    }

    /// <summary>#296: quem ia abrir a porta ainda está em casa e acordado? Antes a visita entrava numa casa de onde ele já tinha saído, e ficava lá sozinha.</summary>
    private static bool AtTheDoor(WorldState world, Npc host, VisitState state) =>
        SocialInteractions.CatalogOf(world) is { } catalog && Awake(world, host, catalog) && InHome(world, host, new BuildingId(state.Building));

    /// <summary>#296: a pessoa recebe uma visita agora (à porta ou dentro de casa)? Então não sai a passeio.</summary>
    internal static bool Receives(WorldState world, Npc npc)
    {
        if (world.Careers?.Visits is not { Count: > 0 } list) return false;
        foreach (var v in list)
            if (v.Host == npc.Id.Value && v.Stage is "ring" or "inside") return true;
        return false;
    }

    private static void Decide(WorldState world, TickContext ctx, Npc visitor, Npc host, VisitState state, VisitRules rules)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        var catalog = SocialInteractions.CatalogOf(world)!;
        var (chance, reason, cause) = SocialInteractions.EvaluateAcceptWithCause(world, catalog, rules.Welcome, visitor, host, now);
        bool accepted = chance >= 100 || chance > 0 && ctx.OneShot($"visit-open-{visitor.Id.Value}-{host.Id.Value}-{now}").NextDouble() * 100.0 < chance;
        if (accepted)
        {
            if (host.ControllerId is null) Excuse(world, ctx, host); // #280: quem estava ocupado (conversa, TV, louça) levanta para receber
            Admit(world, ctx, visitor, host, state, rules);
        }
        else
        {
            TurnAway(world, ctx, visitor, host, state, rules, string.IsNullOrWhiteSpace(reason) ? null : reason);
            NoteIntent(world, rules, visitor, host, cause.Length > 0 ? cause : WhyRefused, now); // #277/#278: o porquê fica como código (o termo que mais pesou, ou o geral); tenta mais tarde ou desiste lembrando
        }
    }

    /// <summary>#280: o morador que o motor conduz interrompe o que fazia (a conversa, o uso do móvel) para receber o visitante: sem isso a conversa começada não deixava a de visita começar.
    /// #407: o prato servido fica na mesa (<see cref="ObjectUsage.Pause"/>): ela abre a porta, conversa e volta a ele com o que sobrou, em vez de jantar de novo mais tarde.</summary>
    private static void Excuse(WorldState world, TickContext ctx, Npc host)
    {
        if (SocialInteractions.Active(host)) SocialInteractions.Stop(world, ctx, host);
        else if (host.BodyTask is { Action: ObjectUsage.Action }) ObjectUsage.Pause(world, ctx, host);
    }

    /// <summary>A porta se abre: efeitos de ser recebido (e da primeira impressão, se os dois não se conheciam), o visitante entra e fica o tempo do dado, conversando com quem o recebeu.</summary>
    internal static void Admit(WorldState world, TickContext ctx, Npc visitor, Npc host, VisitState state, VisitRules rules)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        bool first = !SocialInteractions.Acquainted(world, visitor, host);
        if (first) SocialInteractions.ApplyEffects(world, rules.FirstImpression, visitor, host, 1.0, now, "visit");
        SocialInteractions.ApplyEffects(world, rules.Welcomed, visitor, host, 1.0, now, "visit");
        SocialInteractions.NotePair(world, rules.StayInteraction.Length > 0 ? rules.StayInteraction : "visit", visitor, host, now, accepted: true);
        Fulfilled(world, visitor, host);
        if (world.FindBuilding(new BuildingId(state.Building)) is { Position: { } origin } house && PlayerGround.DoorOf(house) is { } door)
        {
            var inner = Inner(door);
            var cell = PlayerGround.At(world, inner) is { } spot && spot.Building.Id == house.Id ? inner : door.Door;
            visitor.SetFine(null);
            visitor.MoveTo(cell, ctx.CurrentTick);
            InteriorEntry.TryEnter(world, visitor, house.Id, new FloorLevel(0), new CellCoord(cell.X - origin.X, cell.Y - origin.Y));
        }

        visitor.SetBodyTask(null);
        if (world.Illness is { Cases.Count: > 0 } && host.Household is { } hostHome && world.FindHousehold(hostHome) is { } hosts) // #321: a visita recebida é contato com quem está na casa
            foreach (var id in hosts.Members)
                if (world.FindNpc(id) is { IsAlive: true } member && (member.Id == host.Id || PlayerGround.InsideBuilding(world, member) == state.Building)) Illness.OnContact(world, ctx, visitor, member, "visit", now);
        NextPhase(world, ctx, visitor, state, "inside", now + (state.Purpose is null ? rules.StayMin : rules.RingWaitMin) * MinuteMs); // #305: quem veio pelo dom não fica de visita: espera só a resposta
        state.Asker = null;
        Schedule(ctx, visitor, state, NextCheck(rules, state, now));
        if (PlayerHost(world, world.FindHousehold(host.Household!.Value)!, rules) is { } listener)
            Notify(world, listener, NoticeKind, Text(rules, first ? "enteredFirst" : "entered", visitor, listener, "{actor} entrou"), null);
        if (rules.StayInteraction.Length > 0 && PlayerGround.InsideBuilding(world, visitor) == state.Building && PlayerGround.InsideBuilding(world, host) == state.Building) // quem o jogador conduz no térreo não tem Interior: vale o chão do prédio
        {
            Beside(world, ctx, visitor, host, state.Building);
            if (state.Purpose is { } purpose) SocialGifts.AskOnArrival(world, ctx, visitor, [host.Id, .. world.FindHousehold(host.Household!.Value)!.Members.Where(m => m != host.Id)], purpose); // #305
            else SocialInteractions.Start(world, ctx, visitor, host, rules.StayInteraction);
        }

        world.CareersChanged();
    }

    /// <summary>#286: o próximo olhar da estada: a cada <c>hostCheckMin</c> do dado (0: só o fim da estada).</summary>
    private static long NextCheck(VisitRules rules, VisitState state, long now) =>
        state.Purpose is not null ? now + MinuteMs : rules.HostCheckMin > 0 ? Math.Min(state.UntilMs, now + rules.HostCheckMin * MinuteMs) : state.UntilMs;

    /// <summary>#305: quem veio doente pelo dom fica enquanto o recebe ou, se é o jogador quem decide usá-lo, pelo tempo que se espera à porta; aliviado ou sem resposta, vai embora: doente não faz sala.</summary>
    private static bool StillAsking(WorldState world, Npc npc, Npc? host, VisitState state, VisitRules rules, long now) =>
        SocialInteractions.Active(npc)
        || now < state.UntilMs && Illness.CaseOf(world, npc) is { EasedMs: 0 } && HostStays(world, host, state, rules)
            && host is { ControllerId: not null } && !CriticalNeeds.FreeWill(world, host);

    /// <summary>#286: quem recebeu ainda está com a visita: vivo, acordado, fora do turno e em casa (ou à porta, ao alcance da campainha, a mesma régua do jogador e do NPC). Dona Lúcia ficou 4,5 h na casa do
    /// casal depois que Rafael, que a recebeu, saiu para o trabalho: a estada acaba pelo estado de quem recebe, não só pelo relógio ou pela conversa.</summary>
    private static bool HostStays(WorldState world, Npc? host, VisitState state, VisitRules rules)
    {
        if (rules.HostCheckMin <= 0) return true;
        if (host is not { IsAlive: true } || host.CurrentAction == ActionType.Sleep || host.ControlledAction == ActionType.Sleep || CareerWork.IsAway(world, host)) return false;
        if (PlayerGround.InsideBuilding(world, host) == state.Building) return true;
        if (world.FindBuilding(new BuildingId(state.Building)) is not { } house || PlayerGround.DoorOf(house) is not { } door) return false;
        int reach = (int)Math.Ceiling(rules.AnswerReachM / Math.Max(0.1, world.Players.CellM));
        var at = PlayerGround.PoseOf(world, host);
        return Math.Max(Math.Abs(at.X - door.Doorstep.X), Math.Abs(at.Y - door.Doorstep.Y)) <= reach;
    }

    /// <summary>O visitante se põe ao lado de quem o recebeu, na célula livre mais perto dentro da casa (vizinhas em ordem fixa, passo válido pela regra do chão); sem lugar, onde está.</summary>
    private static void Beside(WorldState world, TickContext ctx, Npc visitor, Npc host, long building)
    {
        var at = PlayerGround.PoseOf(world, host);
        if (host.Interior is not null) { SocialInteractions.StandBeside(world, visitor, host); return; } // dentro (usando um móvel): o mesmo lugar do social
        for (int ring = 1; ring <= 2; ring++)
            for (int dy = -ring; dy <= ring; dy++)
                for (int dx = -ring; dx <= ring; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != ring) continue;
                    var cell = new CellCoord(at.X + dx, at.Y + dy);
                    if (PlayerGround.At(world, cell) is not { } spot || spot.Building.Id.Value != building || !PlayerGround.Walkable(world, cell)) continue;
                    if (ring == 1 && PlayerGround.Step(world, visitor, at, cell) is { IsSuccess: false }) continue;
                    if (world.AliveNpcIndex.At(cell).Count > 0) continue;
                    if (visitor.Interior is not null) visitor.ExitBuilding();
                    visitor.MoveTo(cell, ctx.CurrentTick);
                    return;
                }
    }

    /// <summary>Mandado embora (pelo jogador, ou pelo NPC que recusou): efeitos de ter sido recusado e a volta para casa.</summary>
    internal static void TurnAway(WorldState world, TickContext ctx, Npc visitor, Npc host, VisitState state, VisitRules rules, string? reason)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        SocialInteractions.ApplyEffects(world, rules.TurnedAway, visitor, host, 1.0, now, "visit");
        SocialInteractions.NotePair(world, rules.StayInteraction.Length > 0 ? rules.StayInteraction : "visit", visitor, host, now, accepted: false);
        Leave(world, ctx, visitor, state, rules);
    }

    private static void GiveUp(WorldState world, TickContext ctx, Npc visitor, VisitState state, VisitRules rules, Npc? host)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        if (host is not null && state.Stage == "ring")
        {
            SocialInteractions.ApplyEffects(world, rules.Ignored, visitor, host, 1.0, now, "visit");
            NoteIntent(world, rules, visitor, host, WhyNoAnswer, now); // #277: ninguém atendeu: a intenção fica, com o porquê
            SocialInteractions.NotePair(world, rules.StayInteraction.Length > 0 ? rules.StayInteraction : "visit", visitor, host, now, accepted: false); // playtest 9: ficou sem resposta também conta como o último contato (o cooldown): sem isto o mesmo vizinho tocava de novo a cada poucas horas
            if (host.Household is { } hid && world.FindHousehold(hid) is { } home && PlayerHost(world, home, rules) is { } listener)
                Notify(world, listener, NoticeKind, Text(rules, "gaveUp", visitor, listener, "{actor} esperou e foi embora"), null);
        }

        Leave(world, ctx, visitor, state, rules);
    }

    /// <summary>#322: a visita passou mal (vomitou): despede-se já e volta para casa — de dentro, pela porta; a caminho ou à porta, dá meia-volta. Falso se não há visita ou já está voltando.</summary>
    internal static bool GoHomeNow(WorldState world, TickContext ctx, Npc npc)
    {
        if (Of(world, npc.Id.Value) is not { } state || RulesOf(world) is not { } rules || state.Stage == "leave") return false;
        if (state.Stage == "inside") { Leave(world, ctx, npc, state, rules); return true; }
        long now = world.CurrentDate.TotalMilliseconds;
        if (SocialInteractions.Active(npc)) SocialInteractions.Stop(world, ctx, npc);
        NextPhase(world, ctx, npc, state, "leave", now);
        state.Asker = null;
        Hold(npc, state, now);
        Schedule(ctx, npc, state, now + HopMs(world));
        return true;
    }

    private static void Leave(WorldState world, TickContext ctx, Npc npc, VisitState state, VisitRules rules)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        var host = world.FindNpc(new NpcId(state.Host));
        bool wasInside = state.Stage == "inside";
        if (SocialInteractions.Active(npc)) SocialInteractions.Stop(world, ctx, npc);
        else if (npc.BodyTask is { Action: ObjectUsage.Action }) ObjectUsage.Stop(world, ctx, npc); // #368: a estada acabou com a visita no banheiro da casa: o uso vale até aqui
        if (npc.Interior is not null) npc.ExitBuilding();
        if (world.FindBuilding(new BuildingId(state.Building)) is { } house && PlayerGround.DoorOf(house) is { } door) npc.MoveTo(door.Doorstep, ctx.CurrentTick);
        npc.SetFine(null);
        NextPhase(world, ctx, npc, state, "leave", now);
        state.Asker = null;
        Hold(npc, state, now);
        Schedule(ctx, npc, state, now + HopMs(world));
        if (wasInside && host?.Household is { } hid && world.FindHousehold(hid) is { } home && PlayerHost(world, home, rules) is { } listener)
            Notify(world, listener, NoticeKind, Text(rules, "left", npc, listener, "{actor} foi embora"), null);
    }

    private static void Finish(WorldState world, TickContext ctx, Npc npc, VisitState state)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        if (npc.Household is { } hid && world.FindHousehold(hid) is { IsHomeless: false } home && npc.IsAlive) npc.MoveTo(home.Location, ctx.CurrentTick);
        npc.SetBodyTask(null);
        npc.Step(now, 0, now);
        Forget(world, state);
    }

    /// <summary>#1264: pega a caminho da visita ou nela: a visita acaba ali, sem a volta para casa.</summary>
    internal static void Cut(WorldState world, Npc npc)
    {
        if (Of(world, npc.Id.Value) is not { } state) return;
        if (npc.BodyTask is { Action: Action }) npc.SetBodyTask(null);
        Forget(world, state);
    }

    private static void Forget(WorldState world, VisitState state)
    {
        world.Careers?.Visits?.Remove(state);
        if (world.Careers?.Visits is { Count: 0 }) world.Careers.Visits = null;
        world.CareersChanged();
    }

    // ---------------- o jogador ----------------

    /// <summary>O jogador atende a campainha: recebe (a porta se abre) ou manda embora. Só vale para o corpo que foi avisado, enquanto o visitante espera à porta.</summary>
    public static Result<(bool Admitted, string Note)> Answer(WorldState world, TickContext ctx, Npc body, long visitorId, bool receive)
    {
        if (RulesOf(world) is not { } rules || Of(world, visitorId) is not { Stage: "ring" } state || state.Asker != body.Id.Value || world.FindNpc(new NpcId(visitorId)) is not { IsAlive: true } visitor)
            return Result<(bool, string)>.Fail($"{PlayerCommands.Conflict} visita: ninguém está à porta agora");
        if (receive) Admit(world, ctx, visitor, body, state, rules);
        else TurnAway(world, ctx, visitor, body, state, rules, null);
        return Result<(bool, string)>.Ok((receive, Text(rules, receive ? "received" : "sentAway", visitor, body, receive ? "{actor} entrou" : "{actor} foi embora")));
    }

    /// <summary>O morador manda embora quem já entrou (a visita assentou: não há mais campainha). Só vale para o corpo de quem mora na casa visitada, dentro dela, com o visitante em estada. Efeito do dado
    /// (<c>Dismissed</c>, ou <c>TurnedAway</c> sem ele); o visitante sai pela mesma volta de quem foi recusado.</summary>
    public static Result<(bool Admitted, string Note)> Dismiss(WorldState world, TickContext ctx, Npc body, long visitorId)
    {
        if (RulesOf(world) is not { } rules || Of(world, visitorId) is not { Stage: "inside" } state || world.FindNpc(new NpcId(visitorId)) is not { IsAlive: true } visitor
            || !Resident(world, body, state.Building))
            return Result<(bool, string)>.Fail($"{PlayerCommands.Conflict} visita: não há visitante para mandar embora");
        long now = world.CurrentDate.TotalMilliseconds;
        SocialInteractions.ApplyEffects(world, rules.Dismissed ?? rules.TurnedAway, visitor, body, 1.0, now, "visit");
        SocialInteractions.NotePair(world, rules.StayInteraction.Length > 0 ? rules.StayInteraction : "visit", visitor, body, now, accepted: false);
        Leave(world, ctx, visitor, state, rules);
        return Result<(bool, string)>.Ok((false, Text(rules, "dismissed", visitor, body, "{actor} foi embora")));
    }

    private static bool Resident(WorldState world, Npc body, long building) =>
        body.Household is { } hid && world.FindHousehold(hid) is { Dwelling: { } d } && d.Value == building && PlayerGround.InsideBuilding(world, body) == building;

    /// <summary>Os visitantes em estada na casa onde <paramref name="body"/> mora e está: o visitante, a frase de mandar embora (do dado) e onde está (para a oferta do jogador).</summary>
    public static IEnumerable<(Npc Visitor, string Send, CellCoord At)> GuestsFor(WorldState world, Npc body)
    {
        if (world.Careers?.Visits is not { Count: > 0 } list || RulesOf(world) is not { } rules) yield break;
        foreach (var v in list)
            if (v.Stage == "inside" && world.FindNpc(new NpcId(v.Visitor)) is { IsAlive: true } visitor && Resident(world, body, v.Building))
                yield return (visitor, Text(rules, "send", visitor, body, "Mandar {actor} embora"), PlayerGround.PoseOf(world, visitor));
    }

    /// <summary>A porta de uma casa que não é a do jogador: o corpo toca a campainha. Quem atende (o NPC acordado em casa) decide pela chance <c>welcome</c>; sem ninguém, "ninguém atendeu". O corpo só entra se foi recebido.</summary>
    public static Result<(bool Admitted, string Note)> Ring(WorldState world, TickContext ctx, Npc body, Building building)
    {
        if (RulesOf(world) is not { } rules || SocialInteractions.CatalogOf(world) is not { } catalog) return Result<(bool, string)>.Fail($"{PlayerCommands.NotFound} visita: este mundo não tem visitas");
        var home = world.Households.FirstOrDefault(h => h.Dwelling == building.Id);
        if (home is null || home.Id == body.Household) return Result<(bool, string)>.Fail($"{PlayerCommands.Conflict} visita: aí não há quem receba");
        long now = world.CurrentDate.TotalMilliseconds;
        var host = Answerer(world, home);
        if (host is null) return Result<(bool, string)>.Ok((false, Text(rules, "noOne", body, null, "ninguém atendeu")));
        var (chance, reason) = SocialInteractions.EvaluateAccept(world, catalog, rules.Welcome, body, host, now);
        bool accepted = chance >= 100 || chance > 0 && ctx.OneShot($"visit-ring-{body.Id.Value}-{host.Id.Value}-{now}").NextDouble() * 100.0 < chance;
        if (!accepted)
        {
            SocialInteractions.ApplyEffects(world, rules.TurnedAway, body, host, 1.0, now, "visit");
            SocialInteractions.NotePair(world, rules.StayInteraction.Length > 0 ? rules.StayInteraction : "visit", body, host, now, accepted: false);
            string why = string.IsNullOrWhiteSpace(reason) ? "não está recebendo agora" : reason;
            return Result<(bool, string)>.Ok((false, SocialInteractions.Format(rules.Texts.GetValueOrDefault("turnedAt", "{target} não recebe agora: {reason}"), body.Name, host.Name, 0, why)));
        }

        bool first = !SocialInteractions.Acquainted(world, body, host);
        if (first) SocialInteractions.ApplyEffects(world, rules.FirstImpression, body, host, 1.0, now, "visit");
        SocialInteractions.ApplyEffects(world, rules.Welcomed, body, host, 1.0, now, "visit");
        SocialInteractions.NotePair(world, rules.StayInteraction.Length > 0 ? rules.StayInteraction : "visit", body, host, now, accepted: true);
        return Result<(bool, string)>.Ok((true, Text(rules, first ? "welcomedFirst" : "welcomedAt", body, host, "{target} abriu a porta")));
    }

    private static void Notify(WorldState world, Npc who, string kind, string text, string? verb)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var ledger = world.CareersLedger();
        ledger.Notify(world.CurrentDate.TotalMilliseconds, who.Id.Value, who.Household?.Value ?? 0, kind, text, 0, verb, CareerWork.CatalogOf(world)?.Rules.NoticeKeep ?? 40);
        world.CareersChanged();
    }

    // ---------------- leitura ----------------

    /// <summary>O visitante que espera à porta e foi avisado ao corpo <paramref name="body"/> (o jogador pode atender): o visitante e o texto das duas opções (do dado).</summary>
    public static (Npc Visitor, string Receive, string Send, CellCoord Doorstep)? RingingFor(WorldState world, Npc body)
    {
        if (world.Careers?.Visits is not { Count: > 0 } list || RulesOf(world) is not { } rules) return null;
        foreach (var v in list)
            if (v.Stage == "ring" && v.Asker == body.Id.Value && world.FindNpc(new NpcId(v.Visitor)) is { IsAlive: true } visitor && world.FindBuilding(new BuildingId(v.Building)) is { } b && PlayerGround.DoorOf(b) is { } door)
                return (visitor, Text(rules, "receive", visitor, body, "Receber {actor}"), Text(rules, "send", visitor, body, "Mandar {actor} embora"), door.Doorstep);
        return null;
    }

    /// <summary>A porta de <paramref name="building"/> é a casa de outra pessoa (o jogador toca a campainha em vez de entrar)? Só em mundo com visitas no dado.</summary>
    public static bool OthersHome(WorldState world, Npc body, Building building)
    {
        if (RulesOf(world) is null) return false;
        foreach (var h in world.Households)
            if (h.Dwelling == building.Id) return h.Id != body.Household && !h.IsEmpty;
        return false;
    }

    public static string RingText(WorldState world) => RulesOf(world)?.Texts.GetValueOrDefault("ring", "Tocar a campainha") ?? "Tocar a campainha";

    /// <summary>O que a tarefa de visita diz ao cliente (rótulo do dado e fase de caminhada ou parada).</summary>
    public static (string Label, string Phase)? ViewOf(WorldState world, BodyTask task)
    {
        if (task.Action != Action || RulesOf(world) is not { } rules || world.FindNpc(new NpcId(task.Partner)) is not { } host) return null;
        string key = task.Use switch { "ring" => "ringing", "leave" => "returning", _ => "walking" };
        string label = SocialInteractions.Format(rules.Texts.GetValueOrDefault(key, ""), "", host.Name, 0, null);
        return (label, task.Use == "ring" ? "do" : "walk");
    }
}
