using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#456 (AD-341): a mochila da ficha é a carga do motor — o recipiente que a pessoa levou, cada conteúdo com peso e volume
/// da unidade do dado, e de volta às mãos quando ela desfaz a carga em casa. Ler não muda o mundo.</summary>
public class NpcPackViewTests
{
    private static readonly InventionRules Rules = InventionRules.Default with { PantryNeedsPresence = true };

    private static (WorldState World, Npc Npc, Household Home) Packed()
    {
        var world = ScenarioRunner.Create(1, costWeights: ScenarioRunner.RegionalCostWeights, inventionRules: Rules).World;
        var npc = world.Npcs.Where(n => n.IsAlive && n.Household is not null && n.AgeYears(world.CurrentDate) >= 20).OrderBy(n => n.Id.Value).First();
        var home = world.FindHousehold(npc.Household!.Value)!;
        var ledger = world.Invention!;
        var m = Rules.Materials.First(x => x.Formable && !x.CoatingOnly);
        var design = Design.Create([CarryInvention.NeedSized(m, 8000)!.Value], npc.Id.Value, 1, 0, 0, DesignOrigin.Invented);
        ledger.AddDesign(design);
        ledger.MarkCarryDesign(design.Id);
        ledger.Items.Add(new CraftedItem(ledger.NextItemId++, design.Id, home.Id.Value, npc.City, 1, long.MaxValue, 1000));
        ledger.Touch();
        home.Deposit(new ResourceType(world.EconomyRules.WaterResourceId), 50);
        home.Deposit(new ResourceType(world.EconomyRules.FoodResourceId), 50);
        long now = world.CurrentDate.TotalHours;
        PersonalCarry.PackForTrip(world, npc, home, 72, now);
        return (world, npc, home);
    }

    [Fact]
    public void Pack_after_leaving_with_food_and_water_weighs_each_content_by_the_unit_of_the_data()
    {
        var (world, npc, _) = Packed();
        var ledger = world.Invention!;

        var pack = NpcPackView.Of(world, npc)!;

        long expectedG = pack.Contents.Sum(c => (long)ledger.CarriedQuantity(npc.Id.Value, c.ResourceId) * Rules.UnitGramsOf(c.ResourceId));
        Assert.True(pack.Container == "carrier" && pack.ItemId == ledger.HeldBy(npc.Id.Value) && pack.Contents.Count == 2
            && pack.LoadG == expectedG && expectedG == ledger.CarriedGrams(npc.Id.Value, Rules) && pack.FilledMl <= pack.VolumeMl, $"{pack} {string.Join(";", pack.Contents)}");
    }

    [Fact]
    public void Pack_after_unpacking_at_home_is_bare_hands_and_empty()
    {
        var (world, npc, home) = Packed();
        PersonalCarry.Unpack(world, npc, home);

        var pack = NpcPackView.Of(world, npc)!;

        Assert.True(pack is { Container: "hands", Contents.Count: 0, ItemId: null } && pack.VolumeMl == Rules.HandsVolumeMl, $"{pack}");
    }

    [Fact]
    public void Pack_of_someone_back_from_the_well_with_more_water_than_hands_hold_is_the_household_vessel()
    {
        var world = ScenarioRunner.Create(1, costWeights: ScenarioRunner.RegionalCostWeights, inventionRules: Rules).World;
        var npc = world.Npcs.First(n => n.IsAlive && n.Household is not null);
        int water = world.EconomyRules.WaterResourceId;
        world.Invention!.Carry(npc.Id.Value, water, (int)(world.NaturalWaterRules.Fetch.VesselMl / Rules.UnitMlOf(water)));

        var pack = NpcPackView.Of(world, npc)!;

        Assert.True(pack is { Container: "vessel", ItemId: null } && pack.VolumeMl == world.NaturalWaterRules.Fetch.VesselMl && pack.FilledMl <= pack.VolumeMl, $"{pack}");
    }

    [Fact]
    public void Reading_the_pack_leaves_the_world_hash_unchanged()
    {
        var (world, npc, _) = Packed();
        string before = WorldSnapshot.CanonicalHash(world);

        _ = NpcPackView.Of(world, npc);

        Assert.Equal(before, WorldSnapshot.CanonicalHash(world));
    }
}
