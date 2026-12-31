using System.Globalization;
using System.Runtime.CompilerServices;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cosmos;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>#1155: a fraqueza com regra própria (<see cref="PowerWeaknessRule"/>): quanto dela há agora, o que corta de cada poder e o que faz no corpo e na
/// cabeça. O contato é achado por <see cref="PowerEmissions"/> ou vem de um golpe. <see cref="Next"/> só lê; o que muda o corpo (saúde, traço, emoção, forma,
/// quem viu) acontece em <see cref="Settle"/>, num evento marcado ou na hora cheia, nunca no meio de um passo de alguém.</summary>
internal static class PowerWeakness
{
    private const int Full = 1000;
    private const int DoseSteps = 10; // a dose cresce em décimos: é quando o corte muda, e quando há evento
    private const long MicroPerPoint = 1_000_000;
    internal const string DeathCause = "fraqueza", EventKind = "weak|";

    internal static PowerWeaknessRule? RuleOf(WorldState world, string type)
    {
        if (world.Extraordinary.Origins?.Weaknesses is not { } rules) return null;
        for (int i = 0; i < rules.Count; i++)
            if (string.Equals(rules[i].Type, type, StringComparison.Ordinal)) return rules[i];
        return null;
    }

    // --- quanto há agora ---

    /// <summary>Onde <see cref="Next"/> e <see cref="Settle"/> montam a lista: reaproveitada, porque isto roda a cada passo de quem anda por perto.</summary>
    [ThreadStatic] private static List<PowerWeakened>? _next, _settled;

    /// <summary>As fraquezas que agem agora, contando o tempo que passou; a mesma lista se nada mudou. Só lê. Uma lista nova vale só até a próxima
    /// chamada: quem a guarda copia.</summary>
    internal static IReadOnlyList<PowerWeakened>? Next(WorldState world, Npc npc, ExtraordinaryCarrierState carrier, CellCoord cell, bool located)
    {
        var rules = world.Extraordinary.Origins?.Weaknesses;
        var had = carrier.Runtime?.Weakened;
        if (rules is null && had is null) return null;
        if (npc.IsAway) return had; // fora do mundo o corpo está parado
        long now = world.CurrentDate.TotalMilliseconds;
        List<PowerWeakened>? next = null;
        bool? stars = PowerEffects.NoStars(world) ? false : null;
        int had0 = had?.Count ?? 0, kept = 0; // quantas de had seguem iguais, na mesma ordem: a lista só se monta na primeira diferença
        for (int i = 0; i < (rules?.Count ?? 0); i++)
        {
            var rule = rules![i];
            var old = Find(had, rule.Type);
            int near = PowerEmissions.NearPm(world, cell, rule, located);
            if (near < Full && (stars ??= PowerEffects.FeelsStars(world, carrier))) near = Math.Max(near, PowerSun.SickPm(world, npc, carrier, rule)); // #1156
            if (near == 0 && old is null) continue;
            bool subject = Subject(world, npc, carrier, rule);
            Keep(Step(rule, old, subject ? near : 0, subject, now, out bool same), same);
        }
        for (int i = 0; i < had0; i++)
            if (RuleOf(world, had![i].Type) is null) Keep(Over(had[i]), false); // as leis daqui não a conhecem
        if (next is null && kept == had0) return had;
        return next ?? (kept == 0 ? null : Start());

        void Keep(PowerWeakened? item, bool same)
        {
            if (item is not { } at) return;
            if (next is null && kept < had0 && (same ? ReferenceEquals(had![kept].Type, at.Type) : at == had![kept])) kept++;
            else (next ??= Start()).Add(at);
        }

        List<PowerWeakened> Start()
        {
            var list = _next ??= [];
            list.Clear();
            for (int i = 0; i < kept; i++) list.Add(had![i]);
            return list;
        }
    }

