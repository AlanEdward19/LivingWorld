using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>ADR-0073: a reserva de energia do portador. Guardada no último acerto e lida por conta até agora (fonte, carga e gasto
/// da forma), sem nada por tick; quem gasta, carrega ou troca de forma acerta antes, e o sistema horário acerta a cada hora, para
/// a mudança de condição (dormiu, saiu ao sol) valer daí em diante. Um corpo tem uma reserva só: a do poder de maior
/// <see cref="PowerEnergyDescriptor.Max"/>.</summary>
public static class PowerEnergy
{
    private const int FullMastery = 100_000;

    public static PowerEnergyDescriptor? DescriptorOf(WorldState world, ExtraordinaryCarrierState carrier)
    {
        PowerEnergyDescriptor? best = null;
        foreach (var descriptor in PowerEffects.Powers(world, carrier))
            if (descriptor.Energy is { } energy && (best is null || energy.Max > best.Max)) best = energy;
        return best;
    }

    public static long MaxMilli(WorldState world, ExtraordinaryCarrierState carrier) =>
        DescriptorOf(world, carrier) is { } energy ? MaxMilli(world, carrier, energy) : 0;

    private static long MaxMilli(WorldState world, ExtraordinaryCarrierState carrier, PowerEnergyDescriptor energy)
    {
        double mastery = (carrier.Runtime?.MasteryMilli ?? 0) / (double)FullMastery;
        double form = PowerEffects.ActiveForm(world, carrier)?.EnergyFactor ?? 1;
        return (long)Math.Round(energy.Max * 1000 * (1 + energy.MasteryScale * mastery) * form);
    }

    /// <summary>A energia agora, em milésimos. Só lê. Portador que nunca gastou está na reserva inicial do dado.</summary>
    public static long NowMilli(WorldState world, Npc npc, ExtraordinaryCarrierState carrier)
    {
        if (DescriptorOf(world, carrier) is not { } energy) return 0;
        long max = MaxMilli(world, carrier, energy);
        if (carrier.Runtime is not { EnergyMilli: { } stored } runtime) return (long)Math.Round(max * Math.Clamp(energy.Start, 0, 1));
        long elapsed = Math.Max(0, world.CurrentDate.TotalMilliseconds - runtime.EnergyAtMs);
        double gained = RatePerHour(world, npc, carrier, energy) * 1000 * elapsed / WorldMillis.PerHour;
        return (long)Math.Clamp(Math.Round(stored + gained), 0, max);
    }

    /// <summary>Saldo por hora agora: as fontes que valem, a carga e menos o gasto da forma ativa.</summary>
    public static double RatePerHour(WorldState world, Npc npc, ExtraordinaryCarrierState carrier, PowerEnergyDescriptor energy)
    {
        double rate = 0;
        foreach (string token in carrier.Runtime?.WeakenedBy is null ? energy.Regen : [])
        {
            var parsed = PowerFormTokens.Regen(token);
            if (!parsed.IsSuccess) continue; // a carga recusa; só o descritor montado em código chega aqui
            var (source, perHour) = parsed.Value;
            rate += perHour * source switch
            {
                PowerEnergySource.Rest => npc.CurrentAction == ActionType.Sleep ? 1 : 0,
                PowerEnergySource.Sun => InSun(world, npc) ? PowerBody.StarFactor(world, carrier) : 0,
                PowerEnergySource.Food => npc.HungerAt(world.CurrentDate.TotalHours) / 100.0,
                PowerEnergySource.Training => (carrier.Runtime?.MasteryMilli ?? 0) / (double)FullMastery,
                _ => 1,
            };
        }
        if (IsCharging(npc, carrier)) rate += energy.ChargePerSecond * 3600;
        if (PowerEffects.ActiveForm(world, carrier) is { } form) rate -= form.DrainPerSecond * 3600;
        if (carrier.Runtime?.Air is { } air) rate -= air.EnergyPerSecond * 3600;
        return rate;
    }

    public static bool IsCharging(Npc npc, ExtraordinaryCarrierState carrier) =>
        carrier.Runtime is { ChargeFromMs: not null } && npc.CurrentAction is not (ActionType.Travel or ActionType.Sleep);

    private static bool InSun(WorldState world, Npc npc) =>
        !ExtraordinaryManifestationCondition.IsMet("world:is-night", world, npc) && PlayerGround.InsideBuilding(world, npc) is null;

    /// <summary>O estado com a energia acertada até agora (e o domínio ganho carregando); nada muda no mundo.</summary>
    internal static PowerRuntime Settled(WorldState world, Npc npc, ExtraordinaryCarrierState carrier)
    {
        var runtime = carrier.Runtime ?? new PowerRuntime();
        if (DescriptorOf(world, carrier) is not { } energy) return runtime;
        long now = world.CurrentDate.TotalMilliseconds;
        long since = Math.Max(runtime.ChargeFromMs ?? 0, runtime.EnergyAtMs);
        double practiced = IsCharging(npc, carrier) ? Math.Max(0, now - since) / 1000.0 * energy.MasteryPerChargeSecond : 0;
        return runtime with
        {
            EnergyMilli = NowMilli(world, npc, carrier),
            EnergyAtMs = now,
            MasteryMilli = Practice(runtime.MasteryMilli, practiced),
        };
    }

    internal static int Practice(int masteryMilli, double points) =>
        (int)Math.Clamp(masteryMilli + Math.Round(points * 1000), 0, FullMastery);

    /// <summary>Soma (ou tira) energia depois de acertar, entre zero e a reserva cheia, e remarca o fim da forma que gasta.</summary>
    internal static void Add(WorldState world, TickContext? ctx, Npc npc, double amount)
    {
        if (world.CarrierOf(npc.Id) is not { } carrier || DescriptorOf(world, carrier) is null) return;
        var settled = Settled(world, npc, carrier);
        long energy = Math.Clamp((settled.EnergyMilli ?? 0) + (long)Math.Round(amount * 1000), 0, MaxMilli(world, carrier));
        world.UpsertExtraordinaryCarrier(carrier with { Runtime = settled with { EnergyMilli = energy } });
        if (ctx is not null) PowerForms.Reschedule(world, ctx, npc);
    }
}
