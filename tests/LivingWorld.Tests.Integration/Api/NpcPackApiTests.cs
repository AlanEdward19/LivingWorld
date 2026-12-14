using System.Text.Json.Nodes;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Invention;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Api;

/// <summary>#456 (AD-341): <c>GET /npcs/{id}</c> traz a mochila de verdade — quem saiu de casa com comida e água leva o recipiente
/// e os dois conteúdos, com nome do período; quem não leva nada vem de mãos vazias e lista vazia. Leitura pura: o mundo não muda.</summary>
public sealed class NpcPackApiTests : IClassFixture<LivingWorldApiFactory>
{
    private readonly LivingWorldApiFactory _factory;

    public NpcPackApiTests(LivingWorldApiFactory factory) => _factory = factory;

    private WorldState World => _factory.Services.GetRequiredService<WorldHost>().Current;

    private static List<Npc> Adults(WorldState world) => world.Npcs
        .Where(n => n.IsAlive && n.Household is not null && n.AgeYears(world.CurrentDate) >= 20).OrderBy(n => n.Id.Value).ToList();

    private static void GiveContainer(WorldState world, Npc owner)
    {
        var ledger = world.Invention!;
        var m = world.InventionRules!.Materials.First(x => x.Formable && !x.CoatingOnly);
        var design = Design.Create([CarryInvention.NeedSized(m, 8000)!.Value], owner.Id.Value, 1, 0, 0, DesignOrigin.Invented);
        ledger.AddDesign(design);
        ledger.MarkCarryDesign(design.Id);
        ledger.Items.Add(new CraftedItem(ledger.NextItemId++, design.Id, owner.Household!.Value.Value, owner.City, 1, long.MaxValue, 1000));
        ledger.Touch();
    }

    private async Task<JsonNode> PackOf(long id) =>
        JsonNode.Parse(await _factory.CreateClient().GetStringAsync($"/npcs/{id}"))!["pack"]!;

    [Fact]
    public async Task Pack_of_someone_who_left_home_with_food_and_water_lists_the_container_and_both_contents()
    {
        _factory.ResetCanonicalWorld();
        var world = World;
        var npc = Adults(world)[0];
        var home = world.FindHousehold(npc.Household!.Value)!;
        GiveContainer(world, npc);
        int water = world.EconomyRules.WaterResourceId, food = world.EconomyRules.FoodResourceId;
        home.Deposit(new ResourceType(water), 50);
        home.Deposit(new ResourceType(food), 50);
        long now = world.CurrentDate.TotalHours;
        PersonalCarry.PackForTrip(world, npc, home, 72, now);
        int carriedWater = world.Invention!.CarriedQuantity(npc.Id.Value, water), carriedFood = world.Invention.CarriedQuantity(npc.Id.Value, food);
        Assert.True(carriedWater > 0 && carriedFood > 0, $"o cenário não arrumou a saída: água {carriedWater}, comida {carriedFood}");
        string before = WorldSnapshot.CanonicalHash(world);

        var pack = await PackOf(npc.Id.Value);

        var contents = pack["contents"]!.AsArray();
        Assert.True(
            pack["container"]!.GetValue<string>() == "carrier" && pack["itemId"]!.GetValue<long>() == world.Invention.HeldBy(npc.Id.Value)
            && contents.Count == 2
            && contents.Any(c => c!["resourceId"]!.GetValue<int>() == water && c["quantity"]!.GetValue<long>() == carriedWater && c["liquid"]!.GetValue<bool>())
            && contents.Any(c => c!["resourceId"]!.GetValue<int>() == food && c["quantity"]!.GetValue<long>() == carriedFood)
            && pack["loadG"]!.GetValue<long>() > 0 && pack["capacityG"]!.GetValue<long>() >= pack["loadG"]!.GetValue<long>()
            && WorldSnapshot.CanonicalHash(world) == before,
            pack.ToJsonString());
    }

    [Fact]
    public void Named_pack_gives_each_content_the_resource_name_of_the_period()
    {
        var dto = new NpcPackDto("hands", false, 20_000, 2000, 1500, 1000, [new NpcPackItemDto(2, 1, 2000, 1000, true, false)]);
        var names = PresentationNames.None with { Resources = new Dictionary<int, string> { [2] = "água" } };
        var sheet = LivingWorld.Simulation.Cities.Queries.NpcInspectionQuery.Inspect(World, World.Npcs.First(n => n.IsAlive).Id).Value! with { Pack = dto };

        var named = EntityInspectionQuery.Named(sheet, names);

        Assert.Equal("água", named.Pack!.Contents[0].Name);
    }

    [Fact]
    public async Task Pack_of_someone_carrying_nothing_is_bare_hands_with_an_empty_list()
    {
        _factory.ResetCanonicalWorld();
        var world = World;
        var npc = world.Npcs.First(n => n.IsAlive && !n.IsCarrying && world.Invention!.HeldBy(n.Id.Value) == 0 && !world.Invention.CarriesAnything(n.Id.Value));

        var pack = await PackOf(npc.Id.Value);

        Assert.True(pack["container"]!.GetValue<string>() == "hands" && pack["contents"]!.AsArray().Count == 0
            && pack["capacityG"]!.GetValue<long>() == world.InventionRules!.FootCarryKg * 1000L && pack["itemId"] is null, pack.ToJsonString());
    }
}