    /// <summary>O portador como está agora, sem gravar: a recusa de uma forma confere por aqui.</summary>
    internal static ExtraordinaryCarrierState Live(WorldState world, Npc npc, ExtraordinaryCarrierState carrier) =>
        Next(world, npc, carrier, PlayerGround.PoseOf(world, npc), located: false) is var next && ReferenceEquals(next, carrier.Runtime?.Weakened) ? carrier
            : carrier with { Runtime = (carrier.Runtime ?? new PowerRuntime()) with { Weakened = next } };

    private static PowerWeakened? Find(IReadOnlyList<PowerWeakened>? all, string type)
    {
        for (int i = 0; i < (all?.Count ?? 0); i++)
            if (string.Equals(all![i].Type, type, StringComparison.Ordinal)) return all[i];
        return null;
    }

    /// <summary>É vulnerável ao tipo e é de quem a regra fala?</summary>
    internal static bool Subject(WorldState world, Npc npc, ExtraordinaryCarrierState carrier, PowerWeaknessRule rule)
    {
        if (Array.IndexOf(PowerEffects.Weaknesses(world, carrier), rule.Type) < 0) return false;
        if (rule.ActsOn.Count == 0) return true;
        for (int i = 0; i < rule.ActsOn.Count; i++)
        {
            if (PowerFormTokens.Subject(rule.ActsOn[i]) is not { IsSuccess: true, Value: var who }) continue;
            if (who.Kind switch
            {
                PowerSubjectKind.Stranger => Strangers.Of(world, npc) is not null,
                PowerSubjectKind.Culture => npc.Culture.Id == who.Id,
                _ => Array.Exists(PowerEffects.Powers(world, carrier), p => string.Equals(p.Source, who.Key, StringComparison.Ordinal)),
            }) return true;
        }
        return false;
    }

    private static PowerWeakened? Step(PowerWeaknessRule rule, PowerWeakened? old, int near, bool subject, long now, out bool unchanged)
    {
        unchanged = false;
        if (old is null && near == 0) return null;
        long dose = old is { } o ? DoseAt(rule, o, now) : 0, until = old?.UntilMs ?? 0;
        int had = old?.StrengthPm ?? 0, was = old?.NearPm ?? 0, there = StrengthPm(rule, dose, near > 0 ? near : was);
        if (near == 0 && was > 0) until = now + AfterMs(rule); // o contato acabou agora
        else if (there >= had && near > 0) until = 0;
        else if (until == 0) until = now + AfterMs(rule); // afastou-se: o que já tinha segue pelo tempo da regra
        int strength = until > now ? Math.Max(had, there) : near > 0 ? there : 0;
        if (near == 0 && (!subject || strength == 0)) return Over(Accrued(rule, old!.Value, now));
        if (until <= now) until = 0;
        if (old is { } same && (was, had, same.UntilMs) == (near, strength, until))
        {
            unchanged = true;
            return old;
        }
        return (old is { } before ? Accrued(rule, before, now) : new PowerWeakened(rule.Type, 0, now)) with { NearPm = near, StrengthPm = strength, UntilMs = until };
    }

    /// <summary>Acabou: some, ou espera sem força nenhuma até o corpo ser acertado.</summary>
    private static PowerWeakened? Over(PowerWeakened at) => at is { TraitShift: 0, FormId: null, HurtMicro: < MicroPerPoint } ? null
        : at with { StrengthPm = 0, NearPm = 0, UntilMs = 0 };

    private static long AfterMs(PowerWeaknessRule rule) => (long)Math.Round(rule.AfterSeconds * 1000);

    private static long FullDoseMs(PowerWeaknessRule rule) => (long)Math.Round(rule.FullDoseSeconds * 1000);

    private static int DosePm(PowerWeaknessRule rule, long doseMs) =>
        FullDoseMs(rule) is > 0 and var full ? (int)(Math.Min(doseMs, full) * DoseSteps / full) * (Full / DoseSteps) : Full;

    private static int StrengthPm(PowerWeaknessRule rule, long doseMs, int near) => near * DosePm(rule, doseMs) / Full;

