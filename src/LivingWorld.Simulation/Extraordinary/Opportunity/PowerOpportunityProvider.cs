using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Culture;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;

namespace LivingWorld.Simulation.Extraordinary.Opportunity;

/// <summary>Expõe powers aplicáveis do portador como candidatos de utility.
/// Filtra por Mode (<see cref="ExtraordinaryInvocationEngine.IsAvailable"/>)
/// e por estágio de evolução (<c>CurrentStageIndex</c>/<c>Stages</c>).</summary>
public static class PowerOpportunityProvider
{
    /// <summary>Origem padrão da decisão do Agent — só Modes Active/Conditional entram.</summary>
    public static ExtraordinaryInvocationOrigin DecisionOrigin { get; } =
        ExtraordinaryInvocationOrigin.Authored;

    /// <summary>Lista de oportunidades scoráveis para o NPC no tick. Vazia se sem carrier
    /// manifestado/aplicável; nunca lança — mechanic com falha isolada é omitido.</summary>
    public static IReadOnlyList<PowerOpportunity> ApplicableTo(
        WorldState world,
        Npc npc,
        long tick,
        IExtraordinaryMechanicRegistry? registry = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(npc);
        _ = tick;

        if (!world.Extraordinary.Enabled)
            return Array.Empty<PowerOpportunity>();

        var carrier = world.CarrierOf(npc.Id); // AD-197i: busca binária na lista ordenada, sem lambda nem varredura a cada decisão
        if (carrier is null)
            return Array.Empty<PowerOpportunity>();

        registry ??= ExtraordinaryMechanicRegistry.Default;
        var results = new List<PowerOpportunity>();
        var seenTokens = new HashSet<string>(StringComparer.Ordinal);

        bool? concealed = null; // quem está olhando custa uma varredura: só se há o que oferecer
        foreach (string powerId in Ids(world, carrier))
        {
            if (PowerEffects.Find(world, powerId) is not { } descriptor) continue;

            if (!ExtraordinaryInvocationEngine.IsAvailable(
                    descriptor.Mode, DecisionOrigin, carrier.IsManifested))
                continue;
            // ADR-0073: em recarga não se oferece; quem esconde não mostra diante dos outros; o que mira alguém sai na briga, não no ócio
            if (PowerWeakness.Silences(world, carrier, powerId) || PowerCasts.ReadyInMs(world, carrier, PowerCasts.TimerKey(powerId)) > 0
                || descriptor.Effects.Any(PowerRealtimeLoader.IsWilled)
                || !LivingWorld.Simulation.Extraordinary.Study.SpellCasting.Tempts(world, npc, powerId) // #1371: feitiço se lança por um motivo; à toa, só quem ainda é novo
                || descriptor.Manifestations.Count > 0 && (concealed ??= PowerConduct.Hides(world, npc) && PowerWitness.AnyoneSees(world, npc))) continue;

            IReadOnlyList<string> effects;
            try
            {
                effects = EffectsAtCarrierStage(descriptor, carrier.CurrentStageIndex);
            }
            catch
            {
                continue;
            }

            var (pays, danger, strain) = PowerToll.Gauge(world, npc, descriptor); // #1158: o que cobra do corpo pesa na vontade de usar
            if (!pays) continue;

            if (AfterlifeOpportunity.For(world, npc, descriptor, effects) is { } beyond) // #217: o alvo é um morto
            {
                if (beyond.Opportunity is { } one)
                    results.Add(descriptor.Toll is null ? one
                        : PowerToll.Weighed(npc, descriptor, one.MechanicToken, danger, strain) with { SuggestedTarget = one.SuggestedTarget, Pull = one.Pull });
                continue;
            }

            foreach (string effectToken in effects)
            {
                try
                {
                    if (registry.Resolve(effectToken) is null) continue;
                    if (!seenTokens.Add(effectToken)) continue;
                    results.Add(descriptor.Toll is null ? PowerOpportunity.FromDescriptor(descriptor, effectToken) : PowerToll.Weighed(npc, descriptor, effectToken, danger, strain));
                }
                catch
                {
                    // Isola candidato com bug — resto do NPC continua (design Error Handling).
                }
            }
        }

        return results.Count == 0 ? Array.Empty<PowerOpportunity>() : results;
    }

    /// <summary>Os poderes dele na ordem da lista e, depois, os que a forma ativa dá.</summary>
    private static IEnumerable<string> Ids(WorldState world, ExtraordinaryCarrierState carrier) =>
        PowerEffects.ActiveForm(world, carrier) is { Powers.Count: > 0 } form
            ? carrier.PowerIds.Concat(form.Powers.Where(id => !carrier.PowerIds.Contains(id, StringComparer.Ordinal)))
            : carrier.PowerIds;

    /// <summary>Efeitos liberados no estágio atual do carrier: estágio 0 = Effects base;
    /// estágio N&gt;0 = <c>Stages[N-1].EffectTokens</c> (mesma semântica de
    /// <see cref="ExtraordinaryPowerStageSystem.EffectiveEffects"/>).</summary>
    internal static IReadOnlyList<string> EffectsAtCarrierStage(
        PowerDescriptor descriptor, int currentStageIndex)
    {
        if (currentStageIndex <= 0 || descriptor.Stages is not { Count: > 0 })
            return descriptor.Effects;

        int stageOrdinal = Math.Min(currentStageIndex, descriptor.Stages.Count);
        return descriptor.Stages[stageOrdinal - 1].EffectTokens;
    }
}
