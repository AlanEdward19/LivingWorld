using System.Text.Json;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Cities.Buildings;

/// <summary>#46: um andar desenhado: <c>Rows</c> de cima para baixo, uma letra por célula (a letra é o cômodo; <c>.</c> é fora do prédio);
/// <c>Rooms</c> diz o tipo de cada letra (ids de <c>Rooms.kinds</c>). Entre duas letras há parede; <c>Walls</c> levanta outras e <c>Doors</c> abre
/// uma porta, cada uma como a aresta entre duas células vizinhas <c>[x, y, x2, y2]</c>.</summary>
public sealed record DrawnFloor(
    IReadOnlyList<string> Rows,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? Rooms = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IReadOnlyList<int>>? Walls = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IReadOnlyList<int>>? Doors = null);

/// <summary>#46: um móvel do catálogo no lugar desenhado (a célula de trás à esquerda e o giro, como em <see cref="FurnitureSpot"/>).</summary>
public sealed record DrawnPiece(string Id, int Floor, int X, int Y, int Facing = 0);

/// <summary>#46: o texto da planta, como está no cenário (<c>Workplaces[].Plan</c>, <c>AuthoredHouseholds[].Plan</c>), no modelo salvo e no mundo gravado.</summary>
public sealed record DrawnPlanData(
    IReadOnlyList<DrawnFloor> Floors, IReadOnlyList<int> Door,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<int>? Stair = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<DrawnPiece>? Furniture = null);

/// <summary>#46: a planta que o jogador desenhou para um prédio, já conferida. Mora em <see cref="BuildingShape.Plan"/>, então vai a todo lugar aonde a
/// forma vai, e os geradores de planta a usam no lugar da do tipo. É desenhada com a porta para onde for; o giro do lote gira tudo junto.
/// Imutável e comparada pelo conteúdo.</summary>
[JsonConverter(typeof(DrawnPlanJsonConverter))]
public sealed class DrawnPlan : IEquatable<DrawnPlan>
{
    public const char Outside = '.';
    private static readonly CellCoord[] Around = [new(0, 1), new(1, 0), new(0, -1), new(-1, 0)];
    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _text;
    private readonly int _hash;
    private readonly FloorRooms[]?[] _rooms = new FloorRooms[]?[8]; // por giro (4) e material da parede (2); derivado

    private DrawnPlan(DrawnPlanData data, int width, int depth)
    {
        Data = data;
        Width = width;
        Depth = depth;
        _text = JsonSerializer.Serialize(data, Json);
        _hash = (int)StableHash.Mix(_text.Aggregate(17L, static (h, c) => unchecked(h * 31 + c)));
        FurnitureIds = data.Furniture?.Select(p => p.Id).ToArray() ?? [];
    }

    public DrawnPlanData Data { get; }
    public int Width { get; }
    public int Depth { get; }
    public int Floors => Data.Floors.Count;

    /// <summary>Os móveis da planta, na ordem do desenho: é a mobília do prédio, no lugar da do tipo.</summary>
    public IReadOnlyList<string> FurnitureIds { get; }

    public BuildingShape Shape => new(Width, Depth, Floors) { Plan = this };

    public CellCoord Door => new(Data.Door[0], Data.Door[1]);
    public CellCoord? Stair => Data.Stair is { } s ? new CellCoord(s[0], s[1]) : null;

    // ---------------- conferência ----------------

