using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Players;

/// <summary>#1452: a barra de atalhos do personagem (guardada com ele, no mundo) e o que ele leva na mão: pôr, guardar e usar.</summary>
public sealed partial class PlayerService
{
    internal const string HoldVerb = "hold", StowVerb = "stow", UseVerb = "use";

    /// <summary>Os espaços guardados; nulo se ele ainda não arrumou a barra (o cliente monta a primeira) ou não conduz ninguém. Só lê.</summary>
    public static IReadOnlyList<string?>? Hotbar(WorldState world, string playerId) =>
        PlayerCommands.ControlledBy(world, playerId) is { } npc ? BarOf(world, npc)?.Slots : null;

    private static Hotbar? BarOf(WorldState world, Npc npc) => world.Hotbars?.Bars.Find(b => b.NpcId == npc.Id.Value);

    /// <summary>Guarda a barra inteira. Só entra poder ou forma que o corpo tem e coisa que ele leva; o que já estava nela fica, mesmo perdido.</summary>
    public Result<Unit> SetHotbar(WorldState world, string playerId, IReadOnlyList<string?>? slots)
    {
        if (PlayerCommands.ControlledBy(world, playerId) is not { } npc) return Result<Unit>.Fail($"{PlayerCommands.NotFound} jogador não controla nenhum NPC");
        if (slots is null || slots.Count != Players.Hotbar.Size) return Result<Unit>.Fail($"slots: são {Players.Hotbar.Size} espaços");
        var before = BarOf(world, npc)?.Slots;
        PowersView? powers = null;
        foreach (string? slot in slots)
        {
            if (slot is null || before?.Contains(slot) == true) continue;
            bool known = slot.StartsWith(Players.Hotbar.Item, StringComparison.Ordinal)
                ? int.TryParse(slot.AsSpan(Players.Hotbar.Item.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int resource) && Carries(world, npc, resource)
                : Has(powers ??= PowersView.Of(world, Context(world), npc), slot);
            if (!known) return Result<Unit>.Fail($"slots: {npc.Name} não tem '{slot}'");
        }
        world.SetHotbar(new Hotbar(npc.Id.Value, [.. slots]));
        Record(world, playerId, PlayerCommandKind.Hotbar, npc.Id.Value, new PlayerCommandRecord(0, 0, playerId, PlayerCommandKind.Hotbar, Slots: [.. slots]));
        return Result<Unit>.Ok(Unit.Value);
    }

    private static bool Has(PowersView view, string slot) =>
        slot.StartsWith(Players.Hotbar.Power, StringComparison.Ordinal) ? view.Powers.Any(p => p.Id == slot[Players.Hotbar.Power.Length..])
        : slot.StartsWith(Players.Hotbar.Form, StringComparison.Ordinal) && view.Forms.Any(f => f.Id == slot[Players.Hotbar.Form.Length..]);

    private static bool Carries(WorldState world, Npc npc, int resource) =>
        world.Invention?.CarriedQuantity(npc.Id.Value, resource) > 0 || Hands.Of(world, npc) is { Quantity: > 0 } held && held.ResourceId == resource;

    /// <summary>A mão do corpo: <c>hold</c> tira da mochila o recurso e o leva na mão, <c>stow</c> guarda o que está nela, <c>use</c> come ou bebe uma
    /// unidade do que está nela. A carga da obra e a do frete não vão para a mochila: quem as leva a larga no lugar delas.</summary>
    public Result<Unit> Hand(WorldState world, string playerId, string verb, int? resourceId = null)
    {
        var body = BodyFor(world, playerId, ActionType.Idle);
        if (!body.IsSuccess) return Result<Unit>.Fail(body.Error!);
        var npc = body.Value!;
        var result = verb switch
        {
            HoldVerb when resourceId is { } wanted => TakeInHand(world, npc, wanted),
            StowVerb => Stow(world, npc),
            UseVerb => UseHeld(world, npc),
            _ => Result<Unit>.Fail("hold: diga hold e o recurso, stow ou use"),
        };
        if (!result.IsSuccess) return result;
        if (verb == UseVerb) EndSkipOnCommand(world, playerId);
        Record(world, playerId, PlayerCommandKind.Hand, npc.Id.Value, new PlayerCommandRecord(0, 0, playerId, PlayerCommandKind.Hand, Verb: verb, ResourceId: resourceId));
        return result;
    }

    private static Result<Unit> TakeInHand(WorldState world, Npc npc, int wanted)
    {
        if (Hands.Of(world, npc) is { Quantity: > 0 } held && held.ResourceId == wanted) return Result<Unit>.Ok(Unit.Value);
        int had = world.Invention?.CarriedQuantity(npc.Id.Value, wanted) ?? 0;
        if (had <= 0) return Result<Unit>.Fail($"{PlayerCommands.Conflict} hold: {npc.Name} não leva isso");
        if (Stow(world, npc) is { IsSuccess: false } full) return full;
        long fits = Math.Min(had, npc.CarryCapacity > 0 ? npc.CarryCapacity : Npc.DefaultCarryCapacity);
        world.Invention!.Carry(npc.Id.Value, wanted, -(int)fits);
        world.Invention.Carry(npc.Id.Value, wanted, (int)fits, Hands.Own);
        return Result<Unit>.Ok(Unit.Value);
    }

    /// <summary>Quem conduzia larga o corpo: o que ele pôs na mão volta ao que ele leva, senão a pessoa seguia de mãos ocupadas, sem comer dali nem trabalhar.
    /// A carga da obra e a do frete são da vida dela e ficam.</summary>
    internal static void PutAway(WorldState world, Npc npc) => Stow(world, npc);

    private static Result<Unit> Stow(WorldState world, Npc npc)
    {
        if (!Hands.Busy(world, npc)) return Result<Unit>.Ok(Unit.Value);
        if (npc.IsCarrying || Hands.OwnerOf(world, npc) != Hands.Own)
            return Result<Unit>.Fail($"{PlayerCommands.Conflict} hold: {npc.Name} está de mãos cheias com uma carga que não tem onde guardar");
        var (resource, quantity) = Hands.Take(world, npc);
        world.Invention!.Carry(npc.Id.Value, resource, (int)quantity);
        return Result<Unit>.Ok(Unit.Value);
    }

    /// <summary>A mesma conta de quem come do que leva (<see cref="PersonalCarry.ConsumeFromPack"/>), uma unidade da mão.</summary>
    private static Result<Unit> UseHeld(WorldState world, Npc npc)
    {
        var (held, quantity) = Hands.Of(world, npc);
        if (quantity <= 0) return Result<Unit>.Fail($"{PlayerCommands.Conflict} hold: {npc.Name} não tem nada na mão");
        var econ = world.EconomyRules;
        bool drink = held == econ.WaterResourceId, eat = held == econ.FoodResourceId || (econ.FreshFoodResourceId > 0 && held == econ.FreshFoodResourceId);
        if ((!drink && !eat) || npc.IsCarrying || Hands.OwnerOf(world, npc) != Hands.Own) return Result<Unit>.Fail($"{PlayerCommands.Conflict} hold: isso não se usa assim");
        long hours = world.CurrentDate.TotalHours;
        var resource = new ResourceType(held);
        double now = drink ? npc.ThirstAt(hours) : npc.HungerAt(hours);
        int after = ObjectUse.ConsumeLevel(world, resource, drink ? ObjectEffectTargets.Thirst : ObjectEffectTargets.Hunger);
        if (now >= after) return Result<Unit>.Fail($"{PlayerCommands.Conflict} hold: {npc.Name} está sem {(drink ? "sede" : "fome")}");
        world.Invention!.Carry(npc.Id.Value, held, -1, Hands.Own);
        if (drink) npc.SetThirst(after, hours); else npc.SetHunger(after, hours);
        world.RecordResourceConsumed(resource, 1);
        if (drink) world.InventionTally.PackDrunk++; else world.InventionTally.PackEaten++;
        return Result<Unit>.Ok(Unit.Value);
    }
}
