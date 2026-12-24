using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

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
            declaration, _ => Move(world, target, destination, ctx.Tick.CurrentTick)));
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
        return null;
    }

    internal static void Move(WorldState world, Npc npc, CellCoord destination, long tick)
    {
        var from = npc.CurrentLocation;
        if (npc.Interior is not null) npc.ExitBuilding(); // #614: o destino nunca é um prédio; sem sair, o corpo seguia lá dentro e a próxima viagem partia de lá
        npc.MoveTo(destination, tick);
        LivingWorld.Simulation.Population.Family.ChildCare.Follow(world, npc, from, tick); // #201: o que está no colo vai junto
    }
}