    /// <summary>Confere o desenho sozinho (sem catálogo nem mapa). O erro começa pelo campo.</summary>
    public static Result<DrawnPlan> Create(DrawnPlanData? data)
    {
        if (data?.Floors is not { Count: > 0 } floors) return Fail("Floors: precisa de ao menos um andar");
        if (floors.Count > BuildingShape.MaxFloors) return Fail($"Floors: no máximo {BuildingShape.MaxFloors} andares");
        int depth = floors[0]?.Rows?.Count ?? 0, width = depth > 0 ? floors[0].Rows[0]?.Length ?? 0 : 0;
        if (width is < 3 or > BuildingShape.MaxSide || depth is < 3 or > BuildingShape.MaxSide)
            return Fail($"Floors[0].Rows: a planta tem de 3 a {BuildingShape.MaxSide} células de lado, e esta tem {width} × {depth}");
        for (int level = 0; level < floors.Count; level++)
            if (FloorError(floors, level, width, depth) is { } error) return Fail($"Floors[{level}].{error}");

        if (data.Door is not { Count: 2 } d) return Fail("Door: [x, y] da célula de entrada");
        var ground = CellsOf(floors[0]);
        if (DoorError(ground, new CellCoord(d[0], d[1]), width, depth) is { } door) return Fail($"Door: {door}");
        if (StairError(data, ground) is { } stair) return Fail($"Stair: {stair}");

        foreach (var (piece, i) in (data.Furniture ?? []).Select((p, i) => (p, i)))
        {
            if (string.IsNullOrEmpty(piece?.Id)) return Fail($"Furniture[{i}].Id: obrigatório");
            if (piece.Floor < 0 || piece.Floor >= floors.Count) return Fail($"Furniture[{i}].Floor: o andar {piece.Floor} não existe");
            if (piece.Facing is not (0 or 90 or 180 or 270)) return Fail($"Furniture[{i}].Facing: 0, 90, 180 ou 270");
        }

        var plan = new DrawnPlan(data, width, depth);
        return plan.WayOutError() is { } way ? Fail(way) : Result<DrawnPlan>.Ok(plan);
    }

    private static Result<DrawnPlan> Fail(string error) => Result<DrawnPlan>.Fail(error);

    private static string? FloorError(IReadOnlyList<DrawnFloor> floors, int level, int width, int depth)
    {
        var floor = floors[level];
        if (floor?.Rows is null || floor.Rows.Count != depth || floor.Rows.Any(r => r?.Length != width))
            return $"Rows: todas as linhas de todos os andares têm {width} letras e são {depth}";
        for (int y = 0; y < depth; y++)
            for (int x = 0; x < width; x++)
                if ((floor.Rows[y][x] == Outside) != (floors[0].Rows[y][x] == Outside))
                    return $"Rows: o andar precisa ter o contorno do térreo, e ({x}, {y}) não tem";
        foreach (var (letter, kind) in floor.Rooms ?? new Dictionary<string, string>())
        {
            if (letter.Length != 1 || letter[0] == Outside || !floor.Rows.Any(r => r.Contains(letter[0]))) return $"Rooms.{letter}: não é uma letra desenhada";
            if (string.IsNullOrEmpty(kind)) return $"Rooms.{letter}: diga o tipo do cômodo";
        }

        foreach (var (name, edges) in new[] { ("Walls", floor.Walls), ("Doors", floor.Doors) })
            for (int i = 0; i < (edges?.Count ?? 0); i++)
            {
                if (edges![i] is not { Count: 4 } e || Math.Abs((long)e[0] - e[2]) + Math.Abs((long)e[1] - e[3]) != 1) return $"{name}[{i}]: [x, y, x2, y2] de duas células vizinhas";
                if (!Inside(floor, e[0], e[1]) || !Inside(floor, e[2], e[3])) return $"{name}[{i}]: as duas células precisam ser de dentro do prédio";
            }

        return null;
    }

    private static string? DoorError(HashSet<CellCoord> ground, CellCoord door, int width, int depth)
    {
        if (!ground.Contains(door)) return $"({door.X}, {door.Y}) não é piso do térreo";
        var open = Around.Select(d => new CellCoord(door.X + d.X, door.Y + d.Y)).Where(c => !ground.Contains(c)).ToList();
        if (open.Count == 0) return $"a porta em ({door.X}, {door.Y}) não dá para fora do prédio";
        if (open.Count > 1) return $"a porta em ({door.X}, {door.Y}) dá para mais de um lado; ponha-a no meio de uma parede";
        // o vão da frente chega à borda da planta: pátio fechado não é rua
        var seen = new HashSet<CellCoord> { open[0] };
        var queue = new Queue<CellCoord>(seen);
        while (queue.TryDequeue(out var cell))
        {
            if (cell.X < 0 || cell.Y < 0 || cell.X >= width || cell.Y >= depth) return null;
            foreach (var d in Around)
            {
                var next = new CellCoord(cell.X + d.X, cell.Y + d.Y);
                if (!ground.Contains(next) && seen.Add(next)) queue.Enqueue(next);
            }
        }

        return $"a porta em ({door.X}, {door.Y}) dá para um pátio fechado, sem saída para a rua";
    }

