using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>ADR-0073: a reserva de energia do portador. Guardada no último acerto com o saldo que vale desde ele, e lida por conta até agora, sem
/// nada por tick. Mudou o que faz o saldo (dormiu, acordou, viajou, saiu ao sol, trocou de forma, voou, enfraqueceu), acerta-se com o saldo
/// velho e o novo vale dali em diante: o passado não muda. Um corpo tem uma reserva só: a do poder de maior
/// <see cref="PowerEnergyDescriptor.Max"/>.</summary>
public static class PowerEnergy
{
    private const int FullMastery = 100_000;

    public static PowerEnergyDescriptor? DescriptorOf(WorldState world, ExtraordinaryCarrierState carrier) => PowerEffects.Held(world, carrier).Energy;

    /// <summary>O poder que dá esta reserva.</summary>
    private static string OwnerOf(WorldState world, ExtraordinaryCarrierState carrier, PowerEnergyDescriptor energy)
    {
        foreach (var descriptor in PowerEffects.Powers(world, carrier))
            if (ReferenceEquals(descriptor.Energy, energy)) return descriptor.Id;
        return "";
    }

    public static long MaxMilli(WorldState world, ExtraordinaryCarrierState carrier) =>
        PowerEffects.Held(world, carrier) is ({ } energy, var form) ? MaxMilli(carrier, energy, form) : 0;

    private static long MaxMilli(ExtraordinaryCarrierState carrier, PowerEnergyDescriptor energy, PowerFormDescriptor? form)
    {
        double mastery = (carrier.Runtime?.MasteryMilli ?? 0) / (double)FullMastery;
        return (long)Math.Round(energy.Max * 1000 * (1 + energy.MasteryScale * mastery) * (form?.EnergyFactor ?? 1));
    }

    /// <summary>A energia agora, em milésimos. Só lê. Portador que nunca gastou está na reserva inicial do dado.</summary>
    public static long NowMilli(WorldState world, ExtraordinaryCarrierState carrier) => Reserve(world, carrier).Now;

    /// <summary>A energia agora e a reserva cheia, na mesma leitura.</summary>
    internal static (long Now, long Max) Reserve(WorldState world, ExtraordinaryCarrierState carrier) =>
        PowerEffects.Held(world, carrier) is ({ } energy, var form) ? Reserve(world, carrier, energy, form) : (0, 0);

    /// <summary>Quanto da reserva há, em %; sem reserva, tudo.</summary>
    internal static double Percent((long Now, long Max) reserve) => reserve.Max > 0 ? 100.0 * reserve.Now / reserve.Max : 100;

    internal static (long Now, long Max) Reserve(WorldState world, ExtraordinaryCarrierState carrier, PowerEnergyDescriptor energy, PowerFormDescriptor? form)
    {
        long max = MaxMilli(carrier, energy, form);
        if (carrier.Runtime is not { EnergyMilli: { } stored } runtime) return ((long)Math.Round(max * Math.Clamp(energy.Start, 0, 1)), max);
        long elapsed = Math.Max(0, world.CurrentDate.TotalMilliseconds - runtime.EnergyAtMs);
        return ((long)Math.Clamp(Math.Round(stored + runtime.EnergyPerHour * 1000 * elapsed / WorldMillis.PerHour), 0, max), max);
    }

    /// <summary>Saldo por hora nas condições de agora: as fontes que valem, a carga e menos o gasto da forma ativa e do voo.</summary>
    internal static double RatePerHour(WorldState world, Npc npc, ExtraordinaryCarrierState carrier, PowerEnergyDescriptor energy)
    {
        var (rate, stored) = Flow(world, npc, carrier, energy);
        return stored < 0 ? rate - stored : rate;
    }

