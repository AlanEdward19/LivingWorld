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
    private const long UsualDefenseMs = 60_000;

    /// <summary>O motivo do crime cometido com poder.</summary>
    internal const string Motive = "poder";

    /// <summary>Por quanto tempo devolver em quem começou, ou acudir alguém, é defesa: não abre caso.</summary>
    internal static long DefenseMs(WorldState world) => world.Extraordinary.Conduct is { } rules ? (long)(rules.DefenseSeconds * 1000) : UsualDefenseMs;

    /// <summary>De quantos agressores a pessoa guarda conta ao mesmo tempo; passou, o ataque mais antigo sai.</summary>
    private const int MaxAggressors = 8;

    /// <summary>A guarda que o sentido levanta dura até um pouco depois do impacto.</summary>
    private const long SenseMarginMs = 200;

    /// <summary>A parte do dano daquele tipo que passa pela resistência (1 = todo; 0 = imune): cada fonte segura a sua parte do que chega. Passa de 1 em quem é fraco a ele.</summary>
    public static double Passes(WorldState world, Npc npc, string type)
    {
        double passes = Study.SpellActs.WardPasses(world, npc); // #1371
        if (!world.Extraordinary.Enabled || world.CarrierOf(npc.Id) is not { IsManifested: true } carrier) return passes;
        foreach (string effect in PowerEffects.Of(world, carrier))
            if (ResistMechanic.Resist.TryParse(effect, out var resist) && (resist.Type == ResistMechanic.All || resist.Type == type))
                passes *= 1 - resist.Percent / 100;
            else if (CombatWeakMechanic.Weak.TryParse(effect, out var weak) && (weak.Type == ResistMechanic.All || weak.Type == type))
                passes *= 1 + weak.Percent / 100; // #1370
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
        bool held = IsHeld(world, npc);
        if (!npc.IsAlive || held && !CanBlockHeld(world, npc) || npc.Combat is { } had && (had.GuardReadyAtMs > now || had.Guard != CombatGuard.None && had.GuardUntilMs >= impactMs)
            || !Senses(world, npc, attacker)) return;
        npc.SetCombat((npc.Combat ?? new CombatState()) with
        {
            Guard = held ? CombatGuard.Block : CombatGuard.Dodge, // #1426: preso, não sai do lugar: apara
            GuardFromMs = now,
            GuardUntilMs = impactMs + SenseMarginMs,
            GuardReadyAtMs = impactMs + world.Players.GuardCooldownMs,
        });
    }

    // --- quem começou ---

    /// <summary>Quem <paramref name="npc"/> atacou sem estar se defendendo, há pouco: numa briga entre os dois, foi ele que começou.</summary>
    internal static bool Started(Npc npc, Npc against, long atMs)
    {
        if (against.Combat?.Aggressors is not { } aggressors) return false;
        for (int i = 0; i < aggressors.Count; i++)
            if (aggressors[i].Id == npc.Id.Value) return atMs <= aggressors[i].UntilMs;
        return false;
    }

    /// <summary>Um ataque de um no outro, com ou sem poder, quando um deles porta algum: devolve se o atacante se defende (o outro começou contra ele, ou
    /// ele acode alguém). Senão, foi ele que começou, e a vítima guarda isso por <see cref="DefenseMs"/>. <paramref name="sinceMs"/> = quando ele
    /// agiu, se antes de agora: a defesa que sai no prazo não vira ataque porque demorou a chegar.</summary>
    internal static bool NoteAttack(WorldState world, Npc attacker, Npc victim, long atMs, long? sinceMs = null)
    {
        Study.SpellDark.Reveal(world, attacker); // #1504: quem ataca sai da sombra
        PlayerStance.Fought(world, attacker, atMs);
        PlayerStance.Fought(world, victim, atMs);
        if (!world.Extraordinary.Enabled || attacker.Id == victim.Id || (world.CarrierOf(attacker.Id) ?? world.CarrierOf(victim.Id)) is null) return false;
        long acted = sinceMs ?? atMs;
        if (Started(victim, attacker, acted) || attacker.Combat is { } c && c.AnswersTo == victim.Id.Value && acted <= c.AnswersUntilMs) return true;
        var aggressors = (victim.Combat?.Aggressors ?? []).Where(a => a.Id != attacker.Id.Value && a.UntilMs >= atMs - DefenseMs(world)).ToList();
        if (aggressors.Count >= MaxAggressors) aggressors.RemoveAt(0);
        aggressors.Add(new CombatAggressor(attacker.Id.Value, atMs + DefenseMs(world)));
        victim.SetCombat((victim.Combat ?? new CombatState()) with { Aggressors = aggressors });
        return false;
    }

    // --- dano de perto: golpe, toque que fere, tirar de alguém ---

    private static readonly string HealthEffect = $"npc.{NpcStatAccessors.Health.Key}:";

    /// <summary>O efeito fere (ou tira) direto do alvo: vale só ao alcance do braço e à vista.</summary>
    internal static bool IsContact(string effect) => ContactDamage(effect) > 0;

    /// <summary>O efeito pede o corpo de outra pessoa ao alcance do braço: o que fere de perto e o que alivia com as mãos (#305).</summary>
    internal static bool Touches(string effect) => IsContact(effect) || effect.StartsWith(IllnessEaseMechanic.Key, StringComparison.Ordinal);

    /// <summary>O tamanho do dano direto do efeito, ou zero.</summary>
    internal static int ContactDamage(string effect)
    {
        bool takes = effect.StartsWith(TransferMechanic.KeyPrefix, StringComparison.Ordinal) && effect.EndsWith(TransferMechanic.FromTargetSuffix, StringComparison.Ordinal);
        bool hurts = effect.StartsWith(HealthEffect, StringComparison.Ordinal);
        if (!takes && !hurts && !effect.StartsWith(CombatMechanic.StrikePrefix, StringComparison.Ordinal)
            && !effect.StartsWith(CombatMechanic.EngagePrefix, StringComparison.Ordinal)) return 0;
        var parsed = ExtraordinaryMechanicSupport.ParseAmount(takes ? effect[..^TransferMechanic.FromTargetSuffix.Length] : effect, "Effects", allowSigned: true);
        return !parsed.IsSuccess || hurts && parsed.Value.Amount > 0 ? 0 : Math.Abs(parsed.Value.Amount);
    }

    /// <summary>Por que o efeito de perto não alcança o alvo, ou nulo. Só lê.</summary>
    internal static string? ReachRefusal(WorldState world, Npc npc, Npc target)
    {
        if (target.Id == npc.Id || !target.IsAlive) return null;
        double meters = PlayerCombat.MetersBetween(world, npc, target);
        return meters > world.Players.StrikeReachM
            ? string.Create(CultureInfo.InvariantCulture, $"npcId: longe demais (a {meters:0.0} m; alcança {world.Players.StrikeReachM:0.0} m)")
            : PowerShots.InSight(world, npc, target) ? null : "npcId: há uma parede no caminho";
    }

    /// <summary>Todo dano direto de um poder em outra pessoa passa por aqui: o mesmo impacto do disparo (guarda, resistência, mágoa, caso, revide e
    /// morte). O número já vem com a fraqueza e o porte. Em si mesmo é só o custo do corpo. Devolve o que saiu do alvo.</summary>
    internal static int Wounds(WorldState world, TickContext ctx, Npc attacker, Npc target, string type, int amount, string? powerId = null)
    {
        if (amount <= 0) return 0;
        int before = target.Health;
        if (attacker.Id == target.Id || !target.IsAlive)
        {
            target.SetHealth(ExtraordinaryMechanicSupport.ClampNeed((long)before - amount));
            return before - target.Health;
        }
        long now = world.CurrentDate.TotalMilliseconds;
        Alert(world, target, attacker, now);
        return Math.Min(before, Hit(world, ctx, attacker, target, type, amount, now, measured: true, powerId: powerId));
    }

    /// <summary>Tirou de alguém o que não é a saúde (vigor, anos): quem está acordado sabe quem foi e guarda mágoa.</summary>
    internal static void Drained(WorldState world, TickContext ctx, Npc taker, Npc donor)
    {
        if (donor.IsAlive) NoteAttack(world, taker, donor, world.CurrentDate.TotalMilliseconds);
        if (world.CrimeOn && taker.Id != donor.Id && donor.IsAlive && donor.CurrentAction != ActionType.Sleep)
            Violence.AddGrudge(world, donor.Id.Value, taker.Id.Value, "agressao", world.CrimeRules!.Violence.AssaultGrudge / 2, ctx.CurrentTick);
    }

    /// <summary>O impacto num corpo: a guarda dele, a resistência, a fraqueza e o porte decidem o que fere (<paramref name="measured"/>: a fraqueza e
    /// o porte já pesaram). Devolve o dano dado. Quem disparou pode já estar morto: o disparo chega do mesmo jeito.</summary>
    internal static int Hit(WorldState world, TickContext ctx, Npc attacker, Npc victim, string type, double damage, long atMs, bool measured = false,
        long? sinceMs = null, string? powerId = null, string? impact = Impacts.Blow, (double X, double Y)? from = null, bool goes = false)
    {
        if (!victim.IsAlive || attacker.Id == victim.Id) return 0;
        bool defending = NoteAttack(world, attacker, victim, atMs, sinceMs);
        var (outcome, guard) = PlayerCombat.Defend(world, ctx, attacker, victim, atMs);
        double dealt = outcome == CombatOutcome.Dodged ? 0
            : damage * guard * Passes(world, victim, type) * (measured ? 1 : ExtraordinaryInvocationEngine.ResolveVulnerabilityFactor(world, victim, type, powerId));
        int harm = measured ? (int)Math.Round(dealt) : CombatMechanic.ApplyBodyToDamage(world, victim, (int)Math.Round(dealt));
        harm = Mercy.Checked(world, attacker, victim, harm); // #1426
        if (harm <= 0)
        {
            PlayerCombat.NoteIncoming(victim, outcome == CombatOutcome.Dodged ? outcome : CombatOutcome.Blocked, 0, attacker.Id.Value, atMs);
            return 0;
        }
        long? stake = Study.StudyLegends.AtStake(world, victim); // #1371: lida antes, que o morto já não a porta
        Wound(world, ctx, attacker, victim, harm, defending, atMs, measured, goes);
        if (!victim.IsAlive)
        {
            Study.StudyLegends.Won(world, ctx, attacker, victim, stake);
            return harm;
        }
        PowerWeakness.Struck(world, ctx, victim, type, powerId); // #1155
        PlayerCombat.NoteIncoming(victim, outcome, harm, attacker.Id.Value, atMs);
        if (impact is not null) Impacts.Struck(world, ctx, attacker, victim, harm, impact, defending, from, element: impact == Impacts.Shot ? type : null); // #1191
        if (!victim.IsAlive) return harm;
        if (attacker.IsAlive && world.Players.CombatOn && world.CrimeOn && !IsHeld(world, victim) && (victim.ControllerId is null || LivingWorld.Simulation.Objects.CriticalNeeds.FreeWillOn(world, victim)))
            PlayerCombat.React(world, ctx, victim, attacker, atMs, answers: !defending); // #1426: levou o troco, a briga não recomeça sozinha, como no soco
        return harm;
    }

    private static void Wound(WorldState world, TickContext ctx, Npc attacker, Npc victim, int harm, bool defending, long atMs, bool measured, bool goes)
    {
        bool lethal = victim.Health - harm <= AliveNpcIndex.EndangeredHealth;
        if (goes && !lethal && world.CrimeOn && (defending || Violence.Goes(world, attacker, victim, harm, world.CarrierOf(attacker.Id)?.Runtime?.Held?.FirstCase)))
        {
            victim.SetHealth(victim.Health - harm); // #1452: a mesma agressão que não parou: fere mais, sem virar outro caso, outra mágoa e outro fato
            Wounded(world, ctx, victim);
            return;
        }
        if (world.CrimeOn)
        {
            Violence.Wound(world, ctx, attacker, victim, Motive, harm, lethal,
                ctx.OneShot($"power-wound-{attacker.Id.Value}-{victim.Id.Value}-{atMs}"), defending, victimKnows: true);
            return;
        }
        if (!measured) ctx.LogEvent(WorldEventKind.CombatResolved, $"{attacker.Id.Value}|{victim.Id.Value}|{LivingWorld.Domain.Shared.ResolutionResult.Success}", PowerRealtimeSystem.SystemName);
        if (lethal) NpcDeath.Apply(world, ctx, victim, WorldEventKind.Homicide, killer: attacker.Id);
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

    /// <summary>#1426: preso por outro (gelo, mão ou corda) e ainda de pé: não esquiva nem anda, mas levanta os braços.</summary>
    internal static bool CanBlockHeld(WorldState world, Npc npc) => IsHeld(world, npc) && npc.Combat is { Thrown: null } c && c.HeldBy != npc.Id.Value;

    internal static string? GrabRefusal(WorldState world, Npc npc, Npc target, PowerGrab grab)
    {
        if (target.Id == npc.Id) return "npcId: diga quem prender";
        double meters = PlayerCombat.MetersBetween(world, npc, target);
        return meters <= grab.RangeM ? PowerShots.InSight(world, npc, target) ? null : "npcId: há uma parede no caminho"
            : string.Create(CultureInfo.InvariantCulture, $"npcId: longe demais (a {meters:0.0} m; alcança {grab.RangeM:0.0} m)");
    }

    /// <summary>Como dizer que não pode sair do lugar: preso por alguém, ou tonto (#1166, quem o prende é ele mesmo).</summary>
    internal static string HeldWord(Npc npc) => npc.Combat is { Thrown: not null } ? LivingWorld.Domain.Objects.Gendered.Pick("caído", "caída", npc.Sex)
        : npc.Combat?.HeldBy == npc.Id.Value ? LivingWorld.Domain.Objects.Gendered.Pick("tonto", "tonta", npc.Sex)
        : LivingWorld.Domain.Objects.Gendered.Pick("preso", "presa", npc.Sex);

    /// <summary>A força de quem prende sobre a do preso, entre ¼ e 2.</summary>
    internal static double Grip(WorldState world, Npc npc, Npc target)
    {
        double Force(Npc who) => (who.MuscleMass + 5) * AttributeMechanic.StrengthMultiplier(world, who);
        return Math.Clamp(Force(npc) / Math.Max(1, Force(target)), 0.25, 2);
    }

    /// <summary>Prende o alvo onde ele está, se ele não se esquiva: quem voa cai, quem viajava para. O tempo é o do dado vezes a força de quem
    /// prende sobre a do preso (entre ¼ e 2 vezes).</summary>
    internal static void Grab(WorldState world, TickContext ctx, Npc npc, Npc target, PowerGrab grab)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        NoteAttack(world, npc, target, now);
        Alert(world, target, npc, now);
        if (PlayerCombat.Defend(world, ctx, npc, target, now).Outcome == CombatOutcome.Dodged)
        {
            PlayerCombat.NoteIncoming(target, CombatOutcome.Dodged, 0, npc.Id.Value, now);
            return;
        }
        Seize(world, ctx, npc, target, (long)Math.Max(1, Math.Round(grab.HoldMs * Grip(world, npc, target))));
    }

    /// <summary>O corpo de <paramref name="target"/> fica onde está por este tempo (#1369: agarrado, atado ou gelado).</summary>
    internal static void Seize(WorldState world, TickContext ctx, Npc npc, Npc target, long holdMs)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        var road = LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.RoadOf(world, target);
        if (!PowerMobility.StopFlight(world, ctx, target)) PowerMobility.ForceDown(world, ctx, target);
        PowerCommands.StopCharge(world, ctx, target);
        if (target.CurrentAction == ActionType.Travel)
        {
            var here = PlayerGround.PoseOf(world, target);
            target.SetCurrentActionAtMs(ActionType.Idle, now);
            var left = target.CurrentLocation;
            target.MoveTo(here, ctx.CurrentTick);
            LivingWorld.Simulation.Population.Family.ChildCare.Follow(world, target, left, ctx.CurrentTick); // #201
        }
        LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.PayRoad(world, ctx, target, road); // #872: o que já andou da ida
        if (target.Fine is { } pose) target.SetFine(pose with { HeadingX = 0, HeadingY = 0, Run = false, AtMs = now });
        long until = now + Math.Max(1, holdMs);
        if (target.Combat?.LastIncomingAtMs != now) PlayerCombat.NoteIncoming(target, CombatOutcome.Hit, 0, npc.Id.Value, now);
        target.SetCombat(target.Combat! with { HeldUntilMs = until, HeldBy = npc.Id.Value });
        Crime.Seizure.Grabbed(world, ctx, target); // #1264: nem o carro nem a caminhada o levam dali
        if (world.CrimeOn) Violence.AddGrudge(world, target.Id.Value, npc.Id.Value, "agressao", world.CrimeRules!.Violence.AssaultGrudge / 2, ctx.CurrentTick);
        if (world.FineTime && target.ControllerId is null) world.ReplaceNpcWakeAtMs(target.Id.Value, until);
        LivingWorld.Simulation.Multiverse.Passages.OnHeld(world, ctx, target); // #1166: segurar quem atravessa interrompe a travessia
    }
}
