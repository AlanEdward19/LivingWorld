using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

// ADR-0073 e #825: o aprendizado das formas. O treino e a emoção ensinam no instante em que passam do limite; o contato é conferido de hora em hora.
public static partial class PowerForms
{
    private const int ContactCells = 1;
    internal const string Training = "training:", Emotion = "emotion:";

    /// <summary>O domínio subiu, ou a pessoa sentiu algo: se isso já ensina uma forma, ou derruba a de agora, marca a conferência para já. Marcar,
    /// em vez de mudar aqui, deixa quem chamou acabar o que fazia com o portador. <paramref name="by"/> (<see cref="Training"/> ou
    /// <see cref="Emotion"/>) é o que mudou: as regras do outro tipo nem são lidas, porque isto roda a cada emoção sentida.</summary>
    internal static void Notice(WorldState world, Npc npc, string by)
    {
        if (!world.Extraordinary.Enabled || !npc.IsAlive || world.CarrierOf(npc.Id) is not { } carrier) return;
        long tick = world.CurrentDate.TotalHours;
        if (Teachable(world, npc, carrier, tick, by) || by == Emotion && Shaken(world, npc, carrier, tick)) ScheduleCheck(world, npc, world.CurrentDate.TotalMilliseconds + 1);
    }

    private static bool Teachable(WorldState world, Npc npc, ExtraordinaryCarrierState carrier, long tick, string by)
    {
        foreach (string powerId in carrier.PowerIds)
            foreach (var form in PowerEffects.Find(world, powerId)?.Forms ?? [])
            {
                if (Knows(carrier, form)) continue;
                foreach (string token in form.Learn)
                    if (token.StartsWith(by, StringComparison.Ordinal) && PowerFormTokens.Learn(token) is { IsSuccess: true, Value: var rule } && Reached(world, npc, carrier, rule, tick)) return true;
            }
        return false;
    }

    /// <summary>A emoção de agora tira a forma ativa?</summary>
    private static bool Shaken(WorldState world, Npc npc, ExtraordinaryCarrierState carrier, long tick)
    {
        if (carrier.Runtime?.FormId is null || PowerEffects.ActiveForm(world, carrier) is not { } form) return false;
        foreach (string token in form.Loss)
            if (token.StartsWith(Emotion, StringComparison.Ordinal) && PowerFormTokens.Loss(token) is { IsSuccess: true, Value: { Kind: PowerLossKind.Emotion } rule } && Feels(world, npc, rule.Key, tick) >= rule.Level) return true;
        return false;
    }

    private static void ScheduleCheck(WorldState world, Npc npc, long atMs) => world.Scheduler.Schedule(new ScheduledEvent(world.NextEventIdAndAdvance(), atMs,
        PowerRealtimeSystem.SystemName, $"learn|{npc.Id.Value}|{atMs}|{world.CarrierOf(npc.Id)?.Runtime?.ChargeFromMs}"));

    /// <summary>Começou a carregar: o domínio sobe com o tempo, então o instante em que ele ensina a próxima forma já fica marcado.</summary>
    internal static void PlanTraining(WorldState world, Npc npc)
    {
        if (world.CarrierOf(npc.Id) is not { Runtime.ChargeFromMs: not null } carrier || PowerEnergy.DescriptorOf(world, carrier) is not { MasteryPerChargeSecond: > 0 } energy) return;
        int mastery = PowerEnergy.Settled(world, carrier).MasteryMilli;
        int next = int.MaxValue;
        foreach (string powerId in carrier.PowerIds)
            foreach (var form in PowerEffects.Find(world, powerId)?.Forms ?? [])
            {
                if (Knows(carrier, form)) continue;
                foreach (string token in form.Learn)
                    if (PowerFormTokens.Learn(token) is { IsSuccess: true, Value: { Kind: PowerLearnKind.Training } rule }) next = Math.Min(next, rule.Level * 1000);
            }
        if (next < int.MaxValue) // milésimos de domínio que faltam ÷ milésimos por ms
            ScheduleCheck(world, npc, world.CurrentDate.TotalMilliseconds + Math.Max(1, (long)Math.Ceiling(Math.Max(0, next - mastery) / energy.MasteryPerChargeSecond)));
    }

