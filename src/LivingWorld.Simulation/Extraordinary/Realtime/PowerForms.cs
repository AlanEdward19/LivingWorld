using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>ADR-0073: as formas do portador: quais ele sabe, a troca (custo, prazo, recarga), a perda sem querer e o aprendizado.
/// O jogador e o NPC trocam pela mesma <see cref="Switch"/>. O fim (prazo ou energia) é um evento agendado em ms; as outras perdas
/// são conferidas quando a causa acontece (ferimento, emoção) e de hora em hora.</summary>
public static partial class PowerForms
{
    /// <summary>A forma de id <paramref name="formId"/> entre os poderes DELE (a forma não dá outra forma), com o poder que a declara.</summary>
    public static (PowerDescriptor Power, PowerFormDescriptor Form)? Find(WorldState world, ExtraordinaryCarrierState carrier, string formId)
    {
        foreach (var (power, form) in All(world, carrier))
            if (string.Equals(form.Id, formId, StringComparison.Ordinal)) return (power, form);
        return null;
    }

    public static IEnumerable<(PowerDescriptor Power, PowerFormDescriptor Form)> All(WorldState world, ExtraordinaryCarrierState carrier)
    {
        foreach (string powerId in carrier.PowerIds)
            if (PowerEffects.Find(world, powerId) is { Forms: { } forms } power)
                foreach (var form in forms) yield return (power, form);
    }

    public static bool Knows(ExtraordinaryCarrierState carrier, PowerFormDescriptor form) =>
        form.Learn.Count == 0 || carrier.Runtime?.LearnedForms?.Contains(form.Id, StringComparer.Ordinal) == true;

    internal static string TimerKey(string formId) => "form:" + formId;

    /// <summary>Por que a troca não vale agora, ou nulo. Só lê.</summary>
    internal static string? Refusal(WorldState world, TickContext ctx, Npc npc, string formId)
    {
        if (world.CarrierOf(npc.Id) is not { } carrier || Find(world, carrier, formId) is not { } found)
            return $"{PlayerCommands.NotFound} formId: {npc.Name} não tem a forma '{formId}'";
        if (!Knows(carrier, found.Form)) return $"{PlayerCommands.Conflict} formId: {npc.Name} ainda não aprendeu a forma '{formId}'";
        if (carrier.Runtime?.FormId == formId) return $"{PlayerCommands.Conflict} formId: a forma '{formId}' já está ativa";
        if (!carrier.IsManifested) return $"{PlayerCommands.Conflict} formId: o poder não está manifestado";
        long wait = PowerCasts.ReadyInMs(world, carrier, TimerKey(formId));
        if (wait > 0) return string.Create(CultureInfo.InvariantCulture, $"{PlayerCommands.Conflict} formId: a forma ainda se recupera (faltam {wait} ms)");
        if (PowerEmissions.WeaknessOf(world, npc, carrier, found.Power.Id) is { } type) return $"{PlayerCommands.Conflict} formId: '{type}' enfraquece {npc.Name}";
        if (PowerWeakness.HoldsForm(carrier)) return HeldRefusal(npc);
        if (LossOf(world, ctx, npc, PowerWeakness.Live(world, npc, carrier), found) is { } loss) return $"{PlayerCommands.Conflict} formId: {npc.Name} não sustenta a forma agora ({loss})";
        if (found.Form.DrainPerSecond > 0 && PowerEnergy.NowMilli(world, carrier) <= 0) return $"{PlayerCommands.Conflict} formId: sem energia";
        return ExtraordinaryInvocationEngine.CostRefusal(world, ctx, npc, found.Power.Id, found.Form.Costs) is { } cost
            ? $"{PlayerCommands.Conflict} {cost}" : null;
    }

    internal static string HeldRefusal(Npc npc) => $"{PlayerCommands.Conflict} formId: o que enfraquece {npc.Name} não deixa trocar de forma";

    /// <summary>#1155: posto na forma pelo que o enfraquece: sem pagar nem ter aprendido, até o efeito acabar.</summary>
    internal static void Force(WorldState world, TickContext ctx, Npc npc, string formId)
    {
        if (Find(world, world.CarrierOf(npc.Id)!, formId) is not { } found || world.CarrierOf(npc.Id)!.Runtime?.FormId == formId) return;
        if (world.CarrierOf(npc.Id)!.Runtime?.FormId is not null) Leave(world, ctx, npc, "fraqueza");
        Assume(world, ctx, npc, found, null);
    }

