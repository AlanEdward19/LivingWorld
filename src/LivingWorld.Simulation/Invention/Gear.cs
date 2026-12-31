using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Invention;

/// <summary>As peças que se levam para fora: o veículo de terra e a embarcação (#176). Sem <see cref="Domain.Invention.CargoRules"/>, a melhor
/// da casa serve a todos os moradores ao mesmo tempo, onde estiverem (como antes). Com ela, a peça está num lugar só: serve a quem a
/// levou ao sair de casa ou, em casa, a quem sai primeiro.</summary>
internal static class Gear
{
    private static bool OnePlace(WorldState world) => world.InventionRules!.Cargo is not null;

    private static bool AtHome(WorldState world, Npc npc, long householdId) =>
        world.FindHousehold(new HouseholdId(householdId)) is { } home && IsHome(world, npc, home);

    /// <summary>A pessoa está em casa: na célula dela ou em outra célula do mesmo prédio.</summary>
    internal static bool IsHome(WorldState world, Npc npc, Household home) => npc.CurrentLocation == home.Location
        || (home.Dwelling is { } dwelling && npc.Interior is not null
            && LivingWorld.Simulation.Cities.BuildingOccupancySystem.InOwnHome(world, npc, home, dwelling));

    internal static InventionLedger.Hauler HaulerOf(WorldState world, Npc? npc, long householdId)
    {
        var rules = world.InventionRules!;
        if (npc is null || !OnePlace(world)) return world.Invention!.BestHauler(householdId, rules);
        return world.Invention!.GearFor(npc.Id.Value, householdId, rules, 2, AtHome(world, npc, householdId)).Hauler;
    }

    internal static InventionLedger.Craft CraftOf(WorldState world, Npc? npc, long householdId)
    {
        var rules = world.InventionRules!;
        if (npc is null || !OnePlace(world)) return world.Invention!.BestCraft(householdId, rules);
        if (world.Invention!.BestCraftSpeed(householdId, rules) <= 0) return default;
        return world.Invention.GearFor(npc.Id.Value, householdId, rules, 0, AtHome(world, npc, householdId)).Craft;
    }

    /// <summary>O recipiente que a pessoa tem consigo ou, estando em casa, o melhor que ninguém da casa levou.</summary>
    internal static InventionLedger.Carrier CarrierOf(WorldState world, Npc npc, long householdId, out long itemId) =>
        world.Invention!.CarrierFor(npc.Id.Value, householdId, world.InventionRules!, !OnePlace(world) || AtHome(world, npc, householdId), out itemId);

    /// <summary>Ao sair de casa: leva a embarcação livre se há água no caminho e ela ajuda, e o veículo livre se vai buscar carga (compra,
    /// água, espólio) por um caminho que o comporta. Quem sai depois acha a casa sem eles.</summary>
    internal static void TakeAlong(WorldState world, Npc npc, Household home, CellCoord destination)
    {
        if (!OnePlace(world) || home.IsHomeless || (world.Invention!.Items.Count == 0 && world.Invention.Herd is not { Count: > 0 }) || !IsHome(world, npc, home)) return;
        var rules = world.InventionRules!;
        var ledger = world.Invention;
        long id = npc.Id.Value, house = home.Id.Value;
        if (FishingOuting.ShoreNow(world, npc) == destination && ledger.GearFor(id, house, rules, 0, atHome: true) is { ItemId: not 0 } fishing) ledger.HoldAlso(id, fishing.ItemId);
        if (ledger.BestCraftSpeed(house, rules) > 0 && StreetRoutes.WaterCells(world, npc.CurrentLocation, destination) is > 0 and var water)
        {
            var (_, craft, item) = ledger.GearFor(id, house, rules, 0, atHome: true);
            if (item != 0 && WaterCrossing.ExtraCost(world.Map, rules, water, craft.SpeedMmS) < WaterCrossing.ExtraCost(world.Map, rules, water, 0))
                ledger.HoldAlso(id, item);
        }
        // #178: a peça que hoje atravessa pelo ar mais depressa que a pé
        if (ledger.AirDesigns is not null && StreetRoutes.WaterCells(world, npc.CurrentLocation, destination) is > 0 and var over
            && AirCrossing.Of(world, npc, house, over, npc.CurrentLocation, destination, leaving: true) is { } aloft
            && aloft.ExtraCost < WaterCrossing.ExtraCost(world.Map, rules, over, 0)) ledger.HoldAlso(id, aloft.ItemId);
        if (LivingWorld.Simulation.Economy.Supply.WaterFetch.Outbound(world, npc) && Spill.ClosedBeatsJar(world, npc, home, destination)
            && PersonalCarry.RoomOf(world, npc).ItemId is not 0 and var closed) ledger.HoldAlso(id, closed);
        if (rules.Haul is not null) { Transport.TakeBest(world, npc, home, destination, Transport.WantedGrams(world, npc, home, destination)); return; } // #179
        if (!rules.LandVehicles || !ledger.BestHauler(house, rules).Exists) return;
        bool forLoad = npc.TravelPurpose == ActionType.Buy || LivingWorld.Simulation.Economy.Supply.WaterFetch.Outbound(world, npc)
            || Leavings.ErrandDestination(world, npc) is not null;
        if (!forLoad || !StreetRoutes.CartFits(world, home.Location, destination)
            || !LivingWorld.Simulation.Climate.WeatherNow.CartPasses(world, home.Location)) return;
        var (hauler, _, vehicle) = ledger.GearFor(id, house, rules, 2, atHome: true);
        if (vehicle != 0 && hauler.CapacityG > PersonalCarry.RoomOf(world, npc).WeightG) ledger.HoldAlso(id, vehicle);
    }

