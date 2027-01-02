using System.Runtime.CompilerServices;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;

namespace LivingWorld.Simulation.Cities;

/// <summary>#226: os cômodos de cada andar de um prédio e as arestas fechadas (paredes de fora + de dentro), já em conjunto para consulta. Derivado e
/// imutável: função pura da planta e do catálogo de cômodos do cenário; nunca persistido nem lido pelo hash.</summary>
internal sealed class CachedRooms
{
    public CachedRooms(BuildingLayout layout, FloorRooms[] floors)
    {
        Floors = floors;
        _plans = new Plan?[floors.Length];
        Blocked = new HashSet<WallEdge>[floors.Length];
        for (int level = 0; level < floors.Length; level++)
            Blocked[level] = FurniturePlanner.WallsOf(layout.FloorLayouts[level], floors[level]);
    }

    public FloorRooms[] Floors { get; }

    /// <summary>Arestas fechadas do andar (coordenadas locais).</summary>
    public HashSet<WallEdge>[] Blocked { get; }

    /// <summary>#325: o caminho de portas entre dois cômodos do andar (chave: andar e índices dos cômodos), calculado uma vez por planta: andar pela casa e o som que contorna pela porta não alocam.</summary>
    internal System.Collections.Concurrent.ConcurrentDictionary<int, WallSegment[]> DoorPaths { get; } = new(); // perguntado a cada passo de som: lido sem tranca

    /// <summary>O cômodo da célula no andar, ou nulo se a célula não é da planta.</summary>
    public Room? RoomAt(int floor, CellCoord cell)
    {
        var plan = _plans[floor] ??= new Plan(Floors[floor].Rooms); // #1367 (custo): perguntado a cada passo e a cada busca de lugar
        int x = cell.X - plan.Left, y = cell.Y - plan.Top;
        return (uint)x < (uint)plan.Width && (uint)y < (uint)plan.Height ? plan.Cells[y * plan.Width + x] : null;
    }

    private readonly Plan?[] _plans;

    /// <summary>O cômodo de cada célula do retângulo que cobre o andar; numa célula repetida vale o primeiro.</summary>
    private sealed class Plan
    {
        public readonly int Left, Top, Width, Height;
        public readonly Room?[] Cells;

        public Plan(IReadOnlyList<Room> rooms)
        {
            int left = int.MaxValue, top = int.MaxValue, right = int.MinValue, bottom = int.MinValue;
            foreach (var room in rooms)
                foreach (var c in room.Cells)
                    (left, top, right, bottom) = (Math.Min(left, c.X), Math.Min(top, c.Y), Math.Max(right, c.X), Math.Max(bottom, c.Y));
            if (right >= left) (Left, Top, Width, Height) = (left, top, right - left + 1, bottom - top + 1);
            Cells = new Room?[Width * Height];
            foreach (var room in rooms)
                foreach (var c in room.Cells)
                    Cells[(c.Y - Top) * Width + c.X - Left] ??= room;
        }
    }
}

/// <summary>Cômodos por prédio e catálogo, guardados junto do prédio (a tabela fraca solta o cache com ele). Sem catálogo de cômodos o andar é um cômodo só e as
/// únicas paredes são as de fora.</summary>
internal static class BuildingRooms
{
    private sealed record Entry(RoomCatalog? Catalog, CachedBuildingLayout Layout, int Version, CachedRooms Rooms);

    private static readonly ConditionalWeakTable<Building, Entry> Cache = new();

    public static CachedRooms Of(Building building, ObjectCatalog? catalog)
    {
        var rooms = catalog?.Rooms;
        var cached = BuildingLayoutCache.Of(building);
        int version = building.Edit?.Version ?? -1;
        if (Cache.TryGetValue(building, out var known) && ReferenceEquals(known.Catalog, rooms) && ReferenceEquals(known.Layout, cached) && known.Version == version) return known.Rooms;
        var computed = Compute(building, cached, catalog);
        Cache.AddOrUpdate(building, new Entry(rooms, cached, version, computed));
        return computed;
    }

