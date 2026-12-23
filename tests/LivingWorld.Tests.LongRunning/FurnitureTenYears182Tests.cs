using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Objects;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.LongRunning;

/// <summary>#182: dez anos de vila (obras, casas novas, famílias que crescem): em todo prédio, nenhuma peça fora da planta, em andar que não existe, sobre a parede, a escada ou outra peça.</summary>
public class FurnitureTenYears182Tests
{
    [Theory]
    [InlineData("vila-pequena", 7UL)]
    [InlineData("vila-pequena", 42UL)]
    public void After_ten_years_no_piece_of_any_building_is_off_the_plan_on_a_wall_or_on_a_missing_floor(string period, ulong seed)
    {
        var (world, clock) = MenuWorlds.Load(period, seed);
        clock.Run(world, 10L * world.Calendar.MonthsPerYear * world.Calendar.DaysPerMonth * 24);

        int placed = 0;
        foreach (var building in world.Buildings)
        {
            var catalog = world.ObjectCatalog!;
            var layout = BuildingLayoutCache.Of(building).Layout;
            var rooms = BuildingRooms.Of(building, catalog);
            var occupied = new Dictionary<(int, CellCoord), string>();
            foreach (var piece in HomeFurniture.Of(building, catalog))
            {
                if (piece.Spot is not { } spot) continue;
                string where = $"{period} {seed}, prédio {building.Id.Value} (tipo {building.BuildingTypeId}), {piece.Id} em {spot}";
                Assert.True(spot.Floor >= 0 && spot.Floor < layout.Floors, $"{where}: andar inexistente");
                var floor = layout.FloorLayouts[spot.Floor].Cells.Where(c => c.Material == BuildingMaterial.Floor).Select(c => c.Cell).ToHashSet();
                var cells = FurnitureBody.Of(catalog.Find(piece.Id), spot.Cell, spot.Facing).Cells.ToList();
                foreach (var cell in cells)
                {
                    Assert.True(floor.Contains(cell), $"{where}: fora do piso (parede, escada ou fora da planta)");
                    Assert.True(occupied.TryAdd((spot.Floor, cell), piece.Id), $"{where}: em cima de outra peça");
                    foreach (var next in cells)
                        if (Math.Abs(next.X - cell.X) + Math.Abs(next.Y - cell.Y) == 1)
                            Assert.False(rooms.Blocked[spot.Floor].Contains(WallEdge.Between(cell, next)), $"{where}: atravessa uma parede");
                }

                placed++;
            }
        }

        Assert.True(placed > 50, $"só {placed} peças: o teste não pode passar vazio");
    }
}