    private static long DoseAt(PowerWeaknessRule rule, PowerWeakened at, long now) =>
        Math.Min(FullDoseMs(rule), at.DoseMs + at.NearPm * Math.Max(0, now - at.AtMs) / Full);

    /// <summary>O mesmo contato com a dose e a saúde perdida acertadas até agora (ou até o efeito ter acabado).</summary>
    private static PowerWeakened Accrued(PowerWeaknessRule rule, PowerWeakened at, long now) =>
        at with { AtMs = now, DoseMs = DoseAt(rule, at, now), HurtMicro = HurtAt(rule, at, now) };

    private static long HurtAt(PowerWeaknessRule rule, PowerWeakened at, long now)
    {
        if (rule.HealthPerHour == 0) return at.HurtMicro;
        long end = at.NearPm > 0 ? now : Math.Min(now, at.UntilMs);
        double hours = Math.Max(0, end - at.AtMs) / (double)WorldMillis.PerHour;
        return at.HurtMicro + (long)Math.Round(rule.HealthPerHour * at.StrengthPm / Full * hours * MicroPerPoint);
    }

    /// <summary>Saiu do mundo: a conta para aqui.</summary>
    internal static IReadOnlyList<PowerWeakened>? Paused(WorldState world, ExtraordinaryCarrierState carrier) => carrier.Runtime?.Weakened?
        .Select(at => RuleOf(world, at.Type) is { } rule && (at.NearPm > 0 || at.UntilMs > 0) ? Accrued(rule, at, world.CurrentDate.TotalMilliseconds) : at).ToList();

    /// <summary>De volta, <paramref name="awayMs"/> depois: o que tem hora anda esse tempo.</summary>
    internal static IReadOnlyList<PowerWeakened>? Resumed(PowerRuntime runtime, long awayMs) => runtime.Weakened?
        .Select(at => at with { AtMs = at.AtMs + awayMs, UntilMs = at.UntilMs > 0 ? at.UntilMs + awayMs : 0 }).ToList();

    // --- o que corta ---

    /// <summary>Quanto do poder está cortado (milésimos), pela fraqueza sem regra (tudo) e pelas que têm, somadas como o cenário diz.</summary>
    internal static int CutPm(WorldState world, ExtraordinaryCarrierState carrier, string powerId)
    {
        if (carrier.Runtime is not { } runtime) return 0;
        return runtime.WeakenedBy is not null ? Full : runtime.Weakened is { } all ? CutPm(world, all, powerId) : 0;
    }

    internal static int CutPm(WorldState world, IReadOnlyList<PowerWeakened> all, string powerId)
    {
        string? sum = world.Extraordinary.Origins?.WeaknessSum;
        double cut = 0, left = 1;
        for (int i = 0; i < all.Count; i++)
        {
            if (all[i].StrengthPm == 0 || RuleOf(world, all[i].Type) is not { } rule || !Cuts(rule, powerId)) continue;
            double one = rule.CutPercent / 100 * all[i].StrengthPm / Full;
            cut = sum == PowerWeaknessRule.Add ? cut + one : Math.Max(cut, one);
            left *= 1 - one;
        }
        return (int)Math.Round(Full * Math.Clamp(sum == PowerWeaknessRule.Multiply ? 1 - left : cut, 0, 1));
    }

    /// <summary>Uma fraqueza, com regra ou sem (#1209), cala este poder por inteiro, do jeito que está gravado: quem usa sozinho ou no dia a dia não o usa.</summary>
    internal static bool Silences(WorldState world, ExtraordinaryCarrierState carrier, string powerId) =>
        CutPm(world, carrier, powerId) >= Full;

    private static bool Cuts(PowerWeaknessRule rule, string powerId) => rule.Powers.Count == 0 || rule.Powers.Contains(powerId, StringComparer.Ordinal);

