using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Opportunity;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Engine;

public enum ExtraordinaryInvocationOrigin
{
    Triggered,
    Authored,
}

/// <summary>Pedido já identificado pelo autor causal; resolução incerta pertence ao motor.</summary>
public sealed record ExtraordinaryInvocation(
    long InvocationId,
    NpcId CarrierId,
    string PowerId,
    NpcId TargetId,
    ResolutionResult? Resolution = null,
    CellCoord? TargetCell = null,
    ExtraordinaryInvocationOrigin Origin = ExtraordinaryInvocationOrigin.Authored,
    double? TargetHeightM = null,
    double? AimPitchDeg = null);

public sealed record ExtraordinaryInvocationResult(
    long InvocationId,
    ResolutionResult Resolution,
    int CostsPaid,
    int EffectsApplied);

/// <summary>
/// Aplica descritores somente por adaptadores de sistema conhecidos. Valida toda a operação antes
/// de debitar, cobra custos antes da resolução e nunca interpreta nomes de arquétipo.
/// </summary>
public static class ExtraordinaryInvocationEngine
{
    public static Result<ExtraordinaryInvocationResult> InvokeAuthored(
        WorldState world, TickContext ctx, NpcId carrierId, string powerId, NpcId targetId,
        CellCoord? targetCell = null, ResolutionResult? requestedResolution = null, double? targetHeightM = null, double? aimPitchDeg = null)
    {
        // Compatibilidade de contrato: resultados antigos ainda desserializam, mas não têm
        // autoridade. ResolutionCheck sempre é resolvido pelo motor no stream do portador.
        _ = requestedResolution;
        var result = Invoke(
            world, ctx,
            new ExtraordinaryInvocation(
                world.NextEventId, carrierId, powerId, targetId, null, targetCell,
                ExtraordinaryInvocationOrigin.Authored, targetHeightM, aimPitchDeg));
        // Rejeição de validação é zero-state. Uma resolução declarada como falha já pagou seus
        // custos e, portanto, é uma tentativa causal real que precisa reservar o id.
        if (result.IsSuccess || result.Error?.StartsWith("resolution:", StringComparison.Ordinal) == true)
            world.NextEventIdAndAdvance();
        return result;
    }

    internal static readonly string HealthCost = CarrierCostMechanic.KeyPrefix + NpcStatAccessors.Health.Key + ":";

