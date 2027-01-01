using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>ADR-0073: o lado em tempo real dos poderes. O que tem hora marcada (fim da forma, aprendizado, pouso, impacto) é evento em ms; de hora em hora, só
/// para portador vivo, acerta a energia, confere a perda da forma e o aprendizado. Só é registrado com poderes ligados.</summary>
[LivingCapability("EXTRAORDINARY", Events = [WorldEventKind.PowerFormChanged, WorldEventKind.PowerFormLearned, WorldEventKind.StructureDamaged,
    WorldEventKind.RelicFell, WorldEventKind.RelicFound, WorldEventKind.RelicMade, WorldEventKind.PowerAwakened, WorldEventKind.PowerWeakened,
    WorldEventKind.PowerMastered, WorldEventKind.PowerTaught],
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
            if (ctx.CurrentTick % world.Calendar.HoursPerDay == 0) PowerArrivals.Daily(world, ctx, origins); // #697
            PowerArtifacts.Hourly(world, ctx, origins);
            PowerSkySources.Hourly(world, ctx, origins); // #1012
            PowerEmissions.Expose(world, ctx, origins);
            PowerSickness.Hourly(world, ctx, origins); // #1323
            PowerEmissions.RefreshAll(world, ctx, origins);
        }
        PowerElements.Fade(world); // #1369
        PowerSun.Schedule(world, ctx); // #1156
        if (ctx.CurrentTick % world.Calendar.HoursPerDay == 0) PowerToll.Daily(world, ctx); // #1158
        if (world.Players.Fast is not null) LivingWorld.Simulation.Players.HighSpeed.ArmSnares(world, ctx); // #1361
        foreach (var (state, npc) in world.LivingCarriers())
        {
            if (!npc.IsAlive || !Uses(world, state)) continue;
            if (PowerEnergy.VariesNow(world, state)) PowerEnergy.Refresh(world, ctx, npc);
            PowerForms.CheckLoss(world, ctx, npc);
            PowerMobility.CheckHold(world, ctx, npc, hourly: true);
            PowerForms.LearnDue(world, ctx, npc);
            PowerConduct.Rest(world, ctx, npc);
            if (state.Runtime?.Paths is not null) PowerLessons.Hourly(world, ctx, npc); // #1444
        }
    }

    /// <summary>O portador tem algo em tempo real (energia ou forma)? Quem só tem poder antigo não custa nada aqui.</summary>
    private static bool Uses(WorldState world, LivingWorld.Domain.Extraordinary.ExtraordinaryCarrierState state)
    {
        if (state.Runtime is not null) return true;
        for (int i = 0; i < state.PowerIds.Count; i++)
            if (PowerEffects.Find(world, state.PowerIds[i]) is { Forms.Count: > 0 } or { Energy.Start: < 1 } or { Energy.Sun.Store: not null }) return true;
        return false;
    }

    public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt)
    {
        if (evt.Payload is { } payload && payload.StartsWith(PowerWeakness.EventKind, StringComparison.Ordinal))
        {
            PowerWeakness.OnDue(world, ctx, payload.AsSpan(PowerWeakness.EventKind.Length), evt.TargetMs);
            return;
        }
        if (evt.Payload == PowerSun.EventKind)
        {
            PowerSun.OnSky(world, ctx);
            return;
        }
        string[]? parts = evt.Payload?.Split('|');
        if (parts is [PowerArrivals.FallKind, var stone])
        {
            PowerArrivals.Land(world, ctx, stone);
            return;
        }
        if (parts is not [var kind, var who, var at, ..] || !long.TryParse(who, out long npcId) || !long.TryParse(at, out long due)) return;
        if (world.FindNpc(new NpcId(npcId)) is not { } npc) return;
        if (kind == "hit") PowerShots.OnHit(world, ctx, npc, parts); // o que já saiu da mão chega, mesmo que quem disparou tenha morrido
        if (!npc.IsAlive) return;
        if (kind == "form") PowerForms.OnDue(world, ctx, npc, due);
        else if (kind == DoubleLife.Event) DoubleLife.OnDue(world, ctx, npc, due, parts); // #1369
        else if (kind == PowerCommands.FocusEvent) PowerCommands.OnFocus(world, ctx, npc, due); // #1369
        else if (kind == "air") PowerMobility.OnDue(world, ctx, npc, due);
        else if (kind == "cease") Systems.ExtraordinaryStateSystem.CeaseOnTheGround(world, ctx, npc);
        else if (kind == "learn" && parts.Length == 4) PowerForms.OnLearn(world, ctx, npc, parts[3]);
        else if (kind == "born" && parts.Length == 5) PowerArtifacts.OnOpened(world, ctx, npc, parts[3], manifests: parts[4] == "1");
        else if (kind == "aim") PowerShots.OnAim(world, ctx, npc, parts);
    }
}
