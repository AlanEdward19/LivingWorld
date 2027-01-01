using System.Text.Json.Nodes;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Domain.Ecology;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Wildlife;
using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.Unit.Geography.Relief;

/// <summary>#1427: o mundo com mar do menu (<c>scenarios/periods/enseada.json</c>): a vila, a praia, os bichos no lugar e na hora deles.</summary>
public sealed class SeaVillageTests
{
    private static readonly Lazy<WorldState> Shared = new(() => Load());

    private static WorldState Load(Action<JsonObject>? edit = null)
    {
        var root = JsonNode.Parse(File.ReadAllText(RepoFolder.Of("scenarios", "periods", "enseada.json")))!.AsObject();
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
    public void Who_is_chased_keeps_running_away_and_goes_back_only_when_the_way_is_clear()
    {
        var world = Load();
        long noon = world.CurrentDate.TotalHours / world.Calendar.HoursPerDay * world.Calendar.HoursPerDay + 11;
        var walker = world.Npcs.First(n => n.IsAlive);
        static double Far(CellCoord a, CellCoord b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
        int runs = 0;
        foreach (var deer in world.Fauna.Where(a => a.Species == "deer"))
        {
            var memory = new FleeMemory();
            var at = AnimalRoutine.Now(world, deer, noon, null).Cell;
            var pasture = at;
            var from = new CellCoord(at.X - 2, at.Y);
            for (int k = 0; k < 6; k++) // a pessoa vai atrás: fica sempre a dois passos de onde ele acabou de parar, do lado de onde veio
            {
                walker.MoveTo(from, noon);
                var (to, doing) = memory.Now(world, deer, noon, new PeopleNearby(world));
                if (doing != AnimalActivity.Flee) break;
                Assert.True(Far(to, from) > Far(at, from), $"correu para mais perto: {at} para {to}, com gente em {from}");
                Assert.True((to.X - at.X) * (at.X - from.X) + (to.Y - at.Y) * (at.Y - from.Y) > 0, "passou por quem o persegue");
                runs++;
                var step = (X: Math.Sign(to.X - at.X), Y: Math.Sign(to.Y - at.Y));
                (at, from) = (to, new CellCoord(to.X - 2 * step.X, to.Y - 2 * step.Y));
            }
            walker.MoveTo(new CellCoord(0, 0), noon);
            Assert.Equal(pasture, memory.Now(world, deer, noon, new PeopleNearby(world)).Cell); // foi embora: volta a pastar
        }
        Assert.True(runs > 10, $"só {runs} fugas");
    }

    [Fact]
    public void Land_animals_do_not_cross_water_and_the_dolphin_stays_off_the_shallows_and_the_islets()
    {
        var world = Shared.Value;
        var g = world.Map.Geology!;
        long day = world.CurrentDate.TotalHours / world.Calendar.HoursPerDay * world.Calendar.HoursPerDay;
        int trips = 0;
        foreach (var animal in world.Fauna)
        {
            var body = BodyOf(world, animal.Species);
            var medium = body.Habitat?.Medium ?? AnimalMedium.Land;
            if (medium == AnimalMedium.Air) continue;
            for (int hour = 0; hour < 24; hour += 2)
            {
                var to = AnimalRoutine.Now(world, animal, day + hour, null).Cell;
                double steps = 4 * Math.Max(1, Math.Max(Math.Abs(to.X - animal.Position.X), Math.Abs(to.Y - animal.Position.Y)));
                for (int k = 0; k <= steps; k++)
                {
                    var cell = new CellCoord((int)Math.Round(animal.Position.X + (to.X - animal.Position.X) * k / steps), (int)Math.Round(animal.Position.Y + (to.Y - animal.Position.Y) * k / steps));
                    if (medium == AnimalMedium.Land) Assert.False(world.Map.CellAt(cell).HasWater, $"{animal.Species} na água em {cell}");
                    else if (animal.Species == "dolphin") Assert.True(g.SeaDepthM(cell) >= 2.5, $"golfinho em {g.SeaDepthM(cell):0.0} m de água, {cell}");
                    else Assert.True(world.Map.CellAt(cell).HasWater, $"peixe em terra em {cell}");
                }
                if (to != animal.Position) trips++;
            }
        }
        Assert.True(trips > 300, $"só {trips} idas");
    }

    [Fact]
    public void No_tree_grows_on_rock_on_the_cliff_or_where_the_waves_reach()
    {
        var world = Shared.Value;
        var g = world.Map.Geology!;
        var trees = world.Map.Cells.Select(c => c.Coord).Where(c => PlayerNature.TreeAt(world, c) is not null).ToList();
        Assert.True(trees.Count > 300, $"só {trees.Count} árvores");
        Assert.All(trees, c =>
        {
            Assert.False(g.HasBareRock(c), $"árvore na rocha em {c}");
            Assert.True(g.HeightM(c) - g.SeaLevelM >= 1.2, $"árvore rente à água em {c}");
            Assert.False(g.SeaDistanceM(c) < 40 && g.Slope(c) > 0.55, $"árvore no costão em {c}");
        });
    }

    [Fact]
    public void Who_falls_in_the_deep_goes_to_the_nearest_shore_and_every_rule_agrees()
    {
        var world = Shared.Value;
        var g = world.Map.Geology!;
        PlayerGround.Spot? Nothing(CellCoord _) => null;
        var land = world.Map.Cells.Select(c => c.Coord).First(c => !g.IsWater(c) && g.SeaDistanceM(c) is > 5 and < 20 && c.Y > 40);
        var deep = world.Map.Cells.Select(c => c.Coord).Where(g.IsDeepSea).ToList();
        foreach (var start in deep.Where((_, i) => i % 97 == 0))
        {
            var way = g.WayAshore(start);
            Assert.False(g.IsDeepSea(way[^1]));
            var at = start;
            foreach (var next in way)
            {
                Assert.Null(PlayerGround.TerrainRefusal(world, 0, null, at, next, Nothing));
                at = next;
            }
            if (way.Count > 1) Assert.Contains("água funda", PlayerGround.TerrainRefusal(world, 0, null, way[0], start, Nothing)); // de volta para o fundo, não
            Assert.Equal(way, StreetRoutes.PathOf(world, start, land).Skip(1).Take(way.Count)); // quem o motor anda sai pelo mesmo caminho
        }
        // o menor caminho do mapa também não entra no fundo, e a ilha não se alcança a pé
        var beach = world.Map.Cells.Select(c => c.Coord).Where(c => !g.IsWater(c) && g.SeaDistanceM(c) <= 3 && g.SameShore(c, land)).OrderBy(c => c.X).ToList();
        Assert.DoesNotContain(MapPathfinder.ShortestPath(world.Map, beach[0], beach[^1]).Value!, g.IsDeepSea);
        var islet = world.Map.Cells.Select(c => c.Coord).First(c => !g.IsWater(c) && !g.SameShore(c, land));
        Assert.False(MapPathfinder.IsReachable(world.Map, land, islet));
        Assert.False(MapPathfinder.ShortestPath(world.Map, land, islet).IsSuccess);
    }

    [Fact]
    public void The_card_of_an_animal_says_what_the_scene_shows()
    {
        var world = Load();
        long now = world.CurrentDate.TotalHours;
        var walker = world.Npcs.First(n => n.IsAlive);
        int startled = 0;
        foreach (var rabbit in world.Fauna.Where(a => a.Species == "rabbit").Take(10))
        {
            var pasture = AnimalRoutine.Now(world, rabbit, now, null);
            walker.MoveTo(new CellCoord(pasture.Cell.X + 1, pasture.Cell.Y), now);
            var scene = ObservableProjector.Animals(new ObservableContext(world), _ => true).Single(a => a.Id == rabbit.Id.Value);
            var card = Assert.IsType<AnimalEntityState>(EntityInspectionQuery.Inspect(world, "animal", rabbit.Id.Value.ToString(), PresentationNames.None, null)!.State).Animal;
            Assert.Equal((scene.Position, scene.Activity), (card.Position, card.Activity));
            if (scene.Activity != pasture.Activity?.ToString()) startled++;
        }
        Assert.True(startled > 0, "ninguém se assustou: a prova não provou nada");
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
    [InlineData("Habitat", """{"MinWaterDepthM":-1}""", "Habitat.MinWaterDepthM")]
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

    /// <summary>A flora do catálogo é escolha do mundo: a Enseada a pede; quem não pede fica com a cobertura de chão de sempre, e os bichos ficam.</summary>
    [Fact]
    public void Only_the_world_that_asks_shows_the_catalog_plants()
    {
        Assert.Same(NatureCatalog.DefaultPlants, NatureCatalog.PlantsOf(Shared.Value));
        var silent = Load(root => root["Wildlife"]!.AsObject().Remove("CatalogPlants"));
        Assert.Empty(NatureCatalog.PlantsOf(silent));
        Assert.NotEmpty(NatureCatalog.AnimalsOf(silent));
    }

    /// <summary>Os três bichos da Ladeira das andorinhas (#1371) têm corpo próprio: nenhum cai no bicho de quatro patas que sai só do peso.</summary>
    [Fact]
    public void The_three_animals_of_the_wizard_world_have_their_own_bodies()
    {
        string json = File.ReadAllText(RepoFolder.Of("scenarios", "periods", "ladeira-das-andorinhas.json"));
        var wild = WildlifeScenarioLoader.Load(json, EconomyScenarioLoader.Load(json).Value!);
        Assert.True(wild.IsSuccess, wild.Error);
        AnimalLook Look(string species) => NatureCatalog.LookOf(species, wild.Value!.Rules.Species.Single(s => s.Species == species), wild.Value.Rules.Looks);
        Assert.True(Look("lebre-de-lume") is { Body: "quadruped", Hops: true, Ears: > 0.3 });
        Assert.True(Look("potro-de-neblina") is { Body: "quadruped", HeightM: > 1, Neck: > 0.3 });
        Assert.True(Look("serpe-do-telhado") is { Body: "serpent", WingspanM: > 0 and < 1.1, Tail: > 1, HeightM: < 0.3 });
    }
}
