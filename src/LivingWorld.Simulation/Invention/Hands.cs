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

    /// <summary>#1228: a marca do que ficou pousado em casa (a madeira da obra, o insumo do frete) enquanto a pessoa saiu para outra coisa.
    /// Segue sendo a linha dela, mas não pesa, não ocupa e não está nas mãos.</summary>
    public const byte Laid = 8;

    /// <summary>De quem é a linha, esteja nas mãos ou pousada em casa.</summary>
    internal static byte Kind(byte owner) => (byte)(owner & ~Laid);

    internal static bool IsLaid(byte owner) => (owner & Laid) != 0;

    /// <summary>#1228: saindo de casa. Para o trabalho ou o frete leva a carga; para qualquer outra coisa a deixa em casa: com ela nas mãos não
    /// se traz água nem compra, e quem mora só morria de fome com dinheiro no bolso. O corpo que um jogador conduz leva sempre: quem escolhe é ele.</summary>
    internal static void AtTheDoor(WorldState world, Npc npc)
    {
        if (world.Invention is not { Carried.Count: > 0 } ledger || world.InventionRules?.Cargo is not { SetsLoadDown: not false }) return;
        if (npc.ControllerId is not null || npc.TravelPurpose == LivingWorld.Domain.Behavior.ActionType.Work
            || LivingWorld.Simulation.Economy.Supply.Freight.OnTheWay(world, npc)) Lift(world, npc);
        else if (ledger.HandsIndex(npc.Id.Value) is >= 0 and var i && ledger.Carried[i] is { Owner: Work or Freight } load) Mark(ledger, load, (byte)(load.Owner | Laid));
    }

    /// <summary>O corpo conduzido anda pelas próprias pernas, sem a porta do motor: se está em casa, pega o que ficou pousado ali.</summary>
    internal static void OnTheWayOut(WorldState world, Npc npc)
    {
        if (npc.ControllerId is null || world.Invention is not { Carried.Count: > 0 } ledger || ledger.LaidIndex(npc.Id.Value) < 0) return;
        if (npc.Household is { } h && world.FindHousehold(h) is { } home && npc.CurrentLocation == home.Location
            || LivingWorld.Simulation.Objects.CriticalNeeds.AtHomeNow(world, npc)) Lift(world, npc);
    }

    /// <summary>Pega de volta o que deixou pousado em casa; de mãos cheias, fica para a próxima.</summary>
    internal static void Lift(WorldState world, Npc npc)
    {
        if (world.Invention is not { Carried.Count: > 0 } ledger || ledger.LaidIndex(npc.Id.Value) is not (>= 0 and var i) || Busy(world, npc)) return;
        Mark(ledger, ledger.Carried[i], Kind(ledger.Carried[i].Owner));
    }

    private static int LaidIndex(WorldState world, Npc npc, int resource, byte kind) =>
        world.Invention is { Carried.Count: > 0 } ledger ? ledger.CarriedIndex(npc.Id.Value, resource, (byte)(kind | Laid)) : -1;

    /// <summary>Deixou em casa uma carga deste recurso (quem a espera no lote ou na oficina continua a esperar).</summary>
    internal static bool LeftAtHome(WorldState world, Npc npc, int resource, byte kind = Work) => LaidIndex(world, npc, resource, kind) >= 0;

    /// <summary>A viagem acabou: devolve quanto havia dela, pousado em casa (sem passar pelas mãos, que podem estar cheias) ou nas mãos; 0 = nada.</summary>
    internal static long TakeBack(WorldState world, Npc npc, int resource, byte kind = Work)
    {
        if (LaidIndex(world, npc, resource, kind) is >= 0 and var i)
        {
            var load = world.Invention!.Carried[i];
            world.Invention.Carry(load.NpcId, load.ResourceId, -load.Quantity, load.Owner);
            return load.Quantity;
        }
        return Of(world, npc).ResourceId == resource ? Take(world, npc).Quantity : 0;
    }

    /// <summary>#1228: a pessoa trocou de casa ou ficou sem ela. O que tinha pousado na de antes não aparece na nova, longe dali.</summary>
    internal static void LeftHouse(WorldState world, Npc npc, HouseholdId? before)
    {
        if (world.Invention is not { Carried.Count: > 0 } ledger || ledger.LaidIndex(npc.Id.Value) < 0) return;
        SettleLaid(world, npc, before is { } id ? world.FindHousehold(id) : null);
    }

    /// <summary>#1228: a casa inteira muda de lugar, e a despensa vai com ela.</summary>
    internal static void HouseMoves(WorldState world, Household home, CellCoord to)
    {
        if (to == home.Location || world.Invention is not { Carried.Count: > 0 } ledger) return;
        foreach (var id in home.Members)
            if (ledger.LaidIndex(id.Value) >= 0 && world.FindNpc(id) is { IsAlive: true } npc) SettleLaid(world, npc, home);
    }

    /// <summary>Quem está em casa sai com a carga nas mãos, se cabe; o resto fica na despensa, ou no largo se ali não mora mais ninguém. A viagem
    /// que a esperava acaba como a de quem morreu no caminho.</summary>
    private static void SettleLaid(WorldState world, Npc npc, Household? home)
    {
        var ledger = world.Invention!;
        if (home is not null && npc.CurrentLocation == home.Location) Lift(world, npc);
        while (ledger.LaidIndex(npc.Id.Value) is >= 0 and var i)
        {
            var load = ledger.Carried[i];
            var resource = new ResourceType(load.ResourceId);
            ledger.Carry(load.NpcId, load.ResourceId, -load.Quantity, load.Owner);
            if (home is { IsEmpty: false }) home.Deposit(resource, load.Quantity);
            else if (world.FindCity(npc.City) is { } city) city.DepositStock(resource, load.Quantity);
            else ledger.Carry(load.NpcId, load.ResourceId, load.Quantity); // fora de cidade não há largo: segue com ele, como o lanche
            if (Kind(load.Owner) == Work) world.RecordResourceProduced(resource, load.Quantity); // volta à conta do estoque
        }
    }

    private static void Mark(InventionLedger ledger, LivingWorld.Domain.Invention.CarriedLoad load, byte owner)
    {
        ledger.Carry(load.NpcId, load.ResourceId, -load.Quantity, load.Owner);
        ledger.Carry(load.NpcId, load.ResourceId, load.Quantity, owner);
    }

    internal static bool OneInventory(WorldState world) => world.InventionOn && world.InventionRules!.Cargo is not null;

    /// <summary>O recurso e a quantidade nas mãos; (0, 0) = vazias.</summary>
    public static (int ResourceId, long Quantity) Of(WorldState world, Npc npc)
    {
        if (npc.IsCarrying) return (npc.CarriedResourceId, npc.CarriedQuantity);
        if (world.Invention is not { Carried.Count: > 0 } ledger) return (0, 0); // #1452: sem a regra da carga, só a coisa que um jogador tirou da mochila
        int i = ledger.HandsIndex(npc.Id.Value);
        return i < 0 ? (0, 0) : (ledger.Carried[i].ResourceId, ledger.Carried[i].Quantity);
    }

    /// <summary>De quem é o que leva nas mãos: <see cref="Own"/> ou <see cref="Work"/>.</summary>
    internal static byte OwnerOf(WorldState world, Npc npc) =>
        !npc.IsCarrying && world.Invention is { Carried.Count: > 0 } ledger && ledger.HandsIndex(npc.Id.Value) is >= 0 and var i ? ledger.Carried[i].Owner : Own;

    public static bool Busy(WorldState world, Npc npc) => Of(world, npc).Quantity > 0;

    public static Result<Unit> PickUp(WorldState world, Npc npc, ResourceType resource, long quantity, long capacity, byte owner = Own)
    {
        if (!OneInventory(world) && !Busy(world, npc)) return npc.PickUp(resource, quantity, capacity);
        if (quantity <= 0) return Result<Unit>.Fail("CarriedQuantity: deve ser > 0");
        if (Busy(world, npc)) return Result<Unit>.Fail("carry: NPC já transporta um recurso");
        if (quantity > capacity) return Result<Unit>.Fail("carry: excede capacidade");
        world.Invention!.Carry(npc.Id.Value, resource.Id, (int)Math.Min(int.MaxValue, quantity), owner);
        return Result<Unit>.Ok(Unit.Value);
    }

    /// <summary>Junta ao que já leva nas mãos, se for o mesmo recurso e couber.</summary>
    public static Result<Unit> Add(WorldState world, Npc npc, ResourceType resource, long quantity, long capacity)
    {
        if (!OneInventory(world) && (npc.IsCarrying || !Busy(world, npc))) return npc.AddCarried(resource, quantity, capacity);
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