    /// <summary>O tipo com regra que cala este poder por inteiro agora, ou nulo. Só lê: a recusa confere por aqui, sem gravar.</summary>
    internal static string? Silencer(WorldState world, Npc npc, ExtraordinaryCarrierState carrier, string powerId)
    {
        if (Next(world, npc, carrier, PlayerGround.PoseOf(world, npc), located: false) is not { } all || CutPm(world, all, powerId) < Full) return null;
        PowerWeakened strongest = default;
        for (int i = 0; i < all.Count; i++)
            if (all[i].StrengthPm > strongest.StrengthPm && RuleOf(world, all[i].Type) is { CutPercent: > 0 } rule && Cuts(rule, powerId)) strongest = all[i];
        return strongest.Type;
    }

    /// <summary>A forma em que uma fraqueza o pôs: não sai dela por vontade, prazo nem energia.</summary>
    internal static bool HoldsForm(ExtraordinaryCarrierState carrier)
    {
        for (int i = 0; i < (carrier.Runtime?.Weakened?.Count ?? 0); i++)
            if (carrier.Runtime!.Weakened![i].FormId is { } form && form == carrier.Runtime.FormId) return true;
        return false;
    }

    // --- o golpe ---

    private static bool Touches(WorldState world, PowerWeaknessRule rule, string type, string? powerId) =>
        rule.Damage.Contains(type, StringComparer.Ordinal)
        || rule.Sources.Count > 0 && powerId is not null && PowerEffects.Find(world, powerId) is { } power && rule.Sources.Contains(power.Source, StringComparer.Ordinal);

    /// <summary>Quantas vezes o golpe pesa mais por ser o que o enfraquece: o tipo de dano, ou o tipo da regra que conta este dano ou esta origem.</summary>
    internal static int DamageFactor(WorldState world, Npc npc, ExtraordinaryCarrierState carrier, string type, string? powerId)
    {
        var tags = PowerEffects.Powers(world, carrier).SelectMany(power => power.IntrinsicVulnerabilities);
        int factor = ExtraordinaryMechanicSupport.VulnerabilityFactor(tags, type);
        foreach (var rule in world.Extraordinary.Origins?.Weaknesses ?? [])
            if (Touches(world, rule, type, powerId) && Subject(world, npc, carrier, rule)) factor = Math.Max(factor, ExtraordinaryMechanicSupport.VulnerabilityFactor(tags, rule.Type));
        return factor;
    }

    /// <summary>Um golpe do que o enfraquece vale o contato inteiro, e o efeito segue pelo tempo da regra.</summary>
    internal static void Struck(WorldState world, TickContext ctx, Npc npc, string type, string? powerId)
    {
        if (world.Extraordinary.Origins?.Weaknesses is not { } rules || world.CarrierOf(npc.Id) is not { } carrier) return;
        long now = world.CurrentDate.TotalMilliseconds;
        List<PowerWeakened>? next = null;
        foreach (var rule in rules)
        {
            var at = Find(carrier.Runtime?.Weakened, rule.Type);
            if (Touches(world, rule, type, powerId) && Subject(world, npc, carrier, rule))
            {
                at = Accrued(rule, at ?? new PowerWeakened(rule.Type, 0, now), now) with { DoseMs = FullDoseMs(rule), StrengthPm = Full, UntilMs = now + AfterMs(rule) };
            }
            if (at is { } now0) (next ??= []).Add(now0);
        }
        if (next is not null) PowerEmissions.Write(world, ctx, npc, carrier.Runtime?.WeakenedBy, next);
    }

    // --- o corpo e a cabeça ---

