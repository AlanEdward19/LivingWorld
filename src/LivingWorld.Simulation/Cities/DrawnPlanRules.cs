using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Cities.Layout;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population;

namespace LivingWorld.Simulation.Cities;

/// <summary>#46: o que o motor confere numa planta desenhada além do próprio desenho (<see cref="DrawnPlan.Create"/>): os móveis e os cômodos contra o
/// catálogo do mundo, e o lugar contra o mapa e os outros prédios. Quem desenhou escolheu: o que não cabe é recusado com o motivo, nunca mudado de lugar.</summary>
public static class DrawnPlanRules
{
    /// <summary>Lê <c>Plan</c> de um item do cenário; nulo sem o campo. O erro começa por <paramref name="at"/>.</summary>
    public static Result<DrawnPlan?> Read(JsonNode? node, string at)
    {
        if (node is null) return Result<DrawnPlan?>.Ok(null);
        DrawnPlanData? data;
        try { data = node.Deserialize<DrawnPlanData>(Strict); }
        catch (JsonException ex) { return Result<DrawnPlan?>.Fail($"{at}{(ex.Path is { Length: > 1 } path ? path[1..] : "")}: campo desconhecido ou de tipo errado"); }
        var plan = DrawnPlan.Create(data);
        return plan.IsSuccess ? Result<DrawnPlan?>.Ok(plan.Value) : Result<DrawnPlan?>.Fail($"{at}.{plan.Error}");
    }

    private static readonly JsonSerializerOptions Strict = new() { UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow };

    /// <summary>Quantas pessoas a planta serve em cada uso, contado dos pontos de uso dos móveis: leitos, postos de trabalho e o total.</summary>
    public static (int Beds, int Posts, int UsePoints) CountsOf(DrawnPlan plan, ObjectCatalog? catalog)
    {
        int beds = 0, posts = 0, points = 0;
        foreach (var id in plan.FurnitureIds)
        {
            if (catalog?.Find(id) is not { } piece) continue;
            if (piece.UsePoints.Any(p => p.Action == (int)ActionType.Sleep)) beds++; // uma peça de dormir é um leito (HomeFurniture.BedSpots)
            posts += piece.UsePoints.Count(p => p.Action == (int)ActionType.Work);
            points += piece.UsePoints.Count;
        }

        return (beds, posts, points);
    }

    /// <summary>Por que o interior não serve neste mundo (ou nulo): cômodo ou móvel que o catálogo não tem, móvel que não cabe onde foi posto.</summary>
    public static string? InteriorError(DrawnPlan plan, ObjectCatalog? catalog)
    {
        for (int level = 0; level < plan.Floors; level++)
            foreach (var (letter, kind) in plan.Data.Floors[level].Rooms ?? new Dictionary<string, string>())
                if (catalog?.Rooms?.Kinds.Any(k => k.Id == kind) != true) return $"Floors[{level}].Rooms.{letter}: o lugar não tem o cômodo '{kind}'";
        if (plan.FurnitureIds.Count == 0) return null;
        if (catalog is null) return "Furniture: o lugar não tem catálogo de objetos (Objects)";

        var layout = BuildingLayoutGenerator.Generate(default, 0, 0, plan.Shape);
        var wall = BuildingFootprintGenerator.WallMaterialOf(0);
        for (int level = 0; level < plan.Floors; level++)
        {
            var floor = layout.FloorLayouts[level];
            var rooms = plan.RoomsAt(level, 0, wall);
            var materials = floor.Cells.ToDictionary(c => c.Cell, c => c.Material);
            var piso = materials.Where(kv => kv.Value == BuildingMaterial.Floor).Select(kv => kv.Key).ToHashSet();
            var walkable = materials.Keys.ToHashSet();
            var walls = FurniturePlanner.WallsOf(floor, rooms);
            CellCoord? entry = FurniturePlanner.StartOf(materials, level) is { } start ? FurniturePlanner.EntryOf(materials, start, level) : null;
            var doorways = HomeEditor.Doorways(rooms, entry);
            var taken = new HashSet<CellCoord>();
            for (int i = 0; i < plan.FurnitureIds.Count; i++)
            {
                var piece = plan.Data.Furniture![i];
                if (piece.Floor != level) continue;
                string at = $"Furniture[{i}] ({piece.Id} em {piece.X}, {piece.Y}, andar {level})";
                if (catalog.Find(piece.Id) is not { } descriptor) return $"Furniture[{i}].Id: o lugar não tem o móvel '{piece.Id}'";
                var body = FurnitureBody.Of(descriptor, new CellCoord(piece.X, piece.Y), piece.Facing);
                bool needWall = catalog.Home?.Items.FirstOrDefault(x => x.Object == piece.Id)?.Wall == true;
                if (FurniturePlacement.Refusal(body, piso, taken, doorways, walls, walkable, needWall) is { } refusal) return $"{at}: {refusal}";
                foreach (var cell in body.Cells) taken.Add(cell);
                if (!HomeEditor.AllConnected(floor, rooms, taken)) return $"{at}: fecharia o caminho até a porta";
            }
        }

        return null;
    }