    public static Result<ExtraordinaryInvocationResult> Invoke(
        WorldState world, TickContext ctx, ExtraordinaryInvocation invocation,
        IExtraordinaryMechanicRegistry? registry = null,
        long? causeEventId = null)
    {
        const string source = "ExtraordinaryInvocationEngine";
        string prefix = Prefix(invocation);
        var attemptId = ctx.LogEvent(
            WorldEventKind.ExtraordinaryUseAttempted, $"{prefix}attempt", source, causeEventId);

        var prepared = Prepare(world, ctx, invocation, registry ?? ExtraordinaryMechanicRegistry.Default, attemptId);
        if (!prepared.IsSuccess)
            return Fail(ctx, prefix, prepared.Error!, attemptId);

        var plan = prepared.Value!;
        long priorId = attemptId;
        var toll = world.FindNpc(invocation.CarrierId) is { } body && PowerEffects.Find(world, invocation.PowerId) is { Toll: not null } tolled ? (Body: body, Power: tolled) : default; // #1158
        int health = toll.Body?.Health ?? 0;
        bool real = PowerMastery.IsReal(world, invocation.CarrierId, invocation.PowerId, invocation.TargetId); // #1444: antes de o efeito mudar a cena
        foreach (var cost in plan.Costs)
        {
            if (plan.Slipped && cost.Token.StartsWith(HealthCost, StringComparison.Ordinal)) continue; // #1444: escapar cansa e gasta, nunca tira saúde
            cost.Apply(ResolutionResult.Success);
            priorId = ctx.LogEvent(
                WorldEventKind.ExtraordinaryCostPaid, $"{prefix}{cost.Token}", source, priorId);
        }

        bool bled = toll.Body?.Health < health;
        if (plan.Resolution is ResolutionResult.Failure or ResolutionResult.CriticalFailure)
        {
            if (!plan.Slipped) ApplyFailureModes(ctx, prefix, plan.FailureModes, attemptId); // #1444: escapar assusta, não fere
            if (toll.Body is not null && plan.Slipped) PowerToll.Tire(world, invocation.CarrierId, toll.Power); // só o cansaço: sem ferida, sem idade, sem saúde a cobrir o que faltou
            else if (toll.Body is not null) PowerToll.Charge(world, ctx, toll.Body, toll.Power, plan.Missing, bled, prefix, attemptId);
            if (plan.Slipped) PowerMastery.Slipped(world, ctx, invocation.CarrierId, invocation.PowerId, attemptId);
            return Fail(ctx, prefix, plan.Slipped ? PowerMastery.SlipReason : $"resolution:{plan.Resolution}", attemptId);
        }

        foreach (var effect in plan.Effects)
        {
            effect.Apply(plan.Resolution);
            priorId = ctx.LogEvent(
                WorldEventKind.ExtraordinaryEffectApplied, $"{prefix}{effect.Token}", source, priorId);
        }
        PowerUseCounter.RecordSuccessfulUse(world, invocation.CarrierId);
        if (world.Multiverse is { } multiverse && (multiverse.Requests.Count > 0 || multiverse.Ongoing is not null) && plan.Costs.Count > 0) // #690: o hospedeiro pode recusar a travessia: o que ela custou vai com o pedido
            world.TouchMultiverse().Charged(invocation.CarrierId, invocation.PowerId, [.. plan.Costs.Select(c => c.Token)]);
        if (PowerEffects.Find(world, invocation.PowerId) is { } used
            && PowerCasts.Record(world, used, invocation.CarrierId, invocation.TargetId, invocation.TargetCell, attemptId,
                PowerShots.Expected(world, used, invocation.CarrierId, invocation.TargetId, invocation.TargetCell, invocation.AimPitchDeg),
                paid: plan.Costs.Any(cost => EnergyCostMechanic.Spend.TryParse(cost.Token, out var spent) && spent.Amount > 0), real))
            PowerMastery.Lived(world, ctx, invocation.CarrierId, invocation.PowerId, real ? PowerMarks.Real : PowerMarks.Train, attemptId);
        if (invocation.Origin == ExtraordinaryInvocationOrigin.Authored && PowerEffects.Find(world, invocation.PowerId) is { Manifestations.Count: > 0 } shown
            && world.FindNpc(invocation.CarrierId) is { IsAlive: true } user) PowerWitness.Shown(world, ctx, user, shown);
        if (plan.Resolution == ResolutionResult.PartialSuccess)
            ApplyFailureModes(ctx, prefix, plan.FailureModes, attemptId);
        if (toll.Body is not null) PowerToll.Charge(world, ctx, toll.Body, toll.Power, plan.Missing, bled, prefix, attemptId);
        if (world.Multiverse?.Ongoing is not null) Passages.Paid(world, invocation.CarrierId, invocation.PowerId); // #1166: o preço de abrir não é agressão

        return Result<ExtraordinaryInvocationResult>.Ok(new ExtraordinaryInvocationResult(
            invocation.InvocationId, plan.Resolution, plan.Costs.Count, plan.Effects.Count));
    }

    /// <summary>#690: devolve a <paramref name="carrier"/> o que um poder cobrou por algo que nem chegou a ser tentado
    /// (<paramref name="costs"/>: as declarações pagas, já na medida cobrada).</summary>
    public static void Refund(WorldState world, TickContext ctx, Npc carrier, IReadOnlyList<string> costs)
    {
        foreach (string cost in costs)
            (ExtraordinaryMechanicRegistry.Default.Resolve(cost) as ExtraordinaryMechanic)?.RefundCost(world, ctx, carrier, cost);
    }