    /// <summary>O próximo instante a acertar: já, se o corpo ainda não está como elas mandam; senão, quando a dose passa de um décimo ou o efeito acaba.
    /// 0 = nenhum antes da hora cheia, que acerta todos (<see cref="PowerEmissions.RefreshAll"/>): no passo de uma hora, sempre.</summary>
    private static long DueOf(WorldState world, ExtraordinaryCarrierState carrier, IReadOnlyList<PowerWeakened>? all, long now)
    {
        if (all is null || !world.FineTime) return 0;
        if (!Steady(world, carrier, all, now, drift: true)) return now + 1;
        long due = long.MaxValue;
        for (int i = 0; i < all.Count; i++)
        {
            var at = all[i];
            if (at.NearPm == 0 || at.UntilMs > 0) due = Math.Min(due, Math.Max(at.UntilMs, now + 1));
            else if (RuleOf(world, at.Type) is { } rule && FullDoseMs(rule) is > 0 and var full && DoseAt(rule, at, now) is var dose && dose < full)
            {
                long step = dose * DoseSteps / full + 1, need = (step * full + DoseSteps - 1) / DoseSteps - dose;
                due = Math.Min(due, now + Math.Max(1, (need * Full + at.NearPm - 1) / at.NearPm));
            }
        }
        return WorldMillis.ToHourFloor(due) > WorldMillis.ToHourFloor(now) ? 0 : due;
    }

    /// <summary>Grava o que o enfraquece agora, com a energia acertada, e marca o próximo instante (com <paramref name="settling"/>, é o acerto em curso que
    /// o marca).</summary>
    internal static void Commit(WorldState world, TickContext ctx, Npc npc, string? silencedBy, IReadOnlyList<PowerWeakened>? all, bool settling = false)
    {
        var carrier = PowerEnergy.SettleInPlace(world, world.CarrierOf(npc.Id)!);
        var runtime = carrier.Runtime!;
        long had = runtime.WeakDueMs, due = settling && all is not null ? had : DueOf(world, carrier, all, world.CurrentDate.TotalMilliseconds);
        runtime.Weaken(all);
        (runtime.WeakenedBy, runtime.WeakDueMs) = (silencedBy, due);
        PowerEnergy.RateInPlace(world, npc, carrier);
        if (due > 0 && due != had) Schedule(ctx, npc, due);
    }

    /// <summary>Remarca o próximo instante sem mudar mais nada.</summary>
    internal static void Reschedule(WorldState world, TickContext ctx, Npc npc, ExtraordinaryCarrierState? known = null)
    {
        if ((known ?? world.CarrierOf(npc.Id)) is not { Runtime: { } runtime } carrier) return;
        long due = DueOf(world, carrier, runtime.Weakened, world.CurrentDate.TotalMilliseconds);
        if (due == runtime.WeakDueMs) return;
        runtime.WeakDueMs = due;
        if (due > 0) Schedule(ctx, npc, due);
    }

    /// <summary>O mundo entrou no passo fino: o que antes esperava a hora cheia ganha o instante certo.</summary>
    internal static void OnFineEntry(WorldState world)
    {
        if (world.Extraordinary.Origins?.Weaknesses is null) return;
        var ctx = PowerEmissions.BetweenTicks(world);
        foreach (var (state, npc) in world.LivingCarriers())
            if (state.Runtime?.Weakened is not null) Reschedule(world, ctx, npc);
    }

    /// <summary>O texto do evento de cada pessoa é sempre o mesmo: o instante já está no evento.</summary>
    private static readonly ConditionalWeakTable<Npc, string> Payloads = [];

    private static void Schedule(TickContext ctx, Npc npc, long due) => ctx.ScheduleEventAtMs(due, PowerRealtimeSystem.SystemName,
        Payloads.GetValue(npc, static of => string.Create(CultureInfo.InvariantCulture, $"{EventKind}{of.Id.Value}")));

    /// <summary>O instante marcado chegou. Um evento velho não confere com o gravado.</summary>
    internal static void OnDue(WorldState world, TickContext ctx, ReadOnlySpan<char> who, long due)
    {
        if (long.TryParse(who, CultureInfo.InvariantCulture, out long id) && world.FindNpc(new NpcId(id)) is { IsAlive: true } npc
            && world.CarrierOf(npc.Id)?.Runtime?.WeakDueMs == due) Settle(world, ctx, npc);
    }

