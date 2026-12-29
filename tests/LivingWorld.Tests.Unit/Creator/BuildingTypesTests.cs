using System.Text.Json.Nodes;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Creator;

/// <summary>#46: o tipo de prédio que o autor cria tem nome, móveis e cômodos próprios, e alguém trabalha nele; sem o bloco o mundo é o de sempre.</summary>
public class BuildingTypesTests
{
    private const int TeaHouse = 100;

    private static string Scenario(bool named = true)
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "test-living-village.json")))!.AsObject();
        DefaultObjects.AddTo(root);
        root["LocationTypeIds"]!.AsArray().Add(TeaHouse);
        if (named) root["Descriptors"] = JsonNode.Parse($$$"""{"LocationType":[{"Id":{{{TeaHouse}}},"Name":"Casa de chá"}]}"""); // onde todo período diz os nomes (#732)
        root["Furnishings"]![TeaHouse.ToString()] = new JsonArray("counter", "table", "bench");
        root["LocationTypeByProfession"]!["3"] = TeaHouse;
        root["Recipes"]![TeaHouse.ToString()] = JsonNode.Parse("""{"Inputs":{},"Outputs":{"2":40},"MaxWorkersPerCycle":2}"""); // serve de beber e dá mais renda que a lavoura: alguém escolhe trabalhar ali (o bem 4 é a ferramenta da lavoura e só vale sob encomenda; a comida vem do campo)
        root["Workplaces"]!.AsArray().Add(JsonNode.Parse($$$"""{"LocationTypeId":{{{TeaHouse}}},"X":28,"Y":28,"Treasury":500000,"MaxVacancies":2,"Stock":{},"Prices":{"2":5}}"""));
        return root.ToJsonString();
    }

    private static WorldState Load(string scenario)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(scenario);
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value.World;
    }

    [Fact]
    public void An_own_type_has_its_furniture_and_people_who_work_there()
    {
        var world = Load(Scenario());

        var place = Assert.Single(world.Workplaces, w => w.LocationType.Id == TeaHouse);
        var building = world.FindBuilding(place.Building!.Value)!;
        Assert.Equal(["counter", "table", "bench"], HomeFurniture.Of(building, world.ObjectCatalog!).Select(p => p.Id));

        new WorldClock(ScenarioRunner.DefaultSystems()).Run(world, 24 * 10);
        Assert.NotEmpty(world.Workplaces.Single(w => w.Id == place.Id).Employees); // o ofício que se pôs ali vai trabalhar ali
    }

    [Fact]
    public void The_name_does_not_change_how_the_world_runs()
    {
        var (named, plain) = (Load(Scenario()), Load(Scenario(named: false)));

        Assert.Equal(WorldSnapshot.CanonicalHash(plain), WorldSnapshot.CanonicalHash(named)); // nome é apresentação
    }

    /// <summary>Um mundo sem nada do criador não grava campo novo: o que foi salvo antes da #46 abre e reconstrói o hash.</summary>
    [Fact]
    public void A_world_without_drawings_saves_none_of_the_new_fields()
    {
        var world = Load(Scenario(named: false));
        string saved = WorldSnapshot.Serialize(world);
        Assert.DoesNotContain("\"Plan\"", saved, StringComparison.Ordinal);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(saved)));
    }
}
