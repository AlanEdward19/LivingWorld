using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Mechanics;

/// <summary>ADR-0073: custo <c>energy.spend:&lt;n&gt;</c> na reserva do portador (<see cref="PowerEnergy"/>).</summary>
public sealed class EnergyCostMechanic : ExtraordinaryMechanic
{
    public const string Key = "energy.spend";

    public override string Prefix => Key;
    public override ExtraordinaryMechanicKind Kind => ExtraordinaryMechanicKind.Cost;

    public static readonly ExtraordinaryPrimitive<(string Key, int Amount)> Spend = new(
        Key, "energy.spend:<n>", false, "carrier", PrimitiveSyntax.Amount(Key, signed: false));

    public override IReadOnlyList<ExtraordinaryPrimitive> Primitives { get; } = [Spend];

    public override Result<long> CostAvailable(ExtraordinaryMechanicContext ctx, string key) =>
        key == Key && ctx.World.CarrierOf(ctx.Carrier.Id) is { } carrier && PowerEnergy.DescriptorOf(ctx.World, carrier) is not null
            ? Result<long>.Ok(PowerEnergy.NowMilli(ctx.World, carrier) / 1000)
            : Result<long>.Fail($"Costs: '{key}' exige um poder com o bloco Energy");

    public override Result<PreparedMutation> PrepareCost(ExtraordinaryMechanicContext ctx, string declaration, int amount) =>
        Result<PreparedMutation>.Ok(new PreparedMutation(declaration, _ => PowerEnergy.Add(ctx.World, ctx.Tick, ctx.Carrier, -amount)));

    public override void RefundCost(WorldState world, TickContext ctx, Npc carrier, string declaration)
    {
        if (Spend.Parse(declaration) is { IsSuccess: true, Value: var (_, amount) }) PowerEnergy.Add(world, ctx, carrier, amount);
    }
}

/// <summary>ADR-0073: efeito <c>energy.restore:&lt;±n&gt;</c> na reserva do alvo (negativo suga); alvo sem reserva não sente nada.</summary>
public sealed class EnergyRestoreMechanic : ExtraordinaryMechanic
{
    public const string Key = "energy.restore";

    public override string Prefix => Key;
    public override ExtraordinaryMechanicKind Kind => ExtraordinaryMechanicKind.Effect;

    public static readonly ExtraordinaryPrimitive<(string Key, int Amount)> Restore = new(
        Key, "energy.restore:<±n>", true, "target", PrimitiveSyntax.Amount(Key, signed: true));

    public override IReadOnlyList<ExtraordinaryPrimitive> Primitives { get; } = [Restore];

    public override Result<PreparedMutation?> PrepareEffect(ExtraordinaryMechanicContext ctx, string declaration)
    {
        var parsed = Restore.Parse(declaration);
        if (!parsed.IsSuccess) return Result<PreparedMutation?>.Fail(parsed.Error!);
        return Result<PreparedMutation?>.Ok(new PreparedMutation(declaration, resolution =>
            PowerEnergy.Add(ctx.World, ctx.Tick, ctx.Target, ExtraordinaryMechanicSupport.ScaledAmount(parsed.Value.Amount, resolution))));
    }
}
