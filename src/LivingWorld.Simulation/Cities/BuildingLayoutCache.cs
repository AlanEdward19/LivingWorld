using System.Runtime.CompilerServices;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;

namespace LivingWorld.Simulation.Cities;

/// <summary>Planta de um prédio com as células caminháveis de cada andar já separadas. Derivada e imutável:
/// nunca persistida nem lida pelo hash.</summary>
internal sealed class CachedBuildingLayout
{
    private readonly HashSet<CellCoord>[] _walkableSets;
    private readonly HashSet<CellCoord> _ground;
    private readonly Dictionary<CellCoord, BuildingMaterial>[] _materials;

    public CachedBuildingLayout(BuildingLayout layout)
    {
        Layout = layout;
        _ground = [.. layout.FloorLayouts[0].Cells.Select(c => c.Cell)];
        WalkableByFloor = new FootprintCell[layout.FloorLayouts.Count][];
        _walkableSets = new HashSet<CellCoord>[layout.FloorLayouts.Count];
        _materials = new Dictionary<CellCoord, BuildingMaterial>[layout.FloorLayouts.Count];
        for (int level = 0; level < WalkableByFloor.Length; level++)
        {
            var walkable = new List<FootprintCell>();
            foreach (var cell in layout.FloorLayouts[level].Cells)
                if (InteriorWalkability.IsWalkable(cell.Material)) walkable.Add(cell);
            WalkableByFloor[level] = walkable.ToArray();
            _walkableSets[level] = [.. walkable.Select(c => c.Cell)];
            var materials = new Dictionary<CellCoord, BuildingMaterial>(layout.FloorLayouts[level].Cells.Count);
            foreach (var cell in layout.FloorLayouts[level].Cells) materials.TryAdd(cell.Cell, cell.Material); // a primeira da planta vale (como a busca linear que isto troca)
            _materials[level] = materials;
        }
    }

    public BuildingLayout Layout { get; }

    /// <summary>Células caminháveis de cada andar, na ordem da planta (a escolha por hash depende dessa ordem).</summary>
    public FootprintCell[][] WalkableByFloor { get; }

    /// <summary>O material da célula (local) no andar; a mesma resposta da busca linear pela planta, sem alocar (o chão do passo chama isto a cada célula olhada).</summary>
    public BuildingMaterial MaterialAt(int floor, CellCoord localCell) => _materials[floor][localCell];

    public bool IsWalkable(int floor, CellCoord localCell) => _walkableSets[floor].Contains(localCell);

    /// <summary>A célula (local) é da planta do térreo (parede ou piso); fora dela é chão aberto.</summary>
    public bool CoversGround(CellCoord localCell) => _ground.Contains(localCell);

    /// <summary>#353: as células (locais) da planta do térreo (o conjunto da planta: só se lê; o tipo concreto percorre sem alocar).</summary>
    public HashSet<CellCoord> GroundCells => _ground;
}

/// <summary>Planta por prédio, gerada uma vez. A planta de origem é função pura de <c>(Id, BuildingTypeId, Orientation, Shape)</c>, fixos na construção de
/// <see cref="Building"/>; a tabela fraca solta a planta junto com o prédio. #264: a obra do morador (<see cref="Building.Edit"/>) acrescenta células por cima; a
/// planta de agora é refeita quando a versão da edição muda, e a de origem (<see cref="BaseOf"/>) nunca muda (o planejador de cômodos e de móveis trabalha nela).
/// Gerar a planta a cada entrada de NPC era ~10% do tempo de tick (#154).</summary>
internal static class BuildingLayoutCache
{
    private sealed class Holder
    {
        public volatile Entry? Current;
    }

    /// <summary>A planta e a versão da obra dela, trocadas juntas: quem lê não precisa de trava.</summary>
    private sealed record Entry(int Version, CachedBuildingLayout Layout);

    private static readonly ConditionalWeakTable<Building, Holder> Cache = new();
    private static readonly ConditionalWeakTable<Building, CachedBuildingLayout> Bases = new();

    public static CachedBuildingLayout Of(Building building)
    {
        var holder = Cache.GetOrCreateValue(building);
        int version = building.Edit?.Version ?? -1;
        if (holder.Current is { } ready && ready.Version == version) return ready.Layout; // #147: a trava por leitura era ~10% do tick de quem está em casa
        lock (holder)
        {
            if (holder.Current is not { } entry || entry.Version != version)
                holder.Current = entry = new Entry(version, building.Edit is null ? BaseOf(building) : new CachedBuildingLayout(BuildingLayoutGenerator.Generate(building)));
            return entry.Layout;
        }
    }

    private static readonly ConditionalWeakTable<Building, object> Doors = new();

    /// <summary>A porta e a direção dela (locais) da pegada do prédio, uma vez por prédio (a pegada é função pura do que é fixo na construção); o chão do passo pedia isto a cada célula, gerando a pegada inteira de novo.</summary>
    public static (CellCoord Door, CellCoord Facing) DoorOf(Building building) =>
        building.Position is null ? default : ((CellCoord, CellCoord))Doors.GetValue(building, static b => LivingWorld.Simulation.Cities.Layout.LotGeometry.DoorOf(BuildingFootprintGenerator.Generate(b)));

    /// <summary>A planta de origem do prédio, sem a obra do morador.</summary>
    public static CachedBuildingLayout BaseOf(Building building) =>
        Bases.GetValue(building, static b => new CachedBuildingLayout(BuildingLayoutGenerator.GenerateBase(b)));
}
