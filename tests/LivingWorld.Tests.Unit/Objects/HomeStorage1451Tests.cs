using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Api.Visual.Projection;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Objects;

/// <summary>#1451: «Pegar comida · Despensa» no meio de uma sala vazia: toda ação de casa sai de um objeto que se vê, no lugar dele, e toda casa que guarda comida
/// tem onde guardar.</summary>
public class HomeStorage1451Tests
{
    public static TheoryData<string> Worlds()
    {
        var all = new TheoryData<string>();
        foreach (var id in DefaultPeriodSeeder.PresetIds) all.Add(id);
        foreach (var id in new[] { "acampamento", "bairro", "sandbox-casal" }) all.Add(id);
        return all;
    }

    private static WorldState World(string period, Action<JsonNode>? edit = null)
    {
        var root = JsonNode.Parse(DefaultPeriodSeeder.PresetIds.Contains(period) ? DefaultPeriodSeeder.PayloadFor(period) : DefaultPeriodSeeder.DataPayloadFor(period)!)!;
        if ((int?)root["InitialPopulation"] > 80) root["InitialPopulation"] = 80; // a regra não depende do tamanho
        edit?.Invoke(root);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        loaded.Value.Clock.Run(loaded.Value.World, 24);
        return loaded.Value.World;
    }

    private static void Stand(WorldState world, Npc npc, LivingWorld.Domain.Cities.Buildings.Building home, int floor, CellCoord cell)
    {
        npc.SetCurrentAction(ActionType.Idle, world.CurrentDate.TotalHours);
        npc.EnterBuilding(home.Id, new FloorLevel(floor), new CellCoord(cell.X - home.Position!.Value.X, cell.Y - home.Position.Value.Y));
    }

    /// <summary>A varredura: de cada casa habitada, em cada canto do piso, o que se oferece da casa está num objeto desenhado ali, a até um passo.</summary>
    [Theory]
    [MemberData(nameof(Worlds))]
    public void Every_action_of_a_home_comes_from_an_object_one_can_see(string period)
    {
        var world = World(period);
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        int homes = 0, stocks = 0;
        foreach (var household in world.Households.Where(h => !h.IsEmpty && h.Dwelling is not null).OrderBy(h => h.Id.Value))
        {
            if (world.FindBuilding(household.Dwelling!.Value) is not { Position: { } origin } home || homes == 12) continue;
            if (household.Members.Select(world.FindNpc).FirstOrDefault(n => n is { IsAlive: true }) is not { } npc) continue;
            homes++;
            if (household.Stock.GetValueOrDefault(food) == 0) household.Deposit(food, 3);
            var plan = InteriorProjector.Build(world, home.Id).Value!;
            var drawn = plan.Objects!.Furniture.Where(p => p.Cell is not null).ToList();
            var place = HomeStorage.Of(world, household);
            Assert.NotNull(place);
            Assert.Contains(drawn, p => p.Id == place.Id && p.Floor == place.Floor && new CellCoord(origin.X + p.Cell!.Value.X, origin.Y + p.Cell.Value.Y) == place.Cell);
            Assert.Contains(plan.Objects.Catalog, o => o.Id == place.Id && o.Name == place.Name);

            bool offered = false;
            foreach (var floor in plan.Layout.FloorLayouts)
                foreach (var cell in floor.Cells.Where(c => c.Material == LivingWorld.Domain.Cities.Buildings.BuildingMaterial.Floor))
                {
                    var at = new CellCoord(origin.X + cell.Cell.X, origin.Y + cell.Cell.Y);
                    Stand(world, npc, home, floor.Level, at);
                    foreach (var offer in PlayerInteractions.Offers(world, npc).Where(o => o.Kind is "stock" or "bed"))
                    {
                        if (offer is { Kind: "bed", Label: "Chão" }) { Assert.Equal(at, new CellCoord(offer.X, offer.Y)); continue; } // dorme-se no chão, ali mesmo
                        Assert.NotEqual("", offer.Label);
                        Assert.Contains(drawn, p => p.Floor == floor.Level && new CellCoord(origin.X + p.Cell!.Value.X, origin.Y + p.Cell.Value.Y) == new CellCoord(offer.X, offer.Y));
                        Assert.True(place.Within(world, home, at, floor.Level), $"{period} casa {home.Id.Value}: {offer.Kind} oferecido longe do móvel");
                        offered |= offer.Kind == "stock";
                    }
                }

            if (offered) stocks++;
            npc.ExitBuilding();
        }

        Assert.True(homes > 0, "nenhuma casa habitada");
        var catalog = world.ObjectCatalog!;
        bool eatsFromIt = catalog.Objects.Any(o => o.Uses?.Any(u => u.Consumes is { Count: > 0 }) == true); // a geladeira: pega-se pelo uso dela, não por aqui
        if (!eatsFromIt) Assert.Equal(homes, stocks);
    }

