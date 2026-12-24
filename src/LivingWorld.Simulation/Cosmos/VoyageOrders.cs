using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cosmos;

/// <summary>#1179: o que quem administra manda numa viagem em curso. A ordem fica no livro do céu e a viagem se refaz com ela: o que já houve não
/// muda, e a chegada nova toma o lugar da que se esperava.</summary>
public static class VoyageOrders
{
    /// <summary>As viagens em curso agora, com o que já se mandou fazer nelas.</summary>
    public static IReadOnlyList<Castaway> Underway(WorldState world) =>
        world.Cosmos is { Rules.Events.Flight.Craft: not null } cosmos ? cosmos.Events.Underway(world.CurrentDate.TotalMilliseconds, world.Sky?.Orders) : [];

    /// <summary>A chance de chegar (0 a 1) vista de agora.</summary>
    public static double Chance(WorldState world, Castaway who) => Passage.Chance(world.Cosmos!, who, world.Sky?.Orders, world.CurrentDate.TotalMilliseconds);

    /// <param name="order">Sem o instante nem o fim: quem dá a ordem é o relógio do mundo.</param>
    internal static Result<Castaway> Give(WorldState world, TickContext ctx, VoyageOrder order)
    {
        if (world.Cosmos is not { Rules.Events.Flight.Craft: { } craft } cosmos) return Result<Castaway>.Fail("Cosmos.Events.Exodus.Craft: este mundo não tem viagem em que mexer");
        if (Underway(world).FirstOrDefault(c => c.Id == order.Voyage) is not { } who) return Result<Castaway>.Fail("voyage: não está em curso");
        if (!Enum.IsDefined(order.Kind)) return Result<Castaway>.Fail("kind: não existe");
        if (order.Amount is { } amount && !(amount is > 0 and <= 1000)) return Result<Castaway>.Fail("amount: maior que 0, até 1000 (em vezes o que a viagem pedia)");
        if (order.Kind == VoyageOrderKind.Fault && craft.Hazards.All(h => h.Id != order.Hazard))
            return Result<Castaway>.Fail($"hazard: um de {string.Join(", ", craft.Hazards.Select(h => h.Id))}");
        if (order.X is null != order.Y is null || order is { X: { } x, Y: { } y } && !world.Map.TryGetCell(new(x, y), out _)) return Result<Castaway>.Fail("x, y: uma célula do mapa, ou nenhuma (longe dele)");

        (world.SkyBook().Orders ??= []).Add(order with { AtMs = ctx.CurrentMs, EndMs = who.End.StartMs });
        who = who.Under(cosmos, world.Sky!.Orders!);
        CosmosSystem.Reschedule(world, ctx, cosmos, who);
        ctx.LogEvent(WorldEventKind.AuthoringCommandApplied, $"voyage.{order.Kind}|{who.Id}", sourceSystem: "WorldAuthoringCommands");
        return Result<Castaway>.Ok(who);
    }
}
