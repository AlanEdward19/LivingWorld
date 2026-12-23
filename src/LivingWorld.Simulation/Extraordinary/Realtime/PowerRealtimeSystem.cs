using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>ADR-0073: o lado em tempo real dos poderes. O que tem hora marcada (fim da forma, pouso, impacto) é evento em ms; de hora em hora, só
/// para portador vivo, acerta a energia, confere a perda da forma e o aprendizado. Só é registrado com poderes ligados.</summary>
[LivingCapability("EXTRAORDINARY", Events = [WorldEventKind.PowerFormChanged, WorldEventKind.PowerFormLearned, WorldEventKind.StructureDamaged],
    Consumers = ["extraordinary.attributes", "movement.pose", "player.powers", "crime.violence", "works.repair"])]
public sealed class PowerRealtimeSystem : ISimulationSystem
{
    public const string SystemName = "PowerRealtime";
    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Hourly;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (!world.Extraordinary.Enabled) return;
        if (world.Extraordinary.Origins is { } origins)
        {
            PowerArtifacts.Hourly(world, ctx, origins);
            PowerEmissions.Expose(world, ctx, origins);
            foreach (var (_, npc) in world.LivingCarriers().ToList()) PowerEmissions.Refresh(world, ctx, npc);
        }
        foreach (var (state, npc) in world.LivingCarriers().ToList())
        {
            if (!npc.IsAlive || !Uses(world, state)) continue;
            if (state.Runtime is { EnergyMilli: not null } or { ChargeFromMs: not null })
            {
                var settled = PowerEnergy.Settled(world, npc, state);
                if (settled.ChargeFromMs is not null && !PowerEnergy.IsCharging(npc, state)) settled = settled with { ChargeFromMs = null };
                world.UpsertExtraordinaryCarrier(state with { Runtime = settled });
                PowerForms.Reschedule(world, ctx, npc);
            }
            PowerForms.CheckLoss(world, ctx, npc);
            PowerMobility.CheckHold(world, ctx, npc, hourly: true);
            PowerForms.LearnDue(world, ctx, npc);
            PowerConduct.Rest(world, ctx, npc);
        }
    }

    /// <summary>O portador tem algo em tempo real (energia ou forma)? Quem só tem poder antigo não custa nada aqui.</summary>
    private static bool Uses(WorldState world, LivingWorld.Domain.Extraordinary.ExtraordinaryCarrierState state)
    {
        if (state.Runtime is not null) return true;
        foreach (string id in state.PowerIds)
            if (PowerEffects.Find(world, id) is { Forms.Count: > 0 }) return true;
        return false;
    }

    public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt)
    {
        if (evt.Payload?.Split('|') is not [var kind, var who, var at, ..] parts || !long.TryParse(who, out long npcId) || !long.TryParse(at, out long due)) return;
        if (world.FindNpc(new NpcId(npcId)) is not { IsAlive: true } npc) return;
        if (kind == "form") PowerForms.OnDue(world, ctx, npc, due);
        else if (kind == "air") PowerMobility.OnDue(world, ctx, npc, due);
        else if (kind == "aim") PowerShots.OnAim(world, ctx, npc, parts);
        else if (kind == "hit") PowerShots.OnHit(world, ctx, npc, parts);
    }
}