    /// <summary>O instante marcado chegou: acerta o domínio, aprende o que já pode e solta a forma que não se sustenta. O que foi marcado numa carga que já
    /// acabou não vale mais.</summary>
    internal static void OnLearn(WorldState world, TickContext ctx, Npc npc, string chargeFrom)
    {
        if (world.CarrierOf(npc.Id) is not { } carrier || chargeFrom != $"{carrier.Runtime?.ChargeFromMs}") return;
        bool charging = carrier.Runtime?.ChargeFromMs is not null;
        if (charging) PowerEnergy.Commit(world, npc, carrier with { Runtime = PowerEnergy.Settled(world, carrier) });
        CheckLoss(world, ctx, npc);
        LearnDue(world, ctx, npc);
        if (charging) PlanTraining(world, npc);
    }

    /// <summary>De hora em hora e quando o treino ou a emoção passa do limite: aprende cada forma cuja regra vale agora (qualquer uma das regras do
    /// dado basta).</summary>
    internal static void LearnDue(WorldState world, TickContext ctx, Npc npc)
    {
        if (world.CarrierOf(npc.Id) is not { } carrier) return;
        if (!Unlearned(world, carrier)) return;
        for (int p = 0; p < carrier.PowerIds.Count; p++)
        {
            if (PowerEffects.Find(world, carrier.PowerIds[p]) is { Forms: { } forms } power)
                for (int f = 0; f < forms.Count; f++) carrier = Learned(world, ctx, npc, carrier, power, forms[f]);
        }
    }

    private static ExtraordinaryCarrierState Learned(WorldState world, TickContext ctx, Npc npc, ExtraordinaryCarrierState carrier, PowerDescriptor power, PowerFormDescriptor form)
    {
        if (Knows(carrier, form)) return carrier;
        string? how = null;
        for (int i = 0; how is null && i < form.Learn.Count; i++)
            if (PowerFormTokens.Learn(form.Learn[i]) is { IsSuccess: true, Value: var rule } && Taught(world, ctx, npc, carrier, rule)) how = form.Learn[i];
        if (how is null) return carrier;
        var runtime = carrier.Runtime ?? new PowerRuntime();
        var learned = (runtime.LearnedForms ?? []).Append(form.Id).OrderBy(id => id, StringComparer.Ordinal).ToList();
        carrier = carrier with { Runtime = runtime with { LearnedForms = learned } };
        world.UpsertExtraordinaryCarrier(carrier);
        ctx.LogEvent(WorldEventKind.PowerFormLearned, $"{npc.Id.Value}|{power.Id}|{form.Id}|{how}", PowerRealtimeSystem.SystemName);
        return carrier;
    }

    private static bool Unlearned(WorldState world, ExtraordinaryCarrierState carrier)
    {
        for (int i = 0; i < carrier.PowerIds.Count; i++)
            if (PowerEffects.Find(world, carrier.PowerIds[i]) is { Forms: { } forms })
                for (int f = 0; f < forms.Count; f++)
                    if (!Knows(carrier, forms[f])) return true;
        return false;
    }

    private static bool Taught(WorldState world, TickContext ctx, Npc npc, ExtraordinaryCarrierState carrier, PowerLearnRule rule) => rule.Kind switch
    {
        not PowerLearnKind.Contact => Reached(world, npc, carrier, rule, ctx.CurrentTick),
        _ => world.LivingCarriers().Any(other => other.Npc.Id != npc.Id && other.State.Runtime?.FormId == rule.Key && other.Npc.City == npc.City
            && Near(PlayerGround.PoseOf(world, npc), PlayerGround.PoseOf(world, other.Npc))),
    };

    /// <summary>O treino ou a emoção chegou ao que a regra pede?</summary>
    private static bool Reached(WorldState world, Npc npc, ExtraordinaryCarrierState carrier, PowerLearnRule rule, long tick) => rule.Kind == PowerLearnKind.Training
        ? (carrier.Runtime?.MasteryMilli ?? 0) >= rule.Level * 1000 : Feels(world, npc, rule.Key, tick) >= rule.Level;

    private static bool Near(LivingWorld.Domain.Geography.CellCoord a, LivingWorld.Domain.Geography.CellCoord b) =>
        Math.Abs(a.X - b.X) <= ContactCells && Math.Abs(a.Y - b.Y) <= ContactCells;
}
