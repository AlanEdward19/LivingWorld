using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Catalog;
using LivingWorld.Simulation.Extraordinary.Culture;
using LivingWorld.Simulation.Extraordinary.Inheritance;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Systems;

/// <summary>
/// Ponto único de aquisição e manifestação extraordinária. Regras são dados de cenário;
/// condições leem apenas relógio e estado canônico do portador.
/// </summary>
[LivingCapability("EXTRAORDINARY", Events = [WorldEventKind.ExtraordinaryUseAttempted, WorldEventKind.ExtraordinaryCostPaid, WorldEventKind.ExtraordinaryEffectApplied, WorldEventKind.ExtraordinaryUseFailed, WorldEventKind.ExtraordinaryFailureApplied, WorldEventKind.ExtraordinaryAcquired, WorldEventKind.ExtraordinaryAcquisitionFailed, WorldEventKind.ExtraordinaryManifested, WorldEventKind.ExtraordinaryDormant, WorldEventKind.ExtraordinaryCulturalReaction, WorldEventKind.ExtraordinaryConstructCreated, WorldEventKind.ExtraordinaryConstructDamaged, WorldEventKind.ExtraordinaryConstructRemoved, WorldEventKind.ExtraordinaryRevoked, WorldEventKind.CombatResolved, WorldEventKind.CombatEncounterStarted, WorldEventKind.CombatRound, WorldEventKind.PossessionResisted, WorldEventKind.NpcInstantiated, WorldEventKind.IdentityChanged, WorldEventKind.PowerInherited, WorldEventKind.PowerInvoked], Consumers = ["inspector.npc.extraordinary", "map.extraordinary.construct"])]
public sealed class ExtraordinaryStateSystem : ISimulationSystem
{
    public const string SystemName = "ExtraordinaryState";
    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Hourly;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (world.ExtraordinaryConstructs.Count > 0) ExpireConstructs(world, ctx);
        ControlMechanic.ApplyPossessionResistance(world, ctx);