    private static Result<InvocationPlan> Prepare(
        WorldState world, TickContext ctx, ExtraordinaryInvocation invocation,
        IExtraordinaryMechanicRegistry registry, long attemptId)
    {
        if (!world.Extraordinary.Enabled)
            return Result<InvocationPlan>.Fail("Extraordinary.Enabled: false");

        var carrierState = world.CarrierOf(invocation.CarrierId);
        if (carrierState is null || !PowerEffects.Has(world, carrierState, invocation.PowerId))
            return Result<InvocationPlan>.Fail("Carrier.PowerIds: poder não adquirido");

        var descriptor = world.Extraordinary.Descriptors.FirstOrDefault(
            power => string.Equals(power.Id, invocation.PowerId, StringComparison.Ordinal));
        if (descriptor is null)
            return Result<InvocationPlan>.Fail("Extraordinary.Descriptors: poder ausente");
        if (descriptor.ManifestationCondition is not null && !carrierState.IsManifested)
            return Result<InvocationPlan>.Fail("Carrier.ManifestationState: poder não manifestado");
        if (!IsAvailable(descriptor.Mode, invocation.Origin, carrierState.IsManifested))
            return Result<InvocationPlan>.Fail(
                $"Mode: '{descriptor.Mode}' indisponível para origem {invocation.Origin}");

        if (PowerWeakness.Silences(world, carrierState, descriptor.Id))
            return Result<InvocationPlan>.Fail("Carrier.PowerIds: poder calado pelo que enfraquece o portador"); // #1155
        if (PowerSun.CutPm(world, carrierState, descriptor) >= 1000)
            return Result<InvocationPlan>.Fail("Carrier.PowerIds: poder sem efeito com a reserva ou a estrela de agora"); // #1156

        if (descriptor.Cast is not null && PowerCasts.ReadyInMs(world, carrierState, PowerCasts.TimerKey(descriptor.Id)) is > 0 and var wait)
            return Result<InvocationPlan>.Fail(FormattableString.Invariant($"Cast.CooldownMs: o poder ainda se recupera (faltam {wait} ms)"));

        var carrier = world.FindNpc(invocation.CarrierId);
        if (carrier is null || !carrier.IsAlive)
            return Result<InvocationPlan>.Fail("CarrierId: NPC ausente ou morto");

        var effectDeclarations = PowerEffects.Effects(world, carrierState, descriptor, ExtraordinaryPowerStageSystem.EffectiveEffects(
            descriptor, carrier.AgeYears(world.CurrentDate), carrierState.UseCount)); // #1155: o que a fraqueza deixa
        var effectTargets = ResolveEffectTargets(world, invocation.TargetId, descriptor, carrier, effectDeclarations);
        if (!effectTargets.IsSuccess) return Result<InvocationPlan>.Fail(effectTargets.Error!);

        var primaryTarget = world.FindNpc(invocation.TargetId) ?? carrier;
        var mechanicCtx = new ExtraordinaryMechanicContext(
            world, ctx, invocation, carrier, primaryTarget, ExtraordinaryMechanicKind.Effect);
        var effects = PrepareEffectsForTargets(registry, mechanicCtx, effectDeclarations, effectTargets.Value!, AreaTargetResolver.HasSelector(descriptor.Effects));
        if (!effects.IsSuccess) return Result<InvocationPlan>.Fail(effects.Error!);
        var costs = PrepareCosts(registry, mechanicCtx with { Kind = ExtraordinaryMechanicKind.Cost }, descriptor.Costs);
        if (!costs.IsSuccess) return Result<InvocationPlan>.Fail(costs.Error!);
        var failureModes = PrepareFailureModes(descriptor.FailureModes, carrier);
        if (!failureModes.IsSuccess) return Result<InvocationPlan>.Fail(failureModes.Error!);

        var resolution = ResolveDeclaredOutcome(
            world, descriptor, invocation, carrier, primaryTarget, ctx);
        if (!resolution.IsSuccess) return Result<InvocationPlan>.Fail(resolution.Error!);
        bool slipped = invocation.Origin == ExtraordinaryInvocationOrigin.Authored && costs.Value.Missing == 0 && PowerMastery.Slips(world, ctx, carrierState, descriptor, attemptId); // #1444: nunca quando a saúde já paga o que falta
        return Result<InvocationPlan>.Ok(new InvocationPlan(
            costs.Value.Paid, effects.Value!, failureModes.Value!, slipped ? ResolutionResult.Failure : resolution.Value, costs.Value.Missing, slipped));
    }

    /// <summary>Quem o uso alcança. O efeito que fere de perto só vale ao alcance do braço e à vista (ADR-0073): com alvo, a recusa sai antes de
    /// cobrar; em área, quem está atrás de parede fica de fora.</summary>
    internal static Result<IReadOnlyList<Npc>> ResolveEffectTargets(
        WorldState world, NpcId targetId, PowerDescriptor descriptor, Npc carrier, IReadOnlyList<string> effects)
    {
        bool contact = false;
        for (int i = 0; i < effects.Count && !contact; i++) contact = PowerCombat.Touches(effects[i]);
        if (AreaTargetResolver.HasSelector(descriptor.Effects))
        {
            var ids = AreaTargetResolver.Resolve(world, carrier, descriptor.Effects);
            if (!ids.IsSuccess) return Result<IReadOnlyList<Npc>>.Fail(ids.Error!);
            var npcs = ids.Value!
                .Select(world.FindNpc)
                .Where(npc => npc is { IsAlive: true })
                .Cast<Npc>()
                .Where(npc => !contact || npc.Id == carrier.Id || PowerShots.InSight(world, carrier, npc))
                .ToList();
            return Result<IReadOnlyList<Npc>>.Ok(npcs);
        }

        var target = world.FindNpc(targetId);
        // #217: só o poder que declara trazer de volta alcança quem morreu (nunca quem emigrou nem quem está fora do mundo)
        bool reached = target is { DeathDate: not null, Emigrated: false } && SoulMechanic.ReachesDead(descriptor.Effects);
        if (target is null || (!target.IsAlive && !target.IsGhost && !reached))
            return Result<IReadOnlyList<Npc>>.Fail("TargetId: NPC ausente ou morto");
        if (contact && PowerCombat.ReachRefusal(world, carrier, target) is { } far) return Result<IReadOnlyList<Npc>>.Fail(far);
        return Result<IReadOnlyList<Npc>>.Ok([target]);
    }

