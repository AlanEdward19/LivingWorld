using System.Text.Json.Nodes;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Packs.Presentation;

namespace LivingWorld.Tests.Unit.Packs;

/// <summary>#1505: as cidades gêmeas do velocista: o que o dado delas pede ao motor (calçadão, pista, terrenos) e o que ele recusa.</summary>
public class TwinCities1505Tests
{
    [Theory]
    [InlineData("""{"kind":"lago","x":1,"y":1}""", "plots[0].kind")]
    [InlineData("""{"kind":"plaza","x":1,"y":1,"width":2}""", "plots[0].width")]
    [InlineData("""{"kind":"plaza","x":1,"y":1,"depth":500}""", "plots[0].depth")]
    [InlineData("""{"kind":"plaza","x":1,"y":1,"cor":"azul"}""", "cor")]
    public void A_wrong_plot_says_where(string plot, string where)
    {
        var read = PresentationLoader.Load(JsonNode.Parse("{\"Presentation\":{\"plots\":[" + plot + "]}}")!.AsObject());
        Assert.False(read.IsSuccess);
        Assert.Contains(where, read.Error);
    }

    [Fact]
    public void The_twin_cities_are_linked_and_their_walks_have_no_car_lane()
    {
        string map = PackFixtures.Edit(PackFixtures.Read("periods", "campina-do-poente.json"), root => root.Remove(PeriodPacks.Key));
        var world = PackFixtures.World(map).World;

        Assert.Contains("Centrolândia", world.ActiveCities().Select(c => c.Name));
        Assert.Contains("Pedra-Chave", world.ActiveCities().Select(c => c.Name));
        var walks = world.Map.Settlements.SelectMany(s => s.Walks ?? []).ToHashSet();
        Assert.NotEmpty(walks);
        Assert.All(walks, cell => Assert.Contains(cell, world.Map.Settlements.SelectMany(s => s.Streets)));

        // de uma cidade à outra sem sair da rua
        var streets = world.Map.Settlements.SelectMany(s => s.Streets).ToHashSet();
        var seen = new HashSet<CellCoord> { streets.First() };
        var next = new Queue<CellCoord>(seen);
        while (next.TryDequeue(out var at))
            foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                if (new CellCoord(at.X + dx, at.Y + dy) is var near && streets.Contains(near) && seen.Add(near)) next.Enqueue(near);
        foreach (var city in world.ActiveCities())
            Assert.Contains(seen, c => Math.Abs(c.X - city.Location.X) <= 12 && Math.Abs(c.Y - city.Location.Y) <= 12);
    }

    [Fact]
    public void From_one_bank_the_twin_is_seen_and_the_city_down_the_highway_is_not()
    {
        string map = PackFixtures.Edit(PackFixtures.Read("periods", "campina-do-poente.json"), root => root.Remove(PeriodPacks.Key));
        var world = PackFixtures.World(map).World;
        var city = world.ActiveCities().Single(c => c.Name == "Centrolândia");

        var scene = LivingScopeProjector.Build(world, new VisualScope(VisualScopeKind.City, city.Id.ToString()));
        var seen = scene.BuildingStates.Select(b => world.FindBuilding(new BuildingId(b.BuildingId))!.City).Distinct().Select(id => world.FindActiveCity(id)!.Name).Order();

        Assert.Equal(["Centrolândia", "Pedra-Chave"], seen);
    }
}
