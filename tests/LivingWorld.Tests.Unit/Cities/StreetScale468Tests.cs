using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#468: os três cenários autorados têm mapa para a cidade em metros reais. Nenhum volta à planta e à rua de antes da #214, e com a água em
/// rio, lago e brejo (#215) o mundo do menu tem chão para o celeiro do tamanho da turma.</summary>
public class StreetScale468Tests
{
    public static TheoryData<string> Authored => new() { "default.json", "periods/medieval.json", "periods/sandbox-casal.json" };

    private static WorldState Load(string file)
    {
        var result = ScenarioLoaderV2.LoadWorld(File.ReadAllText(PathOf(file)));
        Assert.True(result.IsSuccess, result.Error);
        return result.Value.World;
    }

    private static string PathOf(string file) => Path.Combine([SandboxFixtures.RepoRoot(), "scenarios", .. file.Split('/')]);

    private static IEnumerable<CellCoord> CellsOf(Building b) =>
        b.Position is { } at ? BuildingFootprintGenerator.Generate(b).Select(c => new CellCoord(c.Cell.X + at.X, c.Cell.Y + at.Y)) : [];

    [Theory]
    [MemberData(nameof(Authored))]
    public void An_authored_scenario_uses_the_default_sizes_and_streets_of_four_to_six_metres(string file)
    {
        var written = JsonNode.Parse(File.ReadAllText(PathOf(file)))!["CityLayout"]?.AsObject();
        Assert.False(written?.ContainsKey("Sizes") ?? false, "o cenário não troca a tabela de tamanhos");

        var layout = Load(file).CityRules.EffectiveLayout();

        Assert.Equal(CityLayoutRules.Default.Sizes, layout.Sizes);
        Assert.InRange(layout.StreetWidthCells * WorldScale.CellMeters, 4.0, 6.0);
    }

    [Theory]
    [MemberData(nameof(Authored))]
    public void Every_building_of_an_authored_scenario_stands_inside_the_map_off_the_street_and_off_the_neighbour(string file)
    {
        var world = Load(file);
        var streets = world.ActiveCities().SelectMany(c => CityStreets.Of(world, c).Cells).ToHashSet();
        Assert.NotEmpty(world.Buildings);

        var taken = new Dictionary<CellCoord, long>();
        foreach (var building in world.Buildings)
            foreach (var cell in CellsOf(building))
            {
                Assert.True(world.Map.TryGetCell(cell, out var ground) && !ground.HasWater, $"prédio {building.Id.Value} em {cell}");
                Assert.False(streets.Contains(cell), $"prédio {building.Id.Value} no meio da rua em {cell}");
                Assert.True(taken.TryAdd(cell, building.Id.Value), $"prédios {building.Id.Value} e {taken.GetValueOrDefault(cell)} em {cell}");
            }
    }

    [Fact]
    public void The_suburb_house_measures_ten_and_a_half_by_nine_metres_and_the_shops_are_at_least_six_metres_wide()
    {
        var world = Load("periods/sandbox-casal.json");

        foreach (var building in world.Buildings)
        {
            var cells = CellsOf(building).ToList();
            double width = (cells.Max(c => c.X) - cells.Min(c => c.X) + 1) * WorldScale.CellMeters;
            double depth = (cells.Max(c => c.Y) - cells.Min(c => c.Y) + 1) * WorldScale.CellMeters;
            if (building.BuildingTypeId < 0) Assert.Equal((9.0, 10.5), (Math.Min(width, depth), Math.Max(width, depth)));
            else Assert.True(Math.Min(width, depth) >= 6.0, $"loja {building.Id.Value}: {width} × {depth} m");
        }
    }

    /// <summary><c>CityLayout.PathLotsKeepFrontYard</c>: sem o campo, a busca de lote por vereda punha a porta de quatro casas do bairro dando direto na rua, sem calçada. Com ele fica uma só, a que
    /// o motor já aperta de propósito quando falta terra (<c>LotTerms.AtLevel</c>).</summary>
    [Fact]
    public void Suburb_houses_keep_the_sidewalk_in_front_and_without_the_field_four_doors_open_on_the_street()
    {
        int OnTheStreet(bool field)
        {
            var root = JsonNode.Parse(File.ReadAllText(PathOf("periods/sandbox-casal.json")))!;
            if (!field) root["CityLayout"]!.AsObject().Remove("PathLotsKeepFrontYard");
            var world = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value.World;
            var streets = world.ActiveCities().SelectMany(c => CityStreets.Of(world, c).Cells).ToHashSet();
            return world.Buildings.Count(b => b.BuildingTypeId < 0 && streets.Contains(LivingWorld.Simulation.Players.PlayerGround.DoorOf(b)!.Value.Doorstep));
        }

        Assert.Equal((1, 4), (OnTheStreet(true), OnTheStreet(false)));
    }

    /// <summary>Mundo salvo antes do campo (sem ele no JSON) reabre igual, e mundo que não o usa nem o escreve.</summary>
    [Fact]
    public void A_world_saved_before_the_front_yard_field_reopens_with_the_same_content()
    {
        Assert.DoesNotContain("PathLotsKeepFrontYard", WorldSnapshot.Serialize(MenuWorlds.Load("vila-pequena", 7).World));

        var saved = JsonNode.Parse(WorldSnapshot.Serialize(Load("periods/sandbox-casal.json")))!;
        Assert.True(Strip(saved) > 0);

        var reopened = JsonNode.Parse(WorldSnapshot.Serialize(WorldSnapshot.Deserialize(saved.ToJsonString())));

        Assert.True(JsonNode.DeepEquals(saved, reopened));

        static int Strip(JsonNode? node) => node switch
        {
            JsonObject o => (o.Remove("PathLotsKeepFrontYard") ? 1 : 0) + o.ToList().Sum(p => Strip(p.Value)),
            JsonArray list => list.Sum(Strip),
            _ => 0,
        };
    }

    /// <summary>Antes da #215 a poça de 1,5 m em toda parte deixava só o celeiro menor (9 × 12 m, <see cref="BuildingSizing.Compact"/>).</summary>
    [Theory]
    [InlineData("vila-pequena")]
    [InlineData("cidade-media")]
    [InlineData("grande-metropole")]
    [Trait("Speed", "Slow")]
    public void A_menu_world_has_a_barn_bigger_than_nine_by_twelve_metres(string period)
    {
        var world = MenuWorlds.Load(period, 1).World;
        var barns = world.Buildings.Where(b => BuildingSizes.UseOf(world, b.BuildingTypeId) == BuildingUse.Barn).ToList();
        Assert.NotEmpty(barns);

        double biggest = barns.Max(b => CellsOf(b).Count() * WorldScale.CellMeters * WorldScale.CellMeters);

        Assert.True(biggest > 9 * 12, $"{period}: maior celeiro com {biggest} m² em {barns.Count}");
    }
}
