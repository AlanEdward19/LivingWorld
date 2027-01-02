using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>#1361: o fôlego da corrida por poder (<see cref="PowerBreathDescriptor"/>): cai correndo, volta sozinho e não se carrega. É do corpo e só da corrida: a reserva dos
/// outros poderes não o enche nem o esvazia. Guardado no último acerto e lido por conta até agora.</summary>
public static class PowerBreath
{
    /// <summary>Abaixo desta parte do fôlego a corrida perde velocidade, até a de qualquer pessoa sem nenhum.</summary>
    internal const double Winded = 0.2;

    /// <summary>O fôlego que os poderes deste corpo dão; nulo = a corrida dele não gasta fôlego.</summary>
    internal static PowerBreathDescriptor? Of(WorldState world, ExtraordinaryCarrierState? carrier) =>
        carrier is not null && world.Extraordinary.Enabled ? PowerEffects.BreathOf(world, carrier) : null;

    /// <summary>Quanto do fôlego há agora (0 a 1); nulo para quem não o tem. Só lê.</summary>
    /// <param name="leaves">De onde sai a ida que se mede: a conta não pode perguntar onde o corpo está.</param>
    public static double? Share(WorldState world, Npc npc, CellCoord? leaves = null) =>
        world.CarrierOf(npc.Id) is { } carrier && Of(world, carrier) is { } breath ? Milli(world, npc, carrier, breath, world.CurrentDate.TotalMilliseconds, leaves) / (breath.Max * 1000) : null;

    /// <summary>Correr a esta velocidade gasta quanto por segundo: cresce com o quadrado do que passa da corrida de uma pessoa, então mais rápido custa sempre mais, por segundo e
    /// por metro. Com fome, sono ou frio, cada passo pesa mais.</summary>
    internal static double SpendPerSecond(WorldState world, Npc npc, PowerBreathDescriptor breath, double mps, CellCoord? leaves = null) =>
        breath.SpendPerSecond * PowerMobility.Steep(world, mps, PowerMobility.WholeSprint(world, npc) ?? mps) * (2 - HighSpeed.Vigor(world, npc, Where(npc, leaves))) / Cube(HighSpeed.Reach(world, npc)) * LiftedPeople.Toil(world, npc);

    /// <summary>Quem alcança mais sustenta o próprio teto por muito mais tempo.</summary>
    private static double Cube(double reach) => reach * reach * reach;

    /// <summary>Parado (ou à espera de sair), recupera até <paramref name="stillUntil"/>; correndo por poder não volta nada.</summary>
    private static double Milli(WorldState world, Npc npc, ExtraordinaryCarrierState carrier, PowerBreathDescriptor breath, long stillUntil, CellCoord? leaves)
    {
        double max = breath.Max * 1000;
        if (carrier.Runtime?.BreathMilli is not { } had) return max;
        if (npc.CurrentAction == ActionType.Travel) stillUntil = Math.Min(stillUntil, npc.ActionStartedAtMs); // o trecho em curso é acertado na chegada
        else if (npc.Fine is { } pose && (pose.HeadingX != 0 || pose.HeadingY != 0 || pose.Hold is not null)) stillUntil = Math.Min(stillUntil, pose.AtMs);
        long rested = stillUntil - carrier.Runtime.BreathAtMs;
        return rested <= 0 || had >= max ? Math.Min(max, had) : Math.Min(max, had + breath.StillPerSecond * rested * HighSpeed.Vigor(world, npc, Where(npc, leaves)));
    }

    /// <summary>Quem viaja responde pelo lugar de onde saiu: onde ele está agora sai da duração da ida.</summary>
    private static CellCoord? Where(Npc npc, CellCoord? leaves) => leaves ?? (npc.CurrentAction == ActionType.Travel ? npc.TravelOrigin : null);

    /// <summary>Moveu-se por <paramref name="elapsedMs"/> até agora a esta velocidade: gasta, se corre por poder; senão recupera devagar.</summary>
    internal static void Moved(WorldState world, Npc npc, long elapsedMs, double mps, double share = 1)
    {
        if (elapsedMs <= 0 || world.CarrierOf(npc.Id) is not { } carrier || Of(world, carrier) is not { } breath) return;
        long now = world.CurrentDate.TotalMilliseconds;
        bool runs = mps > world.Players.RunMaxMps && !HighSpeed.Drives(world, npc);
        if (!runs && carrier.Runtime?.BreathMilli is null) return; // cheio e nunca gasto
        double had = Milli(world, npc, carrier, breath, now - elapsedMs, null);
        double change = runs ? -PowerEnergy.Whole(SpendPerSecond(world, npc, breath, mps) * share, now, elapsedMs) : breath.WalkPerSecond * elapsedMs * HighSpeed.Vigor(world, npc, Where(npc, null));
        world.UpsertExtraordinaryCarrier(carrier with
        {
            Runtime = (carrier.Runtime ?? new PowerRuntime()) with { BreathMilli = (long)Math.Clamp(Math.Round(had + change), 0, breath.Max * 1000), BreathAtMs = now },
        });
    }

