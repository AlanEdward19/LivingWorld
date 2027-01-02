using System.Globalization;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>ADR-0073: o que houve com o uso: se pegou (<c>Reason</c> diz por que não) e em quanto tempo o poder volta.</summary>
public sealed record PowerUseResult(
    string PowerId, bool Applied, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reason, long ReadyInMs);

/// <summary>ADR-0073: usar, carregar energia e trocar de forma. É a mesma entrada para o jogador e para a decisão do NPC; a recusa cita o
/// campo e não muda o mundo.</summary>
public static class PowerCommands
{
    /// <summary>Por que o poder não sai agora, ou nulo. Só lê.</summary>
    public static string? UseRefusal(WorldState world, TickContext ctx, Npc npc, string powerId) =>
        BodyRefusal(world, npc, powerId) ?? ReadyRefusal(world, ctx, npc, powerId);

    /// <summary>O corpo não pode este poder agora, esteja ele pronto ou não. Só lê.</summary>
    internal static string? BodyRefusal(WorldState world, Npc npc, string powerId)
    {
        if (!world.Extraordinary.Enabled || world.CarrierOf(npc.Id) is not { } carrier || !PowerEffects.Has(world, carrier, powerId)
            || PowerEffects.Find(world, powerId) is not { } power)
            return $"{PlayerCommands.NotFound} powerId: {npc.Name} não porta o poder '{powerId}'";
        if (!ExtraordinaryInvocationEngine.IsAvailable(power.Mode, ExtraordinaryInvocationOrigin.Authored, carrier.IsManifested))
            return $"{PlayerCommands.Conflict} powerId: o poder age sozinho ou não está manifestado";
        if (Study.SpellCasting.Refusal(world, npc, powerId) is { } wandless) return wandless; // #1371
        if (PowerEmissions.WeaknessOf(world, npc, carrier, powerId) is { } type) return $"{PlayerCommands.Conflict} powerId: '{type}' enfraquece {npc.Name}";
        if (PowerSun.CutPm(world, carrier, power) >= 1000) return $"{PlayerCommands.Conflict} powerId: sem energia, ou sob esta estrela, o poder não faz nada"; // #1156
        return null;
    }

    private static string? ReadyRefusal(WorldState world, TickContext ctx, Npc npc, string powerId)
    {
        long wait = PowerCasts.ReadyInMs(world, world.CarrierOf(npc.Id)!, PowerCasts.TimerKey(powerId));
        if (wait > 0) return string.Create(CultureInfo.InvariantCulture, $"{PlayerCommands.Conflict} powerId: o poder ainda se recupera (faltam {wait} ms)");
        return ExtraordinaryInvocationEngine.CostRefusal(world, ctx, npc, powerId, PowerEffects.Find(world, powerId)!.Costs) is { } cost ? $"{PlayerCommands.Conflict} {cost}" : null;
    }

    /// <summary>O poder fere quem é alvo dele: de perto, com um disparo ou prendendo?</summary>
    internal static bool Harms(PowerDescriptor power)
    {
        foreach (string effect in power.Effects)
            if (PowerCombat.IsContact(effect) || PowerShots.TryRead(effect, out _) || GrabMechanic.Grab.TryParse(effect, out _)) return true;
        return false;
    }

    /// <summary>Quem o uso machucaria se saísse agora, seja qual for a mira (pessoa, chão ou nenhuma), em ordem de id. Só lê.</summary>
    internal static IReadOnlyList<Npc> Victims(WorldState world, Npc npc, string powerId, NpcId? target, CellCoord? cell, double? pitch = null)
    {
        if (PowerEffects.Find(world, powerId) is not { } power || world.CarrierOf(npc.Id) is not { } carrier) return [];
        var effects = ExtraordinaryPowerStageSystem.EffectiveEffects(power, npc.AgeYears(world.CurrentDate), carrier.UseCount);
        var reached = ExtraordinaryInvocationEngine.ResolveEffectTargets(world, target ?? npc.Id, power, npc, effects);
        if (!reached.IsSuccess) return [];
        var hurt = new SortedDictionary<long, Npc>();
        bool around = AreaTargetResolver.HasSelector(power.Effects);
        var aimed = target is { } wanted ? world.FindNpc(wanted) ?? npc : npc; // o que sai uma vez por uso não se repete em cada pessoa da área (#1440)
        foreach (var who in around ? reached.Value!.Append(aimed) : reached.Value!)
            foreach (string effect in effects)
                if (around && (ExtraordinaryMechanicRegistry.Default.Resolve(effect)?.OncePerUse == true) != ReferenceEquals(who, aimed)) continue;
                else if (PowerShots.TryRead(effect, out var shot))
                    foreach (var body in PowerShots.WouldStrike(world, npc, who, cell, shot with { PitchDeg = pitch })) hurt[body.Id.Value] = body;
                else if (who.Id != npc.Id && (PowerCombat.IsContact(effect) || GrabMechanic.Grab.TryParse(effect, out _))) hurt[who.Id.Value] = who;
        return [.. hurt.Values];
    }

