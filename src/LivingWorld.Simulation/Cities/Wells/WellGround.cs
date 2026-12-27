using System.Runtime.CompilerServices;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities.Layout;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cities.Wells;

/// <summary>#194: o chão do poço, dos dois lados. Onde ele pode nascer: terra seca em que se constrói, fora de mina, gruta, rua, largo, prédio, passagem da porta até a rua e
/// quintal alheio, de qualquer cidade. E o que ele toma: o prédio novo não sobe sobre poço nem sobre a obra de um
/// (<see cref="With"/>, no chão da busca de quem grava a posição; prédio que já existe nunca muda de lugar por causa dele).</summary>
internal sealed class WellGround
{
    private readonly WorldState _world;
    private (StreetNetwork Streets, CityGround Ground)[]? _cities;
    private Dictionary<CellCoord, int> _crofts = [];

    /// <summary>O chão de agora; vale enquanto nada é construído. Só lê as cidades quando alguém pergunta por uma célula.</summary>
    public WellGround(WorldState world) => _world = world;

    private (StreetNetwork Streets, CityGround Ground)[] Read()
    {
        _crofts = CroftsOf(_world);
        return [.. _world.ActiveCities().OrderBy(c => c.Id.Value).Select(c => (CityStreets.Of(_world, c), CityStreets.GroundOf(_world, c)))];
    }

    /// <summary>Uma obra de água cabe ali. <paramref name="yards"/>: quantos quintais podem cobrir a célula (0 = o da cidade, fora de todos;
    /// 1 = o do próprio lote, sem outro por cima).</summary>
    public bool Free(CellCoord cell, int yards)
    {
        if (!_world.Map.TryGetCell(cell, out var ground) || !_world.Map.IsBuildable(ground)) return false; // água e, na serra (#308), encosta íngreme
        if (HillGround.Takes(_world, cell) || _world.Mines?.KeepsClear(cell) == true) return false; // boca e leito de gruta, mina e a volta dela
        _cities ??= Read();
        var state = StreetRoutes.StateOf(_world);
        if (state.Owner[cell.Y * state.W + cell.X] != 0 || _crofts.GetValueOrDefault(cell) > yards) return false;
        if (_world.StreetRules.LotsAvoidTrodden && _world.Ground!.SurfaceAt(cell) != GroundSurface.None) return false; // o caminho de todos
        foreach (var (streets, land) in _cities)
            if (streets.Contains(cell) || land.Occupied.Contains(cell) || land.Passages.Contains(cell) || (yards == 0 && land.Crofts.Contains(cell))) return false;
        foreach (var taken in CellsOf(_world)) if (taken == cell) return false;
        return !DoorWaysOf(_world).Contains(cell);
    }

    private sealed class DoorWayMemo
    {
        public (long Routes, long Layout, int Buildings) At = (-1, -1, -1);
        public readonly HashSet<CellCoord> Cells = [];
    }

    private static readonly ConditionalWeakTable<WorldState, DoorWayMemo> DoorWays = new();

    /// <summary>Por onde se entra em cada prédio de fato (AD-185): da porta ao caminho mais perto, que muda com o pisoteio e nem sempre é a passagem
    /// reservada até a rua. Refeito só quando as rotas ou os prédios mudam.</summary>
    private static HashSet<CellCoord> DoorWaysOf(WorldState world)
    {
        var memo = DoorWays.GetOrCreateValue(world);
        var now = (StreetRoutes.StateOf(world).AccessStamp, Building.LayoutVersion, world.Buildings.Count);
        if (memo.At == now) return memo.Cells;
        memo.At = now;
        memo.Cells.Clear();
        foreach (var building in world.Buildings)
            if (StreetRoutes.AccessGeometryOf(world, building) is { } way) memo.Cells.UnionWith(way.Cells);
        return memo.Cells;
    }

    private sealed class CroftMemo
    {
        public long Layout = -1;
        public int Buildings;
        public Dictionary<CellCoord, int> Count = [];
    }

    private static readonly ConditionalWeakTable<WorldState, CroftMemo> Crofts = new();

    /// <summary>Quantos quintais cobrem cada célula, dos prédios de posição gravada; refeito só quando algum nasce, some ou muda.</summary>
    private static Dictionary<CellCoord, int> CroftsOf(WorldState world)
    {
        var memo = Crofts.GetOrCreateValue(world);
        if (memo.Layout == Building.LayoutVersion && memo.Buildings == world.Buildings.Count) return memo.Count;
        (memo.Layout, memo.Buildings) = (Building.LayoutVersion, world.Buildings.Count);
        memo.Count = [];
        foreach (var building in world.Buildings)
            if (building is { Position: { } origin, CroftCells: { } croft })
                foreach (var cell in CroftOf(building, origin, croft))
                    memo.Count[cell] = memo.Count.GetValueOrDefault(cell) + 1;
        return memo.Count;
    }

    /// <summary>As células do quintal de um prédio, no mundo.</summary>
    public static IEnumerable<CellCoord> CroftOf(Building building, CellCoord origin, int croft)
    {
        if (croft <= 0) yield break;
        var footprint = BuildingFootprintGenerator.Generate(building);
        var cells = footprint.Select(c => c.Cell).ToArray();
        foreach (var c in LotGeometry.CroftOf(cells, cells.ToHashSet(), LotGeometry.DoorOf(footprint).Facing, croft))
            yield return new CellCoord(origin.X + c.X, origin.Y + c.Y);
    }

    /// <summary>Os poços e chafarizes de pé e as obras deles em curso, de qualquer cidade.</summary>
    public static IEnumerable<CellCoord> CellsOf(WorldState world)
    {
        if (world.Ground is not { } ground) yield break;
        foreach (var well in ground.Wells ?? []) yield return well.Cell;
        foreach (var work in ground.Builds) if (work.IsWater && work.Repairs is null) yield return new CellCoord(work.X, work.Y);
    }

    /// <summary>Se <paramref name="known"/> ainda são os poços e obras de água de agora, na mesma ordem. Sem alocar: a planta da cidade pergunta isto a
    /// cada consulta.</summary>
    public static bool Same(WorldState world, IReadOnlyList<CellCoord> known)
    {
        int n = 0;
        if (world.Ground is { } ground)
        {
            if (ground.Wells is { } wells)
                for (int i = 0; i < wells.Count; i++, n++)
                    if (n >= known.Count || known[n] != wells[i].Cell) return false;
            for (int i = 0; i < ground.Builds.Count; i++)
            {
                var work = ground.Builds[i];
                if (!work.IsWater || work.Repairs is not null) continue;
                if (n >= known.Count || known[n] != new CellCoord(work.X, work.Y)) return false;
                n++;
            }
        }
        return n == known.Count;
    }

    private sealed class LotMemo
    {
        public int Occupied;
        public CellCoord[] Wells = [];
        public CityGround With = new();
    }

    private static readonly ConditionalWeakTable<CityGround, LotMemo> Lots = new();

    /// <summary>O chão com os poços ocupando a célula deles, para a busca do lote novo; o mesmo objeto quando não há nenhum. Guardado por chão:
    /// ele só cresce, então a contagem de células diz se mudou.</summary>
    public static CityGround With(WorldState world, CityGround ground)
    {
        if (Same(world, [])) return ground;
        var memo = Lots.GetOrCreateValue(ground);
        if (memo.Occupied != ground.Occupied.Count || !Same(world, memo.Wells))
        {
            CellCoord[] wells = [.. CellsOf(world)];
            (memo.Occupied, memo.Wells, memo.With) = (ground.Occupied.Count, wells, ground.WithOccupied(wells));
        }
        return memo.With;
    }
}
