using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>ADR-0073: o corpo no combate de poderes: resistência, sentido de perigo, agarrão e ferimento. O ferimento por poder tem as
/// consequências da briga (<see cref="Violence.Wound"/>): caso na justiça, mágoa, vingança e morte.</summary>
public static class PowerCombat
{
    /// <summary>Quem apanhou há até tanto tempo e devolve no mesmo agressor está se defendendo: não abre caso.</summary>
    private const long SelfDefenseMs = 60_000;

    /// <summary>A guarda que o sentido levanta dura até um pouco depois do impacto.</summary>
    private const long SenseMarginMs = 200;

    /// <summary>A parte do dano daquele tipo que passa pela resistência (1 = todo; 0 = imune): cada fonte segura a sua parte do que chega.</summary>
    public static double Passes(WorldState world, Npc npc, string type)
    {
        if (!world.Extraordinary.Enabled || world.CarrierOf(npc.Id) is not { IsManifested: true } carrier) return 1;
        double passes = 1;
        foreach (string effect in PowerEffects.Of(world, carrier))
            if (ResistMechanic.Resist.TryParse(effect, out var resist) && (resist.Type == ResistMechanic.All || resist.Type == type))
                passes *= 1 - resist.Percent / 100;
        return passes;
    }

    /// <summary>Sente o ataque: tem o sentido, está acordado e o agressor está ao alcance dele.</summary>
    public static bool Senses(WorldState world, Npc npc, Npc attacker)
    {
        if (!world.Extraordinary.Enabled || npc.CurrentAction == ActionType.Sleep || world.CarrierOf(npc.Id) is not { IsManifested: true } carrier) return false;
        double reach = 0;
        foreach (string effect in PowerEffects.Of(world, carrier))
            if (DangerSenseMechanic.Sense.TryParse(effect, out double meters)) reach = Math.Max(reach, meters);
        return reach > 0 && PlayerCombat.MetersBetween(world, npc, attacker) <= reach;
    }

