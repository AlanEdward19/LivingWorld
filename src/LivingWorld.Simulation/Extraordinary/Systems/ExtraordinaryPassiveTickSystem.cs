using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Systems;

/// <summary>
/// Reinvoca poderes <c>Mode=Passive</c> a cada tick Hourly enquanto manifestados.
/// Custo insuficiente pula o tick (log causal do motor) sem revogar o poder.
/// </summary>
[LivingCapability("EXTRAORDINARY")]
public sealed class ExtraordinaryPassiveTickSystem : ISimulationSystem
{
    public const string SystemName = "ExtraordinaryPassiveTick";
    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Hourly;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (!world.Extraordinary.Enabled || !AnyPassivePower(world.Extraordinary.Descriptors)) return;

        foreach (var (carrierState, npc) in world.LivingCarriers()) // AD-156: só vivos, ordem de id
        {
            if (!carrierState.IsManifested) continue;
            if (!npc.IsAlive) continue;

            if (carrierState.Runtime?.WeakenedBy is not null) continue; // ADR-0073: perto do que o enfraquece, nada age sozinho

            foreach (var descriptor in LivingWorld.Simulation.Extraordinary.Realtime.PowerEffects.Powers(world, carrierState)) // por id, com os que a forma dá
            {
                if (!npc.IsAlive) break; // #1158: o passivo anterior o matou
                string powerId = descriptor.Id;
                if (descriptor.Mode != "Passive") continue;
                if (LivingWorld.Simulation.Extraordinary.Realtime.PowerWeakness.Silences(world, carrierState, powerId)) continue; // #1155
                if (!ExtraordinaryManifestationCondition.IsMet(descriptor.ManifestationCondition, world, npc)
                    && !BondMechanic.HasOathEffect(descriptor))
                    continue;

                _ = ExtraordinaryInvocationEngine.Invoke(
                    world, ctx,
                    new ExtraordinaryInvocation(
                        world.NextEventIdAndAdvance(),
                        carrierState.CarrierId,
                        powerId,
                        carrierState.CarrierId,
                        Origin: ExtraordinaryInvocationOrigin.Triggered));
            }
        }
    }

    /// <summary>Algum poder deste mundo age sozinho? Sem nenhum, a hora não passa pelos poderes de cada portador (#765).</summary>
    private static bool AnyPassivePower(IReadOnlyList<LivingWorld.Domain.Extraordinary.PowerDescriptor> descriptors)
    {
        for (int i = 0; i < descriptors.Count; i++)
            if (descriptors[i].Mode == "Passive") return true;
        return false;
    }
}
