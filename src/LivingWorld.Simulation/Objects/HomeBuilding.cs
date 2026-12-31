using System.Globalization;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Objects;

/// <summary>#1365: a obra grande da casa, pelo mesmo caminho da pequena (<see cref="HomeCommands"/>): <c>window|unwindow:andar:ax:ay:bx:by</c> (abrir ou fechar janela numa parede de fora),
/// <c>line:wall|open:andar:ax:ay:bx:by:n</c> (n trechos de parede de uma vez; a parede que isolaria uma parte ganha uma porta), <c>room:pronto:andar:x:y:w:h</c> (o cômodo pronto inteiro: ampliação, paredes, porta, tinta e
/// tipo), <c>kind:tipo:andar:x:y</c>, <c>roof:telhado</c> (<c>roof:original</c> volta ao de sempre) e <c>storey:add[:x:y]</c> ou <c>storey:drop</c> (o andar de cima e onde fica a escada). Tudo ou nada: a obra é
/// experimentada numa cópia, e só vale se ninguém fica preso, nenhum móvel fica atravessado, sem chão ou sem acesso. Preço, tipo, forma e limite são dado (<see cref="HomeBuild"/>).</summary>
public static class HomeBuilding
{
    private const int MaxLine = 16, MaxRoomSide = 8;

    internal static Result<HomeOutcome>? Run(WorldState world, Npc npc, Building building, ObjectCatalog catalog, HomeCatalog home, string[] parts, bool commit)
    {
        var job = new Job(world, npc, building, catalog, home, commit);
        return parts[0] switch
        {
            "window" or "unwindow" when parts.Length == 6 => Window(job, parts[0] == "window", Int(parts[1]), Edge(parts, 2)),
            "line" when parts.Length == 8 && parts[1] is "wall" or "open" => Line(job, parts[1], Int(parts[2]), Edge(parts, 3), Int(parts[7])),
            "room" when parts.Length == 7 => Room(job, parts[1], Int(parts[2]), Int(parts[3]), Int(parts[4]), Int(parts[5]), Int(parts[6])),
            "kind" when parts.Length == 5 => Kind(job, parts[1], Int(parts[2]), new CellCoord(Int(parts[3]), Int(parts[4]))),
            "roof" when parts.Length == 2 => Roof(job, parts[1]),
            "storey" when parts.Length is 2 or 4 && parts[1] == "add" => Raise(job, parts.Length == 4 ? new CellCoord(Int(parts[2]), Int(parts[3])) : null),
            "storey" when parts.Length == 2 && parts[1] == "drop" => Lower(job),
            _ => null,
        };
    }

    private sealed record Job(WorldState World, Npc Npc, Building Building, ObjectCatalog Catalog, HomeCatalog Home, bool Commit)
    {
        public HomeEdit Draft { get; } = Building.Edit?.Copy() ?? new HomeEdit();
        public BuildingLayout Layout => BuildingLayoutCache.Of(Building).Layout;
        public CachedRooms Rooms => BuildingRooms.Of(Building, Catalog);
        public HomeBuild Build => Home.Build;
    }

