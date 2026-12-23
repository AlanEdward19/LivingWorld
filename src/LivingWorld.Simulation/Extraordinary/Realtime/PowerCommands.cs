using System.Globalization;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Engine;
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
    public static string? UseRefusal(WorldState world, TickContext ctx, Npc npc, string powerId)
    {
        if (!world.Extraordinary.Enabled || world.CarrierOf(npc.Id) is not { } carrier || !PowerEffects.Has(world, carrier, powerId)
            || PowerEffects.Find(world, powerId) is not { } power)
            return $"{PlayerCommands.NotFound} powerId: {npc.Name} não porta o poder '{powerId}'";
        if (!ExtraordinaryInvocationEngine.IsAvailable(power.Mode, ExtraordinaryInvocationOrigin.Authored, carrier.IsManifested))
            return $"{PlayerCommands.Conflict} powerId: o poder age sozinho ou não está manifestado";
        if (carrier.Runtime?.WeakenedBy is { } type) return $"{PlayerCommands.Conflict} powerId: '{type}' enfraquece {npc.Name}";
        long wait = PowerCasts.ReadyInMs(world, carrier, PowerCasts.TimerKey(powerId));
        if (wait > 0) return string.Create(CultureInfo.InvariantCulture, $"{PlayerCommands.Conflict} powerId: o poder ainda se recupera (faltam {wait} ms)");
        return ExtraordinaryInvocationEngine.CostRefusal(world, ctx, npc, powerId, power.Costs) is { } cost ? $"{PlayerCommands.Conflict} {cost}" : null;
    }

    private static readonly string HealthEffect = $"npc.{Mechanics.NpcStatAccessors.Health.Key}:";

    /// <summary>O poder fere quem é alvo dele (dano direto ou golpe)?</summary>
    public static bool Harms(WorldState world, string powerId) => PowerEffects.Find(world, powerId) is { } power && Harms(power);

    internal static bool Harms(LivingWorld.Domain.Extraordinary.PowerDescriptor power)
    {
        foreach (string effect in power.Effects)
            if (effect.StartsWith("combat.", StringComparison.Ordinal) && !effect.StartsWith(Mechanics.ResistMechanic.Key, StringComparison.Ordinal)
                    && !effect.StartsWith(Mechanics.DangerSenseMechanic.Key, StringComparison.Ordinal)
                || effect.StartsWith(HealthEffect, StringComparison.Ordinal) && effect.Contains(":-", StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>Usa o poder. Passada a recusa, a tentativa aconteceu (custo e registro): o resultado diz se pegou e, se não, por quê.</summary>
    public static Result<PowerUseResult> Use(WorldState world, TickContext ctx, Npc npc, string powerId, NpcId? target, CellCoord? cell, double? heightM = null)
    {
        PowerEmissions.Refresh(world, ctx, npc);
        if (Steer(world, ctx, npc, powerId, heightM) is { } steered) return steered;
        if (UseRefusal(world, ctx, npc, powerId) is { } refused) return Result<PowerUseResult>.Fail(refused);
        if (target is { } wanted && world.FindNpc(wanted) is not { IsAlive: true })
            return Result<PowerUseResult>.Fail($"{PlayerCommands.NotFound} npcId: alvo ausente ou morto");
        if (cell is { } at && !world.Map.TryGetCell(at, out _)) return Result<PowerUseResult>.Fail("x, y: fora do mapa");
        StopCharge(world, ctx, npc);
        var done = ExtraordinaryInvocationEngine.InvokeAuthored(world, ctx, npc.Id, powerId, target ?? npc.Id, cell, targetHeightM: heightM);
        if (done.IsSuccess) PowerArtifacts.Wear(world, ctx, npc);
        long ready = world.CarrierOf(npc.Id) is { } after ? PowerCasts.ReadyInMs(world, after, PowerCasts.TimerKey(powerId)) : 0;
        return Result<PowerUseResult>.Ok(new PowerUseResult(powerId, done.IsSuccess, done.Error, ready));
    }

    /// <summary>Quem já voa por este poder só muda de altura (sem altura, desce): não paga nem recarrega de novo. Nulo se não é o caso.</summary>
    private static Result<PowerUseResult>? Steer(WorldState world, TickContext ctx, Npc npc, string powerId, double? heightM)
    {
        if (PowerMobility.AirOf(world, npc) is not { Kind: LivingWorld.Domain.Extraordinary.PowerAir.Flight } air || air.PowerId != powerId
            || PowerEffects.Find(world, powerId) is not { } power) return null;
        foreach (string effect in power.Effects)
            if (Mechanics.AscendMechanic.Ascend.TryParse(effect, out var ascend))
            {
                var turned = PowerMobility.ChangeHeight(world, ctx, npc, ascend, heightM ?? 0);
                return turned.IsSuccess ? Result<PowerUseResult>.Ok(new PowerUseResult(powerId, true, null, 0)) : Result<PowerUseResult>.Fail(turned.Error!);
            }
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
        if (npc.CurrentAction is LivingWorld.Domain.Behavior.ActionType.Travel or LivingWorld.Domain.Behavior.ActionType.Sleep || npc.Fine is { HeadingX: not 0 } or { HeadingY: not 0 })
            return Result<Unit>.Fail($"{PlayerCommands.Conflict} energy: só carrega parado e acordado");
        if (PowerEnergy.NowMilli(world, npc, carrier) >= PowerEnergy.MaxMilli(world, carrier))
            return Result<Unit>.Fail($"{PlayerCommands.Conflict} energy: a reserva está cheia");
        world.UpsertExtraordinaryCarrier(carrier with { Runtime = PowerEnergy.Settled(world, npc, carrier) with { ChargeFromMs = world.CurrentDate.TotalMilliseconds } });
        PowerForms.Reschedule(world, ctx, npc);
        return Result<Unit>.Ok(Unit.Value);
    }

    /// <summary>Andar, usar, trocar de forma ou apanhar encerra a carga (o que já carregou fica).</summary>
    internal static void StopCharge(WorldState world, TickContext ctx, Npc npc)
    {
        if (world.CarrierOf(npc.Id) is not { Runtime.ChargeFromMs: not null } carrier) return;
        world.UpsertExtraordinaryCarrier(carrier with { Runtime = PowerEnergy.Settled(world, npc, carrier) with { ChargeFromMs = null } });
        PowerForms.Reschedule(world, ctx, npc);
    }

    /// <summary>Assume a forma, ou volta ao corpo de sempre com <paramref name="formId"/> nulo.</summary>
    public static Result<Unit> Form(WorldState world, TickContext ctx, Npc npc, string? formId)
    {
        if (formId is not null) return PowerForms.Switch(world, ctx, npc, formId);
        if (world.CarrierOf(npc.Id)?.Runtime?.FormId is null) return Result<Unit>.Fail($"{PlayerCommands.Conflict} formId: nenhuma forma ativa");
        PowerForms.Leave(world, ctx, npc, "vontade");
        return Result<Unit>.Ok(Unit.Value);
    }
}