    /// <summary>Os cômodos de origem (o planejador na planta de origem, sem a obra do morador): é o que decide onde a mobília do catálogo fica (#264).</summary>
    public static CachedRooms BaseOf(Building building, ObjectCatalog? catalog)
    {
        var rooms = catalog?.Rooms;
        var cached = BuildingLayoutCache.BaseOf(building);
        if (BaseCache.TryGetValue(building, out var known) && ReferenceEquals(known.Catalog, rooms) && ReferenceEquals(known.Layout, cached)) return known.Rooms;
        var computed = Plan(building, cached, rooms);
        BaseCache.AddOrUpdate(building, new Entry(rooms, cached, 0, computed));
        return computed;
    }

    private static readonly ConditionalWeakTable<Building, Entry> BaseCache = new();

    private static CachedRooms Compute(Building building, CachedBuildingLayout cached, ObjectCatalog? catalog) =>
        building.Edit is null ? BaseOf(building, catalog) : Edited(building, cached.Layout, BaseOf(building, catalog), building.Edit, catalog);

    private static CachedRooms Plan(Building building, CachedBuildingLayout cached, RoomCatalog? catalog)
    {
        var layout = cached.Layout;
        long seed = building.Id.Value * 31 + building.BuildingTypeId;
        var wall = BuildingFootprintGenerator.WallMaterialOf(building.BuildingTypeId);
        var floors = new FloorRooms[layout.FloorLayouts.Count];
        for (int level = 0; level < floors.Length; level++)
        {
            if (building.Shape?.Plan is { } drawn) // #46: os cômodos que o jogador desenhou
            {
                floors[level] = drawn.RoomsAt(level, building.Orientation ?? BuildingFootprintGenerator.DerivedOrientation(building.Id, building.BuildingTypeId), wall);
                continue;
            }

            var cells = layout.FloorLayouts[level].Cells;
            var all = cells.Select(c => c.Cell).ToArray();
            var (plan, like) = catalog?.PlanOf(building.BuildingTypeId, level, floors.Length, ObjectCatalog.CellsOf(building)) ?? ([], level);
            var start = FurniturePlanner.StartOf(cells.ToDictionary(c => c.Cell, c => c.Material), level);
            floors[level] = plan.Count < 1 || start is not { } entry
                ? FloorRooms.Single(all)
                : RoomPlanner.Plan(all, entry, plan, wall, seed ^ (like * 0x5BD1L));
        }

        return new CachedRooms(layout, floors);
    }

    /// <summary>#1365: a planta e os cômodos como ficariam com a obra <paramref name="edit"/>, sem guardar nada: é o que a validação da obra experimenta.</summary>
    internal static (BuildingLayout Layout, CachedRooms Rooms) With(Building building, HomeEdit edit, ObjectCatalog? catalog)
    {
        var layout = HomeEditor.ApplyLayout(BuildingLayoutCache.BaseOf(building).Layout, edit, BuildingFootprintGenerator.WallMaterialOf(building.BuildingTypeId));
        return (layout, Edited(building, layout, BaseOf(building, catalog), edit, catalog));
    }

    private static CachedRooms Edited(Building building, BuildingLayout layout, CachedRooms origin, HomeEdit edit, ObjectCatalog? catalog)
    {
        var wall = BuildingFootprintGenerator.WallMaterialOf(building.BuildingTypeId);
        var floors = new FloorRooms[layout.FloorLayouts.Count];
        for (int level = 0; level < floors.Length; level++)
        {
            var from = level < origin.Floors.Length ? origin.Floors[level] // #1365: o andar que o morador levantou começa com um cômodo só
                : new FloorRooms([new Room(catalog?.Home?.Build.StoreyKind, [.. layout.FloorLayouts[level].Cells.Select(c => c.Cell)])], [], []);
            floors[level] = HomeEditor.ApplyRooms(from, layout.FloorLayouts[level], edit, level, wall);
        }

        return new CachedRooms(layout, floors);
    }
}
