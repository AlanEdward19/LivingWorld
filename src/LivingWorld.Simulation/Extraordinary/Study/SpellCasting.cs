using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: lançar um feitiço: a peça na mão, a chance de errar de quem treinou pouco, o que se aprende ao tentar e o que o erro faz.</summary>
internal static class SpellCasting
{
    private const int MostMissPm = 950;

    /// <summary>Por que o feitiço não sai: sem a peça que o conduz, com ela longe da mão ou suspensa. Nulo se sai (ou se não é feitiço).</summary>
    internal static string? Refusal(WorldState world, Npc npc, string powerId)
    {
        if (StudyPeople.Rules(world) is not { } rules || rules.Spell(powerId) is not { Conduit.Length: > 0 } spell) return null;
        if (!StudyLegends.Conducts(world, npc.Id, spell.Conduit)) return $"{PlayerCommands.Conflict} powerId: sem {spell.Conduit}, o feitiço não sai";
        long now = world.CurrentDate.TotalMilliseconds;
        var page = StudyPeople.Of(world, npc.Id);
        if (page?.DisarmedUntilMs > now) return $"{PlayerCommands.Conflict} powerId: {spell.Conduit} caiu da mão (faltam {Seconds(page.DisarmedUntilMs - now)} s)";
        return page?.SuspendedUntilMs > now ? $"{PlayerCommands.Conflict} powerId: você quebrou o segredo, e o uso de {spell.Conduit} está suspenso (faltam {(page.SuspendedUntilMs - now + 3_599_999) / 3_600_000} h)" : null;
    }

    private static long Seconds(long ms) => (ms + 999) / 1000;

    /// <summary>A chance (‰) de errar agora.</summary>
    internal static int MissPm(WorldState world, Npc npc, StudySpell spell) =>
        Math.Clamp(spell.Difficulty - StudyPeople.Skill(world, npc.Id, spell.Power) - StudyWands.Help(world, npc, spell), Math.Min(spell.Floor, MostMissPm), MostMissPm);

    /// <summary>Erra desta vez? O sorteio é da pessoa, do feitiço e do uso.</summary>
    internal static bool Misses(WorldState world, TickContext ctx, Npc npc, string powerId, long invocation) =>
        StudyPeople.Rules(world)?.Spell(powerId) is { } spell
        && ctx.OneShot($"spell-{npc.Id.Value}-{powerId}-{invocation}-{ctx.CurrentMs}").NextDouble() * 1000 < MissPm(world, npc, spell);

    /// <summary>Lançou (ou errou): treina, e o erro pode ferir. Quem nem chegou a tentar não aprende nada.</summary>
    internal static void After(WorldState world, TickContext ctx, Npc npc, string powerId, bool done, string? error)
    {
        if (StudyPeople.Rules(world) is not { } rules || rules.Spell(powerId) is not { } spell) return;
        bool missed = error?.StartsWith("resolution:", StringComparison.Ordinal) == true;
        if (!done && !missed) return;
        var page = StudyPeople.Edit(world, npc.Id);
        page.CastAtMs = ctx.CurrentMs;
        StudyPeople.Train(page, powerId, missed ? spell.PerCast / 2.0 : spell.PerCast);
        StudyWands.Used(world, ctx, npc, spell, missed);
        StudyCouncils.Cast(world, ctx, rules, npc, powerId); // tentar já é proibido
        if (!missed) return;
        for (int i = 0; i < spell.Backfire.Count; i++)
        {
            var harm = spell.Backfire[i];
            if (ctx.OneShot($"spell-back-{npc.Id.Value}-{powerId}-{ctx.CurrentMs}-{i}").NextDouble() * 1000 >= harm.Chance) continue;
            var (kind, amount) = PowerFormTokens.Harm(harm.Harm).Value;
            if (kind == PowerFormTokens.Wound) npc.SetHealth(Math.Max(1, npc.Health - amount)); // o feitiço que falha machuca, não mata
            else if (kind != BodyHarm.Health || npc.HealthCeiling() > amount + 10) PowerToll.Harm(npc, kind, amount * 1000L, harm.CareDays);
            ctx.LogEvent(WorldEventKind.SpellBackfired, $"{npc.Id.Value}|{powerId}|{harm.Harm}", StudySystem.SystemName);
        }
    }

