using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>ADR-0073 e #63: o personagem próprio saiu do jogo e voltou. Para o corpo não passou tempo nenhum: a energia, a forma, as recargas, o
/// salto e a dose seguem de onde estavam. Os eventos marcados antes da saída se perdem; a volta marca outros.</summary>
internal static class PowerAbsence
{
    /// <summary>Já fora do mundo: a energia e o fôlego são acertados até aqui, com saldo zero, e a carga acaba (ninguém carrega fora do jogo).</summary>
    internal static void Leave(WorldState world, Npc npc)
    {
        if (!world.Extraordinary.Enabled || world.CarrierOf(npc.Id) is not { Runtime: not null } carrier) return;
        PowerEnergy.Commit(world, npc, carrier with { Runtime = PowerBreath.Settled(world, carrier, PowerEnergy.Settled(world, carrier)) with { ChargeFromMs = null, Weakened = PowerWeakness.Paused(world, carrier) } });
    }

    /// <summary>De volta ao mundo depois de <paramref name="awayMs"/>: tudo que tem hora anda esse tempo. O corpo que ficaria preso no que se ergueu
    /// enquanto isso cai até a rua.</summary>
    internal static void Return(WorldState world, TickContext ctx, Npc npc, long awayMs)
    {
        if (!world.Extraordinary.Enabled) return;
        KeepDoses(world, npc, awayMs);
        if (world.CarrierOf(npc.Id) is not { Runtime: { } runtime } carrier) return;
        long now = world.CurrentDate.TotalMilliseconds, left = now - awayMs;
        // o preparo que venceu fora se perdeu: o golpe não saiu
        var casts = runtime.Casts?.Where(c => c.Strike is not { } strike || strike.ReleaseMs <= left || strike.ReleaseMs > now).ToList();
        PowerEnergy.Commit(world, npc, carrier with
        {
            Runtime = runtime with
            {
                EnergyAtMs = runtime.EnergyMilli is null ? runtime.EnergyAtMs : now,
                BreathAtMs = runtime.BreathMilli is null ? runtime.BreathAtMs : now,
                FormSinceMs = runtime.FormId is null ? 0 : runtime.FormSinceMs + awayMs,
                FormUntilMs = 0,
                Timers = runtime.Timers?.Select(t => t with { ReadyAtMs = t.ReadyAtMs + awayMs }).ToList(),
                Strain = runtime.Strain?.Select(t => t with { AtMs = t.AtMs + awayMs }).ToList(), // #1158: fora do mundo o corpo não descansa
                Casts = casts is { Count: > 0 } ? casts : null,
                Held = null, // #1452
                Air = runtime.Air is { } air ? air with { StartMs = air.StartMs + awayMs, EndMs = air.EndMs + awayMs, DueMs = 0 } : null,
                Weakened = PowerWeakness.Resumed(runtime, awayMs),
                WeakDueMs = 0,
            },
        });
        PowerMobility.Unstick(world, ctx, npc);
        PowerWeakness.Reschedule(world, ctx, npc);
        PowerEmissions.Refresh(world, ctx, npc);
        PowerForms.Reschedule(world, ctx, npc);
    }

    /// <summary>#690: o portador como ele parte para outro universo: a energia e o fôlego acertados até aqui e a carga encerrada.</summary>
    internal static ExtraordinaryCarrierState? Leaving(WorldState world, NpcId id) =>
        world.CarrierOf(id) is { Runtime: not null } carrier && world.Extraordinary.Enabled
            ? carrier with { Runtime = PowerBreath.Settled(world, carrier, PowerEnergy.Settled(world, carrier)) with { ChargeFromMs = null, Weakened = PowerWeakness.Paused(world, carrier) } } : world.CarrierOf(id);

    /// <summary>#690: chegou <paramref name="awayMs"/> depois (ou antes) no calendário: recarga, energia, fôlego e forma seguem com o que faltava delas. O que
    /// era do lugar (o uso em curso, o corpo no ar, o que o enfraquecia, quem viu) ficou lá; o que a fraqueza com regra deixou no corpo vem (#1155).</summary>
    internal static void Arrive(WorldState world, TickContext ctx, Npc npc, ExtraordinaryCarrierState carrier, long awayMs)
    {
        if (carrier.Runtime is not { } runtime)
        {
            world.UpsertExtraordinaryCarrier(carrier);
            return;
        }
        PowerEnergy.Commit(world, npc, carrier with
        {
            Runtime = runtime with
            {
                EnergyAtMs = runtime.EnergyMilli is null ? runtime.EnergyAtMs : world.CurrentDate.TotalMilliseconds,
                BreathAtMs = runtime.BreathMilli is null ? runtime.BreathAtMs : world.CurrentDate.TotalMilliseconds, // #1361: o calendário daqui não é o de lá
                FormSinceMs = runtime.FormId is null ? 0 : runtime.FormSinceMs + awayMs,
                FormUntilMs = 0,
                ChargeFromMs = null,
                Timers = runtime.Timers?.Select(t => t with { ReadyAtMs = t.ReadyAtMs + awayMs }).ToList(),
                Strain = runtime.Strain?.Select(t => t with { AtMs = t.AtMs + awayMs }).ToList(), // #1158: fora do mundo o corpo não descansa
                Casts = null,
                Air = null,
                WeakenedBy = null,
                Weakened = PowerWeakness.Resumed(runtime, awayMs), // o que ele traz no corpo segue pelo que faltava
                WeakDueMs = 0,
                WitnessDay = 0,
                Witnesses = null,
            },
        });
        PowerWeakness.Reschedule(world, ctx, npc);
        PowerEmissions.Refresh(world, ctx, npc);
        PowerForms.CheckLoss(world, ctx, npc); // a forma que as leis daqui não conhecem acaba
        PowerForms.Reschedule(world, ctx, npc);
    }

    /// <summary>#690: a dose está no corpo: a que ele traz (nulo = de lá não se mede dose) toma o lugar da que ele deixou aqui.</summary>
    internal static void BringDoses(WorldState world, NpcId id, IReadOnlyList<PowerDose>? doses, long awayMs)
    {
        if (doses is null || world.Extraordinary is not { Enabled: true, Origins: not null }) return;
        var origins = world.PowerOrigins;
        if (doses.Count == 0 && origins?.Doses.Any(d => d.NpcId == id.Value) != true) return;
        long hours = WorldMillis.ToHourFloor(awayMs);
        world.SetPowerOrigins((origins ?? new PowerOriginState([], [])) with
        {
            Doses = [.. (origins?.Doses ?? []).Where(d => d.NpcId != id.Value).Concat(doses.Select(d => d with { NpcId = id.Value, Tick = d.Tick + hours, BlamedTick = d.Blames is null ? 0 : d.BlamedTick + hours, TreatedTick = d.TreatedTick is { } seen ? seen + hours : null }))
                .OrderBy(d => d.NpcId).ThenBy(d => d.Type, StringComparer.Ordinal)],
        });
    }

    internal static void KeepDoses(WorldState world, Npc npc, long awayMs)
    {
        long hours = awayMs / WorldMillis.PerHour;
        if (hours <= 0 || world.PowerOrigins is not { } origins || origins.Doses.All(d => d.NpcId != npc.Id.Value)) return;
        world.SetPowerOrigins(origins with { Doses = origins.Doses.Select(d => d.NpcId == npc.Id.Value ? d with { Tick = d.Tick + hours } : d).ToList() });
    }
}
