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
        if (!world.Extraordinary.Enabled) return;
        bool any = false;
        foreach (var descriptor in world.Extraordinary.Descriptors) any |= descriptor.Mode == "Passive";
        if (!any) return; // nenhum poder deste mundo age sozinho: a hora não lista os poderes de cada portador

        foreach (var (carrierState, npc) in world.LivingCarriers()) // AD-156: só vivos, ordem de id
        {
            if (!carrierState.IsManifested) continue;
            if (!npc.IsAlive) continue;

            if (carrierState.Runtime?.WeakenedBy is not null) continue; // ADR-0073: perto do que o enfraquece, nada age sozinho

            foreach (var descriptor in LivingWorld.Simulation.Extraordinary.Realtime.PowerEffects.Powers(world, carrierState)) // por id, com os que a forma dá
            {
                string powerId = descriptor.Id;
                if (descriptor.Mode != "Passive") continue;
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
}
