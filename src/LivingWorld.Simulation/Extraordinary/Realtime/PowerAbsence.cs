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
    /// <summary>Já fora do mundo: a energia é acertada até aqui, com saldo zero, e a carga acaba (ninguém carrega fora do jogo).</summary>
    internal static void Leave(WorldState world, Npc npc)
    {
        if (!world.Extraordinary.Enabled || world.CarrierOf(npc.Id) is not { Runtime: not null } carrier) return;
        PowerEnergy.Commit(world, npc, carrier with { Runtime = PowerEnergy.Settled(world, carrier) with { ChargeFromMs = null } });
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
                FormSinceMs = runtime.FormId is null ? 0 : runtime.FormSinceMs + awayMs,
                FormUntilMs = 0,
                Timers = runtime.Timers?.Select(t => t with { ReadyAtMs = t.ReadyAtMs + awayMs }).ToList(),
                Casts = casts is { Count: > 0 } ? casts : null,
                Air = runtime.Air is { } air ? air with { StartMs = air.StartMs + awayMs, EndMs = air.EndMs + awayMs, DueMs = 0 } : null,
            },
        });
        PowerMobility.Unstick(world, ctx, npc);
        PowerEmissions.Refresh(world, ctx, npc);
        PowerForms.Reschedule(world, ctx, npc);
    }

    private static void KeepDoses(WorldState world, Npc npc, long awayMs)
    {
        long hours = awayMs / WorldMillis.PerHour;
        if (hours <= 0 || world.PowerOrigins is not { } origins || origins.Doses.All(d => d.NpcId != npc.Id.Value)) return;
        world.SetPowerOrigins(origins with { Doses = origins.Doses.Select(d => d.NpcId == npc.Id.Value ? d with { Tick = d.Tick + hours } : d).ToList() });
    }
}