    private static int Int(string text) => int.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture);

    private static (CellCoord A, CellCoord B) Edge(string[] parts, int at) => (new CellCoord(Int(parts[at]), Int(parts[at + 1])), new CellCoord(Int(parts[at + 2]), Int(parts[at + 3])));

    private static bool Beside(CellCoord a, CellCoord b) => Math.Abs((long)a.X - b.X) + Math.Abs((long)a.Y - b.Y) == 1;

    private static Result<HomeOutcome> Refuse(string why) => HomeCommands.Refuse(why);

    // ---------------- janelas ----------------

    private static Result<HomeOutcome> Window(Job job, bool open, int floor, (CellCoord A, CellCoord B) at)
    {
        if (job.Build.Window is not { } window) return Refuse("aqui não se mexe em janela");
        if (floor < 0 || floor >= job.Layout.FloorLayouts.Count) return Refuse("esse andar não existe");
        if (!Beside(at.A, at.B)) return Refuse("a janela fica numa parede de fora");
        var plan = job.Layout.FloorLayouts[floor];
        var edge = WallEdge.Between(at.A, at.B);
        if (plan.Walls?.Any(w => w.Edge == edge) != true) return Refuse(plan.Doors?.Any(d => d.Edge == edge) == true ? "aí é a porta da rua" : "a janela fica numa parede de fora");
        bool inside = plan.Cells.Any(c => c.Cell == edge.A);
        var (cell, beyond) = inside ? (edge.A, edge.B) : (edge.B, edge.A);
        if (Covered(job.World, job.Building, beyond, floor)) return Refuse("a casa do lado tapa essa parede");
        bool now = HasWindow(job.Building, floor, cell, beyond);
        if (now == open) return Refuse(open ? "já tem uma janela aí" : "não há janela aí");
        var windows = job.Draft.Windows ??= [];
        windows.RemoveAll(w => w.Floor == floor && w.Edge == edge);
        if (Default(job.Building, floor, cell, beyond) != open) windows.Add(new WindowEdit(floor, edge.A.X, edge.A.Y, edge.B.X, edge.B.Y, open));
        return Finish(job, open ? window.Price : window.Close, open ? "a janela" : "fechar a janela", open ? "Abrir janela" : "Fechar janela", open ? "Janela aberta na parede" : "Janela fechada");
    }

    private static bool Default(Building building, int floor, CellCoord cell, CellCoord beyond) =>
        building.Position is { } o && HomeEditor.DefaultWindow(new CellCoord(o.X + cell.X, o.Y + cell.Y), floor, new CellCoord(beyond.X - cell.X, beyond.Y - cell.Y));

    /// <summary>A parede de fora entre <paramref name="cell"/> (da casa) e <paramref name="beyond"/> mostra janela: a que o morador abriu, ou a de sempre se ele não a fechou.</summary>
    public static bool HasWindow(Building building, int floor, CellCoord cell, CellCoord beyond)
    {
        var edge = WallEdge.Between(cell, beyond);
        if (building.Edit?.Windows is { } windows)
            foreach (var w in windows)
                if (w.Floor == floor && w.Edge == edge) return w.Open;
        return Default(building, floor, cell, beyond);
    }

    private static bool Covered(WorldState world, Building building, CellCoord beyond, int floor) =>
        building.Position is { } o && BuildingGroundIndex.Covering(world, new CellCoord(o.X + beyond.X, o.Y + beyond.Y)) is { } other && BuildingLayoutCache.Of(other).Layout.Floors > floor;

    /// <summary>A beleza que a obra deu ao cômodo: a janela aberta soma a vista, a fechada a tira, e o telhado vale para os cômodos do último andar. Sem obra, zero.</summary>
    internal static double Beauty(Building building, HomeCatalog home, int floors, int floor, IReadOnlySet<CellCoord> cells, IReadOnlySet<WallEdge> outer)
    {
        if (building.Edit is not { } edit) return 0;
        double beauty = floor == floors - 1 ? home.Build.Roof(edit.Roof)?.Beauty ?? 0 : 0;
        if (edit.Windows is { } windows && home.Build.Window is { } window)
            foreach (var w in windows)
            {
                var edge = w.Edge;
                if (w.Floor != floor || !outer.Contains(edge)) continue;
                bool a = cells.Contains(edge.A), b = cells.Contains(edge.B);
                if (a == b || Default(building, floor, a ? edge.A : edge.B, a ? edge.B : edge.A) == w.Open) continue;
                beauty += w.Open ? window.Beauty : -window.Beauty;
            }

        return Math.Round(beauty, 2);
    }

    // ---------------- paredes de uma vez ----------------

    private static Result<HomeOutcome> Line(Job job, string op, int floor, (CellCoord A, CellCoord B) at, int count)
    {
        if (floor < 0 || floor >= job.Layout.FloorLayouts.Count) return Refuse("esse andar não existe");
        if (!Beside(at.A, at.B)) return Refuse("a parede fica entre duas células vizinhas");
        if (count is < 1 or > MaxLine) return Refuse($"de 1 a {MaxLine} trechos de uma vez");
        var (dx, dy) = at.A.X == at.B.X ? (1, 0) : (0, 1);
        var plan = job.Layout.FloorLayouts[floor];
        var changed = new List<WallEdge>();
        for (int i = 0; i < count; i++)
        {
            var edge = WallEdge.Between(new CellCoord(at.A.X + dx * i, at.A.Y + dy * i), new CellCoord(at.B.X + dx * i, at.B.Y + dy * i));
            if (HomeEditor.EdgeState(plan, job.Rooms.Floors[floor], edge) == (op == "wall" ? "open" : "wall")) changed.Add(edge);
        }

        if (changed.Count == 0) return Refuse(op == "wall" ? "não há vão aí para levantar parede" : "não há parede de dentro aí");
        foreach (var edge in changed) Set(job.Draft, floor, edge, op);
        if (op == "open") return Finish(job, job.Build.Demolish * changed.Count, "a obra", $"Derrubar {Stretch(changed.Count)}", $"{Stretch(changed.Count)}: parede derrubada");

        var (layout, rooms) = BuildingRooms.With(job.Building, job.Draft, job.Catalog);
        long price = job.Build.Wall * changed.Count;
        if (!Cuts(job, layout, rooms, floor)) return Finish(job, price, "a obra", $"Levantar {Stretch(changed.Count)}", $"{Stretch(changed.Count)}: parede levantada");
        foreach (var edge in changed) // a parede fecharia uma parte da casa: um dos trechos vira porta
        {
            Set(job.Draft, floor, edge, "door");
            if (Trouble(job) is null)
                return Finish(job, price + job.Build.Door, "a obra", $"Levantar {Stretch(changed.Count)} com uma porta", $"{Stretch(changed.Count)}: parede levantada, com uma porta");
            Set(job.Draft, floor, edge, "wall");
        }

        return Refuse("deixaria parte da casa sem caminho até a porta");
    }

    private static string Stretch(int count) => count == 1 ? "1 trecho" : $"{count} trechos";

    private static void Set(HomeEdit draft, int floor, WallEdge edge, string state)
    {
        draft.Edges.RemoveAll(e => e.Floor == floor && e.Edge == edge);
        draft.Edges.Add(new EdgeEdit(floor, edge.A.X, edge.A.Y, edge.B.X, edge.B.Y, state));
    }

    // ---------------- cômodos ----------------

    private static Result<HomeOutcome> Room(Job job, string id, int floor, int x, int y, int w, int h)
    {
        if (job.Build.Rooms?.FirstOrDefault(r => r.Id == id) is not { } plan) return Refuse("esse cômodo pronto não existe");
        if (w is < 1 or > MaxRoomSide || h is < 1 or > MaxRoomSide) return Refuse($"o cômodo vai de 1 a {MaxRoomSide} células de lado");
        if (floor < 0 || floor >= job.Layout.FloorLayouts.Count) return Refuse("esse andar não existe");
        if (job.Catalog.Rooms?.Kinds.FirstOrDefault(k => k.Id == plan.Kind) is { } kind && w * h < kind.MinCells) return Refuse($"{plan.Name} precisa de pelo menos {kind.MinCells} células");
        var rect = new HashSet<CellCoord>();
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++) rect.Add(new CellCoord(x + i, y + j));
        var have = job.Layout.FloorLayouts[floor].Cells.Select(c => c.Cell).ToHashSet();
        long price = 0;
        if (!rect.IsSubsetOf(have))
        {
            if (floor > 0) return Refuse("no andar de cima o cômodo só vai até onde a casa vai");
            if (HomeCommands.Grow(job.World, job.Building, job.Home, x, y, w, h, out var added) is { } outside) return Refuse(outside);
            job.Draft.Cells.AddRange(added);
            price += job.Build.Cell * added.Count;
        }

        var before = job.Rooms;
        var (layout, rooms) = BuildingRooms.With(job.Building, job.Draft, job.Catalog);
        bool door = false;
        var border = new List<(WallEdge Edge, CellCoord Out)>();
        foreach (var cell in rect.OrderBy(c => c.Y).ThenBy(c => c.X))
            foreach (var d in HomeEditor.Around)
            {
                var next = new CellCoord(cell.X + d.X, cell.Y + d.Y);
                var edge = WallEdge.Between(cell, next);
                string state = HomeEditor.EdgeState(layout.FloorLayouts[floor], rooms.Floors[floor], edge);
                if (state is "outer" or "none") continue;
                if (rect.Contains(next))
                {
                    if (state == "open" || edge.A != cell) continue; // cada aresta de dentro uma vez só
                    Set(job.Draft, floor, edge, "open");
                    price += job.Build.Demolish;
                    continue;
                }

                border.Add((edge, next));
                if (state == "door") door = true;
                else if (state == "open")
                {
                    Set(job.Draft, floor, edge, "wall");
                    price += job.Build.Wall;
                }
            }

        job.Draft.Kinds?.RemoveAll(k => k.Floor == floor && rect.Contains(new CellCoord(k.X, k.Y)));
        (job.Draft.Kinds ??= []).Add(new RoomMark(floor, x, y, plan.Kind));
        if (border.Count > 0 && !door)
        {
            string why = "não há onde pôr a porta do cômodo";
            foreach (var (edge, _) in border.OrderByDescending(b => rooms.RoomAt(floor, b.Out)?.Cells.Count(c => !rect.Contains(c)) ?? 0).ThenBy(b => b.Edge.A.Y).ThenBy(b => b.Edge.A.X).ThenBy(b => b.Edge.B.X))
            {
                var old = job.Draft.Edges.FirstOrDefault(e => e.Floor == floor && e.Edge == edge);
                Set(job.Draft, floor, edge, "door");
                if (Trouble(job) is not { } trouble) { door = true; break; }
                why = trouble;
                job.Draft.Edges.RemoveAll(e => e.Floor == floor && e.Edge == edge);
                if (old is not null) job.Draft.Edges.Add(old);
            }

            if (!door) return Refuse(why);
            price += job.Build.Door;
        }

        KeepKinds(job, before, rect, floor);
        price += PaintRoom(job, plan, floor, rect);
        return Finish(job, price, $"{plan.Name} de {w} por {h}", $"Fazer {plan.Name.ToLowerInvariant()} de {w} por {h}", $"{plan.Name} de {w} por {h}: pronto");
    }

    /// <summary>O que sobrou de cada cômodo cortado segue com o tipo que tinha.</summary>
    private static void KeepKinds(Job job, CachedRooms before, IReadOnlySet<CellCoord> rect, int floor)
    {
        var (_, after) = BuildingRooms.With(job.Building, job.Draft, job.Catalog);
        foreach (var room in after.Floors[floor].Rooms)
            foreach (var cell in room.Cells)
            {
                if (rect.Contains(cell)) break;
                if (before.RoomAt(floor, cell) is not { } was) continue;
                if (was.Kind is { } kind && kind != room.Kind) job.Draft.Kinds!.Insert(0, new RoomMark(floor, cell.X, cell.Y, kind));
                break;
            }
    }

    private static long PaintRoom(Job job, HomeRoomPlan plan, int floor, IReadOnlySet<CellCoord> rect)
    {
        var (_, rooms) = BuildingRooms.With(job.Building, job.Draft, job.Catalog);
        var marks = new List<(PaintMark Mark, long Price)>();
        if (job.Home.Paint(plan.Floor ?? "") is { } tile)
            foreach (var cell in rect.OrderBy(c => c.Y).ThenBy(c => c.X)) marks.Add((new PaintMark("floor", floor, cell.X, cell.Y, 0, 0, tile.Id), tile.Price));
        if (job.Home.Paint(plan.Wall ?? "") is { } wall)
            foreach (var cell in rect.OrderBy(c => c.Y).ThenBy(c => c.X))
                foreach (var d in HomeEditor.Around)
                {
                    var next = new CellCoord(cell.X + d.X, cell.Y + d.Y);
                    var edge = WallEdge.Between(cell, next);
                    if (!rect.Contains(next) && rooms.Blocked[floor].Contains(edge)) marks.Add((new PaintMark("wall", floor, edge.A.X, edge.A.Y, edge.B.X, edge.B.Y, wall.Id), wall.Price));
                }

        long price = 0;
        foreach (var (mark, cost) in marks)
        {
            if (job.Draft.Paints.Contains(mark)) continue;
            job.Draft.Paints.RemoveAll(p => HomeCommands.Same(p, mark));
            job.Draft.Paints.Add(mark);
            price += cost;
        }

        return price;
    }

    private static Result<HomeOutcome> Kind(Job job, string kind, int floor, CellCoord cell)
    {
        if (job.Catalog.Rooms?.Kinds.Any(k => k.Id == kind) != true) return Refuse("esse tipo de cômodo não existe");
        if (floor < 0 || floor >= job.Layout.FloorLayouts.Count) return Refuse("esse andar não existe");
        if (job.Rooms.RoomAt(floor, cell) is not { } room) return Refuse("aí não há cômodo");
        if (room.Kind == kind) return Refuse($"já é: {kind}");
        var inside = room.Cells.ToHashSet();
        job.Draft.Kinds?.RemoveAll(k => k.Floor == floor && inside.Contains(new CellCoord(k.X, k.Y)));
        (job.Draft.Kinds ??= []).Add(new RoomMark(floor, cell.X, cell.Y, kind));
        return Finish(job, 0, "o cômodo", $"Usar como {kind}", $"O cômodo agora é: {kind}");
    }

    // ---------------- telhado e andares ----------------

    private static Result<HomeOutcome> Roof(Job job, string id)
    {
        if (job.Build.Roofs is not { Count: > 0 }) return Refuse("aqui não se troca o telhado");
        var roof = job.Build.Roof(id);
        if (roof is null && id != "original") return Refuse("esse telhado não existe");
        if (job.Draft.Roof == roof?.Id) return Refuse("o telhado já é esse");
        job.Draft.Roof = roof?.Id;
        int cells = job.Layout.FloorLayouts[0].Cells.Count;
        return Finish(job, (roof?.Price ?? 0) * cells, "o telhado", roof is null ? "Voltar ao telhado original" : $"Telhado: {roof.Name}", roof is null ? "Telhado original de volta" : $"Telhado novo: {roof.Name}");
    }

    /// <summary>O preço do andar novo: por célula de piso do térreo.</summary>
    internal static long StoreyPrice(Building building, HomeCatalog home) => home.Build.Storey * BuildingLayoutCache.Of(building).Layout.FloorLayouts[0].Cells.Count;

    internal static int MaxFloors(HomeCatalog home) => Math.Min(home.Build.MaxStoreys, BuildingShape.MaxFloors);

    private static Result<HomeOutcome> Raise(Job job, CellCoord? stair)
    {
        int floors = job.Layout.Floors;
        if (floors >= MaxFloors(job.Home)) return Refuse(job.Build.MaxStoreys <= 1 ? "aqui não se levanta andar" : $"a casa vai até {MaxFloors(job.Home)} andares");
        job.Draft.Storeys++;
        if (BuildingLayoutCache.BaseOf(job.Building).Layout.Floors == 1 && floors == 1)
        {
            var ground = job.Layout.FloorLayouts[0].Cells.Where(c => c.Material == BuildingMaterial.Floor).Select(c => c.Cell).ToHashSet();
            if (stair is { } wanted && !ground.Contains(wanted)) return Refuse("a escada fica numa célula de piso da casa");
            var taken = HomeFurniture.CellsOf(HomeFurniture.Of(job.Building, job.Catalog), job.Catalog, 0);
            var kept = HomeFurniture.FamilyBedCells(job.Building, job.Catalog, 0); // o lugar guardado das camas de quem ainda vai chegar fica para o fim
            var closed = job.Rooms.Blocked[0];
            IEnumerable<CellCoord> options = stair is { } one ? [one] // sem pedido, o canto mais fechado que não atrapalha
                : ground.Where(c => !taken.Contains(c)).OrderBy(c => kept.Contains(c)).ThenByDescending(c => HomeEditor.Around.Count(d => closed.Contains(WallEdge.Between(c, new CellCoord(c.X + d.X, c.Y + d.Y))))).ThenBy(c => c.Y).ThenBy(c => c.X);
            string why = "não há lugar livre para a escada: tire um móvel de um canto";
            bool found = false;
            foreach (var cell in options)
            {
                job.Draft.Stair = cell;
                if (StairTrouble(job, cell, taken) is not { } trouble) { found = true; break; }
                if (stair is not null) why = trouble;
            }

            if (!found) return Refuse(why);
        }

        return Finish(job, StoreyPrice(job.Building, job.Home), "o andar", "Levantar um andar", "Andar novo pronto: suba pela escada");
    }

    private static string? StairTrouble(Job job, CellCoord cell, IReadOnlySet<CellCoord> taken)
    {
        if (taken.Contains(cell)) return "tem um móvel onde a escada ficaria";
        var materials = job.Layout.FloorLayouts[0].Cells.ToDictionary(c => c.Cell, c => c.Material);
        CellCoord? entry = FurniturePlanner.StartOf(materials, 0) is { } start ? FurniturePlanner.EntryOf(materials, start, 0) : null;
        return HomeEditor.Doorways(job.Rooms.Floors[0], entry).Contains(cell) ? "a escada bloquearia a passagem da porta" : Trouble(job);
    }

    private static Result<HomeOutcome> Lower(Job job)
    {
        if (job.Draft.Storeys < 1) return Refuse("só se tira o andar que você levantou");
        int top = job.Layout.Floors - 1;
        if (HomeFurniture.Of(job.Building, job.Catalog).Any(p => p.Spot?.Floor == top)) return Refuse("tire antes os móveis do andar de cima");
        job.Draft.Storeys--;
        if (job.Draft.Storeys == 0) job.Draft.Stair = null;
        job.Draft.Edges.RemoveAll(e => e.Floor == top);
        job.Draft.Paints.RemoveAll(p => p.Floor == top);
        job.Draft.Windows?.RemoveAll(w => w.Floor == top);
        job.Draft.Kinds?.RemoveAll(k => k.Floor == top);
        return Finish(job, job.Build.Demolish * job.Layout.FloorLayouts[top].Cells.Count, "a demolição", "Tirar o andar de cima", "Andar de cima retirado");
    }

    // ---------------- validar, pagar, aplicar ----------------

    private static Result<HomeOutcome> Finish(Job job, long price, string what, string ask, string done)
    {
        if (Trouble(job) is { } why) return Refuse(why);
        if (HomeCommands.Pay(job.World, job.Npc, job.Home, price, job.Commit, what) is { } refusal) return Refuse(refusal);
        if (!job.Commit) return HomeCommands.Ok(price, 0, ask);
        Adopt(job.World, job.Building, job.Draft);
        return HomeCommands.Ok(price, 0, done);
    }

    /// <summary>A casa passa a ter a obra de <paramref name="draft"/> (os móveis, a carga e o carro ficam como estão).</summary>
    internal static void Adopt(WorldState world, Building building, HomeEdit draft)
    {
        var edit = HomeCommands.Editable(world, building);
        bool shape = edit.Storeys != draft.Storeys || edit.Cells.Count != draft.Cells.Count;
        (edit.Edges, edit.Cells, edit.Paints) = (draft.Edges, draft.Cells, draft.Paints);
        edit.Windows = draft.Windows is { Count: > 0 } ? draft.Windows : null;
        edit.Kinds = draft.Kinds is { Count: > 0 } ? draft.Kinds : null;
        (edit.Roof, edit.Storeys, edit.Stair) = (draft.Roof, draft.Storeys, draft.Stair);
        HomeCommands.Touched(world, building);
        if (shape) Building.TouchLayoutVersion();
    }

    private static string? Trouble(Job job) => Trouble(job.World, job.Building, job.Catalog, job.Draft);

    /// <summary>A obra deixa sem caminho alguma parte do andar que hoje se alcança.</summary>
    private static bool Cuts(Job job, BuildingLayout layout, CachedRooms rooms, int floor)
    {
        var taken = HomeFurniture.CellsOf(HomeFurniture.Of(job.Building, job.Catalog), job.Catalog, floor);
        return HomeEditor.Unreached(layout.FloorLayouts[floor], rooms.Floors[floor], taken) is > 0 and var cut && cut > HomeEditor.Unreached(job.Layout.FloorLayouts[floor], job.Rooms.Floors[floor], taken);
    }

    /// <summary>Por que a casa não pode ficar como em <paramref name="draft"/> (ou nulo): gente ou móvel sem chão, móvel atravessado ou sem acesso, ou parte da casa sem caminho até a porta.
    /// Só conta o que a obra estraga, não o que já estava assim.</summary>
    internal static string? Trouble(WorldState world, Building building, ObjectCatalog catalog, HomeEdit draft)
    {
        var (layout, rooms) = BuildingRooms.With(building, draft, catalog);
        var now = BuildingLayoutCache.Of(building).Layout;
        var nowRooms = BuildingRooms.Of(building, catalog);
        var pieces = HomeFurniture.Of(building, catalog);
        for (int floor = 0; floor < now.FloorLayouts.Count; floor++)
        {
            var taken = HomeFurniture.CellsOf(pieces, catalog, floor);
            if (floor >= layout.FloorLayouts.Count)
            {
                if (taken.Count > 0) return "há móvel no andar que sairia";
                if (AnyoneAt(world, building, floor, null)) return "há gente no andar que sairia";
                continue;
            }

            var (floorCells, walkable) = CellsOf(layout.FloorLayouts[floor]);
            var (oldFloor, oldWalkable) = CellsOf(now.FloorLayouts[floor]);
            var lost = oldWalkable.Where(c => !walkable.Contains(c)).ToHashSet();
            if (lost.Count > 0 && AnyoneAt(world, building, floor, lost)) return "há gente na parte que sairia";
            foreach (var piece in pieces)
            {
                if (piece.Spot is not { } spot || spot.Floor != floor) continue;
                var body = FurnitureBody.Of(catalog.Find(piece.Id), spot.Cell, spot.Facing);
                string name = catalog.Find(piece.Id)?.Name ?? piece.Id;
                foreach (var cell in body.Cells)
                {
                    if (oldFloor.Contains(cell) && !floorCells.Contains(cell)) return $"há um móvel aí: {name}";
                    foreach (var d in HomeEditor.Around)
                    {
                        var next = new CellCoord(cell.X + d.X, cell.Y + d.Y);
                        var edge = WallEdge.Between(cell, next);
                        if (body.Covers(next) && rooms.Blocked[floor].Contains(edge) && !nowRooms.Blocked[floor].Contains(edge)) return $"a parede atravessaria: {name}";
                    }
                }

                if (FurniturePlacement.HasAccess(body, taken, nowRooms.Blocked[floor], oldWalkable) && !FurniturePlacement.HasAccess(body, taken, rooms.Blocked[floor], walkable)) return $"ninguém alcançaria: {name}";
            }

            foreach (var door in rooms.Floors[floor].Doors)
                if ((taken.Contains(door.A) || taken.Contains(door.B)) && !nowRooms.Floors[floor].Doors.Any(d => d.Edge == door.Edge)) return "há um móvel na frente da porta nova";
        }

        for (int floor = 0; floor < layout.FloorLayouts.Count; floor++)
        {
            var taken = HomeFurniture.CellsOf(pieces, catalog, floor);
            int cut = HomeEditor.Unreached(layout.FloorLayouts[floor], rooms.Floors[floor], taken);
            if (cut > 0 && cut > (floor < now.FloorLayouts.Count ? HomeEditor.Unreached(now.FloorLayouts[floor], nowRooms.Floors[floor], taken) : 0)) return "deixaria parte da casa sem caminho até a porta";
        }

        return null;
    }

    /// <summary>A peça que a parede na aresta cortaria ao meio, ou nulo.</summary>
    internal static string? Splits(IReadOnlyList<HomePiece> pieces, ObjectCatalog catalog, int floor, WallEdge edge)
    {
        foreach (var piece in pieces)
            if (piece.Spot is { } spot && spot.Floor == floor && FurnitureBody.Of(catalog.Find(piece.Id), spot.Cell, spot.Facing) is var body && body.Cells.Contains(edge.A) && body.Cells.Contains(edge.B)) return piece.Id;
        return null;
    }

    private static (HashSet<CellCoord> Floor, HashSet<CellCoord> Walkable) CellsOf(FloorLayout floor) =>
        (floor.Cells.Where(c => c.Material == BuildingMaterial.Floor).Select(c => c.Cell).ToHashSet(), floor.Cells.Where(c => InteriorWalkability.IsWalkable(c.Material)).Select(c => c.Cell).ToHashSet());

    /// <summary>Há alguém no andar (em <paramref name="cells"/>, ou em qualquer célula dele).</summary>
    private static bool AnyoneAt(WorldState world, Building building, int floor, IReadOnlySet<CellCoord>? cells)
    {
        if (building.Position is not { } origin) return false;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (PlayerGround.FloorOf(npc) != floor || PlayerGround.InsideBuilding(world, npc) != building.Id.Value) continue;
            var pose = PlayerGround.PoseOf(world, npc);
            if (cells is null || cells.Contains(new CellCoord(pose.X - origin.X, pose.Y - origin.Y))) return true;
        }

        return false;
    }
}