    /// <summary>Por que o prédio não pode ficar ali (ou nulo): fora do mapa, água, encosta íngreme, mina ou gruta (#308), o largo da praça, outro prédio, ou
    /// porta de onde não se chega à rua. Na encosta em que se constrói, o chão da planta é nivelado como o de qualquer lote.</summary>
    public static string? SiteError(WorldState world, City city, DrawnPlan plan, CellCoord at, int orientation, BuildingId placing) =>
        SiteError(world, city, plan.Shape, at, orientation, placing);

    /// <summary>#1369: o tamanho da casa que o autor pôs no mapa: o que ele disse, ou o da casa inicial do cenário.</summary>
    internal static BuildingShape HomeShape(WorldState world, AuthoredHome home) => home.Shape
        ?? world.ObjectCatalog?.Rooms?.ShapeFor(PopulationSeeder.InitialHouseBuildingTypeId)
        ?? BuildingSizes.For(world, new BuildingId(world.NextBuildingId), PopulationSeeder.InitialHouseBuildingTypeId, LotProfile.UnknownHousehold)
        ?? new BuildingShape(6, 5, 1);

    private static string? SiteError(WorldState world, City city, BuildingShape shape, CellCoord at, int orientation, BuildingId placing)
    {
        var footprint = BuildingFootprintGenerator.Generate(placing, 0, orientation, shape);
        var built = BuiltCells(world);
        var streets = CityStreets.Of(world, city);
        foreach (var part in footprint)
        {
            var cell = new CellCoord(at.X + part.Cell.X, at.Y + part.Cell.Y);
            if (!world.Map.TryGetCell(cell, out var ground)) return $"a planta sai do mapa em ({cell.X}, {cell.Y})";
            if (ground.HasWater) return $"há água em ({cell.X}, {cell.Y}): ali não se constrói";
            if (!world.Map.IsBuildable(ground)) return $"a encosta é íngreme demais em ({cell.X}, {cell.Y}): ali não se constrói";
            if (HillGround.Takes(world, cell) || world.Mines?.KeepsClear(cell) == true) return $"a mina ou a gruta está em ({cell.X}, {cell.Y}): ali não se constrói";
            if (streets.IndexOf(cell) is int street and >= 0 && streets.InSquare(street))
                return $"cai na praça de '{city.Name}' em ({cell.X}, {cell.Y}): o largo fica livre"; // #659 (AD-421), como no local sem planta
            if (built.TryGetValue(cell, out var other)) return $"colide com o prédio {other.Value} em ({cell.X}, {cell.Y})";
        }

        var (door, facing) = BuildingFootprintGenerator.DoorOf(footprint);
        var front = new CellCoord(at.X + door.X + facing.X, at.Y + door.Y + facing.Y);
        var own = footprint.Select(c => new CellCoord(at.X + c.Cell.X, at.Y + c.Cell.Y)).ToHashSet();
        if (CityOccupancy.HiddenOf(world) is { } hidden && CityOccupancy.Secret(hidden, front)) return null; // #1371: a vila escondida tem o caminho dela, e da cidade se chega de trem
        return ReachesStreet(world, city, front, own, built) ? null : $"a porta não alcança a rua: não há caminho a partir de ({front.X}, {front.Y})";
    }

    /// <summary>Por que a cidade não alcança o prédio desenhado (ou nulo): longe demais das casas, o limite dela não chega até ele e o jogador nunca o veria.
    /// Vale com a gente da cidade já no mundo: a população é que diz até onde o limite vai.</summary>
    public static string? ReachError(WorldState world, City city, DrawnPlan plan, CellCoord at, int orientation, BuildingId placing)
    {
        var cells = BuildingFootprintGenerator.Generate(placing, 0, orientation, plan.Shape)
            .Select(part => new CellCoord(at.X + part.Cell.X, at.Y + part.Cell.Y)).ToList();
        return CityOccupancy.Holds(world, city, Queries.CityPopulationQuery.Population(world, city.Id), cells) ? null
            : $"({at.X}, {at.Y}) fica longe demais de '{city.Name}': o limite da cidade não chega até lá; escolha um ponto mais perto das casas";
    }