        foreach (var (carrier, npc) in world.LivingCarriers()) // AD-156: só vivos, ordem de id
        {
            if (!npc.IsAlive || Settled(world, npc, carrier)) continue;
            var resolved = Resolve(world, npc, carrier.PowerIds);
            if (carrier.IsManifested && !resolved.IsManifested)
            {
                if (carrier.PreAlterationTraits is { Count: > 0 } traits)
                    MindMechanic.RevertPreAlterationTraits(world, ctx, npc, traits);
                ControlMechanic.RevertIfCeased(world, ctx, npc, carrier);
                AppearanceMechanic.RevertIfCeased(world, ctx, npc, carrier);
                resolved = Resolve(world, npc, carrier.PowerIds) with { PreAlterationTraits = null };
            }
            if (resolved.IsManifested != carrier.IsManifested)
            {
                ctx.LogEvent(
                    resolved.IsManifested ? WorldEventKind.ExtraordinaryManifested : WorldEventKind.ExtraordinaryDormant,
                    $"{carrier.CarrierId.Value}|{string.Join(',', resolved.PowerIds)}|condition", sourceSystem: SystemName);
                if (resolved.IsManifested)
                    LogCulturalResponses(world, ctx, npc, resolved.PowerIds);
            }
            world.UpsertExtraordinaryCarrier(resolved);
        }
    }

    private static void ExpireConstructs(WorldState world, TickContext ctx)
    {
        foreach (var construct in world.ExtraordinaryConstructs
                     .Where(item => item.ExpiresAtTick <= ctx.CurrentTick)
                     .OrderBy(item => item.Id).ToList())
        {
            world.RemoveExtraordinaryConstruct(construct.Id);
            ctx.LogEvent(
                WorldEventKind.ExtraordinaryConstructRemoved,
                $"{construct.CreatorId.Value}|{construct.SourceInvocationId}|{construct.Id}|expired", sourceSystem: SystemName);
        }
    }

    /// <summary>Nada mudou para o portador nesta hora (mesmos poderes agindo, mesma aparência, mesmo ritmo)? É a conta de <see cref="Resolve"/>
    /// sem alocar: o portador parado, que é quase todos em quase toda hora, não é regravado (#765). Na dúvida (estado trocado no meio da
    /// varredura, ids fora de ordem, portal aberto) responde não, e o caminho completo decide.</summary>
    private static bool Settled(WorldState world, Npc npc, ExtraordinaryCarrierState carrier)
    {
        if (carrier.DimensionalPortals is not null) return false;
        if (!ReferenceEquals(world.CarrierOf(npc.Id), carrier) || !InOrder(carrier.PowerIds)
            || carrier.ManifestationState != (carrier.IsManifested ? "manifested" : "dormant")) return false;
        PowerDescriptor? looks = null, need = null;
        double senescence = 1;
        bool any = false;
        var all = world.Extraordinary.Descriptors;
        for (int i = 0; i < all.Count; i++)
        {
            var descriptor = all[i];
            if (!Holds(carrier.PowerIds, descriptor.Id) || !ExtraordinaryManifestationCondition.IsMet(descriptor.ManifestationCondition, world, npc)) continue;
            senescence = any ? Math.Min(senescence, descriptor.SenescenceRateMultiplier) : descriptor.SenescenceRateMultiplier;
            any = true;
            if (descriptor.Appearance is not null && (looks is null || string.CompareOrdinal(descriptor.Id, looks.Id) < 0)) looks = descriptor;
            if (descriptor.NeedSubstitution is not null && (need is null || string.CompareOrdinal(descriptor.Id, need.Id) < 0)) need = descriptor;
        }
        double form = PowerEffects.ActiveForm(world, carrier)?.Scale ?? 1;
        return carrier.IsManifested == any && carrier.SenescenceRateMultiplier == senescence && Equals(carrier.NeedSubstitution, need?.NeedSubstitution)
            && carrier.Appearance is { } shown && shown.ScaleMultiplier == (looks?.Appearance!.ScaleMultiplier ?? 1) * form
            && shown.SkinTint == (looks?.Appearance!.SkinTint ?? "") && shown.MovementTrail == (looks?.Appearance!.MovementTrail ?? "");
    }

    internal static bool Holds(IReadOnlyList<string> ids, string id)
    {
        for (int i = 0; i < ids.Count; i++)
            if (string.Equals(ids[i], id, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>Os ids já estão na ordem em que <see cref="Resolve"/> os grava?</summary>
    internal static bool InOrder(IReadOnlyList<string> ids)
    {
        for (int i = 1; i < ids.Count; i++)
            if (string.CompareOrdinal(ids[i - 1], ids[i]) > 0) return false;
        return true;
    }

    public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt)
    {
        if (string.IsNullOrWhiteSpace(evt.Payload)) return;
        var parts = evt.Payload.Split('|', StringSplitOptions.TrimEntries);
        // AD-156: início agendado de poder herdado ("onset|npc|poder")
        if (parts.Length == 3 && parts[0] == PowerGeneticsMechanic.OnsetPrefix && long.TryParse(parts[1], out long heir))
        {
            if (world.FindNpc(new NpcId(heir)) is { IsAlive: true } npc && PowerGenome.Find(world, parts[2]) is { } locus
                && PowerGeneticsMechanic.Expresses(world, npc, locus))
            {
                // AD-162: a puberdade atrasou pela fome; o poder espera por ela, revisto a cada mês
                if (PowerGeneticsMechanic.AwaitsPuberty(world, npc, locus, ctx.CurrentTick))
                    ctx.ScheduleEvent(ctx.CurrentTick + world.Calendar.HoursPerMonth, SystemName, evt.Payload);
                else AcquireGenetic(world, ctx, npc, parts[2], causeEventId: null);
            }
            return;
        }
        if (parts.Length != 4 || parts[0] != "acquire" || !long.TryParse(parts[1], out long npcValue))
            return;

        var npcId = new NpcId(npcValue);
        string powerId = parts[2];
        string trigger = parts[3];
        var target = world.FindNpc(npcId);
        var descriptor = world.Extraordinary.Descriptors.FirstOrDefault(
            candidate => string.Equals(candidate.Id, powerId, StringComparison.Ordinal));
        var acquisitionRule = descriptor?.AcquisitionRules.FirstOrDefault(
            rule => MatchesTrigger(rule, trigger));
        if (target is null || !target.IsAlive || descriptor is null || acquisitionRule is null
            || !PassesGenotypeGate(world, target, powerId)
            || !PassesAcquisitionRate(acquisitionRule, target, powerId, evt.Id, ctx))
        {
            ctx.LogEvent(WorldEventKind.ExtraordinaryAcquisitionFailed, $"{npcValue}|{powerId}|{trigger}", sourceSystem: SystemName);
            return;
        }

        Acquire(world, ctx, target, powerId, $"event:{trigger}", causeEventId: null);
    }

    /// <summary>Poder herdado que chega à idade de início (AD-156): entra como aquisição de origem genética.</summary>
    internal static void AcquireGenetic(WorldState world, TickContext ctx, Npc npc, string powerId, long? causeEventId) =>
        Acquire(world, ctx, npc, powerId, "genetic:onset", causeEventId);

    /// <summary>Quem já tinha estes poderes quando o mundo começou: é estado, não aquisição, e não entra no registro.</summary>
    internal static void Hold(WorldState world, Npc npc, IReadOnlyList<string> powers, long tick)
    {
        var ids = (world.CarrierOf(npc.Id)?.PowerIds ?? []).Concat(powers).Distinct(StringComparer.Ordinal).ToList();
        world.UpsertExtraordinaryCarrier(Endowed(world, npc, ids));
        PowerGeneticsMechanic.RefreshMetabolism(world, npc, tick);
    }

    internal static void Acquire(WorldState world, TickContext ctx, Npc npc, string powerId, string origin, long? causeEventId, bool seen = true, bool gift = false, bool settled = false)
    {
        var existing = world.CarrierOf(npc.Id);
        if (existing?.PowerIds.Contains(powerId, StringComparer.Ordinal) == true) return;

        var powerIds = (existing?.PowerIds ?? []).Append(powerId)
            .Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToList();
        var resolved = Endowed(world, npc, powerIds);
        if (!settled) resolved = PowerMastery.Discovered(world, resolved, powerId); // #1444: o poder novo ainda não obedece
        if (gift) resolved = resolved with { Gifts = [.. resolved.Gifts ?? [], powerId] };
        world.UpsertExtraordinaryCarrier(resolved);
        PowerGeneticsMechanic.RefreshMetabolism(world, npc, ctx.CurrentTick);
        LogAcquired(world, ctx, npc, resolved, powerId, origin, causeEventId, resolved.IsManifested && existing?.IsManifested != true, seen);
        PowerCompany.Settle(world, ctx, npc, powerId, origin);
    }

    /// <summary>A aquisição entra no registro e, se foi ela que manifestou a pessoa, a cultura responde; <paramref name="seen"/> falso: ninguém
    /// a viu daqui, e quem chamou diz a quem viu.</summary>
    internal static void LogAcquired(WorldState world, TickContext ctx, Npc npc, ExtraordinaryCarrierState resolved, string powerId, string origin, long? causeEventId, bool manifests, bool seen = true)
    {
        long acquiredId = ctx.LogEvent(
            WorldEventKind.ExtraordinaryAcquired, $"{npc.Id.Value}|{powerId}|{origin}",
            sourceSystem: SystemName, causeEventId: causeEventId);
        if (manifests)
        {
            ctx.LogEvent(
                WorldEventKind.ExtraordinaryManifested, $"{npc.Id.Value}|{powerId}|condition",
                sourceSystem: SystemName, causeEventId: acquiredId);
            if (seen) LogCulturalResponses(world, ctx, npc, resolved.PowerIds);
        }
    }

    /// <summary>O gatilho do ambiente só desperta quem tem o genótipo, quando o poder declara isso (AD-156).</summary>
    internal static bool PassesGenotypeGate(WorldState world, Npc npc, string powerId) =>
        !PowerInheritanceRules.Resolve(world.Extraordinary.InheritanceRules).For(powerId).TriggerRequiresGenotype
        || PowerGenome.Find(world, powerId) is { } locus && PowerGeneticsMechanic.HasAffectedGenotype(world, npc, locus);

    public static Result<ExtraordinaryCarrierState> GrantAuthored(
        WorldState world, TickContext ctx, NpcId npcId, string powerId)
    {
        if (!world.Extraordinary.Enabled)
            return Result<ExtraordinaryCarrierState>.Fail("Extraordinary.Enabled: false");
        var npc = world.FindNpc(npcId);
        if (npc is null || !npc.IsAlive)
            return Result<ExtraordinaryCarrierState>.Fail("NpcId: NPC ausente ou morto");
        if (!world.Extraordinary.Descriptors.Any(item => string.Equals(item.Id, powerId, StringComparison.Ordinal)))
            return Result<ExtraordinaryCarrierState>.Fail("PowerId: descritor ausente");

        var existing = world.CarrierOf(npcId);
        var ids = (existing?.PowerIds ?? []).Append(powerId)
            .Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToList();
        var resolved = Endowed(world, npc, ids);
        world.UpsertExtraordinaryCarrier(resolved);
        PowerGeneticsMechanic.RefreshMetabolism(world, npc, ctx.CurrentTick);
        ctx.LogEvent(WorldEventKind.ExtraordinaryAcquired, $"{npcId.Value}|{powerId}|authoring:web", sourceSystem: SystemName);
        PowerCompany.Settle(world, ctx, npc, powerId, "authoring:web");
        return Result<ExtraordinaryCarrierState>.Ok(world.CarrierOf(npcId)!);
    }

    public static Result<ExtraordinaryCarrierState?> RevokeAuthored(
        WorldState world, TickContext ctx, NpcId npcId, string powerId)
    {
        if (world.FindNpc(npcId) is not { } npc || world.CarrierOf(npcId) is not { } existing || !existing.PowerIds.Contains(powerId, StringComparer.Ordinal))
            return Result<ExtraordinaryCarrierState?>.Fail("PowerId: poder não pertence ao NPC");
        return Result<ExtraordinaryCarrierState?>.Ok(Lose(world, ctx, npc, powerId, "authoring:web"));
    }

    /// <summary>O poder deixa a pessoa; sem nenhum outro, deixa de ser portadora. <paramref name="why"/> vai para o registro. <paramref name="falls"/>: quem estava no ar sem mais
    /// nenhum desce como quem ainda porta algo, e só deixa de ser portadora no chão; senão já está na rua.</summary>
    internal static ExtraordinaryCarrierState? Lose(WorldState world, TickContext ctx, Npc npc, string powerId, string why, bool falls = false)
    {
        if (world.CarrierOf(npc.Id) is not { } existing || !existing.PowerIds.Contains(powerId, StringComparer.Ordinal)) return world.CarrierOf(npc.Id);
        if (existing.Gifts is null || PowerCatalogData.Embedded.ComesAlong(powerId)) return Drop(world, ctx, npc, existing, powerId, why, falls);
        PowerCompany.Leave(world, ctx, npc, existing, powerId, why, falls); // #1368: o que os dados precisam é refeito
        return world.CarrierOf(npc.Id);
    }

    /// <summary>Só este sai; quem chama cuida do que vinha junto.</summary>
    internal static ExtraordinaryCarrierState? Drop(WorldState world, TickContext ctx, Npc npc, ExtraordinaryCarrierState existing, string powerId, string why, bool falls)
    {
        var npcId = npc.Id;
        double came = npc.CurrentAction == ActionType.Travel ? HighSpeed.MpsOf(world, npc) : 0;
        if (existing.Runtime?.FormId is { } form && PowerForms.Find(world, existing, form)?.Power.Id == powerId)
        {
            PowerForms.Leave(world, ctx, npc, "poder"); // #1368: o corpo volta ao tamanho dele antes de perder quem o explicava
            existing = world.CarrierOf(npcId)!;
        }
        PowerBreath.Settle(world, npc); // #1361: sem o poder não há mais como fazer a conta do fôlego
        existing = PowerMastery.Remembered(world, world.CarrierOf(npcId)!, powerId); // #1444
        world.UpsertExtraordinaryCarrier(existing);
        var ids = existing.PowerIds.Where(id => !string.Equals(id, powerId, StringComparison.Ordinal)).ToList();
        var pocket = existing.DimensionalPocket is { Count: > 0 } && !PocketReturn.Opens(world, ids) ? PocketReturn.Empty(world, npc) : null; // #853
        ExtraordinaryCarrierState? resolved = null;
        if (ids.Count == 0 && !(falls && existing.Runtime?.Air is not null)) Cease(world, ctx, npc);
        else
        {
            resolved = Resolve(world, npc, ids);
            world.UpsertExtraordinaryCarrier(resolved);
            PowerMobility.CheckHold(world, ctx, npc, hourly: false); // o que o segurava foi embora: desce já
            if (ids.Count == 0) CeaseOnTheGround(world, ctx, npc);
        }
        if (came > 0) HighSpeed.Falter(world, ctx, npc, came); // #1368: quem ia a toda freia já
        PowerGeneticsMechanic.RefreshMetabolism(world, npc, ctx.CurrentTick);
        long revoked = ctx.LogEvent(WorldEventKind.ExtraordinaryRevoked, $"{npcId.Value}|{powerId}|{why}", sourceSystem: SystemName);
        PocketReturn.Log(ctx, npc, pocket, revoked);
        PowerMobility.LetOut(world, ctx, npc);
        return resolved;
    }

    /// <summary>Deixa de ser portadora agora.</summary>
    private static void Cease(WorldState world, TickContext ctx, Npc npc)
    {
        PowerMobility.Land(world, ctx, npc); // sem estado de portador não há queda: quem estava no ar ou num telhado já está na rua
        PowerPractices.Keep(world, npc.Id, world.CarrierOf(npc.Id)!);
        PowerWeakness.Release(npc, world.CarrierOf(npc.Id)); // #1155
        world.RemoveExtraordinaryCarrier(npc.Id);
    }

    /// <summary>#1368: perdeu o último poder no ar: quando pousar deixa de ser portadora, se não ganhou outro no caminho.</summary>
    internal static void CeaseOnTheGround(WorldState world, TickContext ctx, Npc npc)
    {
        if (world.CarrierOf(npc.Id) is not { PowerIds.Count: 0 } carrier) return;
        long now = world.CurrentDate.TotalMilliseconds;
        if (carrier.Runtime?.Air is { } air)
        {
            long next = Math.Max(air.EndMs, now) + 1;
            ctx.ScheduleEventAtMs(next, PowerRealtimeSystem.SystemName, $"cease|{npc.Id.Value}|{next}");
        }
        else Cease(world, ctx, npc);
    }

    /// <summary>A pessoa com estes poderes, um deles novo: quem não tinha nenhum retoma o que já aprendeu (#825). Ter registro de portador não diz que
    /// tinha: a possessão e a memória mexida criam um, sem poder.</summary>
    private static ExtraordinaryCarrierState Endowed(WorldState world, Npc npc, IReadOnlyList<string> powerIds) =>
        Resolve(world, npc, powerIds) is var now && PowerPractices.Recall(world, now) is var recalled && now.Runtime?.EnergyMilli is null && recalled.Runtime?.EnergyMilli is not null
            ? PowerEnergy.Rated(world, npc, recalled) : recalled;

    internal static ExtraordinaryCarrierState Resolve(WorldState world, Npc npc, IReadOnlyList<string> powerIds)
    {
        var active = world.Extraordinary.Descriptors
            .Where(descriptor => powerIds.Contains(descriptor.Id, StringComparer.Ordinal)
                && ExtraordinaryManifestationCondition.IsMet(descriptor.ManifestationCondition, world, npc))
            .OrderBy(descriptor => descriptor.Id, StringComparer.Ordinal)
            .ToList();
        var appearance = active.Select(descriptor => descriptor.Appearance).FirstOrDefault(value => value is not null);
        var need = active.Select(descriptor => descriptor.NeedSubstitution).FirstOrDefault(value => value is not null);
        double senescence = active.Count == 0 ? 1 : active.Min(descriptor => descriptor.SenescenceRateMultiplier);
        var existing = world.CarrierOf(npc.Id);
        double form = existing is null ? 1 : PowerEffects.ActiveForm(world, existing)?.Scale ?? 1; // ADR-0073: a forma muda o tamanho
        var resolved = new ExtraordinaryCarrierState(
            npc.Id,
            powerIds.OrderBy(id => id, StringComparer.Ordinal).ToList(),
            active.Count > 0,
            active.Count > 0 ? "manifested" : "dormant",
            appearance is null
                ? new ExtraordinaryAppearanceState(form, "", "")
                : new ExtraordinaryAppearanceState(
                    appearance.ScaleMultiplier * form, appearance.SkinTint, appearance.MovementTrail),
            need,
            senescence,
            existing?.PreAlterationTraits,
            existing?.ForgottenFactIds,
            existing?.BondPartnerId,
            existing?.LuckCurseAmount ?? 0,
            existing?.LuckCurseUntilTick ?? 0,
            existing?.GravityTargetMultiplier ?? 1,
            existing?.ImplantedFactIds,
            existing?.DimensionalPocket,
            DimensionMechanic.PortalsStillActive(active) ? existing?.DimensionalPortals : null,
            existing?.PendingReincarnation,
            existing?.PossessedBy,
            existing?.BodySwapPartner,
            existing?.ImpersonatingId,
            existing?.UseCount ?? 0,
            existing?.CurrentStageIndex ?? 0,
            existing?.Runtime,
            existing?.Gifts?.All(id => powerIds.Contains(id, StringComparer.Ordinal)) == false ? [.. existing.Gifts.Where(id => powerIds.Contains(id, StringComparer.Ordinal))] : existing?.Gifts);
        return existing is null ? resolved : PowerEnergy.Carried(world, npc, existing, resolved);
    }

    private static bool MatchesTrigger(string rule, string trigger) =>
        string.Equals(rule, trigger, StringComparison.Ordinal)
        || string.Equals(rule, $"event:{trigger}", StringComparison.Ordinal)
        || TryParseRateRule(rule, out _, out string parsedTrigger)
            && string.Equals(parsedTrigger, trigger, StringComparison.Ordinal);

    private static bool PassesAcquisitionRate(
        string rule, Npc npc, string powerId, long eventId, TickContext ctx)
    {
        if (!TryParseRateRule(rule, out double baseRate, out _)) return true;
        double chance = Math.Clamp(baseRate * npc.RateGene.Value, 0, 1);
        return ctx.OneShot($"extraordinary-acquisition-{npc.Id.Value}-{powerId}-{eventId}").NextDouble() < chance;
    }

    private static bool TryParseRateRule(string rule, out double rate, out string trigger)
    {
        rate = 0;
        trigger = "";
        var parts = rule.Split(':', 4, StringSplitOptions.TrimEntries);
        if (parts.Length != 4 || parts[0] != "rate" || parts[2] != "event"
            || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out rate)
            || rate is < 0 or > 1 || string.IsNullOrWhiteSpace(parts[3]))
            return false;
        trigger = parts[3];
        return true;
    }

    private static void LogCulturalResponses(
        WorldState world, TickContext ctx, Npc carrier, IReadOnlyList<string> activePowerIds)
    {
        foreach (var response in ExtraordinaryCultureInterpreter.Responses(world, carrier, activePowerIds))
            ctx.LogEvent(
                WorldEventKind.ExtraordinaryCulturalReaction,
                $"{carrier.Id.Value}|{response.CultureId}|{response.Manifestation}|{response.Response}", sourceSystem: SystemName);
    }
}