    /// <summary>Por que este pedido de uso não vale, ou nulo. Só lê: a recusa nunca muda o mundo.</summary>
    internal static string? Refusal(WorldState world, TickContext ctx, Npc npc, string powerId, NpcId? target, CellCoord? cell, double? heightM)
    {
        if (Steering(world, npc, powerId) is { } ascend) return PowerMobility.HeightRefusal(world, npc, ascend, heightM ?? 0);
        if (PowerMobility.Climbing(world, npc, powerId) is not null) return PowerMobility.ClimbRefusal(world, npc, cell, heightM ?? 0);
        if (UseRefusal(world, ctx, npc, powerId) is { } refused) return refused;
        if (target is { } wanted && world.FindNpc(wanted) is not { IsAlive: true }) return $"{PlayerCommands.NotFound} npcId: alvo ausente ou morto";
        if (cell is { } at && !world.Map.TryGetCell(at, out _)) return "x, y: fora do mapa";
        return target is null && PowerEffects.Find(world, powerId) is { } power && !AreaTargetResolver.HasSelector(power.Effects)
            && power.Effects.Any(PowerCombat.Touches) ? "npcId: diga em quem" : null; // sem alvo o dano cairia em quem usa
    }

    /// <summary>Usa o poder. Passada a recusa, a tentativa aconteceu (custo e registro): o resultado diz se pegou e, se não, por quê.</summary>
    public static Result<PowerUseResult> Use(WorldState world, TickContext ctx, Npc npc, string powerId, NpcId? target, CellCoord? cell, double? heightM = null, double? pitch = null)
    {
        if (Refusal(world, ctx, npc, powerId, target, cell, heightM) is { } refused) return Result<PowerUseResult>.Fail(refused);
        if (Steering(world, npc, powerId) is not null) // já voa por este poder: só muda de altura (sem altura, desce), sem pagar nem recarregar de novo
        {
            PowerMobility.ChangeHeight(world, ctx, npc, heightM ?? 0);
            return Result<PowerUseResult>.Ok(new PowerUseResult(powerId, true, null, 0));
        }
        if (PowerMobility.Climbing(world, npc, powerId) is { } climb) // já está na parede ou no telhado por este poder: sobe, desce ou passa a beira
        {
            PowerMobility.ClimbTo(world, ctx, npc, climb, cell, heightM ?? 0);
            return Result<PowerUseResult>.Ok(new PowerUseResult(powerId, true, null, 0));
        }
        PowerEmissions.Refresh(world, ctx, npc);
        StopCharge(world, ctx, npc);
        var done = ExtraordinaryInvocationEngine.InvokeAuthored(world, ctx, npc.Id, powerId, target ?? npc.Id, cell, targetHeightM: heightM, aimPitchDeg: pitch);
        Study.SpellCasting.After(world, ctx, npc, powerId, done.IsSuccess, done.Error); // #1371
        if (done.IsSuccess && npc.IsAlive) PowerArtifacts.Wear(world, ctx, npc);
        long ready = world.CarrierOf(npc.Id) is { } after ? PowerCasts.ReadyInMs(world, after, PowerCasts.TimerKey(powerId)) : 0;
        return Result<PowerUseResult>.Ok(new PowerUseResult(powerId, done.IsSuccess, done.Error, ready));
    }

    /// <summary>Já voa por este poder?</summary>
    internal static bool Flies(WorldState world, Npc npc, string powerId) => Steering(world, npc, powerId) is not null;

    /// <summary>Já voa ou escala por este poder? Usá-lo de novo só muda a altura.</summary>
    internal static bool Holds(WorldState world, Npc npc, string powerId) =>
        Steering(world, npc, powerId) is not null || PowerMobility.Climbing(world, npc, powerId) is not null;

