using System.Text.Json;
using LivingWorld.Api.Visual.Projection;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Integration.Stage4;

/// <summary>Fase 15.1, Stage 4, T18 (LWV-04.5): o marcador de prédio concluído expõe
/// <c>location</c>/<c>locationIsDerived</c> no fio camelCase que o cliente da cidade consome —
/// mesma origem que <see cref="BuildingPlacementResolver"/>, nunca só o anel do front.</summary>
public class CityBuildingMarkerContractTests
{
    private static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web);

    [Fact]
    public void Marker_json_exposes_camelCase_location_and_locationIsDerived()
    {
        var marker = new CityBuildingMarker(
            new BuildingId(8), 2, new CellCoord(4, -2), LocationIsDerived: true, Orientation: 270);

        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(marker, Wire));
        var root = doc.RootElement;

        Assert.Equal(4, root.GetProperty("location").GetProperty("x").GetInt32());
        Assert.Equal(-2, root.GetProperty("location").GetProperty("y").GetInt32());
        Assert.True(root.GetProperty("locationIsDerived").GetBoolean());
        Assert.Equal(2, root.GetProperty("buildingTypeId").GetInt32());
        Assert.Equal(270, root.GetProperty("orientation").GetInt32());
    }

    [Fact]
    public void Authored_marker_json_sets_locationIsDerived_false()
    {
        var marker = new CityBuildingMarker(new BuildingId(3), 1, new CellCoord(9, 7), LocationIsDerived: false);

        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(marker, Wire));

        Assert.False(doc.RootElement.GetProperty("locationIsDerived").GetBoolean());
        Assert.Equal(9, doc.RootElement.GetProperty("location").GetProperty("x").GetInt32());
        Assert.Equal(7, doc.RootElement.GetProperty("location").GetProperty("y").GetInt32());
    }

    [Fact]
    public void Projector_marker_location_matches_BuildingPlacementResolver()
    {
        // #515: a casa nova, sem posição autorada, na própria vila. Antes era uma cidade nova "longe da vila" (AD-173), mas com os
        // prédios em metros (#214, AD-343) a vila de 80 ocupa o mapa (que tem o tamanho da população) e a cidade nova ficava colada
        // nela: o limite dela não absorve a casa (a folga até a vila) e o projetor, com razão, não a desenha.
        var world = ScenarioRunner.Create(seed: 18, initialPopulation: 80).World;
        var city = world.Cities.First();
        var building = new Building(world.NextBuildingIdAndAdvance(), city.Id, -1, 0);
        world.AddBuilding(building);

        var marker = Assert.Single(CityProjector.Build(world, city.Id).Value!.Buildings, m => m.Id == building.Id);
        Assert.True(marker.LocationIsDerived); // premissa: o lote é o que o motor escolhe, não a posição gravada
        // dynamic-city-growth, T3: mesmos bounds que CityProjector.Build resolve internamente (o limite crescido),
        // pra comparar com o mesmo contexto de ocupação.
        long population = CityPopulationQuery.Population(world, city.Id);
        var bounds = CityOccupancy.ResolveGrownBounds(world, city, population).Bounds;
        var resolved = BuildingPlacementResolver.Resolve(building, city, world, bounds);

        Assert.NotNull(resolved);
        Assert.Equal(resolved!.Value.Position, marker.Location);
        Assert.Equal(resolved.Value.IsDerived, marker.LocationIsDerived);
        Assert.Equal(resolved.Value.Orientation, marker.Orientation);
    }
}