    /// <summary>Casa sem móvel de guardar (o muito pobre): um saco no chão, num canto livre, desenhado e com a comida.</summary>
    [Fact]
    public void A_home_with_nothing_to_store_in_keeps_the_food_in_a_sack_on_the_floor()
    {
        var world = World("vila-pequena", root => root["Furnishings"] = new JsonObject { ["default"] = new JsonArray("table", "bench") });
        var household = world.Households.First(h => !h.IsEmpty && h.Dwelling is { } d && world.FindBuilding(d)?.Position is not null);
        var home = world.FindBuilding(household.Dwelling!.Value)!;
        var place = HomeStorage.Of(world, household)!;
        Assert.Null(place.Piece);
        var plan = InteriorProjector.Build(world, home.Id).Value!;
        var sack = Assert.Single(plan.Objects!.Furniture, p => p.Id == HomeStorage.Sack.Id);
        Assert.Single(plan.Objects.Furniture, p => p.Floor == 0 && p.Cell == sack.Cell); // num canto livre
        Assert.Contains(plan.Objects.Catalog, o => o.Id == HomeStorage.Sack.Id && o.Model is not null);
    }

    /// <summary>Casa abarrotada, sem móvel de guardar: ou o saco tem uma célula livre e a comida sai dele, ou não há lugar à vista e a ação não aparece.</summary>
    [Fact]
    public void A_packed_home_offers_food_only_from_a_place_one_can_see()
    {
        var world = World("vila-pequena", root => root["Furnishings"] = new JsonObject { ["default"] = new JsonArray([.. Enumerable.Repeat(0, 60).Select(_ => (JsonNode)"bench")]) });
        int homes = 0;
        foreach (var household in world.Households.Where(h => !h.IsEmpty && h.Dwelling is not null).OrderBy(h => h.Id.Value).Take(12))
        {
            if (world.FindBuilding(household.Dwelling!.Value) is not { Position: { } origin } home) continue;
            if (household.Members.Select(world.FindNpc).FirstOrDefault(n => n is { IsAlive: true }) is not { } npc) continue;
            homes++;
            household.Deposit(new ResourceType(world.EconomyRules.FoodResourceId), 3);
            var plan = InteriorProjector.Build(world, home.Id).Value!;
            var sacks = plan.Objects!.Furniture.Where(p => p.Id == HomeStorage.Sack.Id).ToList();
            var place = HomeStorage.Of(world, household);
            Stand(world, npc, home, 0, place?.Cell ?? origin);
            var stocks = PlayerInteractions.Offers(world, npc).Where(o => o.Kind == "stock").ToList();
            Assert.Equal(place is null ? 0 : 1, stocks.Count);
            Assert.Equal(place is null ? 0 : 1, sacks.Count);
        }
        Assert.True(homes > 0);
    }