    /// <summary>O saldo por hora sem o sol guardado no corpo, e quanto dele entra (positivo) ou volta à reserva (negativo): <c>#1156</c>.</summary>
    private static (double Rate, double Stored) Flow(WorldState world, Npc npc, ExtraordinaryCarrierState carrier, PowerEnergyDescriptor energy)
    {
        if (npc.IsAway) return (0, 0); // fora do mundo o corpo não gasta nem recupera
        double rate = 0, sun = 0;
        for (int i = 0; carrier.Runtime?.WeakenedBy is null && i < energy.Regen.Count; i++)
        {
            var parsed = PowerFormTokens.Regen(energy.Regen[i]);
            if (!parsed.IsSuccess) continue; // a carga recusa; só o descritor montado em código chega aqui
            var (source, perHour) = parsed.Value;
            double income = perHour * source switch
            {
                PowerEnergySource.Rest => npc.CurrentAction == ActionType.Sleep ? 1 : 0,
                PowerEnergySource.Sun => PowerSun.Yield(world, npc, carrier, energy),
                PowerEnergySource.Food => npc.HungerAt(world.CurrentDate.TotalHours) / 100.0,
                PowerEnergySource.Training => (carrier.Runtime?.MasteryMilli ?? 0) / (double)FullMastery,
                _ => 1,
            };
            rate += income;
            if (source == PowerEnergySource.Sun) sun += income;
        }
        double left = carrier.Runtime?.WeakenedBy is not null ? 0
            : carrier.Runtime?.Weakened is not null ? 1 - PowerWeakness.CutPm(world, carrier, OwnerOf(world, carrier, energy)) / 1000.0 : 1; // #1155
        if (rate > 0) rate *= left;
        if (carrier.Runtime?.ChargeFromMs is not null) rate += energy.ChargePerSecond * 3600;
        if (PowerEffects.ActiveForm(world, carrier) is { } form) rate -= form.DrainPerSecond * 3600;
        if (carrier.Runtime?.Air is { } air) rate -= air.EnergyPerSecond * 3600;
        if (carrier.Runtime?.FocusFromMs is not null && Mechanics.TimeFocusMechanic.Of(world, carrier) is { } focus) rate -= focus.EnergyPerSecond * 3600; // #1369
        return (rate, energy.Sun?.Store is { } store ? PowerSun.StoreRate(world, carrier, store, sun * left, rate, left) : 0);
    }

    /// <summary>Viajando ou dormindo não se carrega por vontade.</summary>
    internal static bool CanCharge(Npc npc) => npc.CurrentAction is not (ActionType.Travel or ActionType.Sleep);

    /// <summary>O estado com a energia acertada até agora (e o domínio ganho carregando); nada muda no mundo. Quem grava usa <see cref="Commit"/>.</summary>
    internal static PowerRuntime Settled(WorldState world, ExtraordinaryCarrierState carrier)
    {
        var runtime = carrier.Runtime ?? new PowerRuntime();
        if (DescriptorOf(world, carrier) is not { } energy) return runtime;
        long now = world.CurrentDate.TotalMilliseconds;
        double practiced = runtime.ChargeFromMs is { } from ? Math.Max(0, now - Math.Max(from, runtime.EnergyAtMs)) / 1000.0 * energy.MasteryPerChargeSecond : 0;
        return runtime with
        {
            EnergyMilli = NowMilli(world, carrier),
            EnergyAtMs = now,
            SunMilli = SunMilli(world, carrier, energy),
            MasteryMilli = Practice(runtime.MasteryMilli, practiced),
        };
    }

    /// <summary>Grava o estado já acertado com o saldo das condições dele: vale daqui em diante.</summary>
    internal static void Commit(WorldState world, Npc npc, ExtraordinaryCarrierState settled) => world.UpsertExtraordinaryCarrier(Rated(world, npc, settled));

    /// <summary>O mesmo saldo, acertado agora no próprio registro: o portador só é refeito se ainda não o tinha, ou se pratica carregando.</summary>
    internal static ExtraordinaryCarrierState SettleInPlace(WorldState world, ExtraordinaryCarrierState carrier)
    {
        if (carrier.Runtime is not { ChargeFromMs: null } runtime)
        {
            carrier = carrier with { Runtime = Settled(world, carrier) };
            world.UpsertExtraordinaryCarrier(carrier);
        }
        else
            SettleAccounts(world, carrier, runtime);
        return carrier;
    }

