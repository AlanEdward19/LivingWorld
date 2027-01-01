using System.Text.Json.Nodes;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1534: a loja que entra num mapa já feito (<c>Workplaces[].Late</c>) não muda a casa de ninguém: é erguida depois, no terreno que sobrou.</summary>
public class LateShops1534Tests
{
    [Theory]
    [InlineData("sandbox-casal")]
    [InlineData("altos-do-varal")]
    [InlineData("vale-da-brasa")]
    [InlineData("campina-do-poente")]
    [InlineData("porto-aurora")]
    [InlineData("serra-clara")]
    [InlineData("ladeira-das-andorinhas")]
    public void The_new_shops_leave_every_house_as_it_was(string map)
    {
        string json = File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "periods", map + ".json"));
        var (before, after) = (Homes(SandboxFixtures.WithoutNewShops(JsonNode.Parse(json)!.AsObject())), Homes(JsonNode.Parse(json)!.AsObject()));
        Assert.NotEmpty(before);
        Assert.Equal(before, after);

        static List<string> Homes(JsonObject root)
        {
            var open = new LivingWorld.Api.Packs.PackLibrary(null).Open(root.ToJsonString());
            Assert.True(open.IsSuccess, open.Error);
            var loaded = ScenarioLoaderV2.LoadWorld(open.Value!);
            Assert.True(loaded.IsSuccess, loaded.Error);
            var world = loaded.Value.World;
            return world.Buildings.Where(b => b.BuildingTypeId < 210).OrderBy(b => b.Id.Value)
                .Select(b => $"{b.Id.Value} {b.BuildingTypeId} {b.Position} {b.Orientation} {string.Join(",", HomeFurniture.Of(b, world.ObjectCatalog!).Select(p => $"{p.Id}@{p.Spot}"))}").ToList();
        }
    }

    [Fact]
    public void A_late_place_keeps_its_turn_in_the_list_and_late_is_true_or_false()
    {
        var root = SandboxFixtures.Parse();
        root["Workplaces"]![1]!["Late"] = true;
        var world = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value.World;
        Assert.Equal(root["Workplaces"]!.AsArray().Select(w => w!["LocationTypeId"]!.GetValue<int>()), world.Workplaces.Select(w => w.LocationType.Id)); // o emprego aponta o lugar pela posição
        Assert.Equal(world.Workplaces.Select(w => w.Id.Value).Order(), world.Workplaces.Select(w => w.Id.Value));
        Assert.True(world.Workplaces[1].Building!.Value.Value > world.Workplaces[2].Building!.Value.Value);

        root["Workplaces"]![1]!["Late"] = "depois";
        Assert.Contains("Workplaces[].Late", ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Error);
    }
}
