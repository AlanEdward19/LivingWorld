using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cosmos;
using LivingWorld.Simulation.Extraordinary.Mechanics;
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
    internal const string DeathCause = "fraqueza";

    internal static PowerWeaknessRule? RuleOf(WorldState world, string type)
    {
        if (world.Extraordinary.Origins?.Weaknesses is not { } rules) return null;
        for (int i = 0; i < rules.Count; i++)
            if (string.Equals(rules[i].Type, type, StringComparison.Ordinal)) return rules[i];
        return null;
    }

    // --- quanto há agora ---

    /// <summary>As fraquezas que agem agora, contando o tempo que passou; a mesma lista se nada mudou. Só lê.</summary>
    internal static IReadOnlyList<PowerWeakened>? Next(WorldState world, Npc npc, ExtraordinaryCarrierState carrier, bool located)
    {
        var rules = world.Extraordinary.Origins?.Weaknesses;
        var had = carrier.Runtime?.Weakened;
        if (rules is null && had is null) return null;
        if (npc.IsAway) return had; // fora do mundo o corpo está parado
        if (had is null && PowerEffects.Weaknesses(world, carrier).Length == 0) return null;
        long now = world.CurrentDate.TotalMilliseconds;
        List<PowerWeakened>? next = null;
        for (int i = 0; i < (rules?.Count ?? 0); i++)
        {
            var rule = rules![i];
            bool subject = Subject(world, npc, carrier, rule);
            if (Step(rule, Find(had, rule.Type), subject ? PowerEmissions.NearPm(world, npc, rule, located) : 0, subject, now) is { } item) (next ??= []).Add(item);
        }
        foreach (var old in had ?? [])
            if (RuleOf(world, old.Type) is null && Over(old) is { } left) (next ??= []).Add(left); // as leis daqui não a conhecem
        return had is not null && next is not null && had.SequenceEqual(next) ? had : next;
    }

    /// <summary>O portador como está agora, sem gravar: a recusa confere por aqui.</summary>
    internal static ExtraordinaryCarrierState Live(WorldState world, Npc npc, ExtraordinaryCarrierState carrier) =>
        Next(world, npc, carrier, located: false) is var next && ReferenceEquals(next, carrier.Runtime?.Weakened) ? carrier
            : carrier with { Runtime = (carrier.Runtime ?? new PowerRuntime()) with { Weakened = next } };

    private static PowerWeakened? Find(IReadOnlyList<PowerWeakened>? all, string type)
    {
        for (int i = 0; i < (all?.Count ?? 0); i++)
            if (string.Equals(all![i].Type, type, StringComparison.Ordinal)) return all[i];
        return null;
    }

    /// <summary>É vulnerável ao tipo e é de quem a regra fala?</summary>
    private static bool Subject(WorldState world, Npc npc, ExtraordinaryCarrierState carrier, PowerWeaknessRule rule)
    {
        if (Array.IndexOf(PowerEffects.Weaknesses(world, carrier), rule.Type) < 0) return false;
        if (rule.ActsOn.Count == 0) return true;
        foreach (string token in rule.ActsOn)
        {
            if (PowerFormTokens.Subject(token) is not { IsSuccess: true, Value: var who }) continue;
            if (who.Kind switch
            {
                PowerSubjectKind.Stranger => Strangers.Of(world, npc) is not null,
                PowerSubjectKind.Culture => npc.Culture.Id == who.Id,
                _ => Array.Exists(PowerEffects.Powers(world, carrier), p => string.Equals(p.Source, who.Key, StringComparison.Ordinal)),
            }) return true;
        }
        return false;
    }

    private static PowerWeakened? Step(PowerWeaknessRule rule, PowerWeakened? old, int near, bool subject, long now)
    {
        if (old is null && near == 0) return null;
        var at = old is null ? new PowerWeakened(rule.Type, 0, now) : Accrued(rule, old, now);
        int there = StrengthPm(rule, at.DoseMs, near > 0 ? near : at.NearPm);
        long until = at.UntilMs;
        if (near == 0 && at.NearPm > 0) until = now + AfterMs(rule); // o contato acabou agora
        else if (there >= at.StrengthPm && near > 0) until = 0;
        else if (until == 0) until = now + AfterMs(rule); // afastou-se: o que já tinha segue pelo tempo da regra
        int strength = until > now ? Math.Max(at.StrengthPm, there) : near > 0 ? there : 0;
        if (near == 0 && (!subject || strength == 0)) return Over(at);
        if (until <= now) until = 0;
        return old is not null && (old.NearPm, old.StrengthPm, old.UntilMs) == (near, strength, until) ? old : at with { NearPm = near, StrengthPm = strength, UntilMs = until };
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
    private static PowerWeakened Accrued(PowerWeaknessRule rule, PowerWeakened at, long now)
    {
        long end = at.NearPm > 0 ? now : Math.Min(now, at.UntilMs);
        double hours = Math.Max(0, end - at.AtMs) / (double)WorldMillis.PerHour;
        return at with
        {
            AtMs = now,
            DoseMs = DoseAt(rule, at, now),
            HurtMicro = at.HurtMicro + (long)Math.Round(rule.HealthPerHour * at.StrengthPm / Full * hours * MicroPerPoint),
        };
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
        if (runtime.WeakenedBy is not null) return Full;
        if (runtime.Weakened is not { } all) return 0;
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

    /// <summary>Uma fraqueza com regra cala este poder por inteiro, do jeito que está gravado: quem usa sozinho ou no dia a dia não o usa.</summary>
    internal static bool Silences(WorldState world, ExtraordinaryCarrierState carrier, string powerId) =>
        carrier.Runtime is { WeakenedBy: null, Weakened: not null } && CutPm(world, carrier, powerId) >= Full;

    private static bool Cuts(PowerWeaknessRule rule, string powerId) => rule.Powers.Count == 0 || rule.Powers.Contains(powerId, StringComparer.Ordinal);

    /// <summary>O tipo que cala este poder por inteiro agora, ou nulo.</summary>
    internal static string? Silencer(WorldState world, ExtraordinaryCarrierState carrier, string powerId)
    {
        if (carrier.Runtime?.WeakenedBy is { } type) return type;
        if (CutPm(world, carrier, powerId) < Full) return null;
        PowerWeakened? strongest = null;
        foreach (var at in carrier.Runtime!.Weakened!)
            if (RuleOf(world, at.Type) is { CutPercent: > 0 } rule && Cuts(rule, powerId) && at.StrengthPm > (strongest?.StrengthPm ?? 0)) strongest = at;
        return strongest!.Type;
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
                at = Accrued(rule, at ?? new PowerWeakened(rule.Type, 0, now), now);
                at = at with { DoseMs = FullDoseMs(rule), StrengthPm = Full, UntilMs = now + AfterMs(rule) };
            }
            if (at is not null) (next ??= []).Add(at);
        }
        if (next is not null) PowerEmissions.Write(world, ctx, npc, carrier.Runtime?.WeakenedBy, next);
    }

    // --- o corpo e a cabeça ---

    /// <summary>Marca o próximo instante: já, se <paramref name="soon"/> (mudou e falta acertar o corpo), ou quando a dose passa de um décimo ou o efeito
    /// acaba.</summary>
    internal static void Reschedule(WorldState world, TickContext ctx, Npc npc, bool soon)
    {
        if (world.CarrierOf(npc.Id) is not { Runtime: { } runtime } carrier || runtime.Weakened is null && runtime.WeakDueMs == 0) return;
        long now = world.CurrentDate.TotalMilliseconds, due = long.MaxValue;
        foreach (var at in runtime.Weakened ?? [])
        {
            if (soon) due = now + 1;
            else if (at.NearPm == 0 || at.UntilMs > 0) due = Math.Min(due, Math.Max(at.UntilMs, now + 1));
            else if (RuleOf(world, at.Type) is { } rule && FullDoseMs(rule) is > 0 and var full && DoseAt(rule, at, now) is var dose && dose < full)
            {
                long step = dose * DoseSteps / full + 1, need = (step * full + DoseSteps - 1) / DoseSteps - dose;
                due = Math.Min(due, now + Math.Max(1, (need * Full + at.NearPm - 1) / at.NearPm));
            }
        }
        if (due == long.MaxValue) due = 0;
        if (due == runtime.WeakDueMs) return;
        world.UpsertExtraordinaryCarrier(carrier with { Runtime = runtime with { WeakDueMs = due } });
        if (due > 0) ctx.ScheduleEventAtMs(due, PowerRealtimeSystem.SystemName, $"weak|{npc.Id.Value}|{due}");
    }

    internal static void OnDue(WorldState world, TickContext ctx, Npc npc, long due)
    {
        if (world.CarrierOf(npc.Id)?.Runtime?.WeakDueMs == due) Settle(world, ctx, npc);
    }

    /// <summary>Acerta o corpo com o que age agora: a saúde que já se perdeu, o traço, a emoção, a forma e quem viu.</summary>
    internal static void Settle(WorldState world, TickContext ctx, Npc npc, bool located = false)
    {
        PowerEmissions.Refresh(world, ctx, npc, located);
        if (npc.IsAway || world.CarrierOf(npc.Id) is not { Runtime.Weakened: { } all } carrier) return;
        long now = world.CurrentDate.TotalMilliseconds, points = 0;
        string? force = null, seen = null;
        bool release = false;
        var next = new List<PowerWeakened>(all.Count);
        foreach (var was in all)
        {
            var rule = RuleOf(world, was.Type);
            var at = rule is null || was.StrengthPm == 0 && was.NearPm == 0 ? was with { AtMs = now } : Accrued(rule, was, now);
            points += at.HurtMicro / MicroPerPoint;
            at = at with { HurtMicro = at.HurtMicro % MicroPerPoint };
            if (rule?.Emotion is { } token && at.StrengthPm > 0 && PowerFormTokens.Emotion(token) is { IsSuccess: true, Value: var emotion })
                Feel(world, npc, emotion.Name, emotion.Amount / 100.0 * at.StrengthPm / Full, ctx.CurrentTick);
            string? form = rule?.Form is { } wanted && at.StrengthPm > 0 && DosePm(rule, at.DoseMs) == Full && PowerForms.Find(world, carrier, wanted) is not null ? wanted : null;
            if (form is not null && at.FormId is null) force ??= form;
            if (form is null && at.FormId is not null) release = true;
            at = at with { FormId = form };
            if (at.StrengthPm > 0 && !at.Shown)
            {
                seen ??= at.Type;
                at = at with { Shown = at.Type == seen }; // um de cada vez: o próximo conta no acerto seguinte
            }
            next.Add(at);
        }
        Sway(world, npc, next);
        next.RemoveAll(at => at is { StrengthPm: 0, NearPm: 0 });
        carrier = world.CarrierOf(npc.Id)!;
        PowerEnergy.Commit(world, npc, carrier with { Runtime = PowerEnergy.Settled(world, carrier) with { Weakened = next.Count > 0 ? next : null } });
        if (release && force is null && !HoldsForm(world.CarrierOf(npc.Id)!)) PowerForms.Leave(world, ctx, npc, "fraqueza");
        if (force is not null) PowerForms.Force(world, ctx, npc, force);
        Reschedule(world, ctx, npc, soon: next.Exists(a => a.StrengthPm > 0 && !a.Shown));
        if (seen is not null) Show(world, ctx, npc, seen);
        if (points > 0) Hurt(world, ctx, npc, points);
    }

    /// <summary>Os traços vão até onde as regras mandam agora. Um traço para em 0 e em 100, então o desvio de um tipo depende dos que vieram antes: na
    /// mudança, todos voltam na ordem inversa e entram de novo. Assim, no fim, o traço é exatamente o que era.</summary>
    private static void Sway(WorldState world, Npc npc, List<PowerWeakened> all)
    {
        if (all.TrueForAll(at => Wanted(world, at) is var want && (want.Amount, want.Amount == 0 ? null : want.Name) == (at.TraitShift, at.Trait))) return;
        Unsway(npc, all);
        for (int i = 0; i < all.Count; i++)
        {
            var (name, amount) = Wanted(world, all[i]);
            int shift = amount == 0 ? 0 : MindMechanic.Shift(npc, name, amount);
            all[i] = all[i] with { TraitShift = shift, Trait = shift == 0 ? null : name };
        }
    }

    private static (string Name, int Amount) Wanted(WorldState world, PowerWeakened at) =>
        RuleOf(world, at.Type)?.Trait is { } token && PowerFormTokens.Trait(token) is { IsSuccess: true, Value: var trait }
            ? (trait.Name, (int)Math.Round(trait.Amount * at.StrengthPm / (double)Full)) : ("", 0);

    private static void Unsway(Npc npc, IReadOnlyList<PowerWeakened> all)
    {
        for (int i = all.Count - 1; i >= 0; i--)
            if (all[i].Trait is { } trait) MindMechanic.Shift(npc, trait, -all[i].TraitShift);
    }

    /// <summary>Deixou de ser portador com um efeito em curso: o traço volta ao que era.</summary>
    internal static void Release(Npc npc, ExtraordinaryCarrierState? carrier) => Unsway(npc, carrier?.Runtime?.Weakened ?? []);

    /// <summary>Sustenta a emoção nesse nível: só soma o que falta.</summary>
    private static void Feel(WorldState world, Npc npc, string emotion, double level, long tick)
    {
        double missing = level - PowerForms.Feels(world, npc, emotion, tick) / 100;
        if (missing <= 0) return;
        PsycheMechanic.Feel(world, npc, tick, emotion switch
        {
            "fear" => new LifeEventImpact(0, Fear: missing),
            "anger" => new LifeEventImpact(0, Anger: missing),
            "joy" => new LifeEventImpact(0, Joy: missing),
            "grief" => new LifeEventImpact(0, Grief: missing),
            _ => new LifeEventImpact(0, Shame: missing),
        });
    }

    private static void Hurt(WorldState world, TickContext ctx, Npc npc, long points)
    {
        if (NpcStatAccessors.Health.Read(npc, ctx.CurrentTick) - points <= AliveNpcIndex.EndangeredHealth)
        {
            NpcDeath.Apply(world, ctx, npc, WorldEventKind.Death, DeathCause);
            return;
        }
        NpcStatAccessors.Health.SubtractRaw(npc, (int)points, ctx.CurrentTick);
        PowerForms.CheckLoss(world, ctx, npc);
    }

    // --- quem viu ---

    /// <summary>Quem está acordado e o vê, e ele mesmo, passam a saber o que o enfraquece. Só entra na história se alguém ali não sabia.</summary>
    private static void Show(WorldState world, TickContext ctx, Npc npc, string type)
    {
        var seers = PowerWitness.Watching(world, npc);
        if (Knows(npc, npc, type) && seers.TrueForAll(s => Knows(s, npc, type))) return;
        ctx.LogEvent(WorldEventKind.PowerWeakened, $"{npc.Id.Value}|{type}", PowerRealtimeSystem.SystemName);
        if (Known(npc, npc, type) is not { } told) return; // sem história ou sem conversa, ninguém guarda relato
        foreach (var seer in seers)
            if (!Knows(seer, npc, type)) Gossip.Learn(world, seer, told, world.NeedsRules.Psyche.GossipOrDefault);
    }

    private static bool Knows(Npc who, Npc about, string type) => Known(who, about, type) is not null;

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