    /// <summary>O saldo por hora das condições de agora, no próprio registro que <see cref="SettleInPlace"/> acertou.</summary>
    internal static void RateInPlace(WorldState world, Npc npc, ExtraordinaryCarrierState carrier)
    {
        if (DescriptorOf(world, carrier) is { } energy) Rate(carrier.Runtime!, Flow(world, npc, carrier, energy));
    }

    private static void Rate(PowerRuntime runtime, (double Rate, double Stored) flow) =>
        (runtime.EnergyPerHour, runtime.SunPerHour) = (flow.Stored < 0 ? flow.Rate - flow.Stored : flow.Rate, flow.Stored);

    /// <summary>As contas do registro acertadas até agora, no lugar.</summary>
    private static void SettleAccounts(WorldState world, ExtraordinaryCarrierState carrier, PowerRuntime runtime)
    {
        if (DescriptorOf(world, carrier) is { } energy)
            (runtime.EnergyMilli, runtime.SunMilli, runtime.EnergyAtMs) =
                (NowMilli(world, carrier), SunMilli(world, carrier, energy), world.CurrentDate.TotalMilliseconds);
    }

    /// <summary>O sol guardado agora; sem o bloco, o que já estava gravado.</summary>
    private static long? SunMilli(WorldState world, ExtraordinaryCarrierState carrier, PowerEnergyDescriptor energy) =>
        energy.Sun?.Store is { } store ? PowerSun.StoredMilli(world, carrier, store) : carrier.Runtime?.SunMilli;

    internal static ExtraordinaryCarrierState Rated(WorldState world, Npc npc, ExtraordinaryCarrierState settled)
    {
        if (settled.Runtime is null || DescriptorOf(world, settled) is not { } energy) return settled;
        var runtime = settled.Runtime with { };
        Rate(runtime, Flow(world, npc, settled, energy));
        return settled with { Runtime = runtime };
    }

    /// <summary>O portador ganhou ou perdeu um poder: a reserva é acertada com a conta de antes, e a quantidade que havia é a que fica.</summary>
    internal static ExtraordinaryCarrierState Carried(WorldState world, Npc npc, ExtraordinaryCarrierState before, ExtraordinaryCarrierState after)
    {
        if (before.Runtime?.EnergyMilli is null || before.PowerIds.SequenceEqual(after.PowerIds, StringComparer.Ordinal)) return after;
        var runtime = Settled(world, before);
        if (after.Gifts is not null) // #1368: o que vem junto chega e sai um de cada vez, e no meio pode não haver reserva, ou só uma menor: a energia que havia espera a próxima
        {
            long now = world.CurrentDate.TotalMilliseconds;
            if (before.Runtime.EnergyAtMs == now || DescriptorOf(world, before) is null) runtime = runtime with { EnergyMilli = before.Runtime.EnergyMilli, EnergyAtMs = now };
            return Rated(world, npc, after with { Runtime = runtime }); // quem lê nunca passa da reserva
        }
        return Rated(world, npc, after with { Runtime = runtime with { EnergyMilli = Math.Min(runtime.EnergyMilli ?? 0, MaxMilli(world, after)) } });
    }

    /// <summary>O saldo pode ter mudado só pela passagem da hora? A fome muda sempre, o sol nasce e se põe; o resto (dormir, andar, entrar, carregar,
    /// trocar de forma) avisa no instante em que muda.</summary>
    internal static bool VariesNow(WorldState world, ExtraordinaryCarrierState carrier)
    {
        if (carrier.Runtime is not { EnergyMilli: not null, ChargeFromMs: null }) return true;
        if (DescriptorOf(world, carrier) is not { } energy) return false;
        if (energy.Sun is { } sun && !PowerSun.Steady(world, carrier, sun)) return true; // #1156: a altura, o tempo e a sombra mudam com a hora
        for (int i = 0; i < energy.Regen.Count; i++)
            if (PowerFormTokens.Regen(energy.Regen[i]) is { IsSuccess: true, Value.Source: var source }
                && (source == PowerEnergySource.Food || source == PowerEnergySource.Sun && energy.Sun is null && world.CurrentDate.Hour is (6 or 18))) return true;
        return false;
    }