    /// <summary>#1426: forçou o corpo parado (preso no gelo): gasta como a corrida de base.</summary>
    internal static void Strain(WorldState world, Npc npc, long elapsedMs)
    {
        if (elapsedMs <= 0 || world.CarrierOf(npc.Id) is not { } carrier || Of(world, carrier) is not { } breath) return;
        long now = world.CurrentDate.TotalMilliseconds;
        double had = Milli(world, npc, carrier, breath, now, null);
        world.UpsertExtraordinaryCarrier(carrier with { Runtime = (carrier.Runtime ?? new PowerRuntime()) with { BreathMilli = (long)Math.Clamp(Math.Round(had - breath.SpendPerSecond * elapsedMs), 0, breath.Max * 1000), BreathAtMs = now } });
    }

    /// <summary>Correu por <paramref name="elapsedMs"/> à custa da energia: o fôlego não se gasta, e também não volta.</summary>
    internal static void Held(WorldState world, Npc npc, long elapsedMs)
    {
        if (elapsedMs <= 0 || world.CarrierOf(npc.Id) is not { Runtime.BreathMilli: not null } carrier || Of(world, carrier) is not { } breath) return;
        long now = world.CurrentDate.TotalMilliseconds;
        world.UpsertExtraordinaryCarrier(carrier with { Runtime = carrier.Runtime with { BreathMilli = (long)Math.Round(Milli(world, npc, carrier, breath, now - elapsedMs, null)), BreathAtMs = now } });
    }

    /// <summary>Acerta o que recuperou parado até agora: vai começar a se mover.</summary>
    internal static void Settle(WorldState world, Npc npc)
    {
        if (world.CarrierOf(npc.Id) is not { Runtime.BreathMilli: { } had } carrier || Of(world, carrier) is not { } breath) return;
        long now = world.CurrentDate.TotalMilliseconds, has = (long)Math.Round(Milli(world, npc, carrier, breath, now, null));
        if (has != had || carrier.Runtime.BreathAtMs != now) world.UpsertExtraordinaryCarrier(carrier with { Runtime = carrier.Runtime with { BreathMilli = has, BreathAtMs = now } });
    }

    /// <summary>O estado com o fôlego acertado até agora; nada muda no mundo.</summary>
    internal static PowerRuntime Settled(WorldState world, ExtraordinaryCarrierState carrier, PowerRuntime runtime)
    {
        if (runtime.BreathMilli is null || Of(world, carrier) is not { } breath || world.FindNpc(carrier.CarrierId) is not { } npc) return runtime;
        long now = world.CurrentDate.TotalMilliseconds;
        return runtime with { BreathMilli = (long)Math.Round(Milli(world, npc, carrier, breath, now, null)), BreathAtMs = now };
    }

    /// <summary>O fôlego que resta a quem vai deixar de ser portador; nulo = cheio.</summary>
    internal static long? Spent(WorldState world, ExtraordinaryCarrierState carrier) =>
        Settled(world, carrier, carrier.Runtime ?? new PowerRuntime()).BreathMilli is { } left && (Of(world, carrier) is not { } breath || left < breath.Max * 1000) ? left : null;

    /// <summary>O fôlego de agora paga correr assim por este tempo, sem chegar arfando?</summary>
    internal static bool Pays(WorldState world, Npc npc, double mps, double ms, CellCoord? leaves)
    {
        if (world.CarrierOf(npc.Id) is not { } carrier || Of(world, carrier) is not { } breath) return true;
        return SpendPerSecond(world, npc, breath, mps, leaves) * ms <= Milli(world, npc, carrier, breath, world.CurrentDate.TotalMilliseconds, leaves) - Winded * breath.Max * 1000;
    }

    /// <summary>Em quantos segundos de mundo, neste passo, o fôlego começa a faltar; nulo = não gasta fôlego.</summary>
    internal static double? LeftSeconds(WorldState world, Npc npc, double mps)
    {
        if (world.CarrierOf(npc.Id) is not { } carrier || Of(world, carrier) is not { } breath || SpendPerSecond(world, npc, breath, mps) is not (> 0 and var each)) return null;
        return Math.Max(0, (Share(world, npc) ?? 1) - Winded) * breath.Max / each;
    }
}