    private static string? StairError(DrawnPlanData data, HashSet<CellCoord> ground)
    {
        int floors = data.Floors.Count;
        if (data.Stair is not { } s) return floors > 1 ? $"a planta tem {floors} andares e nenhuma escada os liga" : null;
        if (s.Count != 2) return "[x, y] da célula da escada";
        if (floors == 1) return $"a escada em ({s[0]}, {s[1]}) não liga andar nenhum: a planta só tem o térreo";
        if (!ground.Contains(new CellCoord(s[0], s[1]))) return $"a escada em ({s[0]}, {s[1]}) está solta: ali não há piso nos andares";
        return s[0] == data.Door[0] && s[1] == data.Door[1] ? $"a escada em ({s[0]}, {s[1]}) está em cima da porta da rua" : null;
    }

    /// <summary>Todo piso de cada andar chega à porta da rua (ou à escada) por porta aberta: nenhum cômodo prende ninguém.</summary>
    private string? WayOutError()
    {
        for (int level = 0; level < Floors; level++)
        {
            var (cells, closed) = (CellsOf(Data.Floors[level]), ClosedEdges(level));
            var start = level == 0 ? Door : Stair!.Value;
            var seen = new HashSet<CellCoord> { start };
            var queue = new Queue<CellCoord>(seen);
            while (queue.TryDequeue(out var cell))
                foreach (var d in Around)
                {
                    var next = new CellCoord(cell.X + d.X, cell.Y + d.Y);
                    if (cells.Contains(next) && !closed.Contains(WallEdge.Between(cell, next)) && seen.Add(next)) queue.Enqueue(next);
                }

            foreach (var cell in cells.OrderBy(c => c.Y).ThenBy(c => c.X))
                if (!seen.Contains(cell)) return $"Floors[{level}].Doors: o cômodo em ({cell.X}, {cell.Y}) não tem porta que leve {(level == 0 ? "à rua" : "à escada")}";
        }

        return null;
    }

    // ---------------- o que os geradores leem ----------------

    private static bool Inside(DrawnFloor floor, int x, int y) =>
        y >= 0 && y < floor.Rows.Count && x >= 0 && x < floor.Rows[y].Length && floor.Rows[y][x] != Outside;

    private static HashSet<CellCoord> CellsOf(DrawnFloor floor)
    {
        var cells = new HashSet<CellCoord>();
        for (int y = 0; y < floor.Rows.Count; y++)
            for (int x = 0; x < floor.Rows[y].Length; x++)
                if (floor.Rows[y][x] != Outside) cells.Add(new CellCoord(x, y));
        return cells;
    }

    /// <summary>É piso do prédio (a planta tem o mesmo contorno em todos os andares).</summary>
    internal bool Covers(int x, int y) => Inside(Data.Floors[0], x, y);

    private HashSet<WallEdge> ClosedEdges(int level)
    {
        var floor = Data.Floors[level];
        var closed = new HashSet<WallEdge>();
        foreach (var cell in CellsOf(floor))
            foreach (var next in new[] { new CellCoord(cell.X + 1, cell.Y), new CellCoord(cell.X, cell.Y + 1) })
                if (Inside(floor, next.X, next.Y) && floor.Rows[next.Y][next.X] != floor.Rows[cell.Y][cell.X]) closed.Add(WallEdge.Between(cell, next));
        foreach (var e in floor.Walls ?? []) closed.Add(EdgeOf(e));
        foreach (var e in floor.Doors ?? []) closed.Remove(EdgeOf(e));
        return closed;
    }

    private static WallEdge EdgeOf(IReadOnlyList<int> e) => WallEdge.Between(new CellCoord(e[0], e[1]), new CellCoord(e[2], e[3]));