    /// <summary>O voo que este poder já sustenta, ou nulo.</summary>
    private static PowerAscend? Steering(WorldState world, Npc npc, string powerId)
    {
        if (PowerMobility.AirOf(world, npc) is not { Kind: PowerAir.Flight } air || air.PowerId != powerId || PowerEffects.Find(world, powerId) is not { } power) return null;
        foreach (string effect in power.Effects)
            if (AscendMechanic.Ascend.TryParse(effect, out var ascend)) return ascend;
        return null;
    }

    /// <summary>Começa (parado) ou para de carregar a reserva.</summary>
    public static Result<Unit> Charge(WorldState world, TickContext ctx, Npc npc, bool on)
    {
        if (world.CarrierOf(npc.Id) is not { } carrier || PowerEnergy.DescriptorOf(world, carrier) is not { } energy)
            return Result<Unit>.Fail($"{PlayerCommands.NotFound} energy: {npc.Name} não tem reserva de energia");
        if (!on)
        {
            StopCharge(world, ctx, npc);
            return Result<Unit>.Ok(Unit.Value);
        }
        if (energy.ChargePerSecond <= 0) return Result<Unit>.Fail($"{PlayerCommands.Conflict} energy: esta reserva não carrega por vontade");
        if (carrier.Runtime?.ChargeFromMs is not null) return Result<Unit>.Fail($"{PlayerCommands.Conflict} energy: já está carregando");
        if (!PowerEnergy.CanCharge(npc) || npc.Fine is { HeadingX: not 0 } or { HeadingY: not 0 })
            return Result<Unit>.Fail($"{PlayerCommands.Conflict} energy: só carrega parado e acordado");
        if (PowerEnergy.NowMilli(world, carrier) >= PowerEnergy.MaxMilli(world, carrier))
            return Result<Unit>.Fail($"{PlayerCommands.Conflict} energy: a reserva está cheia");
        PowerEnergy.Commit(world, npc, carrier with { Runtime = PowerEnergy.Settled(world, carrier) with { ChargeFromMs = world.CurrentDate.TotalMilliseconds } });
        PowerForms.PlanTraining(world, npc);
        PowerForms.Reschedule(world, ctx, npc);
        if (npc.ControllerId is not null && FullAtMs(world, npc) is { } full) PlayerStance.LookBy(world, npc, full); // #958
        return Result<Unit>.Ok(Unit.Value);
    }

    /// <summary>#1369: liga ou desliga a câmera lenta. Só quem joga sozinho segura o relógio de todos.</summary>
    public static Result<Unit> Focus(WorldState world, TickContext ctx, Npc npc, bool on)
    {
        if (TimeFocusMechanic.Of(world, world.CarrierOf(npc.Id)) is not { } focus && on) return Result<Unit>.Fail($"{PlayerCommands.NotFound} focus: {npc.Name} não sabe fazer o mundo andar devagar");
        if (world.CarrierOf(npc.Id) is not { } carrier || on == carrier.Runtime?.FocusFromMs is not null) return Result<Unit>.Ok(Unit.Value);
        if (on && PlayerService.PlayersPresent(world) > 1) return Result<Unit>.Fail($"{PlayerCommands.Conflict} focus: com outra pessoa jogando, o relógio é de todos");
        if (on && Spent(world, carrier)) return Result<Unit>.Fail($"{PlayerCommands.Conflict} energy: falta energia para segurar o tempo");
        PowerEnergy.Commit(world, npc, carrier with { Runtime = PowerEnergy.Settled(world, carrier) with { FocusFromMs = on ? world.CurrentDate.TotalMilliseconds : null } });
        PowerForms.Reschedule(world, ctx, npc);
        if (on) NextFocus(world, ctx, npc, world.CurrentDate.TotalMilliseconds);
        return Result<Unit>.Ok(Unit.Value);
    }

    internal const string FocusEvent = "focus";