    /// <summary>Do lado de fora, encostado na parede, a comida de dentro não se pega: nem oferta, nem saco na calçada.</summary>
    [Fact]
    public void Nothing_is_taken_through_the_wall()
    {
        var world = World("vila-pequena");
        int tried = 0;
        foreach (var household in world.Households.Where(h => !h.IsEmpty && h.Dwelling is { } d && HomeStorage.Planned(world, d)))
        {
            if (household.Members.Select(world.FindNpc).FirstOrDefault(n => n is { IsAlive: true }) is not { } npc) continue;
            household.Deposit(new ResourceType(world.EconomyRules.FoodResourceId), 3);
            household.CampAt(world.FindBuilding(household.Dwelling!.Value)!.Position!.Value); // dorme no canto da casa, junto da parede de fora
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    var at = new CellCoord(household.Location.X + dx, household.Location.Y + dy);
                    if (PlayerGround.BuildingIdAt(world, at) is not null) continue;
                    tried++;
                    npc.ExitBuilding();
                    npc.SetCurrentAction(ActionType.Idle, world.CurrentDate.TotalHours);
                    npc.MoveTo(at, world.CurrentDate.TotalHours);
                    Assert.DoesNotContain(PlayerInteractions.Offers(world, npc), o => o.Kind == "stock" && o.Id == household.Id.Value);
                }
        }
        Assert.True(tried > 0, "nenhuma casa com o canto na rua");
    }

    /// <summary>Uma parede de dentro entre o corpo e o móvel: do outro cômodo não se pega, ainda que a célula seja a vizinha.</summary>
    [Fact]
    public void Nothing_is_taken_from_the_next_room_through_the_inner_wall()
    {
        var world = World("vila-pequena");
        int tried = 0;
        foreach (var household in world.Households.Where(h => !h.IsEmpty && h.Dwelling is { } d && HomeStorage.Planned(world, d)).OrderBy(h => h.Id.Value))
        {
            if (household.Members.Select(world.FindNpc).FirstOrDefault(n => n is { IsAlive: true }) is not { } npc) continue;
            household.Deposit(new ResourceType(world.EconomyRules.FoodResourceId), 3);
            var home = world.FindBuilding(household.Dwelling!.Value)!;
            if (HomeStorage.Of(world, household) is not { Cells.Count: 1 } place) continue;
            var (origin, view) = (home.Position!.Value, InteriorProjector.Build(world, home.Id).Value!);
            foreach (var wall in view.Rooms![place.Floor].Walls)
            {
                var local = new CellCoord(place.Cell.X - origin.X, place.Cell.Y - origin.Y);
                if (wall.A != local && wall.B != local) continue;
                var beyond = wall.A == local ? wall.B : wall.A;
                tried++;
                Stand(world, npc, home, place.Floor, new CellCoord(origin.X + beyond.X, origin.Y + beyond.Y));
                Assert.DoesNotContain(PlayerInteractions.Offers(world, npc), o => o.Kind == "stock");
                Stand(world, npc, home, place.Floor, place.Cell); // do lado dele, sim
                Assert.Contains(PlayerInteractions.Offers(world, npc), o => o.Kind == "stock");
            }
            npc.ExitBuilding();
        }

        Assert.True(tried > 0, "nenhum móvel de guardar encostado numa parede de dentro");
    }

    /// <summary>Pegar da casa de outra família é furto, e a oferta diz de quem é.</summary>
    [Fact]
    public void Food_of_another_family_is_offered_as_theft_from_their_storage()
    {
        var world = World("vila-pequena");
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        var theirs = world.Households.First(h => !h.IsEmpty && h.Dwelling is not null && HomeStorage.Of(world, h) is not null);
        if (theirs.Stock.GetValueOrDefault(food) == 0) theirs.Deposit(food, 3);
        var thief = world.Npcs.First(n => n.IsAlive && n.Household is { } h && h != theirs.Id && world.FindHousehold(h)!.Dwelling != theirs.Dwelling && n.AgeYears(world.CurrentDate) >= 18);
        var place = HomeStorage.Of(world, theirs)!;
        Stand(world, thief, world.FindBuilding(theirs.Dwelling!.Value)!, place.Floor, place.Cell);

        var offer = Assert.Single(PlayerInteractions.Offers(world, thief), o => o.Kind == "stock" && o.Id == theirs.Id.Value);
        Assert.Equal(["steal"], offer.Verbs);
        Assert.Equal($"{place.Name} de outra família", offer.Label);
        Assert.Equal(place.Cell, new CellCoord(offer.X, offer.Y));
    }

    /// <summary>O móvel de um bloco só ganha nome e modelo na tela; o que o cenário modelou ou nomeou fica, e o catálogo do mundo não muda.</summary>
    [Fact]
    public void Plain_pieces_are_shown_with_a_name_and_a_model_and_the_world_keeps_its_catalog()
    {
        var world = World("vila-pequena");
        var shelf = world.ObjectCatalog!.Find("shelf")!;
        Assert.Null(shelf.Model);
        var dressed = ObjectLooks.Dressed(shelf);
        Assert.Equal(("Prateleira", "shelf"), (dressed.Name, dressed.Model!.Kind));
        Assert.Null(world.ObjectCatalog.Find("shelf")!.Model);
        var own = shelf with { Name = "Estante da vó", Model = new ObjectModel("bookshelf", [1, 0.3, 1.8]) };
        Assert.Equal((own.Name, own.Model), (ObjectLooks.Dressed(own).Name, ObjectLooks.Dressed(own).Model));
        foreach (var piece in world.ObjectCatalog.Objects.Where(o => o.Category != "resource")) Assert.NotNull(ObjectLooks.Dressed(piece).Model);
    }
}