    /// <summary>Assume a forma: paga, sai da anterior (que entra em recarga) e marca o fim.</summary>
    internal static Result<Unit> Switch(WorldState world, TickContext ctx, Npc npc, string formId)
    {
        if (Refusal(world, ctx, npc, formId) is { } refused) return Result<Unit>.Fail(refused);
        var (power, form) = Find(world, world.CarrierOf(npc.Id)!, formId)!.Value;
        // paga na mesma conta em que foi conferido, antes de sair da forma de agora: se não couber, nada mudou
        var paid = ExtraordinaryInvocationEngine.PayCosts(world, ctx, npc, power.Id, form.Costs);
        if (!paid.IsSuccess) return Result<Unit>.Fail($"{PlayerCommands.Conflict} {paid.Error}");
        if (!npc.IsAlive) return Result<Unit>.Ok(Unit.Value); // #1158: o preço o matou antes da troca
        PowerEmissions.Refresh(world, ctx, npc);
        long? had = world.CarrierOf(npc.Id)!.Runtime is { EnergyMilli: not null, FormId: not null } ? PowerEnergy.NowMilli(world, world.CarrierOf(npc.Id)!) : null;
        if (world.CarrierOf(npc.Id)!.Runtime?.FormId is not null) Leave(world, ctx, npc, "troca");
        Assume(world, ctx, npc, (power, form), had);
        if (form.Persona is not null) DoubleLife.Seen(world, ctx, npc, changing: true); // #1369: quem viu a troca sabe quem é
        PowerWitness.Shown(world, ctx, npc, power);
        PowerArtifacts.Wear(world, ctx, npc);
        PlayerStance.Stay(world, npc); // #958
        return Result<Unit>.Ok(Unit.Value);
    }

    /// <summary>O corpo entra na forma agora, com a energia que <paramref name="had"/> (nulo = a que sobrou no corpo de base).</summary>
    private static void Assume(WorldState world, TickContext ctx, Npc npc, (PowerDescriptor Power, PowerFormDescriptor Form) found, long? had)
    {
        string formId = found.Form.Id;
        var carrier = world.CarrierOf(npc.Id)!;
        var settled = PowerEnergy.Settled(world, carrier);
        long now = world.CurrentDate.TotalMilliseconds;
        Wear(world, npc, carrier with
        {
            // de forma a forma o teto é o da nova, não o do corpo de base por onde passou
            Runtime = settled with { FormId = formId, FormSinceMs = now, FormUntilMs = 0, ChargeFromMs = null, EnergyMilli = had ?? settled.EnergyMilli },
        });
        Refresh(world, npc);
        Reschedule(world, ctx, npc);
        ctx.LogEvent(WorldEventKind.PowerFormChanged, $"{npc.Id.Value}|{found.Power.Id}|{formId}|assumiu", PowerRealtimeSystem.SystemName);
    }

    /// <summary>Grava a troca. A reserva cresce ou encolhe com a forma, mas a energia é a que havia: trocar não cria nenhuma, e o que não cabe na
    /// reserva menor se perde.</summary>
    private static void Wear(WorldState world, Npc npc, ExtraordinaryCarrierState carrier)
    {
        if (carrier.Runtime is { EnergyMilli: { } had } runtime)
            carrier = carrier with { Runtime = runtime with { EnergyMilli = Math.Min(had, PowerEnergy.MaxMilli(world, carrier)) } };
        PowerEnergy.Commit(world, npc, carrier);
    }

    /// <summary>Sai da forma ativa (por querer ou não): ela entra em recarga.</summary>
    internal static void Leave(WorldState world, TickContext ctx, Npc npc, string reason)
    {
        if (world.CarrierOf(npc.Id) is not { Runtime.FormId: { } formId } carrier) return;
        var found = Find(world, carrier, formId);
        long now = world.CurrentDate.TotalMilliseconds;
        if (found?.Form.Persona is not null) DoubleLife.Seen(world, ctx, npc, changing: true); // #1369
        carrier = world.CarrierOf(npc.Id)!;
        var runtime = PowerEnergy.Settled(world, carrier) with { FormId = null, FormSinceMs = 0, FormUntilMs = 0 };
        runtime = PowerCasts.WithTimer(runtime, TimerKey(formId), now + (found?.Form.CooldownMs ?? 0), now);
        Wear(world, npc, carrier with { Runtime = runtime });
        Refresh(world, npc);
        ctx.LogEvent(WorldEventKind.PowerFormChanged, $"{npc.Id.Value}|{found?.Power.Id}|{formId}|{reason}", PowerRealtimeSystem.SystemName);
        PowerMobility.CheckHold(world, ctx, npc, hourly: false); // o voo que a forma dava acaba com ela
        HighSpeed.Falter(world, ctx, npc); // #1361: e a corrida
        if (npc.ControllerId is not null) PlayerCommands.WakeNow(world, npc); // #958: o corpo conduzido olha o que esperou enquanto a forma durou
    }

