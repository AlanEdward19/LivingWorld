using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

// ADR-0073: a velocidade e a rota de quem anda por poder: o passo solto do jogador e a viagem do NPC no passo fino leem a mesma regra.
public static partial class PowerMobility
{
    /// <summary>A corrida longa do corpo, se tem uma e energia para ela.</summary>
    internal static PowerSprint? SprintOf(WorldState world, Npc npc)
    {
        if (!world.Extraordinary.Enabled || world.CarrierOf(npc.Id) is not { IsManifested: true } carrier) return null;
        PowerSprint? best = null;
        foreach (string effect in PowerEffects.Of(world, carrier))
            if (SprintMechanic.Sprint.TryParse(effect, out var sprint) && (best is null || sprint.Mps > best.Value.Mps)) best = sprint;
        return best is { EnergyPerSecond: > 0 } && PowerEnergy.NowMilli(world, npc, carrier) <= 0 ? null : best;
    }

    /// <summary>A velocidade (m/s) do passo solto com o que os poderes mudam: <paramref name="mps"/> é a do corpo sem eles.</summary>
    internal static double PacedMps(WorldState world, Npc npc, double mps, bool running)
    {
        if (!world.Extraordinary.Enabled || world.CarrierOf(npc.Id) is null) return mps;
        double paced = mps * ExtraordinaryLocomotion.Resolve(world, npc).SpeedMultiplier;
        return running && SprintOf(world, npc) is { } sprint ? Math.Max(paced, sprint.Mps) : paced;
    }

    /// <summary>A velocidade de quem voa: a de referência do corpo (sem chão, sem lama) vezes a do poder; correndo, a da corrida.</summary>
    internal static double FlyingMps(WorldState world, Npc npc, bool running) =>
        PacedMps(world, npc, world.Players.WalkMps * (running ? world.Players.RunFactor : 1), running);

    /// <summary>Cobra a corrida longa pelo tempo corrido; zerou, a forma que gasta também acerta o fim.</summary>
    internal static void PaySprint(WorldState world, TickContext ctx, Npc npc, long elapsedMs)
    {
        if (SprintOf(world, npc) is not { EnergyPerSecond: > 0 } sprint) return;
        PowerEnergy.Add(world, null, npc, -sprint.EnergyPerSecond * elapsedMs / 1000.0);
        if (PowerEnergy.NowMilli(world, npc, world.CarrierOf(npc.Id)!) <= 0) PowerForms.Reschedule(world, ctx, npc);
    }

    /// <summary>Quem voa entra na célula: dentro do mapa e acima do que está de pé ali.</summary>
    internal static bool Clears(WorldState world, CellCoord cell, double heightM) =>
        world.Map.TryGetCell(cell, out _) && ObstacleM(world, cell) is var obstacle && (obstacle <= 0 || heightM > obstacle);

    /// <summary>O teto do voo do portador (m): o maior <c>movement.ascend</c> dos poderes; 0 = rente ao chão.</summary>
    internal static double CeilingM(WorldState world, ExtraordinaryCarrierState carrier)
    {
        double ceiling = 0;
        foreach (string effect in PowerEffects.Of(world, carrier))
            if (AscendMechanic.Ascend.TryParse(effect, out var ascend)) ceiling = Math.Max(ceiling, ascend.MaxM);
        return ceiling;
    }

    // --- a viagem do NPC no passo fino ---

    /// <summary>A linha reta da viagem de quem voa e passa por cima de tudo no caminho; nula para quem vai pelo chão.</summary>
    internal static IReadOnlyList<CellCoord>? FlightLine(WorldState world, Npc npc, CellCoord from, CellCoord to)
    {
        if (!world.Extraordinary.Enabled || world.CarrierOf(npc.Id) is not { } carrier || !ExtraordinaryLocomotion.Resolve(world, npc).CanFly) return null;
        var line = ExtraordinaryLocomotion.StraightLine(from, to);
        double ceiling = CeilingM(world, carrier);
        for (int i = 1; i < line.Count - 1; i++)
            if (!Clears(world, line[i], ceiling) && !SameBuilding(world, line[i], from) && !SameBuilding(world, line[i], to)) return null;
        return line;
    }

    private static bool SameBuilding(WorldState world, CellCoord a, CellCoord b) =>
        PlayerGround.BuildingIdAt(world, a) is { } id && PlayerGround.BuildingIdAt(world, b) == id;

    /// <summary>Quanto a viagem dura em ms: a de qualquer pessoa, na proporção da linha reta (quem voa) e da velocidade do poder.</summary>
    internal static long TripMs(WorldState world, Npc npc, CellCoord from, CellCoord to)
    {
        long walk = Mobility.TravelMs(world, npc, from, to, BodyMechanic.MovementCostMultiplier(world, npc));
        if (!world.Extraordinary.Enabled || from == to || world.CarrierOf(npc.Id) is not { } carrier) return walk;
        double ms = walk;
        if (FlightLine(world, npc, from, to) is { } line && TravelPose.PathOf(world, from, to) is { Count: > 1 } path)
            ms *= Math.Min(1, (line.Count - 1) / (double)(path.Count - 1));
        double factor = Math.Max(0.1, ExtraordinaryLocomotion.Resolve(world, npc).SpeedMultiplier);
        if (SprintOf(world, npc) is { } sprint && sprint.Mps / world.Players.WalkMps is var fast && fast > factor
            && (sprint.EnergyPerSecond <= 0 || PowerEnergy.NowMilli(world, npc, carrier) >= sprint.EnergyPerSecond * ms / fast)) // ms de corrida × energia/s = milésimos
            factor = fast;
        return Math.Max(WorldMillis.PerSecond, (long)Math.Ceiling(ms / factor));
    }

    /// <summary>A chegada paga o que o poder cobra por viajar: os custos do poder de movimento e a corrida longa pelo tempo da ida.</summary>
    internal static void PayTrip(WorldState world, TickContext ctx, Npc npc, long tripMs)
    {
        if (!world.Extraordinary.Enabled || world.CarrierOf(npc.Id) is null) return;
        if (ExtraordinaryLocomotion.Resolve(world, npc).HasModifier) ExtraordinaryLocomotion.TryPayMovementCosts(world, npc, ctx.CurrentTick, ctx);
        PaySprint(world, ctx, npc, tripMs);
    }

    /// <summary>A altura de quem viaja voando, para quem olha: sobe no começo, passa por cima do que há no caminho e desce no fim.</summary>
    private static double CruiseM(WorldState world, Npc npc, ExtraordinaryCarrierState carrier)
    {
        if (npc.CurrentAction != ActionType.Travel || npc.TravelLegTo is not { } to || CeilingM(world, carrier) is not (> 0 and var ceiling)) return 0;
        if (FlightLine(world, npc, npc.CurrentLocation, to) is not { Count: > 1 } line) return 0;
        double tallest = 0;
        for (int i = 1; i < line.Count - 1; i++) tallest = Math.Max(tallest, ObstacleM(world, line[i]));
        double cruise = Math.Min(ceiling, tallest + WorldScale.FloorMeters);
        double t = Math.Clamp((world.CurrentDate.TotalMilliseconds - npc.ActionStartedAtMs) / (double)Math.Max(1, npc.TravelLegEndMs - npc.ActionStartedAtMs), 0, 1);
        return cruise * Math.Min(1, Math.Min(t, 1 - t) * 5); // um quinto da ida para subir e outro para descer
    }
}