    /// <summary>Em área (<paramref name="around"/>), o que é de cada um se repete em cada pessoa alcançada; o que sai uma vez por uso (<see cref="IExtraordinaryMechanic.OncePerUse"/>)
    /// vai só para onde o uso mira (#1440: antes, uma explosão com cura em volta explodia uma vez por pessoa, pagando uma).</summary>
    private static Result<IReadOnlyList<PreparedMutation>> PrepareEffectsForTargets(
        IExtraordinaryMechanicRegistry registry,
        ExtraordinaryMechanicContext ctx,
        IReadOnlyList<string> declarations,
        IReadOnlyList<Npc> targets,
        bool around)
    {
        var result = new List<PreparedMutation>();
        if (around && declarations.Any(Once))
        {
            var aimed = PrepareEffects(registry, ctx with { Target = ctx.Target.IsAlive ? ctx.Target : ctx.Carrier }, [.. declarations.Where(Once)]);
            if (!aimed.IsSuccess) return aimed;
            result.AddRange(aimed.Value!);
            declarations = [.. declarations.Where(d => !Once(d))];
        }
        foreach (var target in targets)
        {
            var perTarget = PrepareEffects(registry, ctx with { Target = target }, declarations);
            if (!perTarget.IsSuccess)
                return perTarget;
            result.AddRange(perTarget.Value!);
        }
        return Result<IReadOnlyList<PreparedMutation>>.Ok(result);

        bool Once(string declaration) => registry.Resolve(declaration)?.OncePerUse == true;
    }

    private static Result<IReadOnlyList<PreparedMutation>> PrepareEffects(
        IExtraordinaryMechanicRegistry registry,
        ExtraordinaryMechanicContext ctx,
        IReadOnlyList<string> declarations)
    {
        var result = new List<PreparedMutation>();
        foreach (var declaration in declarations)
        {
            var mechanic = registry.Resolve(declaration);
            if (mechanic is null)
            {
                var parsed = ExtraordinaryMechanicSupport.ParseAmount(declaration, "Effects", allowSigned: true);
                if (!parsed.IsSuccess)
                    return Result<IReadOnlyList<PreparedMutation>>.Fail(parsed.Error!);
                return Result<IReadOnlyList<PreparedMutation>>.Fail(
                    $"Effects: alvo não suportado '{parsed.Value.Key}'");
            }

            var prepared = PrepareMagnitudeMutation(
                ctx, registry, mechanic, declaration, ctx.Target, isCost: false);
            if (!prepared.IsSuccess)
                return Result<IReadOnlyList<PreparedMutation>>.Fail(prepared.Error!);
            if (prepared.Value is { } mutation)
                result.Add(mutation);
        }
        return Result<IReadOnlyList<PreparedMutation>>.Ok(result);
    }

    private static Result<PreparedMutation?> PrepareMagnitudeMutation(
        ExtraordinaryMechanicContext ctx,
        IExtraordinaryMechanicRegistry registry,
        IExtraordinaryMechanic mechanic,
        string declaration,
        Npc vulnerabilitySubject,
        bool isCost)
    {
        var scaled = ScaleTypedMagnitude(ctx, registry, declaration, vulnerabilitySubject, isCost);
        if (!scaled.IsSuccess)
            return Result<PreparedMutation?>.Fail(scaled.Error!);
        bool typed = scaled.Value.Declaration != declaration && ExtraordinaryMechanicSupport.TrySplitTypedMagnitude(declaration, out _, out _);
        if (!typed) return mechanic.PrepareEffect(ctx, scaled.Value.Declaration);
        ExtraordinaryMechanicSupport.TrySplitTypedMagnitude(declaration, out _, out string type);
        return mechanic.PrepareEffect(ctx with { DamageType = type }, scaled.Value.Declaration);
    }