    /// <summary>Remarca o fim da forma: o prazo dela ou quando a energia acaba no saldo de agora, o que vier antes. Evento velho não
    /// confere com o fim gravado e sai sem efeito.</summary>
    internal static void Reschedule(WorldState world, TickContext ctx, Npc npc)
    {
        PowerMobility.Reschedule(world, ctx, npc); // o voo gasta a mesma reserva
        if (world.CarrierOf(npc.Id) is not { Runtime: { FormId: not null } runtime } carrier || PowerEffects.ActiveForm(world, carrier) is not { } form) return;
        bool held = PowerWeakness.HoldsForm(carrier); // sem prazo nem gasto que a acabe
        long now = world.CurrentDate.TotalMilliseconds;
        long until = !held && form.DurationMs > 0 ? runtime.FormSinceMs + form.DurationMs : long.MaxValue;
        if (!held && form.DrainPerSecond > 0 && PowerEnergy.DescriptorOf(world, carrier) is { } energy
            && PowerEnergy.RatePerHour(world, npc, carrier, energy) is < 0 and var rate)
            until = Math.Min(until, now + (long)Math.Ceiling(PowerEnergy.NowMilli(world, carrier) / 1000.0 / -rate * WorldMillis.PerHour));
        if (until == long.MaxValue) until = 0;
        else until = Math.Max(until, now + 1);
        if (until == runtime.FormUntilMs) return;
        world.UpsertExtraordinaryCarrier(carrier with { Runtime = runtime with { FormUntilMs = until } });
        if (until > 0) ctx.ScheduleEventAtMs(until, PowerRealtimeSystem.SystemName, $"form|{npc.Id.Value}|{until}");
    }

    /// <summary>O fim marcado chegou: a forma acaba se o prazo venceu ou a energia zerou; senão (a fonte mudou) remarca.</summary>
    internal static void OnDue(WorldState world, TickContext ctx, Npc npc, long until)
    {
        if (world.CarrierOf(npc.Id) is not { Runtime: { FormId: not null } runtime } carrier || runtime.FormUntilMs != until) return;
        var form = PowerEffects.ActiveForm(world, carrier);
        bool expired = form is null || form.DurationMs > 0 && world.CurrentDate.TotalMilliseconds >= runtime.FormSinceMs + form.DurationMs;
        if (expired || PowerEnergy.NowMilli(world, carrier) <= 0) Leave(world, ctx, npc, expired ? "prazo" : "energia");
        else Reschedule(world, ctx, npc);
    }

    /// <summary>Perde a forma se algo que a derruba vale agora; chamado no ferimento e de hora em hora.</summary>
    internal static void CheckLoss(WorldState world, TickContext ctx, Npc npc)
    {
        if (world.CarrierOf(npc.Id) is not { Runtime.FormId: not null } carrier) return;
        if (Find(world, carrier, carrier.Runtime.FormId) is not { } found) Leave(world, ctx, npc, "poder");
        else if (!PowerWeakness.HoldsForm(carrier) && LossOf(world, ctx, npc, carrier, found) is { } loss) Leave(world, ctx, npc, loss);
    }

    private static string? LossOf(WorldState world, TickContext ctx, Npc npc, ExtraordinaryCarrierState carrier, (PowerDescriptor Power, PowerFormDescriptor Form) found)
    {
        if (!carrier.IsManifested) return "poder";
        for (int i = 0; i < found.Form.Loss.Count; i++) // sem enumerador: corre a cada passo de quem anda perto do que o enfraquece
        {
            var rule = PowerFormTokens.Loss(found.Form.Loss[i]);
            if (!rule.IsSuccess) continue;
            switch (rule.Value.Kind)
            {
                case PowerLossKind.Stat when NpcStatAccessors.TryGet(rule.Value.Key, out var stat) && stat.Read(npc, ctx.CurrentTick) < rule.Value.Level: return stat.Key;
                case PowerLossKind.Weakness when PowerWeakness.CutPm(world, carrier, found.Power.Id) > 0: return "fraqueza";
                case PowerLossKind.Sleep when npc.CurrentAction == ActionType.Sleep: return "sono";
                case PowerLossKind.Emotion when Feels(world, npc, rule.Value.Key, ctx.CurrentTick) >= rule.Value.Level: return "emocao";
            }
        }
        return null;
    }

    /// <summary>A emoção agora, de 0 a 100.</summary>
    internal static double Feels(WorldState world, Npc npc, string emotion, long tick)
    {
        var affect = PsycheMechanic.AffectOf(world, npc, tick);
        return 100 * emotion switch
        {
            "fear" => affect.Fear,
            "anger" => affect.Anger,
            "joy" => affect.Joy,
            "grief" => affect.Grief,
            _ => affect.Shame,
        };
    }

    /// <summary>A aparência gravada (tamanho) acompanha a forma na hora, sem esperar a hora cheia.</summary>
    private static void Refresh(WorldState world, Npc npc) =>
        world.UpsertExtraordinaryCarrier(Systems.ExtraordinaryStateSystem.Resolve(world, npc, world.CarrierOf(npc.Id)!.PowerIds));
}
