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
        _ground = new HashSet<CellCoord>(layout.FloorLayouts[0].Cells.Count); // tamanhos de saída: crescer do zero dobrava os bytes da planta
        foreach (var cell in layout.FloorLayouts[0].Cells) _ground.Add(cell.Cell);
        WalkableByFloor = new FootprintCell[layout.FloorLayouts.Count][];
        _walkableSets = new HashSet<CellCoord>[layout.FloorLayouts.Count];
        _materials = new Dictionary<CellCoord, BuildingMaterial>[layout.FloorLayouts.Count];
        for (int level = 0; level < WalkableByFloor.Length; level++)
        {
            var walkable = new List<FootprintCell>(layout.FloorLayouts[level].Cells.Count);
            foreach (var cell in layout.FloorLayouts[level].Cells)
                if (InteriorWalkability.IsWalkable(cell.Material)) walkable.Add(cell);
            WalkableByFloor[level] = walkable.ToArray();
            _walkableSets[level] = new HashSet<CellCoord>(walkable.Count);
            foreach (var cell in walkable) _walkableSets[level].Add(cell.Cell);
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

    /// <summary>#147 (custo): o material de cada célula do andar (só se lê): quem procura a porta não monta outra tabela.</summary>
    public IReadOnlyDictionary<CellCoord, BuildingMaterial> MaterialsOf(int floor) => _materials[floor];

    public bool IsWalkable(int floor, CellCoord localCell) => _walkableSets[floor].Contains(localCell);

    /// <summary>A célula (local) é da planta do térreo (parede ou piso); fora dela é chão aberto.</summary>
    public bool CoversGround(CellCoord localCell) => _ground.Contains(localCell);

    /// <summary>#353: as células (locais) da planta do térreo (o conjunto da planta: só se lê; o tipo concreto percorre sem alocar).</summary>
    public HashSet<CellCoord> GroundCells => _ground;
}

/// <summary>Planta por prédio, gerada uma vez. A planta de origem é função pura de <c>(Id, BuildingTypeId, Orientation, Shape)</c>. Três deles são fixos na
/// construção de <see cref="Building"/>; a orientação muda uma vez, quando o prédio derivado ganha lote (<see cref="Building.RecordLot"/>), e a planta guardada
/// confere a dela a cada leitura (#154: antes a planta de antes do lote ficava até o mundo ser reaberto). A tabela fraca solta a planta junto com o prédio.
/// #264: a obra do morador (<see cref="Building.Edit"/>) acrescenta células por cima; a planta de agora é refeita quando a versão da edição muda, e a de origem
/// (<see cref="BaseOf"/>) não muda com a obra (o planejador de cômodos e de móveis trabalha nela). Gerar a planta a cada entrada de NPC era ~10% do tempo de
/// tick (#154). Campo novo que a planta leia: some aqui; <c>BuildingLayoutCacheTests</c> o acha no código do gerador e reprova.
/// <para>A leitura não tranca: o que se guarda é publicado inteiro e nunca muda depois. O alcance da conversa e o passo leem a planta milhares de
/// vezes por hora de mundo, e a trava era metade do custo da leitura. Só gerar tranca.</para></summary>
internal static class BuildingLayoutCache
{
    /// <summary>O que vale para um lado do lote e uma versão da obra.</summary>
    private sealed class Entry(int? orientation, int version, CachedBuildingLayout origin, CachedBuildingLayout layout)
    {
        public readonly int? Orientation = orientation;
        public readonly int Version = version;
        public readonly CachedBuildingLayout Origin = origin, Layout = layout;
    }

    private sealed class DoorEntry(int? orientation, CellCoord door, CellCoord facing)
    {
        public readonly int? Orientation = orientation;
        public readonly (CellCoord, CellCoord) Value = (door, facing);
    }

    private sealed class Holder
    {
        public volatile Entry? Plan;
        public volatile DoorEntry? Door;
    }

    private static readonly ConditionalWeakTable<Building, Holder> Cache = new();

    /// <summary>#854: os defeitos que o cache cura, religados só por teste e só na thread dele, para provar que as réguas os pegam. A leitura
    /// que acha a planta guardada não passa por aqui.</summary>
    internal enum Defect { None, KeepsTheOldSide, ForgetsEveryRead }

    [ThreadStatic] internal static Defect DefectForTests;

    /// <summary>O que está guardado para o prédio (planta, porta e o que as segura), para a régua de peso. Nulo: nada ainda.</summary>
    internal static object? StoredFor(Building building) => Cache.TryGetValue(building, out var holder) ? holder : null;

    /// <summary>A planta de agora, com a obra do morador.</summary>
    public static CachedBuildingLayout Of(Building building) => EntryOf(building).Layout;

    /// <summary>A planta de origem do prédio, sem a obra do morador.</summary>
    public static CachedBuildingLayout BaseOf(Building building) => EntryOf(building).Origin;

    /// <summary>A porta e a direção dela (locais) da pegada do prédio, uma vez por prédio; o chão do passo pedia isto a cada célula, gerando a pegada inteira de novo.</summary>
    public static (CellCoord Door, CellCoord Facing) DoorOf(Building building)
    {
        if (building.Position is null) return default;
        var holder = Cache.GetOrCreateValue(building);
        int? orientation = building.Orientation;
        if (holder.Door is { } known && known.Orientation == orientation) return known.Value;
        if (DefectForTests == Defect.KeepsTheOldSide && holder.Door is { } old) return old.Value;
        var (door, facing) = Layout.LotGeometry.DoorOf(BuildingFootprintGenerator.Generate(building));
        holder.Door = new DoorEntry(orientation, door, facing);
        return (door, facing);
    }

    private static Entry EntryOf(Building building)
    {
        var holder = Cache.GetOrCreateValue(building);
        int? orientation = building.Orientation;
        int version = building.Edit?.Version ?? -1;
        return holder.Plan is { } known && known.Orientation == orientation && known.Version == version
            ? known : Generate(holder, building, orientation, version);
    }

    // o prédio é novo, ganhou lote e virou de lado (tudo se refaz) ou mudou com a obra (a origem fica); um fio por vez gera
    private static Entry Generate(Holder holder, Building building, int? orientation, int version)
    {
        lock (holder)
        {
            var known = holder.Plan;
            if (known is not null && known.Orientation == orientation && known.Version == version) return known;
            if (DefectForTests == Defect.KeepsTheOldSide && known is not null) return known;
            var origin = known is not null && known.Orientation == orientation ? known.Origin : new CachedBuildingLayout(BuildingLayoutGenerator.GenerateBase(building));
            var layout = building.Edit is null ? origin : new CachedBuildingLayout(BuildingLayoutGenerator.Generate(building));
            var entry = new Entry(orientation, version, origin, layout);
            if (DefectForTests != Defect.ForgetsEveryRead) holder.Plan = entry;
            return entry;
        }
    }
}