    /// <summary>Acerta o corpo com o que age agora: a saúde que já se perdeu, o traço, a emoção, a forma e quem viu.</summary>
    internal static void Settle(WorldState world, TickContext ctx, Npc npc, bool located = false, ExtraordinaryCarrierState? known = null)
    {
        if (PowerEmissions.Refreshed(world, ctx, npc, known ?? world.CarrierOf(npc.Id), located, settling: true) is not { Runtime.Weakened: { } all } carrier || npc.IsAway) return;
        long now = world.CurrentDate.TotalMilliseconds, points = 0;
        if (Steady(world, carrier, all, now))
        {
            for (int i = 0; i < all.Count; i++) Feel(world, npc, all[i], ctx.CurrentTick);
            Reschedule(world, ctx, npc, carrier);
            return;
        }
        string? force = null, seen = null;
        bool release = false;
        var next = _settled ??= [];
        next.Clear();
        for (int i = 0; i < all.Count; i++)
        {
            var was = all[i];
            var rule = RuleOf(world, was.Type);
            var at = was; // a conta segue aberta desde AtMs: só se acerta quando fecha um ponto de saúde
            if (rule is not null && HurtAt(rule, was, now) >= MicroPerPoint) at = Accrued(rule, was, now);
            points += at.HurtMicro / MicroPerPoint;
            if (at.HurtMicro >= MicroPerPoint) at = at with { HurtMicro = at.HurtMicro % MicroPerPoint };
            Feel(world, npc, at, ctx.CurrentTick);
            string? form = FormOf(world, carrier, rule, at, now);
            if (form is not null && at.FormId is null) force ??= form;
            if (form is null && at.FormId is not null) release = true;
            if (at.FormId != form) at = at with { FormId = form };
            if (at.StrengthPm > 0 && !at.Shown)
            {
                seen ??= at.Type;
                at = at with { Shown = at.Type == seen }; // um de cada vez: o próximo conta no acerto seguinte
            }
            next.Add(at);
        }
        Sway(world, npc, next);
        next.RemoveAll(at => at is { StrengthPm: 0, NearPm: 0 });
        Commit(world, ctx, npc, carrier.Runtime.WeakenedBy, next.Count > 0 ? next : null);
        if (release && force is null && !HoldsForm(world.CarrierOf(npc.Id)!)) PowerForms.Leave(world, ctx, npc, "fraqueza");
        if (force is not null) PowerForms.Force(world, ctx, npc, force);
        if (seen is not null) Show(world, ctx, npc, seen);
        if (points > 0) Hurt(world, ctx, npc, points);
    }

    /// <summary>O corpo já está como as fraquezas mandam: nada a gravar. Com <paramref name="drift"/>, o traço de quem segue enfraquecido pode esperar o
    /// próximo acerto: um passo para mais perto ou mais longe não pede um só para ele.</summary>
    private static bool Steady(WorldState world, ExtraordinaryCarrierState carrier, IReadOnlyList<PowerWeakened> all, long now, bool drift = false)
    {
        for (int i = 0; i < all.Count; i++)
        {
            var at = all[i];
            if (at.StrengthPm > 0 ? !at.Shown : at.NearPm == 0) return false;
            var rule = RuleOf(world, at.Type);
            if (rule is null || HurtAt(rule, at, now) >= MicroPerPoint || FormOf(world, carrier, rule, at, now) != at.FormId || !(drift && at.StrengthPm > 0) && !Swayed(world, at)) return false;
        }
        return true;
    }

    /// <summary>A forma em que esta fraqueza o põe agora, ou nulo.</summary>
    private static string? FormOf(WorldState world, ExtraordinaryCarrierState carrier, PowerWeaknessRule? rule, PowerWeakened at, long now) =>
        rule?.Form is { } wanted && at.StrengthPm > 0 && DosePm(rule, DoseAt(rule, at, now)) == Full && PowerForms.Find(world, carrier, wanted) is not null ? wanted : null;