    /// <summary>Em casa: a peça que a pessoa trouxe e que era de outra casa (mudou-se com ela) passa a ser desta.</summary>
    internal static void Settle(WorldState world, Npc npc, Household home)
    {
        if (!OnePlace(world)) return;
        foreach (long item in world.Invention!.HeldItemsOf(npc.Id.Value)) world.Invention.GiveItem(item, home.Id.Value, home.City);
    }

    /// <summary>A casa se desfez: as peças dela vão com quem saiu por último (se vive) ou para a casa do herdeiro dele; sem ninguém, a peça se
    /// perde com a casa. Peça exposta segue no mercado e passa ao mesmo dono.</summary>
    internal static void HouseEnded(WorldState world, Household household)
    {
        if (!world.InventionOn || !OnePlace(world)) return;
        var ledger = world.Invention!;
        bool herd = ledger.HerdOf(household.Id.Value) is not null;
        List<CraftedItem>? items = null;
        foreach (var item in ledger.ItemsOf(household.Id.Value)) (items ??= []).Add(item);
        bool stored = false;
        foreach (var row in ledger.Stored) stored |= row.HouseholdId == household.Id.Value;
        if (items is null && !stored && !herd) return;
        var last = world.FindNpc(household.Head);
        var heir = last is null ? null : Population.Lifecycle.EstateSystem.HeirsOf(world, last).Find(n => n.Household is { } h && h != household.Id)?.Household;
        long keeper = last is { IsAlive: true, Household: { } now } && now != household.Id ? now.Value
            : heir is { } kin && world.FindHousehold(kin) is not null ? kin.Value : -1; // a casa 0 existe
        if (herd) DraftHerd.HouseEnded(world, household.Id.Value, keeper); // #179
        if (stored) world.InventionTally.MaterialGramsLost += ledger.MoveStored(household.Id.Value, keeper);
        if (items is null) return;
        bool gone = false;
        foreach (var item in items)
        {
            if (ledger.OutOfHouse(item.Id) && !item.ForSale) continue; // com quem a leva ou no chão
            if (last is { IsAlive: true } && last.Household is { } next && next != household.Id) ledger.GiveItem(item.Id, next.Value, last.City);
            else if (last is { IsAlive: true }) { ledger.TakeOffMarket(item.Id); ledger.HoldAlso(last.Id.Value, item.Id); } // sem casa: a peça à venda volta para a mão de quem a fez
            else if (heir is { } to && world.FindHousehold(to) is { } home) ledger.GiveItem(item.Id, to.Value, home.City);
            else { ledger.Items.RemoveAll(i => i.Id == item.Id); gone = true; }
        }
        if (!gone) return;
        ledger.Touch();
        foreach (int design in items.Select(i => i.DesignId).Distinct().Order()) InventionIntake.BuryIfLost(world, design, world.CurrentDate.TotalHours);
    }

    /// <summary>Peça gasta não fica nas mãos de ninguém.</summary>
    internal static void DropWorn(WorldState world)
    {
        var ledger = world.Invention!;
        if (!OnePlace(world) || ledger.Held is not { Count: > 0 } held) return;
        var alive = new HashSet<long>();
        foreach (var item in ledger.Items) alive.Add(item.Id);
        foreach (var h in held.ToList()) if (!alive.Contains(h.ItemId)) ledger.LetGo(h.NpcId, h.ItemId);
    }
}
