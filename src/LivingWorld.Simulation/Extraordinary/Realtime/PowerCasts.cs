using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>ADR-0073: recargas e usos visíveis do portador. O vencido sai na próxima escrita; quem lê ignora o que passou.</summary>
public static class PowerCasts
{
    internal static string TimerKey(string powerId) => "power:" + powerId;

    public static long ReadyInMs(WorldState world, ExtraordinaryCarrierState carrier, string key)
    {
        if (carrier.Runtime?.Timers is not { } timers) return 0;
        foreach (var timer in timers)
            if (string.Equals(timer.Key, key, StringComparison.Ordinal)) return Math.Max(0, timer.ReadyAtMs - world.CurrentDate.TotalMilliseconds);
        return 0;
    }

    internal static PowerRuntime WithTimer(PowerRuntime runtime, string key, long readyAtMs, long now)
    {
        var timers = (runtime.Timers ?? []).Where(t => t.ReadyAtMs > now && t.Key != key).ToList();
        if (readyAtMs > now) timers.Add(new PowerTimer(key, readyAtMs));
        timers.Sort(static (a, b) => string.CompareOrdinal(a.Key, b.Key));
        return runtime with { Timers = timers.Count == 0 ? null : timers };
    }

    /// <summary>O uso saiu: conta para o domínio, entra em recarga e aparece em <c>casts[]</c> enquanto dura. Poder sem
    /// <see cref="PowerDescriptor.Cast"/> nem energia não muda o estado (os bytes de antes).</summary>
    internal static void Record(WorldState world, PowerDescriptor power, NpcId carrierId, NpcId targetId, CellCoord? cell, long castId, long travelMs)
    {
        if (world.CarrierOf(carrierId) is not { } carrier || world.FindNpc(carrierId) is not { } npc || power.Cast is null && power.Energy is not { MasteryPerUse: > 0 }) return;
        long now = world.CurrentDate.TotalMilliseconds;
        var runtime = carrier.Runtime ?? new PowerRuntime();
        // a reserva cresce com o domínio: acerta antes, para o tempo que passou não render na reserva nova
        if (power.Energy is { MasteryPerUse: > 0 } energy) runtime = PowerEnergy.Settled(world, carrier) with { MasteryMilli = PowerEnergy.Practice(runtime.MasteryMilli, energy.MasteryPerUse) };
        if (power.Cast is { } cast)
        {
            runtime = WithTimer(runtime, TimerKey(power.Id), now + cast.WindupMs + cast.CooldownMs, now);
            long lasts = cast.WindupMs + Math.Max(cast.DurationMs, travelMs);
            var casts = (runtime.Casts ?? []).Where(c => c.StartMs + c.DurationMs > now).ToList();
            if (cast.EffectId is { } effect && lasts > 0)
                casts.Add(new PowerCast(castId, power.Id, effect, now, lasts, targetId == carrierId ? null : targetId.Value, cell?.X, cell?.Y));
            runtime = runtime with { Casts = casts.Count == 0 ? null : casts };
        }
        PowerEnergy.Commit(world, npc, carrier with { Runtime = runtime });
    }
}