    private static Dictionary<CellCoord, BuildingId> BuiltCells(WorldState world)
    {
        var built = new Dictionary<CellCoord, BuildingId>();
        foreach (var building in world.Buildings)
            if (building.Position is { } origin)
                foreach (var cell in BuildingFootprintGenerator.Generate(building))
                    built.TryAdd(new CellCoord(origin.X + cell.Cell.X, origin.Y + cell.Cell.Y), building.Id);
        return built;
    }

    /// <summary>Da soleira se anda, por chão seco e sem prédio, até a rua; sem rua traçada, até o centro do lugar.</summary>
    private static bool ReachesStreet(WorldState world, City city, CellCoord front, HashSet<CellCoord> own, Dictionary<CellCoord, BuildingId> built)
    {
        var streets = CityStreets.Of(world, city);
        var hill = new HashSet<CellCoord>();
        HillGround.AddTo(world, hill); // #308: pelo poço, pelo monte de rejeito e pela gruta não se passa
        bool Walkable(CellCoord c) => world.Map.TryGetCell(c, out var ground) && !ground.HasWater && !own.Contains(c) && !built.ContainsKey(c) && !hill.Contains(c);
        if (!Walkable(front)) return false;
        var seen = new HashSet<CellCoord> { front };
        var queue = new Queue<CellCoord>(seen);
        while (queue.TryDequeue(out var cell))
        {
            if (streets.Count > 0 ? streets.Contains(cell) : Math.Abs(cell.X - city.Location.X) + Math.Abs(cell.Y - city.Location.Y) <= BuildingShape.MaxSide) return true;
            foreach (var d in HomeEditor.Around)
            {
                var next = new CellCoord(cell.X + d.X, cell.Y + d.Y);
                if (!seen.Contains(next) && Walkable(next)) { seen.Add(next); queue.Enqueue(next); }
            }
        }

        return false;
    }

    /// <summary>A casa desenhada para a família em <paramref name="city"/>: o lote seco, com saída para a rua, ou a recusa. Só lê o mundo; nulo sem planta.</summary>
    internal static Result<(CellCoord Position, int Orientation, int Croft)?> HomeLot(WorldState world, City city, AuthoredHousehold family, string at)
    {
        static Result<(CellCoord, int, int)?> Fail(string error) => Result<(CellCoord, int, int)?>.Fail(error);
        if (family.Home is { } home) // #1369: o autor disse onde a casa fica
        {
            if (home.Shape?.Plan is { } inside && InteriorError(inside, world.ObjectCatalog) is { } wrongInside) return Fail($"{at}.Home.Plan.{wrongInside}");
            return SiteError(world, city, HomeShape(world, home), home.At, home.Orientation, new BuildingId(world.NextBuildingId)) is { } wrong
                ? home.OrAnyLot ? Result<(CellCoord, int, int)?>.Ok(null) /* #1371: o lugar não serve: a família mora onde a cidade der */ : Fail($"{at}.Home: {wrong}") : Result<(CellCoord, int, int)?>.Ok((home.At, home.Orientation, 0));
        }
        if (family.Plan is not { } plan) return Result<(CellCoord, int, int)?>.Ok(null);
        if (InteriorError(plan, world.ObjectCatalog) is { } interior) return Fail($"{at}.Plan.{interior}");
        if (LotFor(world, city, plan, PopulationSeeder.InitialHouseBuildingTypeId, family.Members.Count) is not { } lot)
            return Fail($"{at}.Plan: não há lote seco livre para uma casa de {plan.Width} × {plan.Depth} células em '{city.Name}'");
        return SiteError(world, city, plan, lot.Position, lot.Orientation, new BuildingId(world.NextBuildingId)) is { } site
            ? Fail($"{at}.Plan: {site}") : Result<(CellCoord, int, int)?>.Ok(lot);
    }

    private static (CellCoord Position, int Orientation, int Croft)? LotFor(WorldState world, City city, DrawnPlan plan, int buildingTypeId, int population)
    {
        var candidate = new Building(new BuildingId(world.NextBuildingId), city.Id, buildingTypeId, world.CurrentDate.TotalHours, shape: plan.Shape);
        var bounds = CityOccupancy.ResolveGrownBounds(world, city, population).Bounds;
        return BuildingPlacementResolver.ResolveLot(candidate, city, world, bounds, LotProfile.UnknownHousehold, 0, PlacementPolicy.LevelCount - 2, chooseOrientation: true)
            is { } lot ? (lot.Position, lot.Orientation, lot.Croft) : null;
    }
}