    private static Result<(string Declaration, string Key, int Amount)> ScaleTypedMagnitude(
        ExtraordinaryMechanicContext ctx,
        IExtraordinaryMechanicRegistry registry,
        string declaration,
        Npc vulnerabilitySubject,
        bool isCost)
    {
        string field = isCost ? "Costs" : "Effects";
        var parsed = ExtraordinaryMechanicSupport.ParseAmount(declaration, field, allowSigned: !isCost);
        if (!parsed.IsSuccess)
        {
            if (isCost)
                return Result<(string, string, int)>.Fail(parsed.Error!);
            return Result<(string, string, int)>.Ok((declaration, declaration, 0));
        }

        if (!ExtraordinaryMechanicSupport.TrySplitTypedMagnitude(declaration, out string stripped, out string type))
            return Result<(string, string, int)>.Ok((declaration, parsed.Value.Key, parsed.Value.Amount));

        var strippedParsed = ExtraordinaryMechanicSupport.ParseAmount(stripped, field, allowSigned: !isCost);
        if (!strippedParsed.IsSuccess)
            return Result<(string, string, int)>.Ok((declaration, parsed.Value.Key, parsed.Value.Amount));

        bool accepted = isCost
            ? registry.Resolve(strippedParsed.Value.Key)?.CostAvailable(ctx, strippedParsed.Value.Key).IsSuccess == true
            : registry.Resolve(stripped)?.PrepareEffect(ctx, stripped).IsSuccess == true;
        if (!accepted)
            return Result<(string, string, int)>.Ok((declaration, parsed.Value.Key, parsed.Value.Amount));

        int factor = ResolveVulnerabilityFactor(ctx.World, vulnerabilitySubject, type, ctx.Invocation.PowerId);
        int amount = ExtraordinaryMechanicSupport.ApplyVulnerabilityFactor(strippedParsed.Value.Amount, factor);
        string scaledDeclaration = $"{strippedParsed.Value.Key}:{amount}";
        return Result<(string, string, int)>.Ok((scaledDeclaration, strippedParsed.Value.Key, amount));
    }

    internal static int ResolveVulnerabilityFactor(WorldState world, Npc subject, string type, string? powerId = null)
    {
        var carrier = world.CarrierOf(subject.Id);
        if (carrier is null)
            return 1;
        if (world.Extraordinary.Origins?.Weaknesses is not null) return PowerWeakness.DamageFactor(world, subject, carrier, type, powerId);
        var tags = PowerEffects.Powers(world, carrier).SelectMany(power => power.IntrinsicVulnerabilities);
        return ExtraordinaryMechanicSupport.VulnerabilityFactor(tags, type);
    }

    /// <summary>Por que o portador não paga estes custos agora (o campo e o motivo), ou nulo. Só lê (ADR-0073: troca de forma).</summary>
    internal static string? CostRefusal(WorldState world, TickContext ctx, Npc carrier, string powerId, IReadOnlyList<string> costs) =>
        costs.Count == 0 ? null : PrepareCosts(ExtraordinaryMechanicRegistry.Default, CostContext(world, ctx, carrier, powerId, 0), costs).Error;

    /// <summary>Paga os custos fora de uma invocação, com o mesmo registro; o que não couber é o erro, sem pagar nada.</summary>
    /// <param name="use">É um uso do poder: cansa e pode ferir (#1158). Falso = mais uma parte de um uso que já fez isso (a etapa de uma travessia).</param>
    /// <param name="eased">O desconto do domínio (#1444) já está nestes custos.</param>
    /// <returns>O que foi cobrado, na medida cobrada.</returns>
    internal static Result<IReadOnlyList<string>> PayCosts(WorldState world, TickContext ctx, Npc carrier, string powerId, IReadOnlyList<string> costs, bool use = true, bool eased = false)
    {
        var power = PowerEffects.Find(world, powerId);
        if (costs.Count == 0 && (power?.Toll is null || !use)) return Result<IReadOnlyList<string>>.Ok([]);
        var context = CostContext(world, ctx, carrier, powerId, world.NextEventId);
        var prepared = PrepareCosts(ExtraordinaryMechanicRegistry.Default, context, costs, eased);
        if (!prepared.IsSuccess) return Result<IReadOnlyList<string>>.Fail(prepared.Error!);
        world.NextEventIdAndAdvance(); // só quem paga gasta o número
        int health = carrier.Health;
        foreach (var cost in prepared.Value.Paid)
        {
            cost.Apply(ResolutionResult.Success);
            ctx.LogEvent(WorldEventKind.ExtraordinaryCostPaid, Prefix(context.Invocation) + cost.Token, "ExtraordinaryInvocationEngine");
        }
        bool bled = carrier.Health < health;
        if (use) PowerToll.Charge(world, ctx, carrier, power, prepared.Value.Missing, bled, Prefix(context.Invocation), context.Invocation.InvocationId); // #1158
        else PowerToll.Cover(world, ctx, carrier, power, prepared.Value.Missing, bled, Prefix(context.Invocation));
        return Result<IReadOnlyList<string>>.Ok([.. prepared.Value.Paid.Select(c => c.Token)]);
    }

