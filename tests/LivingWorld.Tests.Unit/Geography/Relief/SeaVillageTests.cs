using System.Text.Json.Nodes;
using LivingWorld.Domain.Ecology;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Wildlife;

namespace LivingWorld.Tests.Unit.Geography.Relief;

/// <summary>#1427: o mundo com mar do menu (<c>scenarios/periods/enseada.json</c>): a vila, a praia, os bichos no lugar e na hora deles.</summary>
public sealed class SeaVillageTests
{
    private static readonly Lazy<WorldState> Shared = new(() => Load());

    private static WorldState Load(Action<JsonObject>? edit = null)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LivingWorld.slnx")) && !Directory.Exists(Path.Combine(dir.FullName, "scenarios"))) dir = dir.Parent;
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(dir!.FullName, "scenarios", "periods", "enseada.json")))!.AsObject();
        edit?.Invoke(root);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value.World;
    }

    private static SpeciesBody BodyOf(WorldState world, string species) => world.WildlifeRules!.Species.Single(s => s.Species == species);

    [Fact]
    public void Each_animal_starts_where_its_kind_lives()
    {
        var world = Shared.Value;
        var g = world.Map.Geology!;
        Assert.All(world.WildlifeRules!.Species, s => Assert.Contains(world.Fauna, a => a.Species == s.Species));
        Assert.All(world.Fauna, a =>
        {
            bool water = world.Map.CellAt(a.Position).HasWater;
            var habitat = BodyOf(world, a.Species).Habitat;
            if (habitat?.Medium == AnimalMedium.Water) Assert.True(water, $"{a.Species} fora da água");
            if ((habitat?.Medium ?? AnimalMedium.Land) == AnimalMedium.Land) Assert.False(water, $"{a.Species} na água");
            Assert.True(g.SeaDistanceM(a.Position) <= (habitat?.MaxSeaDistanceM ?? double.PositiveInfinity), $"{a.Species} longe do mar");
        });
    }

    [Fact]
    public void The_hour_moves_the_animals_and_sends_each_to_sleep_at_its_time()
    {
        var world = Shared.Value;
        var rabbits = world.Fauna.Where(a => a.Species == "rabbit").ToList();
        var body = BodyOf(world, "rabbit");
        long midnight = world.CurrentDate.TotalHours / world.Calendar.HoursPerDay * world.Calendar.HoursPerDay;
        var night = rabbits.Select(a => AnimalRoutine.Now(world, a, midnight + (body.SleepHour + 3) % 24, null)).ToList();
        var morning = rabbits.Select(a => AnimalRoutine.Now(world, a, midnight + body.WakeHour + 4, null)).ToList();
        var noon = rabbits.Select(a => AnimalRoutine.Now(world, a, midnight + body.WakeHour + 8, null)).ToList();
        Assert.All(night, n => Assert.Equal(AnimalActivity.Sleep, n.Activity));
        Assert.All(noon, n => Assert.NotEqual(AnimalActivity.Sleep, n.Activity));
        Assert.True(morning.Zip(noon).Count(p => p.First.Cell != p.Second.Cell) > rabbits.Count / 2, "ninguém mudou de pasto em quatro horas");
        Assert.Equal(noon, rabbits.Select(a => AnimalRoutine.Now(world, a, midnight + body.WakeHour + 8, null))); // a mesma pergunta, a mesma resposta
        int range = AnimalRoutine.RangeOf(body);
        Assert.All(rabbits.Zip(noon), p => Assert.True(Math.Abs(p.First.Position.X - p.Second.Cell.X) <= range && Math.Abs(p.First.Position.Y - p.Second.Cell.Y) <= range));
    }

    [Fact]
    public void Birds_fly_and_fish_swim()
    {
        var world = Shared.Value;
        long noon = world.CurrentDate.TotalHours / world.Calendar.HoursPerDay * world.Calendar.HoursPerDay + 11;
        var seen = world.Fauna.ToLookup(a => a.Species, a => AnimalRoutine.Now(world, a, noon, null).Activity);
        Assert.Contains(AnimalActivity.Fly, seen["seagull"]);
        Assert.Contains(AnimalActivity.Swim, seen["fish"]);
        Assert.DoesNotContain(AnimalActivity.Fly, seen["rabbit"]);
    }

    [Fact]
    public void Whoever_comes_close_makes_the_animal_run_or_hide()
    {
        var world = Load();
        long noon = world.CurrentDate.TotalHours / world.Calendar.HoursPerDay * world.Calendar.HoursPerDay + 11;
        var deer = world.Fauna.Where(a => a.Species == "deer").Select(a => (Animal: a, AnimalRoutine.Now(world, a, noon, null).Cell)).ToList();
        var walker = world.Npcs.First(n => n.IsAlive);
        var reactions = new HashSet<AnimalActivity?>();
        foreach (var (animal, cell) in deer)
        {
            walker.MoveTo(new CellCoord(cell.X + 1, cell.Y), noon);
            var (to, doing) = AnimalRoutine.Now(world, animal, noon, new PeopleNearby(world));
            reactions.Add(doing);
            if (doing == AnimalActivity.Flee) Assert.True(Math.Abs(to.X - walker.CurrentLocation.X) + Math.Abs(to.Y - walker.CurrentLocation.Y) > 3, "fugiu para perto");
            else Assert.Equal(AnimalActivity.Hide, doing);
        }
        Assert.Contains(AnimalActivity.Flee, reactions);
    }

    [Fact]
    public void Nobody_walks_into_the_deep_and_the_shallows_are_free()
    {
        var world = Shared.Value;
        var g = world.Map.Geology!;
        var cells = world.Map.Cells.Select(c => c.Coord).ToList();
        CellCoord Next(CellCoord c) => new(c.X, c.Y - 1);
        var brink = cells.First(c => g.IsSea(c) && !g.IsDeepSea(c) && g.IsDeepSea(Next(c)));
        var shore = cells.First(c => !g.IsWater(c) && g.IsSea(Next(c)) && !g.IsDeepSea(Next(c)));
        PlayerGround.Spot? Nothing(CellCoord _) => null;
        Assert.Contains("água funda", PlayerGround.TerrainRefusal(world, 0, null, brink, Next(brink), Nothing));
        Assert.Null(PlayerGround.TerrainRefusal(world, 0, null, Next(brink), brink, Nothing)); // quem caiu sai
        Assert.Null(PlayerGround.TerrainRefusal(world, 0, null, shore, Next(shore), Nothing));
    }

    [Fact]
    public void The_way_along_a_bay_goes_around_the_deep_water()
    {
        var world = Shared.Value;
        var g = world.Map.Geology!;
        var beach = world.Map.Cells.Select(c => c.Coord).Where(c => !g.IsWater(c) && g.SeaDistanceM(c) <= 3 && c.Y > 40).OrderBy(c => c.X).ToList();
        var (a, b) = (beach[0], beach[^1]);
        var way = StreetRoutes.PathOf(world, a, b);
        Assert.True(way.Count > 40);
        Assert.DoesNotContain(way, g.IsDeepSea);
        Assert.Equal(b, way[^1]);
    }

    [Theory]
    [InlineData("Look", """{"Body":"dragon"}""", "Look.Body")]
    [InlineData("Look", """{"LengthM":-1}""", "Look.LengthM")]
    [InlineData("Habitat", """{"FlyingShare":2}""", "Habitat.FlyingShare")]
    public void A_wrong_look_or_habitat_names_the_field(string block, string json, string field)
    {
        var error = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => Load(root => root["Wildlife"]!["Species"]![0]![block] = JsonNode.Parse(json)));
        Assert.Contains(field, error.Message);
    }

    [Fact]
    public void A_plant_and_an_animal_of_the_scenario_need_no_code()
    {
        var world = Load(root =>
        {
            root["Wildlife"]!["Plants"] = JsonNode.Parse("""[{"Id":"cacto","Form":"bush","HeightM":1.5,"Terrains":[2]}]""");
            root["Wildlife"]!["Species"]![0]!["Look"] = JsonNode.Parse("""{"Body":"bird","WingspanM":3}""");
            root["Wildlife"]!["Looks"] = JsonNode.Parse("""[{"Species":["deer","rabbit"],"Look":{"LengthM":2.5}}]""");
        });
        Assert.Equal("cacto", Assert.Single(NatureCatalog.PlantsOf(world)).Id);
        Assert.Equal(3, NatureCatalog.AnimalsOf(world).Single(a => a.Species == "rabbit").Look.WingspanM);
        Assert.Equal(2.5, NatureCatalog.AnimalsOf(world).Single(a => a.Species == "deer").Look.LengthM); // pelo nome, sem repetir o corpo
        Assert.NotEmpty(NatureCatalog.DefaultPlants);
    }
}
