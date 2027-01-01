using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Mechanics;

public sealed class TeleportMechanic : ExtraordinaryMechanic
{
    public override string Prefix => "npc.teleport";
    public override ExtraordinaryMechanicKind Kind => ExtraordinaryMechanicKind.Effect;

    /// <summary>Parser único de <c>npc.teleport:&lt;alcance&gt;</c>; lê só a magnitude, sem conferir a chave.</summary>
    public static readonly ExtraordinaryPrimitive<(string Key, int Amount)> Range = new(
        "npc.teleport", "npc.teleport:<alcance>", false, "target", PrimitiveSyntax.AnyKeyAmount(false),
        looseHead: true);

    public override IReadOnlyList<ExtraordinaryPrimitive> Primitives { get; } = [Range];

    public override Result<PreparedMutation?> PrepareEffect(
        ExtraordinaryMechanicContext ctx, string declaration)
    {
        var parsed = Range.Parse(declaration);
        if (!parsed.IsSuccess) return Result<PreparedMutation?>.Fail(parsed.Error!);
        int maxDistance = parsed.Value.Amount;
        var invocation = ctx.Invocation;
        var world = ctx.World;
        var target = ctx.Target;

        if (invocation.TargetCell is not { } destination)
            return Result<PreparedMutation?>.Fail("Effects: npc.teleport exige uma célula alvo (TargetCell)");

        int distance = Math.Max(
            Math.Abs(destination.X - target.CurrentLocation.X),
            Math.Abs(destination.Y - target.CurrentLocation.Y));
        if (distance > maxDistance)
            return Result<PreparedMutation?>.Fail(
                $"Effects: npc.teleport excede o alcance ({distance} > {maxDistance})");

        var blocked = DestinationError(world, destination);
        if (blocked is not null) return Result<PreparedMutation?>.Fail(blocked);

        return Result<PreparedMutation?>.Ok(new PreparedMutation(
            declaration, _ => Move(world, ctx.Tick, target, destination)));
    }

    internal static string? DestinationError(WorldState world, CellCoord destination, Npc? occupantIgnore = null)
    {
        if (!world.Map.TryGetCell(destination, out _))
            return "Effects: npc.teleport exige célula dentro do mapa";
        if (ExtraordinaryMechanicSupport.IsBuildingCell(world, destination))
            return "Effects: npc.teleport não pode mirar em prédio";
        if (world.ExtraordinaryConstructs.SelectMany(item => item.Footprint).Contains(destination))
            return "Effects: npc.teleport não pode mirar em constructo";
        if (world.Npcs.Any(npc => npc.IsAlive && npc != occupantIgnore && npc.CurrentLocation == destination))
            return "Effects: npc.teleport não pode mirar em célula ocupada";
        if (PowerMobility.ClosedIn(world, destination)) // #1063: por último, só quando o resto serve
            return "Effects: npc.teleport não pode mirar em vão fechado, de onde não se sai a pé";
        return null;
    }

    /// <summary>O destino é sempre chão aberto (<see cref="DestinationError"/>): quem estava num prédio sai dele. #722: sem isso o corpo continuava no cômodo de
    /// onde partiu para o alcance, a linha do disparo e o desenho. Quem estava no ar ou num telhado chega de pé no chão, e a viagem em curso acaba: a
    /// altura e o arco eram do lugar de onde saiu. O trecho que já andou, paga (#872).</summary>
    internal static void Move(WorldState world, TickContext ctx, Npc npc, CellCoord destination)
    {
        var road = BehaviorDecisionSystem.RoadOf(world, npc);
        PowerMobility.Land(world, ctx, npc);
        var from = npc.CurrentLocation; // depois do pouso, que já leva o que está no colo
        if (world.FineTime && npc.CurrentAction == ActionType.Travel) npc.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
        if (npc.Interior is not null) npc.ExitBuilding();
        npc.MoveTo(destination, ctx.CurrentTick);
        LivingWorld.Simulation.Population.Family.ChildCare.Follow(world, npc, from, ctx.CurrentTick); // #201: o que está no colo vai junto
        BehaviorDecisionSystem.PayRoad(world, ctx, npc, road);
    }
}