    /// <summary>#1158: os custos com o esforço de agora, a saúde que cobriria o que falta (0 se não dá para pagar) e a que o próprio custo pede. Só lê.</summary>
    internal static (IReadOnlyList<string> Costs, int Missing, int Health) CostsNow(WorldState world, TickContext ctx, Npc carrier, string powerId, IReadOnlyList<string> costs)
    {
        var context = CostContext(world, ctx, carrier, powerId, 0);
        var scaled = ScaleCosts(ExtraordinaryMechanicRegistry.Default, context, costs);
        if (!scaled.IsSuccess) return (costs, 0, 0);
        var prepared = PrepareCosts(ExtraordinaryMechanicRegistry.Default, context, costs);
        return ([.. scaled.Value!.Select(c => c.Declaration)], prepared.IsSuccess ? prepared.Value.Missing : 0, scaled.Value!.Where(c => c.Key == HealthFailureKey).Sum(c => c.Amount));
    }

    /// <summary>#1166: o mesmo que <see cref="CostsNow"/>, para um uso que abre uma passagem: o do poder e o de cada etapa, na ordem em que saem. O cansaço do uso
    /// já pesa da abertura em diante; o descanso até lá não se conta, para o que se lê nunca ser menos do que se cobra. A etapa que não couber não cobra: ela
    /// se interrompe. <c>Own</c> = a saúde que cobre o que falta só do custo do poder.</summary>
    internal static (IReadOnlyList<string> Costs, int Missing, int Health, int Own) PassageCostsNow(
        WorldState world, TickContext ctx, Npc carrier, PowerDescriptor power, PassageRules passage)
    {
        var registry = ExtraordinaryMechanicRegistry.Default;
        var context = CostContext(world, ctx, carrier, power.Id, 0);
        double perMissing = power.Toll?.HealthPerMissing ?? 0, tired = power.Toll is { Tires: true } toll ? toll.StrainPerUse : 0;
        var left = new Dictionary<string, long>(StringComparer.Ordinal);
        var total = new List<(string Key, int Amount)>();
        int missing = 0, own = 0;
        foreach (var (costs, more, covers, first) in new[] { (power.Costs, 0d, true, true), (passage.Prepare.Costs, 0, true, false),
            (passage.Open.Costs, tired, true, false), (passage.Pass.Costs, tired, true, false), (passage.Arrive.Costs, 0, false, false) }) // do outro lado o poder já não cobra do corpo
        {
            if (ScaleCosts(registry, context, costs, more) is not { IsSuccess: true, Value: { } scaled }) continue;
            var after = new Dictionary<string, long>(StringComparer.Ordinal);
            double uncovered = 0;
            bool fits = true;
            foreach (var (_, key, amount) in scaled)
            {
                var mechanic = registry.Resolve(key);
                if (!after.TryGetValue(key, out long has) && !left.TryGetValue(key, out has))
                {
                    if (mechanic?.CostAvailable(context, key) is not { IsSuccess: true, Value: var there }) { fits = false; break; }
                    has = there - (key == HealthFailureKey ? missing : 0);
                }
                if (amount > has && (!covers || perMissing <= 0 || key == HealthFailureKey || mechanic is not (EnergyCostMechanic or CarrierCostMechanic))) { fits = false; break; }
                uncovered += Math.Max(0, amount - has);
                after[key] = Math.Max(0, has - amount);
            }
            if (!fits && !first) continue;
            foreach (var (key, value) in after) left[key] = value;
            int health = PowerToll.Covers(perMissing, uncovered);
            if (left.TryGetValue(HealthFailureKey, out long body)) left[HealthFailureKey] = body - health;
            missing += health;
            if (first) own = health;
            foreach (var (_, key, amount) in scaled)
            {
                int same = total.FindIndex(c => c.Key == key);
                if (same < 0) total.Add((key, amount));
                else total[same] = (key, total[same].Amount + amount);
            }
        }
        return ([.. total.Select(c => $"{c.Key}:{c.Amount}")], missing, total.Where(c => c.Key == HealthFailureKey).Sum(c => c.Amount), own);
    }

    private static ExtraordinaryMechanicContext CostContext(WorldState world, TickContext ctx, Npc carrier, string powerId, long id) =>
        new(world, ctx, new ExtraordinaryInvocation(id, carrier.Id, powerId, carrier.Id), carrier, carrier, ExtraordinaryMechanicKind.Cost);

