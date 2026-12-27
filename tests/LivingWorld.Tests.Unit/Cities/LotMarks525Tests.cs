using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Cities.Layout;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Performance;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#525 (custo): quem grava a posição (a família da semeadura, a obra) retoma a busca do lote do ponto em que a anterior provou que nada serve. O lote tem de ser o da busca desde o
/// começo, também quando o que barra muda (o alcance da vila cresce, o chão pisado): candidato só barrado não pode ser pulado para sempre.</summary>
public class LotMarks525Tests
{
    [Fact]
    public void Lot_found_from_the_marks_is_the_lot_of_a_search_from_scratch()
    {
        var (world, clock) = ScaleScenarioFixture.CreateWorld(42, 300);
        var city = world.ActiveCities().First();
        int type = world.Buildings.First(b => b.City == city.Id && CityOccupancy.IsDwelling(world, b.BuildingTypeId)).BuildingTypeId;
        LotProfile[] profiles = [LotProfile.UnknownHousehold, LotProfile.Workshop, new(true, true, 3, 10, 10), new(true, false, 9, 40, 10), new(true, false, 2, 1, 10)];
        int placed = 0;
        var lots = new HashSet<CellCoord>();
        for (int step = 0; step < 30; step++)
        {
            if (step % 10 == 9) clock.Run(world, 12); // o chão pisado muda entre uma busca e outra
            var profile = profiles[step % profiles.Length];
            // o alcance alterna entre o da vila de agora e o de uma vila maior: o que estava barrado deixa de estar, e volta a estar
            long reach = step % 4 == 3 ? 6_000 : 0;
            var warm = Find(world, city.Id.Value, type, profile, reach);
            var cold = Find(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)), city.Id.Value, type, profile, reach); // sem marco nenhum
            Assert.Equal(cold, warm);
            if (warm is not { } lot) continue;
            placed++;
            lots.Add(lot.Position);
            world.AddBuilding(new Building(world.NextBuildingIdAndAdvance(), city.Id, type, world.CurrentDate.TotalHours, lot.Position, lot.Orientation, croftCells: lot.Croft));
        }
        Assert.True(placed >= 20 && lots.Count == placed, $"o teste precisa de lotes achados, um em cada lugar ({placed}, {lots.Count})");
    }

    /// <summary>O que barra aparece perto do largo e some: a busca retomada do marco acha o lote da busca desde o começo, de frente para a rua e por caminho a pé, enquanto o chão enche.</summary>
    [Fact]
    public void Marks_survive_a_bar_that_comes_and_goes()
    {
        var (world, _) = ScaleScenarioFixture.CreateWorld(42, 60);
        var city = world.ActiveCities().First();
        var network = CityStreets.Of(world, city);
        var rules = world.CityRules.EffectiveLayout();
        int type = world.Buildings.First(b => b.City == city.Id && CityOccupancy.IsDwelling(world, b.BuildingTypeId)).BuildingTypeId;
        var options = Enumerable.Range(0, 4)
            .Select(r => new LotPlanner.Option(r * 90, BuildingFootprintGenerator.Generate(new BuildingId(1), type, r * 90))).ToArray();
        var ground = new CityGround();
        var center = network.Center;
        var rng = new Random(525);
        int skipped = 0, barredThenFree = 0;
        for (int level = 0; level < PlacementPolicy.StreetLevels; level++)
        {
            int street = 0, path = 0; // os marcos
            CellCoord? barredChoice = null; // o lote escolhido com a barreira: sem ela, o escolhido é outro, mais perto
            for (int step = 0; step < 24; step++)
            {
                int side = rng.Next(4, 30);
                var box = new CityBounds(new CellCoord(center.X - rng.Next(side), center.Y - rng.Next(side)), side, side);
                // sem barreira nos passos ímpares; nos pares, o chão de uma vizinha em volta do largo ou o alcance só de um lado dele
                var reach = new CityBounds(new CellCoord(center.X + 3, center.Y - 60), 120, 120);
                var seen = (step % 4) switch
                {
                    0 => ground.WithBar(new LotBar(null, [box])),
                    2 => ground.WithBar(new LotBar(null, [], reach)),
                    _ => ground,
                };

                var lot = LotPlanner.Find(seen, network, world.Map, rules, options, LotProfile.UnknownHousehold, level, street, out _, out int firm);
                Assert.Equal(LotPlanner.Find(seen, network, world.Map, rules, options, LotProfile.UnknownHousehold, level, 0, out _), lot);
                var foot = LotPlanner.FindViaPath(seen, network, world.Map, rules, options, LotProfile.UnknownHousehold, level, path, int.MaxValue, out _, out int pathFirm);
                Assert.Equal(LotPlanner.FindViaPath(seen, network, world.Map, rules, options, LotProfile.UnknownHousehold, level, 0, out _), foot);
                (street, path) = (Math.Max(street, firm), Math.Max(path, pathFirm));
                if (street > 0) skipped++;
                if (lot is not { } found) continue;
                if (step % 2 == 0) barredChoice = found.Origin;
                else if (barredChoice != found.Origin) barredThenFree++;
                if (step % 2 == 1) ground.Add(options[found.Orientation / 90].Footprint, found.Origin, found.Croft, network, world.Map, rules);
            }
        }
        Assert.True(skipped > 10 && barredThenFree > 0, $"o teste precisa de marcos em uso ({skipped}) e de lote barrado que volta a servir ({barredThenFree})");
    }

    /// <summary>#659 com os marcos: na vila já com prédios (e a faixa livre na frente e no fundo deles), o melhor lote barrado agora não é dado por perdido, e o que a faixa livre recusa
    /// não volta: aberta a barreira, a busca retomada do marco acha o mesmo lote de antes dela.</summary>
    [Fact]
    public void A_lot_barred_now_is_found_again_when_the_bar_opens()
    {
        var (world, _) = ScaleScenarioFixture.CreateWorld(42, 60);
        var city = world.ActiveCities().First();
        var network = CityStreets.Of(world, city);
        var rules = world.CityRules.EffectiveLayout();
        Assert.True(rules.EffectiveRowGap() > 0, "o teste precisa da faixa livre entre fileiras");
        int type = world.Buildings.First(b => b.City == city.Id && CityOccupancy.IsDwelling(world, b.BuildingTypeId)).BuildingTypeId;
        var options = Enumerable.Range(0, 4)
            .Select(r => new LotPlanner.Option(r * 90, BuildingFootprintGenerator.Generate(new BuildingId(1), type, r * 90))).ToArray();
        for (int level = 0; level < PlacementPolicy.StreetLevels; level++)
        {
            var ground = new CityGround();
            int mark = 0;
            for (int step = 0; step < 12; step++)
            {
                var free = LotPlanner.Find(ground, network, world.Map, rules, options, LotProfile.UnknownHousehold, level, mark, out _, out int firm);
                Assert.NotNull(free);
                var lot = free.Value;
                var cells = options[lot.Orientation / 90].Footprint.Select(c => new CellCoord(c.Cell.X + lot.Origin.X, c.Cell.Y + lot.Origin.Y)).ToArray();
                if (level < 2) Assert.DoesNotContain(cells, ground.Clearance.Contains);

                var barred = ground.WithBar(new LotBar(null, [new CityBounds(cells[0], 1, 1)]));
                var other = LotPlanner.Find(barred, network, world.Map, rules, options, LotProfile.UnknownHousehold, level, firm, out _, out int barredFirm);
                Assert.NotEqual(free, other);
                mark = Math.Max(mark, barredFirm);
                Assert.Equal(free, LotPlanner.Find(ground, network, world.Map, rules, options, LotProfile.UnknownHousehold, level, mark, out _));
                ground.Add(options[lot.Orientation / 90].Footprint, lot.Origin, lot.Croft, network, world.Map, rules);
            }
        }
    }

    private static (CellCoord Position, int Orientation, bool IsDerived, int Croft)? Find(WorldState world, Guid cityId, int type, LotProfile profile, long reach)
    {
        var city = world.ActiveCities().First(c => c.Id.Value == cityId);
        var bounds = CityOccupancy.ResolveGrownBounds(world, city, 300).Bounds;
        var candidate = new Building(new BuildingId(world.NextBuildingId), city.Id, type, world.CurrentDate.TotalHours);
        return BuildingPlacementResolver.ResolveLot(candidate, city, world, bounds, profile, 0, PlacementPolicy.LevelCount - 1, chooseOrientation: true, seedingPopulation: reach);
    }
}
