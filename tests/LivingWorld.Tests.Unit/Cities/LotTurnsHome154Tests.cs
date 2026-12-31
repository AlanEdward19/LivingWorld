using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#154: a casa sem lote gravado pode virar de lado quando ganha o lote (na virada do mês). A mobília, a beleza dos cômodos e a
/// resposta "cabe mais uma peça?" viram junto com as paredes, sem esperar o mundo ser reaberto.</summary>
public class LotTurnsHome154Tests
{
    [Fact]
    public void The_furniture_and_the_rooms_turn_with_the_house_that_gets_its_lot()
    {
        var (world, _) = Sandbox();
        var catalog = world.ObjectCatalog!;
        int turnedPieces = 0, turnedRooms = 0, turnedFits = 0, homes = 0;
        foreach (var type in world.Buildings.GroupBy(b => (b.BuildingTypeId, b.Shape)).Select(g => g.First()))
            foreach (int turn in new[] { 90, 180, 270 })
            {
                var home = Unplaced(type);
                int side = (BuildingFootprintGenerator.DerivedOrientation(home.Id, home.BuildingTypeId) + turn) % 360;
                var before = Answers(home, catalog); // alguém já dormiu nela: tudo guardado do lado antigo

                home.RecordLot(new CellCoord(10, 10), side, 0);
                var after = Answers(home, catalog);

                var fresh = Unplaced(type);
                fresh.RecordLot(new CellCoord(10, 10), side, 0);
                var expected = Answers(fresh, catalog);
                Assert.Equal(expected.Pieces, after.Pieces);
                Assert.Equal(expected.Rooms, after.Rooms);
                Assert.Equal(expected.Fits, after.Fits);
                homes++;
                if (before.Pieces != after.Pieces) turnedPieces++;
                if (before.Rooms != after.Rooms) turnedRooms++;
                if (before.Fits != after.Fits) turnedFits++;
            }
        // o caso existe na casa do jogo: sem virada de verdade o teste não provaria nada
        Assert.True(turnedPieces > 0 && turnedRooms > 0 && turnedFits > 0, $"{homes} casas viradas: mobília {turnedPieces}, cômodos {turnedRooms}, lugar para peça {turnedFits}");
    }

    /// <summary>A vila do menu salva antes de os prédios terem lote (na virada do mês a casa 13 vira de lado, com gente dormindo nela): a corrida
    /// direta e a que foi salva e reaberta logo depois seguem iguais. Antes, a direta seguia com a mobília do lado antigo e as duas já
    /// divergiam no primeiro dia.</summary>
    [Fact]
    public void A_run_and_the_same_run_saved_and_reopened_after_the_lots_agree()
    {
        int turned = 0;
        foreach (ulong seed in new ulong[] { 7, 1, 18 }) // poucas casas viram ao ganhar o lote (nenhuma na semente 7 desde o lenheiro, #189): três vilas
        {
            var (seeded, clock) = Village(seed);
            var json = JsonNode.Parse(WorldSnapshot.Serialize(seeded))!;
            foreach (var building in json["Buildings"]!.AsArray())
                foreach (var field in new[] { "Position", "Orientation", "CroftCells" }) building![field] = null;
            var world = WorldSnapshot.Deserialize(json.ToJsonString());
            var sides = world.Buildings.ToDictionary(b => b.Id, b => BuildingFootprintGenerator.DerivedOrientation(b.Id, b.BuildingTypeId));

            for (int hour = 0; hour < 31 * world.Calendar.HoursPerDay && world.Buildings.Any(b => sides.ContainsKey(b.Id) && b.Position is null); hour++)
                clock.Run(world, 1); // até a virada do mês: a reabertura é logo depois dela
            var homes = world.Households.Select(h => h.Dwelling).ToHashSet();
            turned += world.Buildings.Count(b => homes.Contains(b.Id) && sides.TryGetValue(b.Id, out int side) && b.Orientation is { } now && now != side);

            var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
            Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
            clock.Run(world, 3 * world.Calendar.HoursPerDay);
            Village(seed).Clock.Run(reopened, 3 * world.Calendar.HoursPerDay);
            Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
        }

        Assert.True(turned > 0, "nenhuma casa virou: o teste não mediu nada");
    }

    /// <summary>A vila pequena do menu com o catálogo de objetos do jogo.</summary>
    private static (WorldState World, WorldClock Clock) Village(ulong seed = 7)
    {
        var root = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor("vila-pequena"))!.AsObject();
        root["Seed"] = seed;
        DefaultObjects.AddTo(root);
        return Load(root);
    }

    /// <summary>O mundo da casa do jogo: tem mobília, pintura e loja no catálogo.</summary>
    private static (WorldState World, WorldClock Clock) Sandbox() => Load(SandboxFixtures.Parse());

    private static (WorldState World, WorldClock Clock) Load(JsonObject root)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value;
    }

    private static Building Unplaced(Building model) => new(model.Id, model.City, model.BuildingTypeId, 0, null, null, shape: model.Shape);

    private static (string Pieces, string Rooms, string Fits) Answers(Building home, ObjectCatalog catalog) => (
        string.Join('|', HomeFurniture.Of(home, catalog)),
        string.Join('|', BuildingLayoutCache.Of(home).GroundCells.OrderBy(c => c.Y).ThenBy(c => c.X).Select(c => $"{c}={RoomBeauty.At(home, catalog, 0, c)}")),
        string.Join('|', catalog.Home!.Items.Select(i => HomePlan.HasRoom(home, catalog, catalog.Home, new PlanGoal("t", i.Object, "", 1, [])))));
}