    /// <summary>Os custos como são cobrados agora: a fraqueza ao tipo e o esforço (#1158) já contados.</summary>
    private static Result<List<(string Declaration, string Key, int Amount)>> ScaleCosts(
        IExtraordinaryMechanicRegistry registry, ExtraordinaryMechanicContext ctx, IReadOnlyList<string> declarations, double more = 0, bool eased = false)
    {
        var parsedCosts = new List<(string Declaration, string Key, int Amount)>();
        var power = PowerEffects.Find(ctx.World, ctx.Invocation.PowerId);
        double strain = power?.Toll is not null && ctx.World.CarrierOf(ctx.Carrier.Id) is { } state ? PowerToll.StrainOf(ctx.World, state, power) + more : 0;
        foreach (var declaration in declarations)
        {
            var scaled = ScaleTypedMagnitude(ctx, registry, declaration, ctx.Carrier, isCost: true);
            if (!scaled.IsSuccess)
                return Result<List<(string, string, int)>>.Fail(scaled.Error!);
            var cost = scaled.Value;
            if (strain > 0 && PowerToll.Raised(power!.Toll!, strain, cost.Amount) is var raised && raised != cost.Amount) cost = ($"{cost.Key}:{raised}", cost.Key, raised);
            if (!eased && cost.Key == EnergyCostMechanic.Key && PowerMastery.Cost(ctx.World, ctx.World.CarrierOf(ctx.Carrier.Id), ctx.Invocation.PowerId, cost.Amount) is var now && now != cost.Amount) cost = ($"{cost.Key}:{now}", cost.Key, now); // #1444
            parsedCosts.Add(cost);
        }
        return Result<List<(string, string, int)>>.Ok(parsedCosts);
    }

    /// <summary>O que sai de cada conta e, no poder que deixa passar do limite, a saúde que cobre o que falta (#1158).</summary>
    private static Result<(IReadOnlyList<PreparedMutation> Paid, int Missing)> PrepareCosts(
        IExtraordinaryMechanicRegistry registry,
        ExtraordinaryMechanicContext ctx,
        IReadOnlyList<string> declarations,
        bool eased = false)
    {
        static Result<(IReadOnlyList<PreparedMutation>, int)> Refused(string error) => Result<(IReadOnlyList<PreparedMutation>, int)>.Fail(error);
        var scaled = ScaleCosts(registry, ctx, declarations, eased: eased);
        if (!scaled.IsSuccess) return Refused(scaled.Error!);
        var parsedCosts = scaled.Value!;
        double perMissing = parsedCosts.Count == 0 ? 0 : PowerEffects.Find(ctx.World, ctx.Invocation.PowerId)?.Toll?.HealthPerMissing ?? 0, uncovered = 0;
        foreach (var group in parsedCosts.GroupBy(cost => cost.Key, StringComparer.Ordinal).ToList())
        {
            long required = group.Sum(cost => (long)cost.Amount);
            var mechanic = registry.Resolve(group.Key);
            if (mechanic is null)
                return Refused($"Costs: alvo não suportado '{group.Key}'");
            var available = mechanic.CostAvailable(ctx, group.Key);
            if (!available.IsSuccess)
                return Refused(available.Error!);
            if (required <= available.Value) continue;
            if (perMissing <= 0 || group.Key == HealthFailureKey || mechanic is not (EnergyCostMechanic or CarrierCostMechanic))
                return Refused($"Costs[{group.Key}]: insuficiente");
            uncovered += required - available.Value;
            PayWhatThereIs(parsedCosts, group.Key, available.Value);
        }

        var result = new List<PreparedMutation>();
        foreach (var (declaration, key, amount) in parsedCosts)
        {
            if (amount == 0) continue; // #1158: a conta já estava vazia, a saúde cobre tudo
            var mechanic = registry.Resolve(key)!;
            var prepared = mechanic.PrepareCost(ctx, declaration, amount);
            if (!prepared.IsSuccess)
                return Refused(prepared.Error!);
            result.Add(prepared.Value!);
        }
        return Result<(IReadOnlyList<PreparedMutation>, int)>.Ok((result, PowerToll.Covers(perMissing, uncovered)));
    }

    /// <summary>#1158: destes custos sai só o que há.</summary>
    private static void PayWhatThereIs(List<(string Declaration, string Key, int Amount)> costs, string key, long left)
    {
        for (int i = 0; i < costs.Count; i++)
        {
            if (costs[i].Key != key) continue;
            int paid = (int)Math.Min(left, costs[i].Amount);
            costs[i] = ($"{key}:{paid}", key, paid);
            left -= paid;
        }
    }

    private static readonly string HealthFailureKey = CarrierCostMechanic.KeyPrefix + NpcStatAccessors.Health.Key;
    private static readonly string HealthFailurePrefix = HealthFailureKey + ":";

    private static Result<IReadOnlyList<PreparedFailureMode>> PrepareFailureModes(
        IReadOnlyList<string> declarations, Npc carrier)
    {
        var result = new List<PreparedFailureMode>();
        foreach (var declaration in declarations)
        {
            if (declaration.StartsWith(HealthFailurePrefix, StringComparison.Ordinal))
            {
                var parsed = ExtraordinaryMechanicSupport.ParseAmount(declaration, "FailureModes", allowSigned: false);
                if (!parsed.IsSuccess || parsed.Value.Key != HealthFailureKey)
                    return Result<IReadOnlyList<PreparedFailureMode>>.Fail(
                        parsed.Error ?? $"FailureModes: {HealthFailureKey} inválido");
                int amount = parsed.Value.Amount;
                result.Add(new PreparedFailureMode(
                    declaration, () => carrier.SetHealth(Math.Max(0, carrier.Health - amount))));
                continue;
            }
            result.Add(new PreparedFailureMode(declaration, () => { }));
        }
        return Result<IReadOnlyList<PreparedFailureMode>>.Ok(result);
    }

