using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Invention;

/// <summary>O que a pessoa leva nas mãos (a madeira da obra, a água do processo, o que o jogador pegou), numa porta só (#176). Sem
/// <see cref="Domain.Invention.CargoRules"/>, o campo de sempre do <see cref="Npc"/>. Com ela, a carga das mãos é uma linha do mesmo
/// inventário do que vai no recipiente (<see cref="InventionLedger.Carried"/>), com a marca de quem ela é: pesa e ocupa junto, cai junto
/// no chão com quem morre e nunca é desarrumada em casa como se fosse o lanche.</summary>
public static class Hands
{
    /// <summary>De quem é a linha: o lanche e a água da pessoa; o que leva nas mãos; o material de obra (já saiu da conta do estoque
    /// quando foi pego: <c>RecordResourceConsumed</c> da AD-195).</summary>
    /// O insumo do frete (#179) é de quem o comprou e segue na conta do estoque.
    public const byte Pack = 0, Own = 1, Work = 2, Freight = 3;

    internal static bool OneInventory(WorldState world) => world.InventionOn && world.InventionRules!.Cargo is not null;

    /// <summary>O recurso e a quantidade nas mãos; (0, 0) = vazias.</summary>
    public static (int ResourceId, long Quantity) Of(WorldState world, Npc npc)
    {
        if (npc.IsCarrying) return (npc.CarriedResourceId, npc.CarriedQuantity);
        if (world.InventionRules?.Cargo is null || world.Invention is not { Carried.Count: > 0 } ledger) return (0, 0);
        int i = ledger.HandsIndex(npc.Id.Value);
        return i < 0 ? (0, 0) : (ledger.Carried[i].ResourceId, ledger.Carried[i].Quantity);
    }

    /// <summary>De quem é o que leva nas mãos: <see cref="Own"/> ou <see cref="Work"/>.</summary>
    internal static byte OwnerOf(WorldState world, Npc npc) =>
        !npc.IsCarrying && world.Invention is { Carried.Count: > 0 } ledger && ledger.HandsIndex(npc.Id.Value) is >= 0 and var i ? ledger.Carried[i].Owner : Own;

    public static bool Busy(WorldState world, Npc npc) => Of(world, npc).Quantity > 0;

    public static Result<Unit> PickUp(WorldState world, Npc npc, ResourceType resource, long quantity, long capacity, byte owner = Own)
    {
        if (!OneInventory(world)) return npc.PickUp(resource, quantity, capacity);
        if (quantity <= 0) return Result<Unit>.Fail("CarriedQuantity: deve ser > 0");
        if (Busy(world, npc)) return Result<Unit>.Fail("carry: NPC já transporta um recurso");
        if (quantity > capacity) return Result<Unit>.Fail("carry: excede capacidade");
        world.Invention!.Carry(npc.Id.Value, resource.Id, (int)Math.Min(int.MaxValue, quantity), owner);
        return Result<Unit>.Ok(Unit.Value);
    }

    /// <summary>Junta ao que já leva nas mãos, se for o mesmo recurso e couber.</summary>
    public static Result<Unit> Add(WorldState world, Npc npc, ResourceType resource, long quantity, long capacity)
    {
        if (!OneInventory(world)) return npc.AddCarried(resource, quantity, capacity);
        var (held, had) = Of(world, npc);
        if (had == 0) return PickUp(world, npc, resource, quantity, capacity);
        if (npc.IsCarrying) return npc.AddCarried(resource, quantity, capacity); // o que já levava quando a regra ligou
        if (held != resource.Id) return Result<Unit>.Fail("carry: NPC já transporta outro recurso");
        if (quantity <= 0 || had + quantity > capacity) return Result<Unit>.Fail("carry: excede capacidade");
        int i = world.Invention!.HandsIndex(npc.Id.Value);
        world.Invention.Carry(npc.Id.Value, resource.Id, (int)quantity, world.Invention.Carried[i].Owner);
        return Result<Unit>.Ok(Unit.Value);
    }

    /// <summary>Larga o que leva nas mãos e diz o que era; mãos vazias = (0, 0).</summary>
    public static (int ResourceId, long Quantity) Take(WorldState world, Npc npc)
    {
        if (npc.IsCarrying) return npc.TakeCarried();
        var taken = Of(world, npc);
        if (taken.Quantity == 0) return (0, 0);
        int i = world.Invention!.HandsIndex(npc.Id.Value);
        world.Invention.Carry(npc.Id.Value, taken.ResourceId, -(int)taken.Quantity, world.Invention.Carried[i].Owner);
        return taken;
    }

    public static Result<Unit> GiveTo(WorldState world, Npc npc, Household household)
    {
        var (resource, quantity) = Take(world, npc);
        if (quantity <= 0) return Result<Unit>.Fail("carry: nada em trânsito");
        household.Deposit(new ResourceType(resource), quantity);
        return Result<Unit>.Ok(Unit.Value);
    }
}