    private static bool Swayed(WorldState world, PowerWeakened at) =>
        Wanted(world, at) is var want && (want.Amount, want.Amount == 0 ? null : want.Name) == (at.TraitShift, at.Trait);

    /// <summary>Os traços vão até onde as regras mandam agora. Um traço para em 0 e em 100, então o desvio de um tipo depende dos que vieram antes: na
    /// mudança, todos voltam na ordem inversa e entram de novo. Assim, no fim, o traço é exatamente o que era.</summary>
    private static void Sway(WorldState world, Npc npc, List<PowerWeakened> all)
    {
        bool still = true;
        for (int i = 0; i < all.Count; i++) still &= Swayed(world, all[i]);
        if (still) return;
        if (all.Count == 1 && Wanted(world, all[0]) is { Amount: not 0 } want && (all[0].Trait ?? want.Name) == want.Name)
        {
            all[0] = all[0] with { TraitShift = MindMechanic.Reshift(npc, want.Name, all[0].TraitShift, want.Amount), Trait = want.Name };
            if (all[0].TraitShift == 0) all[0] = all[0] with { Trait = null };
            return;
        }
        Unsway(npc, all);
        for (int i = 0; i < all.Count; i++)
        {
            var (name, amount) = Wanted(world, all[i]);
            int shift = amount == 0 ? 0 : MindMechanic.Shift(npc, name, amount);
            all[i] = all[i] with { TraitShift = shift, Trait = shift == 0 ? null : name };
        }
    }

    private static (string Name, int Amount) Wanted(WorldState world, PowerWeakened at) =>
        RuleOf(world, at.Type) is { Trait: not null } rule && Read(rule) is { Trait: { } trait }
            ? (trait.Name, (int)Math.Round(trait.Amount * at.StrengthPm / (double)Full)) : ("", 0);

    /// <summary>#1224: o traço e a emoção da regra, já lidos: a última regra que esta linha de execução leu, porque quase todos os portadores perguntam da mesma.</summary>
    private sealed record Told(PowerWeaknessRule Rule, (string Name, int Amount)? Trait, (string Name, int Amount)? Emotion);

    [ThreadStatic] private static Told? _told;

    private static Told Read(PowerWeaknessRule rule) => _told is { } had && ReferenceEquals(had.Rule, rule) ? had : _told = new Told(rule,
        rule.Trait is { } trait && PowerFormTokens.Trait(trait) is { IsSuccess: true, Value: var sway } ? (sway.Name, sway.Amount) : null,
        rule.Emotion is { } emotion && PowerFormTokens.Emotion(emotion) is { IsSuccess: true, Value: var felt } ? (felt.Item1, felt.Item2) : null);

    private static void Unsway(Npc npc, IReadOnlyList<PowerWeakened> all)
    {
        for (int i = all.Count - 1; i >= 0; i--)
            if (all[i].Trait is { } trait) MindMechanic.Shift(npc, trait, -all[i].TraitShift);
    }

    /// <summary>Deixou de ser portador com um efeito em curso: o traço volta ao que era.</summary>
    internal static void Release(Npc npc, ExtraordinaryCarrierState? carrier) => Unsway(npc, carrier?.Runtime?.Weakened ?? []);

    /// <summary>Sustenta a emoção em volta desse nível: só soma o que falta, quando falta mais de um quinto.</summary>
    private static void Feel(WorldState world, Npc npc, PowerWeakened at, long tick)
    {
        if (at.StrengthPm == 0 || RuleOf(world, at.Type) is not { Emotion: not null } rule || Read(rule).Emotion is not var (emotion, amount)) return;
        double level = amount / 100.0 * at.StrengthPm / Full;
        double missing = level - PowerForms.Feels(world, npc, emotion, tick) / 100;
        if (missing <= level / 5) return; // a emoção esfria devagar: um quinto a menos ainda é ela
        PsycheMechanic.Feel(world, npc, tick, emotion switch
        {
            "fear" => new LifeEventImpact(0, Fear: missing),
            "anger" => new LifeEventImpact(0, Anger: missing),
            "joy" => new LifeEventImpact(0, Joy: missing),
            "grief" => new LifeEventImpact(0, Grief: missing),
            _ => new LifeEventImpact(0, Shame: missing),
        });
    }