    private static Result<ResolutionResult> ResolveDeclaredOutcome(
        WorldState world, PowerDescriptor descriptor, ExtraordinaryInvocation invocation,
        Npc carrier, Npc target, TickContext ctx)
    {
        if (Study.SpellCasting.Misses(world, ctx, carrier, descriptor.Id, invocation.InvocationId)) // #1371: quem treinou pouco erra o feitiço
            return Result<ResolutionResult>.Ok(ResolutionResult.Failure);
        if (descriptor.Reliability == "Guaranteed")
            return Result<ResolutionResult>.Ok(ResolutionResult.Success);
        if (descriptor.Reliability == "ResolutionCheck" && invocation.Resolution is { } resolution)
            return Result<ResolutionResult>.Ok(resolution);
        if (descriptor.Reliability != "ResolutionCheck")
            return Result<ResolutionResult>.Fail($"Reliability: valor inválido '{descriptor.Reliability}'");

        int largestMagnitude = descriptor.Effects
            .Select(effect => ExtraordinaryMechanicSupport.ParseAmount(effect, "Effects", allowSigned: true))
            .Where(parsed => parsed.IsSuccess)
            .Select(parsed => Math.Abs(parsed.Value.Amount))
            .DefaultIfEmpty(1)
            .Max();
        int difficulty = 10 + (int)Math.Ceiling(largestMagnitude / 10d)
            + Math.Clamp((100 - target.Health) / 20, 0, 5);
        int capacity = LuckMechanic.AdjustCapacity(
            world, carrier, ctx.CurrentTick,
            (int)Math.Clamp(
                Math.Round((carrier.Vitality / 10d + carrier.RateGene.Value * 5d)
                    * LivingWorld.Simulation.Extraordinary.Inheritance.PowerGeneticsMechanic.Intensity(world, carrier, descriptor.Id)), 0, 20));
        capacity = Math.Max(0, capacity + LuckMechanic.ManifestedCapacityBonus(world, target));
        string stream = $"extraordinary-resolution-{carrier.Id.Value}-{descriptor.Id}-{invocation.InvocationId}";
        return Result<ResolutionResult>.Ok(Resolver.Resolve(
            difficulty, capacity, VarianceProfile.Dramatico("extraordinary"), ctx.Rng(stream)));
    }

    /// <summary>Disponibilidade por Mode × origem × manifestação — compartilhado com
    /// <see cref="PowerOpportunityProvider"/>.</summary>
    internal static bool IsAvailable(
        string mode, ExtraordinaryInvocationOrigin origin, bool isManifested) => mode switch
        {
            "Active" => origin == ExtraordinaryInvocationOrigin.Authored,
            "Passive" => origin == ExtraordinaryInvocationOrigin.Triggered,
            "Triggered" => origin == ExtraordinaryInvocationOrigin.Triggered,
            "Conditional" => origin == ExtraordinaryInvocationOrigin.Authored && isManifested,
            _ => false,
        };

    private static void ApplyFailureModes(
        TickContext ctx, string prefix, IReadOnlyList<PreparedFailureMode> failureModes, long causeEventId)
    {
        foreach (var failureMode in failureModes)
        {
            failureMode.Apply();
            ctx.LogEvent(
                WorldEventKind.ExtraordinaryFailureApplied, $"{prefix}{failureMode.Token}",
                "ExtraordinaryInvocationEngine", causeEventId);
        }
    }

    private static Result<ExtraordinaryInvocationResult> Fail(
        TickContext ctx, string prefix, string error, long causeEventId)
    {
        ctx.LogEvent(
            WorldEventKind.ExtraordinaryUseFailed, $"{prefix}{error}",
            "ExtraordinaryInvocationEngine", causeEventId);
        return Result<ExtraordinaryInvocationResult>.Fail(error);
    }

    private static string Prefix(ExtraordinaryInvocation invocation) =>
        $"{invocation.CarrierId.Value}|{invocation.InvocationId}|{invocation.PowerId}|{invocation.TargetId.Value}|";

    private sealed record PreparedFailureMode(string Token, Action Apply);
    private sealed record InvocationPlan(
        IReadOnlyList<PreparedMutation> Costs,
        IReadOnlyList<PreparedMutation> Effects,
        IReadOnlyList<PreparedFailureMode> FailureModes,
        ResolutionResult Resolution,
        int Missing,
        bool Slipped);
}
