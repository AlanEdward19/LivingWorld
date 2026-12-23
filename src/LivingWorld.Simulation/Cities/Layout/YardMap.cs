using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cities.Layout;

/// <summary>#674 (AD-428): os quintais cercados e os caminhos de porta dos prédios com posição gravada: função pura dos prédios, do mapa e
/// das regras (nada no snapshot). O quintal é o do lote que o cliente desenha (<see cref="CityStreets.LotOf"/>), menos o que virou planta ou
/// passagem de outro prédio quando faltou terra: ali não há cerca.</summary>
internal sealed class YardMap
{
    /// <summary>Célula de quintal cercado → prédio dono (o de menor id, se dois lotes a declaram).</summary>
    public Dictionary<CellCoord, long> Fenced { get; } = [];

    /// <summary>Células do caminho da porta de cada prédio até a rua (ou só a soleira, sem caminho).</summary>
    public HashSet<CellCoord> Paths { get; } = [];

    /// <summary>Os quintais dos prédios concluídos até <paramref name="tick"/> (em horas do mundo), em ordem de id.</summary>
    public static YardMap Of(WorldState world, long tick)
    {
        var map = new YardMap();
        var layout = world.CityRules.EffectiveLayout();
        if (!layout.Enabled || layout.Streets.OpenYards) return map;
        var grounds = new Dictionary<LivingWorld.Domain.Shared.CityId, CityGround>();
        List<(Building Building, CellCoord Origin)>? yards = null;
        foreach (var building in world.Buildings.OrderBy(b => b.Id.Value))
        {
            if (building.Position is not { } origin || building.CompletedAtTick > tick || world.FindCity(building.City) is not { } city) continue;
            if (!grounds.TryGetValue(building.City, out var ground)) grounds[building.City] = ground = new CityGround();
            ground.Add(BuildingFootprintGenerator.Generate(building), origin, building.CroftCells ?? 0, CityStreets.Of(world, city), world.Map, layout);
            if (building.CroftCells > 0) (yards ??= []).Add((building, origin));
        }

        foreach (var ground in grounds.Values) map.Paths.UnionWith(ground.Passages);
        if (yards is null) return map;
        foreach (var (building, origin) in yards)
        {
            var footprint = BuildingFootprintGenerator.Generate(building);
            var cells = new CellCoord[footprint.Count];
            for (int i = 0; i < cells.Length; i++) cells[i] = footprint[i].Cell;
            var set = cells.ToHashSet();
            foreach (var local in LotGeometry.CroftOf(cells, set, LotGeometry.DoorOf(footprint, set).Facing, building.CroftCells!.Value))
            {
                var cell = new CellCoord(local.X + origin.X, local.Y + origin.Y);
                if (map.Paths.Contains(cell) || !world.Map.TryGetCell(cell, out _)) continue;
                bool built = false;
                foreach (var ground in grounds.Values) built |= ground.Occupied.Contains(cell);
                if (!built) map.Fenced.TryAdd(cell, building.Id.Value);
            }
        }
        return map;
    }
}
