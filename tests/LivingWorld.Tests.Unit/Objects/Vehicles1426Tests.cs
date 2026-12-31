using System.Text.Json.Nodes;
using LivingWorld.Domain.Objects;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Objects;

/// <summary>#1426: os modelos de veículo são dado; cada casa escolhe o seu pelo bolso, pela família, pelo ofício e pelo gosto dela, sempre o mesmo para o mesmo mundo; o mundo salvo com um carro só abre com todos.</summary>
public class Vehicles1426Tests
{
    private static WorldState World(string id = "altos-do-varal")
    {
        string root = SandboxFixtures.RepoRoot();
        var node = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "scenarios", "periods", id + ".json")))!.AsObject();
        var packs = (node["Packs"] as JsonArray)?.Select(p => WorldPack.Parse(File.ReadAllText(Path.Combine(root, "scenarios", "packs", p!.ToString(), "pack.json"))).Value!).ToArray() ?? [];
        node.Remove("Packs");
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
        foreach (var v in haul.Vehicles)
        {
            Assert.Null(VehicleLoader.Error(v, v.Id));
            Assert.NotEmpty(v.Shape!);
            Assert.Contains(v.UsePoints!, p => p.Name == "drive");
            Assert.True(v.MassKg > 0 && v.Seats > 0 && v.TurnRadiusM > 0 && v.SizeM is { Count: 3 });
        }

        Assert.Equal(haul.Vehicles.Count, haul.Vehicles.Select(v => (v.SizeM![0], v.SizeM[1], v.MassKg)).Distinct().Count());
    }

    [Fact]
    public void Homes_pick_different_vehicles_and_the_same_world_picks_the_same()
    {
        var (one, two) = (World(), World());
        Assert.All(Owned(one), Assert.Null);
        Vehicles.Hourly(one, one.CurrentDate.TotalMilliseconds);
        Vehicles.Hourly(two, two.CurrentDate.TotalMilliseconds);
        Assert.Equal(Owned(one), Owned(two));
        Assert.True(Owned(one).OfType<OwnedVehicle>().Select(v => v.Model).Distinct().Count() >= 3);
        var before = Owned(one);
        Vehicles.Hourly(one, one.CurrentDate.TotalMilliseconds + 3_600_000);
        Assert.Equal(before, Owned(one)); // quem já tem não troca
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
        long cheapest = haul.Vehicles.Where(v => v.TradeOnly != true).Min(v => v.Price ?? 0);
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
        var car = Haul(world).Vehicle("car")!;
        var plain = new HomeVehicle(car.Id, "Carro", 111, car.TrunkLiters, car.Mps, car.Color, car.SizeM, car.Style);
        var old = catalog with { Home = catalog.Home! with { Haul = Haul(world) with { Pick = null, Fleet = ["car"], Vehicles = [plain] } } };
        var now = Vehicles.Modern(old)!.Home!.Haul!;
        Assert.Equal(11, now.Vehicles.Count);
        Assert.Equal(111, now.Vehicle("car")!.TrunkKg);
        Assert.NotNull(now.Vehicle("car")!.Shape);
        Assert.Same(catalog, Vehicles.Modern(catalog));

        Vehicles.Hourly(world, world.CurrentDate.TotalMilliseconds);
        var opened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(Owned(world), Owned(opened));
    }

    [Fact]
    public void Wrong_vehicle_data_is_refused_with_the_place_of_the_mistake()
    {
        var car = Haul(World()).Vehicle("car")!;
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
}
