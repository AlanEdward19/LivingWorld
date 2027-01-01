using System.Text.Json.Nodes;
using LivingWorld.Domain.Objects;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Objects;

/// <summary>#1426: os modelos de veículo são dado; cada casa escolhe o seu pelo bolso, pela família, pelo ofício e pelo gosto dela, sempre o mesmo para o mesmo mundo; o mundo salvo com um carro só abre com todos.</summary>
public class Vehicles1426Tests
{
    private static WorldState World(string id = "campina-do-poente", Action<JsonObject>? edit = null)
    {
        string root = SandboxFixtures.RepoRoot();
        var node = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "scenarios", "periods", id + ".json")))!.AsObject();
        var packs = (node["Packs"] as JsonArray)?.Select(p => WorldPack.Parse(File.ReadAllText(Path.Combine(root, "scenarios", "packs", p!.ToString(), "pack.json"))).Value!).ToArray() ?? [];
        node.Remove("Packs");
        edit?.Invoke(node);
        var loaded = ScenarioLoaderV2.LoadWorld(WorldPackMerger.Apply(node.ToJsonString(), packs).Value!.Json);
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value.World;
    }

    private static HomeHaul Haul(WorldState world) => HomeFreight.HaulOf(world)!;

    private static List<OwnedVehicle?> Owned(WorldState world) => [.. world.Buildings.Select(b => b.Vehicle)];

    [Fact]
    public void Every_model_has_a_shape_a_place_to_sit_and_its_own_numbers()
    {
        var haul = Haul(World());
        Assert.Equal(11, haul.Fleet.Count);
        foreach (var v in haul.Fleet.Select(id => haul.Vehicle(id)!))
        {
            Assert.Null(VehicleLoader.Error(v, v.Id));
            Assert.NotEmpty(v.Shape!);
            Assert.Contains(v.UsePoints!, p => p.Name == "drive");
            Assert.True(v.MassKg > 0 && v.Seats > 0 && v.TurnRadiusM > 0 && v.SizeM is { Count: 3 });
        }

        Assert.Equal(11, haul.Fleet.Select(id => haul.Vehicle(id)!).Select(v => (v.SizeM![0], v.SizeM[1], v.MassKg)).Distinct().Count());
    }

    [Fact]
    public void Homes_pick_different_vehicles_and_the_same_world_picks_the_same()
    {
        var (one, two) = (World(), World());
        Assert.Equal(Owned(one), Owned(two));
        Assert.True(Owned(one).OfType<OwnedVehicle>().Select(v => v.Model).Distinct().Count() >= 3);
        var before = Owned(one);
        Vehicles.Hourly(one, one.CurrentDate.TotalMilliseconds + 3_600_000);
        Assert.Equal(before, Owned(one)); // quem já tem não troca
    }

    [Fact]
    public void The_worlds_share_one_catalog_of_models_and_what_a_world_declares_wins()
    {
        var root = SandboxFixtures.Parse();
        Assert.True(HomeLifeLoader.Extend(root).IsSuccess);
        var haul = root["Home"]!["haul"]!.AsObject();
        haul["vehicles"] = JsonNode.Parse("""[{"id":"car","name":"Meu","trunkKg":1,"trunkLiters":1,"mps":3},{"id":"sled","name":"Trenó","trunkKg":1,"trunkLiters":1,"mps":2}]""");
        haul["fleet"] = new JsonArray("car", "sled", "bus");
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var made = Haul(loaded.Value.World);
        Assert.Equal(["car", "sled", "bus"], made.Vehicles.Select(v => v.Id));
        Assert.Equal((3.0, null), (made.Vehicle("car")!.Mps, made.Vehicle("car")!.Shape));
        Assert.NotNull(made.Vehicle("bus")!.Shape);
    }

    [Theory]
    [InlineData("campina-do-poente")]
    [InlineData("noite-do-berco")]
    public void Buses_and_trucks_are_rare_even_among_the_trades_that_use_them(string id)
    {
        var world = World(id);
        Vehicles.Hourly(world, world.CurrentDate.TotalMilliseconds);
        var haul = Haul(world);
        var owned = Owned(world).OfType<OwnedVehicle>().ToList();
        int big = owned.Count(v => haul.Vehicle(v.Model)!.TradeOnly == true);
        Assert.True(owned.Count >= 10 && big * 5 <= owned.Count, $"{big} de {owned.Count}: {string.Join(", ", owned.Select(v => v.Model))}");
    }

    [Fact]
    public void The_road_goes_to_the_fuel_bill_by_the_model_and_an_unpaid_bill_keeps_the_car_home()
    {
        var world = World(edit: SandboxFixtures.WithCrash);
        long now = world.CurrentDate.TotalMilliseconds;
        var house = world.Households.First(h => h.Dwelling is not null && h.Members.Count > 0);
        var home = world.FindBuilding(house.Dwelling!.Value)!;
        var bill = world.CareersLedger().BillOf(house.Id.Value, "combustivel");
        if (bill is null) world.CareersLedger().AddBill(bill = new BillState { Household = house.Id.Value, Bill = "combustivel", NextIssueDay = 100 });

        home.Vehicle = new OwnedVehicle("bicycle", "3d7a5a", now);
        Vehicles.Burn(world, home, house.Id.Value, 10_000);
        Assert.Equal(0, bill.Usage);
        home.Vehicle = new OwnedVehicle("truck", "3d5a80", now);
        Vehicles.Burn(world, home, house.Id.Value, 10_000);
        Assert.Equal(2.2, bill.Usage, 6);

        Assert.Null(Vehicles.Dry(world, home, house.Id.Value));
        bill.Cut = true;
        Assert.NotNull(Vehicles.Dry(world, home, house.Id.Value));
        home.Vehicle = new OwnedVehicle("bicycle", "3d7a5a", now);
        Assert.Null(Vehicles.Dry(world, home, house.Id.Value)); // a bicicleta não depende da bomba
    }

    [Fact]
    public void A_poor_home_does_not_pick_what_it_cannot_pay_and_a_big_family_wants_seats()
    {
        var world = World();
        var haul = Haul(world);
        var rule = haul.Pick! with { IncomeMonths = 0, Taste = 0 };
        var house = world.Households.First(h => h.Dwelling is not null && h.Members.Count >= 2);
        var home = world.FindBuilding(house.Dwelling!.Value)!;
        long purse = house.Members.Sum(m => world.FindNpc(m)?.Wallet.Amount ?? 0);
        long cheapest = haul.Fleet.Select(id => haul.Vehicle(id)!).Where(v => v.TradeOnly != true).Min(v => v.Price ?? 0);
        var poor = haul.Vehicle(Vehicles.Pick(world, haul, rule, house, home, 0).Model)!;
        Assert.True(poor.Price <= Math.Max(purse, cheapest), $"{poor.Id} custa {poor.Price}, há {purse}");
        var rich = haul.Vehicle(Vehicles.Pick(world, haul, rule with { IncomeMonths = 120, Seat = 100 }, house, home, 0).Model)!;
        Assert.True(rich.Seats >= house.Members.Count(m => world.FindNpc(m) is { IsAlive: true }));
    }

    [Fact]
    public void A_world_saved_with_one_car_opens_with_every_model_and_the_choice_survives_the_save()
    {
        var world = World();
        var catalog = world.ObjectCatalog!;
        var old = catalog with { Home = catalog.Home! with { Haul = Haul(world) with { Pick = null, Fleet = ["car"], Vehicles = [.. Haul(world).Vehicles.Where(v => v.Id == "car")] } } };
        Assert.Single(old.Home!.Haul!.Vehicles);
        var now = Vehicles.Modern(old, "campina-do-poente")!.Home!.Haul!;
        Assert.Equal(Haul(world).Fleet, now.Fleet);
        Assert.Equal(Haul(world).Pick, now.Pick);
        Assert.All(now.Fleet, id => Assert.NotNull(now.Vehicle(id)!.Shape));
        Assert.Same(catalog, Vehicles.Modern(catalog, "campina-do-poente")); // quem já tem a frota fica como está
        Assert.Same(old, Vehicles.Modern(old, "altos-do-varal")); // e o mundo que não a pede também
        Assert.Same(old, Vehicles.Modern(old, null));

        Vehicles.Hourly(world, world.CurrentDate.TotalMilliseconds);
        var opened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(Owned(world), Owned(opened));
    }

    [Fact]
    public void Wrong_vehicle_data_is_refused_with_the_place_of_the_mistake()
    {
        var car = Haul(World()).Vehicle("sedan")!;
        var part = car.Shape![0];
        string? Say(VehiclePart p) => VehicleLoader.Error(car with { Shape = [p] }, "v");
        Assert.Null(Say(part));
        Assert.Contains("shape[0].shape", Say(part with { Shape = "torus" }));
        Assert.Contains("size", Say(part with { Size = [1, 2] }));
        Assert.Contains("material", Say(part with { Material = "agua" }));
        Assert.Contains("breaks", Say(part with { Breaks = "dent", StrengthJ = 0 }));
        Assert.Contains("taper", Say(part with { Taper = [9, 9, 0] }));
        Assert.Contains("seats", VehicleLoader.Error(car with { Seats = 0 }, "v"));
    }

    [Fact]
    public void An_authored_home_has_the_vehicle_its_author_gave_it()
    {
        var world = SandboxWorld("van");
        var marina = world.Npcs.Single(n => n.Name == "Marina");
        Assert.Equal("van", world.FindBuilding(world.FindHousehold(marina.Household!.Value)!.Dwelling!.Value)!.Vehicle!.Model);
        Assert.NotNull(ScenarioLoaderV2.LoadWorld(Authored("spaceship")).Error);
    }

    private static string Authored(string? model)
    {
        var root = SandboxFixtures.Parse();
        SandboxFixtures.WithCrash(root);
        if (model is not null) root["AuthoredHouseholds"]![0]!["Vehicle"] = model;
        return root.ToJsonString();
    }

    private static WorldState SandboxWorld(string? model) => ScenarioLoaderV2.LoadWorld(Authored(model)).Value.World;

    [Fact]
    public void Every_lived_in_home_starts_with_its_vehicle_and_no_bay_moves_in_the_first_hours()
    {
        var world = World();
        var bays = world.Households.Where(h => h.Members.Count > 0 && h.Dwelling is not null).Select(h => world.FindBuilding(h.Dwelling!.Value)!).Distinct().ToDictionary(b => b.Id, b => HomeFreight.FrontOf(world, b)?.Park);
        Assert.NotEmpty(bays);
        Assert.All(bays.Keys, id => Assert.NotNull(world.FindBuilding(id)!.Vehicle));
        Vehicles.Hourly(world, world.CurrentDate.TotalMilliseconds + 3_600_000);
        Assert.All(bays, b => Assert.Equal(b.Value, HomeFreight.FrontOf(world, world.FindBuilding(b.Key)!)?.Park));
    }

    /// <summary>A frota vale só onde o cenário a pede: os outros mundos seguem com o carro de sempre, e nenhuma casa deles ganha um veículo escolhido.</summary>
    [Theory]
    [InlineData("altos-do-varal")]
    [InlineData("vale-da-brasa")]
    [InlineData("sandbox-casal")]
    public void A_world_that_does_not_ask_keeps_its_one_car(string id)
    {
        var world = World(id);
        Vehicles.Hourly(world, world.CurrentDate.TotalMilliseconds);
        Assert.Equal((IReadOnlyList<string>)["car"], Haul(world).Fleet);
        Assert.All(Owned(world), Assert.Null);
        string saved = WorldSnapshot.Serialize(world);
        Assert.DoesNotContain("\"Vehicle\":", saved);
        var opened = WorldSnapshot.Deserialize(saved);
        Assert.Equal(saved, WorldSnapshot.Serialize(opened)); // o jogo salvo com um carro só abre igual
        Assert.Equal((IReadOnlyList<string>)["car"], Haul(opened).Fleet);
    }
}