    /// <summary>Tira saúde; quem não tem o bastante morre, com a causa no registro.</summary>
    internal static void Hurt(WorldState world, TickContext ctx, Npc npc, long points, string cause = DeathCause)
    {
        if (NpcStatAccessors.Health.Read(npc, ctx.CurrentTick) - points <= AliveNpcIndex.EndangeredHealth)
        {
            NpcDeath.Apply(world, ctx, npc, WorldEventKind.Death, cause);
            return;
        }
        NpcStatAccessors.Health.SubtractRaw(npc, (int)points, ctx.CurrentTick);
        PowerForms.CheckLoss(world, ctx, npc);
    }

    // --- quem viu ---

    /// <summary>Quem está acordado e o vê, e ele mesmo, passam a saber o que o enfraquece. Só entra na história se alguém ali não sabia.</summary>
    private static void Show(WorldState world, TickContext ctx, Npc npc, string type)
    {
        if (!Gossip.On(world, out var gossip)) return; // sem história ou sem conversa, ninguém guarda relato
        var seers = PowerWitness.Watching(world, npc);
        bool news = !Knows(npc, npc, type);
        for (int i = 0; i < seers.Count && !news; i++) news = !Knows(seers[i], npc, type);
        if (!news) return;
        ctx.LogEvent(WorldEventKind.PowerWeakened, $"{npc.Id.Value}|{type}", PowerRealtimeSystem.SystemName, PowerSkySources.CauseOf(world, type, npc.CurrentLocation));
        if (Known(npc, npc, type) is not { } told) return;
        foreach (var seer in seers)
            if (!Knows(seer, npc, type)) Gossip.Learn(world, seer, told, gossip);
    }

    private static bool Knows(Npc who, Npc about, string type) => Known(who, about, type) is not null;

    /// <summary>O que enfraquece o personagem agora, como ele o sente: a força sempre, o tipo só se já descobriu; nulo = nada.</summary>
    internal static IReadOnlyList<PowerWeakenedView>? Felt(Npc npc, ExtraordinaryCarrierState carrier)
    {
        var felt = new List<PowerWeakenedView>();
        if (carrier.Runtime?.WeakenedBy is { } whole) felt.Add(new(Named(whole), 100));
        foreach (var at in carrier.Runtime?.Weakened ?? [])
            if (at.StrengthPm > 0) felt.Add(new(Named(at.Type), at.StrengthPm / 10.0));
        return felt.Count > 0 ? felt : null;

        string? Named(string type) => Knows(npc, npc, type) ? type : null;
    }

    private static HeardFact? Known(Npc who, Npc about, string type)
    {
        if (who.Psyche?.Heard is not { } heard) return null;
        for (int i = 0; i < heard.Count; i++)
            if (heard[i].What == WorldEventKind.PowerWeakened && heard[i].Who == about.Id.Value && heard[i].About == type) return heard[i];
        return null;
    }

    /// <summary>O poder, com este tipo de dano, explora uma fraqueza que <paramref name="npc"/> acredita que <paramref name="target"/> tem? É a versão dele:
    /// pode ter ouvido errado.</summary>
    internal static bool Exploits(WorldState world, Npc npc, Npc target, PowerDescriptor power, string type)
    {
        if (npc.Psyche?.Heard is not { } heard) return false;
        for (int i = 0; i < heard.Count; i++)
            if (heard[i] is { What: WorldEventKind.PowerWeakened, About: { } believed } fact && fact.Who == target.Id.Value
                && (believed == type || RuleOf(world, believed) is { } rule && Touches(world, rule, type, power.Id))) return true;
        return false;
    }
}
