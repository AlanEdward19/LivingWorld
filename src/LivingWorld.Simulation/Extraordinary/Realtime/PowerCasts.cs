using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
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

    /// <summary>#825: usar é que ensina, e estar ligado não: o uso que gasta a reserva (no custo, ou no ar por este poder) treina quem a tem, seja de
    /// que poder for; o passivo, que age sozinho, nunca. Quanto ensina, diz o próprio poder; se ele não diz, a reserva que ele gasta.</summary>
    internal static double Practiced(WorldState world, PowerDescriptor power, ExtraordinaryCarrierState carrier, bool paid)
    {
        if (power.Mode == "Passive" || !paid && carrier.Runtime?.Air is not { EnergyPerSecond: > 0 }) return 0;
        bool flies = carrier.Runtime?.Air is { EnergyPerSecond: > 0 } air && air.PowerId == power.Id && air.StartMs == world.CurrentDate.TotalMilliseconds;
        return !paid && !flies ? 0 : PerUse(world, power, carrier);
    }

    /// <summary>Quanto um uso que gasta a reserva ensina, em pontos.</summary>
    internal static double PerUse(WorldState world, PowerDescriptor power, ExtraordinaryCarrierState carrier)
    {
        return power.Energy is { MasteryPerUse: > 0 and var own } ? own : PowerEnergy.DescriptorOf(world, carrier)?.MasteryPerUse is > 0 and var reserve ? reserve : world.Extraordinary.Mastery?.PerUse ?? 0;
    }

    /// <summary>O uso saiu: conta para o domínio se gastou a reserva (<paramref name="paid"/>: no custo), entra em recarga e aparece em
    /// <c>casts[]</c> enquanto dura. Poder sem <see cref="PowerDescriptor.Cast"/> nem treino não muda o estado (os bytes de antes).</summary>
    /// <param name="real">#1444: foi numa situação de verdade, que ensina mais.</param>
    /// <returns>Se este uso ensinou algo.</returns>
    internal static bool Record(WorldState world, PowerDescriptor power, NpcId carrierId, NpcId targetId, CellCoord? cell, long castId, PowerStrike? strike, bool paid, bool real = false)
    {
        if (world.CarrierOf(carrierId) is not { } carrier || world.FindNpc(carrierId) is not { } npc) return false;
        double practiced = Practiced(world, power, carrier, paid) * (real ? world.Extraordinary.Mastery?.RealFactor ?? 1 : 1);
        if (power.Cast is null && practiced <= 0) return false;
        long now = world.CurrentDate.TotalMilliseconds;
        var runtime = carrier.Runtime ?? new PowerRuntime();
        // a reserva cresce com o domínio: acerta antes, para o tempo que passou não render na reserva nova
        if (practiced > 0) runtime = PowerEnergy.Settled(world, carrier) with { MasteryMilli = PowerEnergy.Practice(runtime.MasteryMilli, practiced) };
        if (practiced > 0) runtime = PowerMastery.Practiced(world, runtime, power.Id, practiced);
        if (power.Cast is { } cast)
        {
            long windup = PowerHolds.WindupMs(world, carrierId, power); // #1452: o que já carregou segurando não se prepara de novo
            if (runtime.Held?.PowerId == power.Id) runtime = runtime with { Held = null };
            runtime = WithTimer(runtime, TimerKey(power.Id), now + windup + PowerMastery.CooldownMs(world, carrier, power.Id, cast.CooldownMs), now);
            long lasts = windup + Math.Max(cast.DurationMs, strike is null ? 0 : strike.HitMs - strike.ReleaseMs);
            var casts = (runtime.Casts ?? []).Where(c => c.StartMs + c.DurationMs > now).ToList();
            bool self = power.Effects.Count > 0 && power.Effects.All(e => e.StartsWith("stealth.", StringComparison.Ordinal)); // #1504: some quem usa: o efeito abre no corpo dele, não onde a mira apontava
            if (cast.EffectId is { } effect && lasts > 0)
                casts.Add(new PowerCast(castId, power.Id, effect, now, lasts, targetId == carrierId ? null : targetId.Value, self ? null : cell?.X, self ? null : cell?.Y, strike));
            runtime = runtime with { Casts = casts.Count == 0 ? null : casts };
        }
        PowerEnergy.Commit(world, npc, carrier with { Runtime = runtime });
        if (practiced > 0) PowerForms.Notice(world, npc, PowerForms.Training);
        return practiced > 0;
    }

    /// <summary>#1444: o poder escapou: nada saiu, mas o corpo se cansou igual e aprendeu um pouco.</summary>
    internal static void Slipped(WorldState world, PowerDescriptor power, Npc npc, double part)
    {
        if (world.CarrierOf(npc.Id) is not { } carrier) return;
        long now = world.CurrentDate.TotalMilliseconds;
        var runtime = PowerEnergy.Settled(world, carrier);
        double learned = Practiced(world, power, carrier, paid: true) * part;
        runtime = PowerMastery.Practiced(world, runtime with { MasteryMilli = PowerEnergy.Practice(runtime.MasteryMilli, learned) }, power.Id, learned);
        if (power.Cast is { } cast) runtime = WithTimer(runtime, TimerKey(power.Id), now + PowerHolds.WindupMs(world, npc.Id, power) + PowerMastery.CooldownMs(world, carrier, power.Id, cast.CooldownMs), now);
        if (runtime.Held?.PowerId == power.Id) runtime = runtime with { Held = null }; // #1452: a carga acabou, e o preparo já feito não vale outra vez
        PowerEnergy.Commit(world, npc, carrier with { Runtime = runtime });
        PowerForms.Notice(world, npc, PowerForms.Training);
    }

    /// <summary>O disparo saiu, ou seguiu adiante de quem deixou o caminho: o uso visível passa a dizer quando e onde ele bate. Nulo = perdeu-se no
    /// preparo e deixa de aparecer.</summary>
    internal static void Aimed(WorldState world, NpcId carrierId, ShotUse use, (long HitMs, ShotPoint At)? hit)
    {
        if (world.CarrierOf(carrierId) is not { Runtime: { Casts: { } casts } runtime } carrier) return;
        var now = casts.ToList();
        int at = now.FindIndex(c => c.Strike is not null && c.StartMs == use.StartMs && c.PowerId == use.PowerId);
        if (at < 0) return;
        if (hit is not { } there) now.RemoveAt(at);
        else
        {
            var strike = PowerShots.StrikeOf(now[at].Strike!.ReleaseMs, there.HitMs, there.At);
            if (strike == now[at].Strike) return;
            now[at] = now[at] with { Strike = strike, DurationMs = Math.Max(now[at].DurationMs, there.HitMs - now[at].StartMs) };
        }
        world.UpsertExtraordinaryCarrier(carrier with { Runtime = runtime with { Casts = now.Count == 0 ? null : now } });
    }
}
