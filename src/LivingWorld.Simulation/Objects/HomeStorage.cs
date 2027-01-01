using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Objects;

/// <summary>#1451: onde a casa guarda a comida: o móvel de que se come (a geladeira), senão o de guardar que fica na cozinha (a prateleira, o barril, o cesto),
/// senão outro de guardar que caiba na casa, senão um saco no chão. <c>Cells</c>: as células do mundo que ele ocupa. <c>Piece</c>: a posição na mobília; nula = o
/// saco. Tudo vem do catálogo do cenário, então segue a época e o que a casa tem. Função pura: nada é gravado.</summary>
public sealed record StoragePlace(string Id, string Name, int Floor, CellCoord Cell, IReadOnlyList<CellCoord> Cells, int? Piece)
{
    /// <summary>O corpo alcança: no mesmo andar, a até um passo do móvel e sem parede de dentro no meio.</summary>
    public bool Within(WorldState world, Building home, CellCoord at, int floor)
    {
        if (floor != Floor || home.Position is not { } origin || !Cells.Any(c => Math.Max(Math.Abs(c.X - at.X), Math.Abs(c.Y - at.Y)) <= 1)) return false;
        var walls = BuildingRooms.Of(home, world.ObjectCatalog).Blocked[floor];
        bool Open(CellCoord a, CellCoord b) => !walls.Contains(WallEdge.Between(new CellCoord(a.X - origin.X, a.Y - origin.Y), new CellCoord(b.X - origin.X, b.Y - origin.Y)));
        foreach (var c in Cells)
        {
            if (Math.Max(Math.Abs(c.X - at.X), Math.Abs(c.Y - at.Y)) > 1) continue;
            CellCoord across = new(c.X, at.Y), along = new(at.X, c.Y); // na diagonal, o braço passa por um dos dois lados da quina
            if (c == at || (across == at || along == at ? Open(at, c) : Open(at, across) && Open(across, c) || Open(at, along) && Open(along, c))) return true;
        }

        return false;
    }
}

public static class HomeStorage
{
    private const string StorageCategory = "storage";

    /// <summary>O saco de quem não tem onde guardar: desenhado como os outros móveis, sem lugar no catálogo do cenário. Tamanho de um saco de 30 kg de grão.</summary>
    public static readonly ObjectDescriptor Sack = new("food-sack", StorageCategory,
        [new ObjectPart("box", [0.27, 0.33, 0.23], [0, 0.165, 0], "b59a6a")], 0, [], Name: "Saco de comida",
        Model: new ObjectModel("sack", [0.4, 0.35, 0.5], new Dictionary<string, string> { ["fabric"] = "b59a6a", ["accent"] = "7d6640" }));

    /// <summary>Onde <paramref name="home"/> guarda a comida; nulo só quando a planta não diz (casa sem catálogo de objetos nem lugar no mapa): aí vale o lugar da família.</summary>
    public static StoragePlace? Of(WorldState world, Household home) =>
        home.Dwelling is { } id && world.FindBuilding(id) is { } building ? Of(world, building) : null;

    /// <summary>A casa tem planta com objetos: a comida dela só se pega de um lugar que se vê nela.</summary>
    public static bool Planned(WorldState world, BuildingId dwelling) => world.ObjectCatalog is not null && world.FindBuilding(dwelling)?.Position is not null;

    public static StoragePlace? Of(WorldState world, Building building)
    {
        if (world.ObjectCatalog is not { } catalog || building.Position is not { } origin) return null;
        var pieces = HomeFurniture.Of(building, catalog);
        int best = -1, bestRank = int.MaxValue;
        for (int i = 0; i < pieces.Count; i++)
            if (pieces[i].Spot is not null && catalog.Find(pieces[i].Id) is { } descriptor && Rank(catalog, descriptor) is { } rank && rank < bestRank)
                (best, bestRank) = (i, rank);
        if (best >= 0)
        {
            var spot = pieces[best].Spot!.Value;
            var descriptor = catalog.Find(pieces[best].Id)!;
            var cells = FurnitureBody.Of(descriptor, spot.Cell, spot.Facing).Cells.Select(c => new CellCoord(origin.X + c.X, origin.Y + c.Y)).ToList();
            return new StoragePlace(descriptor.Id, ObjectLooks.NameOf(descriptor), spot.Floor, new CellCoord(origin.X + spot.Cell.X, origin.Y + spot.Cell.Y), cells, best);
        }

        if (SackCell(building, catalog) is not { } corner) return null;
        var at = new CellCoord(origin.X + corner.X, origin.Y + corner.Y);
        return new StoragePlace(Sack.Id, Sack.Name!, 0, at, [at], null);
    }

    /// <summary>0: gasta da despensa (a geladeira); 1: de guardar, na cozinha; 2: de guardar, sem cômodo certo; 3: de guardar, noutro cômodo; nulo: não guarda.</summary>
    private static int? Rank(ObjectCatalog catalog, ObjectDescriptor piece)
    {
        if (piece.Uses?.Any(u => u.Consumes is { Count: > 0 }) == true) return 0;
        if (piece.Category != StorageCategory) return null;
        if (piece.Rooms is not { Count: > 0 } rooms) return 2;
        return catalog.Rooms?.Kinds.Any(k => rooms.Contains(k.Id) && k.Uses.Contains((int)ActionType.Eat)) == true ? 1 : 3;
    }

    /// <summary>O canto do saco no térreo: piso livre com mais paredes em volta, longe da porta (junto dela só se não sobra outro); nulo se a casa não tem uma célula livre.</summary>
    private static CellCoord? SackCell(Building building, ObjectCatalog catalog)
    {
        var floor = BuildingLayoutCache.Of(building).Layout.FloorLayouts[0];
        var materials = floor.Cells.ToDictionary(c => c.Cell, c => c.Material);
        var taken = HomeFurniture.CellsOf(HomeFurniture.Of(building, catalog), catalog, 0);
        var start = FurniturePlanner.StartOf(materials, 0);
        CellCoord? best = null, doorway = null;
        (int Walls, int Away) most = (-1, -1);
        foreach (var (cell, material) in materials.OrderBy(kv => kv.Key.Y).ThenBy(kv => kv.Key.X))
        {
            if (material != BuildingMaterial.Floor || taken.Contains(cell)) continue;
            if (cell == start) { doorway = cell; continue; }
            int walls = 0;
            foreach (var side in (CellCoord[])[new(0, -1), new(-1, 0), new(1, 0), new(0, 1)])
                if (!materials.TryGetValue(new CellCoord(cell.X + side.X, cell.Y + side.Y), out var next) || !InteriorWalkability.IsWalkable(next)) walls++;
            int away = start is { } from ? Math.Abs(cell.X - from.X) + Math.Abs(cell.Y - from.Y) : 0;
            if ((walls, away).CompareTo(most) > 0) (best, most) = (cell, (walls, away));
        }

        return best ?? doorway; // casa abarrotada: o saco fica junto da porta
    }
}