    /// <summary>Acerta se o saldo mudou desde o último acerto. A energia parada (cheia, ou sem saldo) não reescreve o estado.</summary>
    internal static void Refresh(WorldState world, TickContext? ctx, Npc npc)
    {
        if (world.CarrierOf(npc.Id) is not { } carrier || DescriptorOf(world, carrier) is not { } energy) return;
        var runtime = carrier.Runtime;
        if (runtime?.EnergyMilli is null && energy.Start >= 1 && energy.Sun?.Store is null) return; // cheia e nunca gasta
        bool interrupted = runtime?.ChargeFromMs is not null && !CanCharge(npc);
        var flow = Flow(world, npc, carrier, energy);
        if (!interrupted && runtime?.EnergyMilli is not null && (flow.Stored < 0 ? flow.Rate - flow.Stored : flow.Rate) == runtime.EnergyPerHour
            && flow.Stored == runtime.SunPerHour) return; // a conta de sempre segue valendo
        if (runtime is { EnergyMilli: not null, ChargeFromMs: null })
        {
            // o mesmo saldo, acertado agora: no lugar, sem refazer o portador
            SettleAccounts(world, carrier, runtime);
            Rate(runtime, flow);
        }
        else
        {
            var settled = Settled(world, carrier);
            Commit(world, npc, carrier with { Runtime = interrupted ? settled with { ChargeFromMs = null } : settled });
        }
        if (runtime is { FormId: not null } or { Air: not null }) PowerForms.Reschedule(world, ctx ?? new TickContext(world, world.Rng, world.Scheduler), npc);
    }

    /// <summary>A pessoa mudou de ação ou de lugar neste instante (<see cref="AliveNpcIndex.ConditionObserver"/>): o que a enfraquece pode tê-la
    /// alcançado ou soltado, e a energia passa a render pelo que faz agora.</summary>
    internal static void OnCondition(WorldState world, Npc npc)
    {
        if (world.CarrierOf(npc.Id) is not { } carrier) return;
        bool emitters = world.Extraordinary.Origins is { Emitters.Count: > 0 } or { Weaknesses: not null };
        if (!emitters && carrier.Runtime?.EnergyMilli is null) return;
        if (emitters) PowerEmissions.Refresh(world, null, npc);
        if (world.CarrierOf(npc.Id) is { Runtime.EnergyMilli: not null }) Refresh(world, null, npc);
    }

    /// <summary>#1361: o domínio do poder, de 0 a 1.</summary>
    internal static double MasteryShare(ExtraordinaryCarrierState? carrier) => (carrier?.Runtime?.MasteryMilli ?? 0) / (double)FullMastery;

    internal static int Practice(int masteryMilli, double points) =>
        (int)Math.Clamp(masteryMilli + Math.Round(points * 1000), 0, FullMastery);

    /// <summary>#1361: quantas unidades inteiras cabem neste passo de um gasto contínuo (<paramref name="perMs"/> por ms): a conta sai do relógio, então vinte passos curtos cobram o
    /// mesmo que um longo. Arredondar cada passo dava de graça a corrida leve e cobrava o mesmo de velocidades diferentes.</summary>
    internal static long Whole(double perMs, long nowMs, long elapsedMs) => (long)(Math.Floor(perMs * nowMs) - Math.Floor(perMs * (nowMs - elapsedMs)));

    /// <summary>Soma (ou tira) energia depois de acertar, entre zero e a reserva cheia, e remarca o fim da forma que gasta.</summary>
    internal static void Add(WorldState world, TickContext? ctx, Npc npc, double amount)
    {
        if (world.CarrierOf(npc.Id) is not { } carrier || DescriptorOf(world, carrier) is null) return;
        var settled = Settled(world, carrier);
        long energy = Math.Clamp((settled.EnergyMilli ?? 0) + (long)Math.Round(amount * 1000), 0, MaxMilli(world, carrier));
        Commit(world, npc, carrier with { Runtime = settled with { EnergyMilli = energy } });
        if (ctx is not null) PowerForms.Reschedule(world, ctx, npc);
    }
}