    /// <summary>Lançaria no tempo livre, sem motivo? Só quem ainda é novo se exibe, com o que acende ou move; e só com a peça na mão. O que não é feitiço segue a regra de sempre.</summary>
    internal static bool Tempts(WorldState world, Npc npc, string powerId) =>
        StudyPeople.Rules(world) is not { } rules || rules.Spell(powerId) is null && !Lent(world, rules, powerId)
        || npc.AgeYears(world.CurrentDate) < 18 && Refusal(world, npc, powerId) is null
            && PowerEffects.Find(world, powerId)!.Effects.All(e => e.StartsWith(SpellLightMechanic.Key, StringComparison.Ordinal) || e.StartsWith(SpellMoveMechanic.Key, StringComparison.Ordinal));

    /// <summary>O poder vem de uma peça do povo (a faísca da varinha, o voo da vassoura).</summary>
    internal static bool Lent(WorldState world, PowerStudyRules rules, string powerId)
    {
        foreach (var kit in rules.Kits)
            if (world.Extraordinary.Origins?.Artifacts.FirstOrDefault(a => a.Id == kit.Artifact)?.Powers.Contains(powerId) == true) return true;
        return false;
    }

    /// <summary>O feitiço da pessoa que faz isto e que sai agora; nulo se nenhum.</summary>
    internal static string? Ready(WorldState world, TickContext ctx, Npc npc, string effect)
    {
        if (StudyPeople.Rules(world) is not { } rules) return null;
        foreach (var spell in rules.Spells)
            if (StudyPeople.Has(world, npc.Id, spell.Power) && PowerEffects.Find(world, spell.Power)!.Effects.Any(e => e.StartsWith(effect, StringComparison.Ordinal))
                && PowerCommands.UseRefusal(world, ctx, npc, spell.Power) is null) return spell.Power;
        return null;
    }

    /// <summary>#1426: a chance de acertar o feitiço de duelo que tem pronto e alcança <paramref name="target"/> agora, e que poderia lançar diante de quem está olhando; 0 se nenhum. Só lê.</summary>
    internal static double Dueling(WorldState world, TickContext ctx, Npc npc, Npc target) =>
        world.PowerStudy is not null && StudyPeople.Rules(world) is { } rules && StudyPeople.Folk(world, rules, npc) && !(npc.Health > 40 && StudySecrets.Outsiders(world, rules, npc).Count > 0)
            ? Math.Max(Lands(world, ctx, rules, npc, target, SpellMoveMechanic.Key), SpellActs.Armed(world, target) ? Lands(world, ctx, rules, npc, target, SpellDisarmMechanic.Key) : 0) : 0;

    private static double Lands(WorldState world, TickContext ctx, PowerStudyRules rules, Npc npc, Npc target, string effect) =>
        Ready(world, ctx, npc, effect) is { } power && PowerEffects.Find(world, power)!.Effects.First(e => e.StartsWith(effect, StringComparison.Ordinal)).Split(':') is var parts
        && (parts.Length < 2 || !double.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out double reach) || SpellActs.ReachRefusal(world, npc, target, reach) is null)
            ? 1 - MissPm(world, npc, rules.Spells.First(s => s.Power == power)) / 1000.0 : 0;

    /// <summary>O duelo do NPC: ergue a proteção, tira a peça da mão do outro ou o empurra. Falso = luta como qualquer um. Quem não corre perigo não faz isso diante de quem não pode saber.</summary>
    internal static bool Duel(WorldState world, TickContext ctx, Npc npc, Npc target)
    {
        if (world.PowerStudy is null || StudyPeople.Rules(world) is not { } rules || !StudyPeople.Folk(world, rules, npc)) return false;
        if (npc.Health > 40 && StudySecrets.Outsiders(world, rules, npc).Count > 0) return false;
        if (StudyLegends.Vanish(world, ctx, npc)) return true;
        bool rival = SpellActs.Armed(world, target);
        long now = world.CurrentDate.TotalMilliseconds;
        if ((rival || npc.Health < 60) && !(StudyPeople.Of(world, npc.Id)?.WardUntilMs > now) && Cast(SpellWardMechanic.Key, null)) return true;
        return rival && Cast(SpellDisarmMechanic.Key, target) || Cast(SpellMoveMechanic.Key, target);

        bool Cast(string effect, Npc? at)
        {
            if (Ready(world, ctx, npc, effect) is not { } power) return false;
            PowerConduct.Defends(world, npc, target, now);
            return PowerCommands.Use(world, ctx, npc, power, at?.Id, null) is { IsSuccess: true, Value: { } done }
                && (done.Applied || done.Reason?.StartsWith("resolution:", StringComparison.Ordinal) == true); // errar também gasta a vez
        }
    }
}