    /// <summary>Os cômodos do andar no giro do prédio: cada região fechada por parede ou porta, o da entrada primeiro.</summary>
    public FloorRooms RoomsAt(int level, int orientation, BuildingMaterial wall)
    {
        int turn = (orientation / 90 % 4 + 4) % 4, slot = turn * 2 + (wall == BuildingMaterial.StoneWall ? 0 : 1);
        return (_rooms[slot] ??= [.. Enumerable.Range(0, Floors).Select(l => ComputeRooms(l, turn * 90, wall))])[level];
    }

    private FloorRooms ComputeRooms(int level, int orientation, BuildingMaterial wall)
    {
        var floor = Data.Floors[level];
        var cells = CellsOf(floor);
        var closed = ClosedEdges(level);
        var doors = (floor.Doors ?? []).Select(EdgeOf).ToHashSet();
        var start = level == 0 ? Door : Stair!.Value;
        var seen = new HashSet<CellCoord>();
        var rooms = new List<Room>();
        foreach (var from in cells.OrderBy(c => c == start ? 0 : 1).ThenBy(c => c.Y).ThenBy(c => c.X))
        {
            if (!seen.Add(from)) continue;
            var part = new List<CellCoord> { from };
            for (int i = 0; i < part.Count; i++)
                foreach (var d in Around)
                {
                    var next = new CellCoord(part[i].X + d.X, part[i].Y + d.Y);
                    var edge = WallEdge.Between(part[i], next);
                    if (cells.Contains(next) && !closed.Contains(edge) && !doors.Contains(edge) && seen.Add(next)) part.Add(next);
                }

            string letter = floor.Rows[from.Y][from.X].ToString();
            rooms.Add(new Room(floor.Rooms?.GetValueOrDefault(letter), [.. part.OrderBy(c => c.Y).ThenBy(c => c.X).Select(c => Turn(c, orientation))]));
        }

        return new FloorRooms(rooms, Segments(closed, orientation, wall), Segments(doors, orientation, BuildingMaterial.Door));
    }

    private WallSegment[] Segments(IEnumerable<WallEdge> edges, int orientation, BuildingMaterial material) =>
        [.. edges.Select(e => WallEdge.Between(Turn(e.A, orientation), Turn(e.B, orientation)))
            .OrderBy(e => e.A.Y).ThenBy(e => e.A.X).ThenBy(e => e.B.Y).ThenBy(e => e.B.X).Select(e => new WallSegment(e.A, e.B, material))];

    /// <summary>Onde cada móvel fica no giro do prédio, na ordem de <see cref="FurnitureIds"/>.</summary>
    public FurnitureSpot[] SpotsAt(int orientation) =>
        [.. (Data.Furniture ?? []).Select(p => new FurnitureSpot(p.Floor, Turn(new CellCoord(p.X, p.Y), orientation), ((p.Facing - orientation) % 360 + 360) % 360))];

    public CellCoord Turn(CellCoord c, int orientation) => BuildingFootprintGenerator.Rotate(c.X, c.Y, Width, Depth, (orientation % 360 + 360) % 360);

    public bool Equals(DrawnPlan? other) => ReferenceEquals(this, other) || (other is not null && _hash == other._hash && _text == other._text);
    public override bool Equals(object? obj) => Equals(obj as DrawnPlan);
    public override int GetHashCode() => _hash;
    public override string ToString() => _text;
}

/// <summary>No mundo gravado a planta é o mesmo texto do cenário; ler confere de novo.</summary>
public sealed class DrawnPlanJsonConverter : JsonConverter<DrawnPlan>
{
    public override DrawnPlan Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var plan = DrawnPlan.Create(JsonSerializer.Deserialize<DrawnPlanData>(ref reader, DrawnPlan.Json));
        return plan.IsSuccess ? plan.Value! : throw new JsonException($"Plan.{plan.Error}");
    }

    public override void Write(Utf8JsonWriter writer, DrawnPlan value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value.Data, DrawnPlan.Json);
}
