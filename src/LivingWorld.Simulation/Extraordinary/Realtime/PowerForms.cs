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
/// são conferidas quando a causa acontece (ferimento) e de hora em hora.</summary>
public static class PowerForms
{
    private const int ContactCells = 1;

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
        if (PowerEmissions.WeaknessOf(world, npc, carrier) is { } type) return $"{PlayerCommands.Conflict} formId: '{type}' enfraquece {npc.Name}";
        if (LossOf(world, ctx, npc, carrier, found.Form) is { } loss) return $"{PlayerCommands.Conflict} formId: {npc.Name} não sustenta a forma agora ({loss})";
        if (found.Form.DrainPerSecond > 0 && PowerEnergy.NowMilli(world, carrier) <= 0) return $"{PlayerCommands.Conflict} formId: sem energia";
        return ExtraordinaryInvocationEngine.CostRefusal(world, ctx, npc, found.Power.Id, found.Form.Costs) is { } cost
            ? $"{PlayerCommands.Conflict} {cost}" : null;
    }

    /// <summary>Assume a forma: paga, sai da anterior (que entra em recarga) e marca o fim.</summary>
    internal static Result<Unit> Switch(WorldState world, TickContext ctx, Npc npc, string formId)
    {
        if (Refusal(world, ctx, npc, formId) is { } refused) return Result<Unit>.Fail(refused);
        var (power, form) = Find(world, world.CarrierOf(npc.Id)!, formId)!.Value;
        // paga na mesma conta em que foi conferido, antes de sair da forma de agora: se não couber, nada mudou
        var paid = ExtraordinaryInvocationEngine.PayCosts(world, ctx, npc, power.Id, form.Costs);
        if (!paid.IsSuccess) return Result<Unit>.Fail($"{PlayerCommands.Conflict} {paid.Error}");
        PowerEmissions.Refresh(world, ctx, npc);
        if (world.CarrierOf(npc.Id)!.Runtime?.FormId is not null) Leave(world, ctx, npc, "troca");
        var carrier = world.CarrierOf(npc.Id)!;
        long now = world.CurrentDate.TotalMilliseconds;
        Wear(world, npc, carrier with
        {
            Runtime = PowerEnergy.Settled(world, carrier) with { FormId = formId, FormSinceMs = now, FormUntilMs = 0, ChargeFromMs = null },
        });
        Refresh(world, npc);
        Reschedule(world, ctx, npc);
        ctx.LogEvent(WorldEventKind.PowerFormChanged, $"{npc.Id.Value}|{power.Id}|{formId}|assumiu", PowerRealtimeSystem.SystemName);
        PowerWitness.Shown(world, ctx, npc, power);
        PowerArtifacts.Wear(world, ctx, npc);
        PlayerStance.Stay(world, npc); // #958
        return Result<Unit>.Ok(Unit.Value);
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
        var runtime = PowerEnergy.Settled(world, carrier) with { FormId = null, FormSinceMs = 0, FormUntilMs = 0 };
        runtime = PowerCasts.WithTimer(runtime, TimerKey(formId), now + (found?.Form.CooldownMs ?? 0), now);
        Wear(world, npc, carrier with { Runtime = runtime });
        Refresh(world, npc);
        ctx.LogEvent(WorldEventKind.PowerFormChanged, $"{npc.Id.Value}|{found?.Power.Id}|{formId}|{reason}", PowerRealtimeSystem.SystemName);
        PowerMobility.CheckHold(world, ctx, npc, hourly: false); // o voo que a forma dava acaba com ela
        if (npc.ControllerId is not null) PlayerCommands.WakeNow(world, npc); // #958: o corpo conduzido olha o que esperou enquanto a forma durou
    }

    /// <summary>Remarca o fim da forma: o prazo dela ou quando a energia acaba no saldo de agora, o que vier antes. Evento velho não
    /// confere com o fim gravado e sai sem efeito.</summary>
    internal static void Reschedule(WorldState world, TickContext ctx, Npc npc)
    {
        PowerMobility.Reschedule(world, ctx, npc); // o voo gasta a mesma reserva
        if (world.CarrierOf(npc.Id) is not { Runtime: { FormId: not null } runtime } carrier || PowerEffects.ActiveForm(world, carrier) is not { } form) return;
        long now = world.CurrentDate.TotalMilliseconds;
        long until = form.DurationMs > 0 ? runtime.FormSinceMs + form.DurationMs : long.MaxValue;
        if (form.DrainPerSecond > 0 && PowerEnergy.DescriptorOf(world, carrier) is { } energy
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
        if (PowerEffects.ActiveForm(world, carrier) is not { } form) Leave(world, ctx, npc, "poder");
        else if (LossOf(world, ctx, npc, carrier, form) is { } loss) Leave(world, ctx, npc, loss);
    }

    private static string? LossOf(WorldState world, TickContext ctx, Npc npc, ExtraordinaryCarrierState carrier, PowerFormDescriptor form)
    {
        if (!carrier.IsManifested) return "poder";
        foreach (string token in form.Loss)
        {
            var rule = PowerFormTokens.Loss(token);
            if (!rule.IsSuccess) continue;
            switch (rule.Value.Kind)
            {
                case PowerLossKind.Stat when NpcStatAccessors.TryGet(rule.Value.Key, out var stat) && stat.Read(npc, ctx.CurrentTick) < rule.Value.Level: return stat.Key;
                case PowerLossKind.Weakness when carrier.Runtime?.WeakenedBy is not null: return "fraqueza";
                case PowerLossKind.Sleep when npc.CurrentAction == ActionType.Sleep: return "sono";
                case PowerLossKind.Emotion when Feels(world, npc, rule.Value.Key, ctx.CurrentTick) >= rule.Value.Level: return "emocao";
            }
        }
        return null;
    }

    private static double Feels(WorldState world, Npc npc, string emotion, long tick)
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

    /// <summary>De hora em hora: aprende cada forma cuja regra vale agora (qualquer uma das regras do dado basta).</summary>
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
        PowerLearnKind.Training => (carrier.Runtime?.MasteryMilli ?? 0) >= rule.Level * 1000,
        PowerLearnKind.Emotion => Feels(world, npc, rule.Key, ctx.CurrentTick) >= rule.Level,
        _ => world.LivingCarriers().Any(other => other.Npc.Id != npc.Id && other.State.Runtime?.FormId == rule.Key && other.Npc.City == npc.City
            && Near(PlayerGround.PoseOf(world, npc), PlayerGround.PoseOf(world, other.Npc))),
    };

    private static bool Near(LivingWorld.Domain.Geography.CellCoord a, LivingWorld.Domain.Geography.CellCoord b) =>
        Math.Abs(a.X - b.X) <= ContactCells && Math.Abs(a.Y - b.Y) <= ContactCells;

    /// <summary>A aparência gravada (tamanho) acompanha a forma na hora, sem esperar a hora cheia.</summary>
    private static void Refresh(WorldState world, Npc npc) =>
        world.UpsertExtraordinaryCarrier(Systems.ExtraordinaryStateSystem.Resolve(world, npc, world.CarrierOf(npc.Id)!.PowerIds));
}