    /// <summary>A próxima conferida: quando a energia acaba no saldo de agora, ou em um segundo.</summary>
    private static void NextFocus(WorldState world, TickContext ctx, Npc npc, long from)
    {
        long wait = WorldMillis.PerSecond;
        if (world.CarrierOf(npc.Id) is { Runtime.EnergyPerHour: < 0 and var rate } carrier && PowerEnergy.DescriptorOf(world, carrier) is not null)
            wait = Math.Clamp((long)Math.Ceiling(PowerEnergy.NowMilli(world, carrier) / 1000.0 / -rate * WorldMillis.PerHour), 1, wait);
        ctx.ScheduleEventAtMs(world.CurrentDate.TotalMilliseconds + wait, PowerRealtimeSystem.SystemName, $"{FocusEvent}|{npc.Id.Value}|{from}");
    }

    /// <summary>#1369: sem energia, sem quem jogue no corpo ou com outra pessoa no mundo, a câmera lenta se desliga sozinha e para de gastar.</summary>
    internal static void OnFocus(WorldState world, TickContext ctx, Npc npc, long from)
    {
        if (world.CarrierOf(npc.Id)?.Runtime?.FocusFromMs != from) return; // desligada, ou outra mais nova tem a conferida dela
        if (npc.ControllerId is null || PlayerService.PlayersPresent(world) > 1 || FocusOf(world, npc) is null) Focus(world, ctx, npc, false);
        else NextFocus(world, ctx, npc, from);
    }

    /// <summary>A câmera lenta que ele segura agora; nulo = nenhuma, ou acabou a energia dela.</summary>
    internal static PowerFocus? FocusOf(WorldState world, Npc npc) =>
        world.CarrierOf(npc.Id) is { Runtime.FocusFromMs: not null } carrier && TimeFocusMechanic.Of(world, carrier) is { } focus
            && (focus.EnergyPerSecond <= 0 || !Spent(world, carrier)) ? focus : null;

    private static bool Spent(WorldState world, ExtraordinaryCarrierState carrier) =>
        PowerEnergy.DescriptorOf(world, carrier) is not null && PowerEnergy.NowMilli(world, carrier) <= 0;

    /// <summary>#958: quando a reserva que ele carrega enche, no saldo de agora; nulo se não carrega ou se o gasto vence a carga.</summary>
    internal static long? FullAtMs(WorldState world, Npc npc)
    {
        if (world.CarrierOf(npc.Id) is not { Runtime: { ChargeFromMs: not null, EnergyPerHour: > 0 } runtime } carrier) return null;
        long missing = Math.Max(0, PowerEnergy.MaxMilli(world, carrier) - PowerEnergy.NowMilli(world, carrier));
        return world.CurrentDate.TotalMilliseconds + (long)Math.Ceiling(missing / 1000.0 / runtime.EnergyPerHour * WorldMillis.PerHour);
    }

    /// <summary>#958: com a reserva cheia não há o que carregar: a carga do corpo conduzido acaba, mesmo que o "soltei a tecla" tenha se perdido.</summary>
    internal static void StopFullCharge(WorldState world, TickContext ctx, Npc npc)
    {
        if (npc.ControllerId is not null && FullAtMs(world, npc) <= world.CurrentDate.TotalMilliseconds) StopCharge(world, ctx, npc);
    }

    /// <summary>Andar, usar, trocar de forma ou apanhar encerra a carga (o que já carregou fica).</summary>
    internal static void StopCharge(WorldState world, TickContext ctx, Npc npc)
    {
        if (world.CarrierOf(npc.Id) is not { Runtime.ChargeFromMs: not null } carrier) return;
        PowerEnergy.Commit(world, npc, carrier with { Runtime = PowerEnergy.Settled(world, carrier) with { ChargeFromMs = null } });
        PowerForms.Reschedule(world, ctx, npc);
    }

    /// <summary>Assume a forma, ou volta ao corpo de sempre com <paramref name="formId"/> nulo.</summary>
    public static Result<Unit> Form(WorldState world, TickContext ctx, Npc npc, string? formId)
    {
        if (formId is not null) return PowerForms.Switch(world, ctx, npc, formId);
        if (world.CarrierOf(npc.Id)?.Runtime?.FormId is null) return Result<Unit>.Fail($"{PlayerCommands.Conflict} formId: nenhuma forma ativa");
        if (PowerWeakness.HoldsForm(world.CarrierOf(npc.Id)!)) return Result<Unit>.Fail(PowerForms.HeldRefusal(npc));
        PowerForms.Leave(world, ctx, npc, "vontade");
        return Result<Unit>.Ok(Unit.Value);
    }
}