    /// <summary>O sentido de perigo levanta a esquiva sozinho até o impacto, se a guarda está livre (a mesma recarga da guarda por vontade).</summary>
    internal static void Alert(WorldState world, Npc npc, Npc attacker, long impactMs)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        if (!npc.IsAlive || IsHeld(world, npc) || npc.Combat is { } had && (had.GuardReadyAtMs > now || had.Guard != CombatGuard.None && had.GuardUntilMs >= impactMs)
            || !Senses(world, npc, attacker)) return;
        npc.SetCombat((npc.Combat ?? new CombatState()) with
        {
            Guard = CombatGuard.Dodge,
            GuardFromMs = now,
            GuardUntilMs = impactMs + SenseMarginMs,
            GuardReadyAtMs = impactMs + world.Players.GuardCooldownMs,
        });
    }

    /// <summary>O impacto num corpo: a guarda dele, a resistência, a fraqueza e o porte decidem o que fere. Devolve o dano dado.</summary>
    internal static int Hit(WorldState world, TickContext ctx, Npc attacker, Npc victim, string type, double damage, long atMs)
    {
        if (!victim.IsAlive || !attacker.IsAlive || attacker.Id == victim.Id) return 0;
        var (outcome, guard) = PlayerCombat.Defend(world, ctx, attacker, victim, atMs);
        double dealt = outcome == CombatOutcome.Dodged ? 0
            : damage * guard * Passes(world, victim, type) * ExtraordinaryInvocationEngine.ResolveVulnerabilityFactor(world, victim, type);
        int harm = CombatMechanic.ApplyBodyToDamage(world, victim, (int)Math.Round(dealt));
        if (harm <= 0)
        {
            PlayerCombat.NoteIncoming(victim, outcome == CombatOutcome.Dodged ? outcome : CombatOutcome.Blocked, 0, attacker.Id.Value, atMs);
            return 0;
        }
        bool defending = attacker.Combat is { } c && (c.LastIncomingBy == victim.Id.Value && c.LastIncomingAtMs > 0 && atMs - c.LastIncomingAtMs <= SelfDefenseMs
            || c.AnswersTo == victim.Id.Value && atMs <= c.AnswersUntilMs);
        Wound(world, ctx, attacker, victim, harm, defending, atMs);
        if (!victim.IsAlive) return harm;
        PlayerCombat.NoteIncoming(victim, outcome, harm, attacker.Id.Value, atMs);
        if (world.Players.CombatOn && world.CrimeOn && !IsHeld(world, victim) && (victim.ControllerId is null || LivingWorld.Simulation.Objects.CriticalNeeds.FreeWill(world, victim)))
            PlayerCombat.React(world, ctx, victim, attacker, atMs);
        return harm;
    }

    private static void Wound(WorldState world, TickContext ctx, Npc attacker, Npc victim, int harm, bool defending, long atMs)
    {
        bool lethal = victim.Health - harm <= AliveNpcIndex.EndangeredHealth;
        if (world.CrimeOn)
        {
            Violence.Wound(world, ctx, attacker, victim, "poder", harm, lethal,
                ctx.OneShot($"power-wound-{attacker.Id.Value}-{victim.Id.Value}-{atMs}"), defending, victimKnows: true);
            return;
        }
        ctx.LogEvent(WorldEventKind.CombatResolved, $"{attacker.Id.Value}|{victim.Id.Value}|{LivingWorld.Domain.Shared.ResolutionResult.Success}", PowerRealtimeSystem.SystemName);
        if (lethal) NpcDeath.Apply(world, ctx, victim, WorldEventKind.Homicide);
        else
        {
            victim.SetHealth(victim.Health - harm);
            Wounded(world, ctx, victim);
        }
    }

    /// <summary>Apanhou: para de carregar e perde a forma que o ferimento derruba.</summary>
    internal static void Wounded(WorldState world, TickContext ctx, Npc victim)
    {
        if (!world.Extraordinary.Enabled || world.CarrierOf(victim.Id)?.Runtime is null) return;
        PowerCommands.StopCharge(world, ctx, victim);
        PowerForms.CheckLoss(world, ctx, victim);
    }

    // --- agarrar ---

    public static bool IsHeld(WorldState world, Npc npc) =>
        npc.Combat is { HeldUntilMs: > 0 } c && c.HeldUntilMs > world.CurrentDate.TotalMilliseconds
        && world.FindNpc(new LivingWorld.Domain.Shared.NpcId(c.HeldBy)) is { IsAlive: true };

    internal static string? GrabRefusal(WorldState world, Npc npc, Npc target, PowerGrab grab)
    {
        if (target.Id == npc.Id) return "npcId: diga quem prender";
        double meters = PlayerCombat.MetersBetween(world, npc, target);
        return meters <= grab.RangeM ? null
            : string.Create(CultureInfo.InvariantCulture, $"npcId: longe demais (a {meters:0.0} m; alcança {grab.RangeM:0.0} m)");
    }

    /// <summary>Prende o alvo onde ele está, se ele não se esquiva: quem voa cai, quem viajava para. O tempo é o do dado vezes a força de quem
    /// prende sobre a do preso (entre ¼ e 2 vezes).</summary>
    internal static void Grab(WorldState world, TickContext ctx, Npc npc, Npc target, PowerGrab grab)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        Alert(world, target, npc, now);
        if (PlayerCombat.Defend(world, ctx, npc, target, now).Outcome == CombatOutcome.Dodged)
        {
            PlayerCombat.NoteIncoming(target, CombatOutcome.Dodged, 0, npc.Id.Value, now);
            return;
        }
        PowerMobility.ForceDown(world, ctx, target);
        PowerCommands.StopCharge(world, ctx, target);
        if (target.CurrentAction == ActionType.Travel)
        {
            var here = PlayerGround.PoseOf(world, target);
            target.SetCurrentActionAtMs(ActionType.Idle, now);
            target.MoveTo(here, ctx.CurrentTick);
        }
        if (target.Fine is { } pose) target.SetFine(pose with { HeadingX = 0, HeadingY = 0, Run = false, AtMs = now });
        double Force(Npc who) => (who.MuscleMass + 5) * AttributeMechanic.StrengthMultiplier(world, who);
        long until = now + (long)Math.Max(1, Math.Round(grab.HoldMs * Math.Clamp(Force(npc) / Math.Max(1, Force(target)), 0.25, 2)));
        PlayerCombat.NoteIncoming(target, CombatOutcome.Hit, 0, npc.Id.Value, now);
        target.SetCombat(target.Combat! with { HeldUntilMs = until, HeldBy = npc.Id.Value });
        if (world.CrimeOn) Violence.AddGrudge(world, target.Id.Value, npc.Id.Value, "agressao", world.CrimeRules!.Violence.AssaultGrudge / 2, ctx.CurrentTick);
        if (world.FineTime && target.ControllerId is null) world.ReplaceNpcWakeAtMs(target.Id.Value, until);
    }
}
