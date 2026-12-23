using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Layout;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Tests.Shared.Cities;

/// <summary>#194: confere o lugar de um poço relendo o mundo, sem a regra que o escolheu: planta, porta e quintal de cada prédio de cada cidade,
/// rua, largo e água do mapa.</summary>
public static class WellSpots
{
    /// <summary>O que há de errado com um poço naquela célula; nulo se nada. <paramref name="ownYard"/>: a casa dona (-1 = da cidade).
    /// <paramref name="town"/>: só o traçado desta cidade conta como rua (a cidade-filha que nasce depois reserva o dela por cima do que já existe,
    /// casa ou poço, e ali a rua fica cortada), e não a reta até a trilha mais perto, que muda com o pisoteio e passa até por prédio (quem anda
    /// contorna); nulo = tudo, como na hora de cavar.</summary>
    public static string? Wrong(WorldState world, CellCoord cell, long ownYard, Guid? town = null)
    {
        if (!world.Map.TryGetCell(cell, out var ground)) return "fora do mapa";
        if (ground.HasWater) return "na água";
        bool inOwnYard = false;
        foreach (var city in world.ActiveCities())
        {
            if ((town is null || town == city.Id.Value) && CityStreets.Of(world, city).Contains(cell)) return "na rua ou no largo";
            foreach (var (building, origin, croft) in CityStreets.Placed(world, city))
            {
                if (Covers(building, origin, cell)) return $"no prédio {building.Id.Value}";
                if (Math.Max(Math.Abs(origin.X - cell.X), Math.Abs(origin.Y - cell.Y)) > 80) continue;
                var lot = CityStreets.LotOf(world, city, building, origin, croft);
                if (lot.FrontPath.Contains(cell)) return $"na porta do prédio {building.Id.Value}";
                if (town is null && lot.AccessCells?.Contains(cell) == true) return $"no caminho até a porta do prédio {building.Id.Value}";
                if (!lot.Croft.Contains(cell)) continue;
                if (building.Id.Value == ownYard) inOwnYard = true;
                else return $"no quintal do prédio {building.Id.Value}";
            }
        }
        return ownYard >= 0 && !inOwnYard ? "fora do quintal da casa dona" : null;
    }

    public static bool Covers(Building building, CellCoord origin, CellCoord cell) =>
        BuildingFootprintGenerator.Generate(building).Any(c => c.Cell.X + origin.X == cell.X && c.Cell.Y + origin.Y == cell.Y);
}
