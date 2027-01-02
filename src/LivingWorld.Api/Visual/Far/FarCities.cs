using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;

namespace LivingWorld.Api.Visual.Far;

/// <summary>#1600: o retrato simples de todas as cidades, para desenhá-las de longe. <see cref="Night"/>: as janelas de <see cref="FarCity.Lit"/> estão acesas.</summary>
public sealed record FarCitiesView(bool Night, IReadOnlyList<FarCity> Cities);

/// <summary>Uma cidade. <see cref="Version"/> muda só quando o desenho dela muda (obra, incêndio, queda, prédio novo); de quem já a tem (<c>?known=id:versão</c>),
/// <see cref="Kinds"/>, <see cref="Buildings"/> e <see cref="Avenues"/> não voltam. <see cref="Lit"/> (os prédios com luz na janela) vem sempre e não conta na versão.</summary>
public sealed record FarCity(Guid Id, string Version, IReadOnlyList<long> Lit)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<FarKind>? Kinds { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<FarBuilding>? Buildings { get; init; }

    /// <summary>As ruas asfaltadas, nas linhas de <see cref="AvenueRows"/>; ausente na cidade de terra.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FarAvenues? Avenues { get; init; }
}

public sealed record FarAvenues(int X, int Y, IReadOnlyList<string> Rows);

/// <summary>O que dá a cara do prédio e se repete pela cidade: o mesmo que <see cref="BuildingStateVisual"/> diz, sem quem está nele.</summary>
public sealed record FarKind(
    int Type, string Function, string? TypeName, string? PlaceName, string? Name, bool Closed,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<BuildingPartVisual>? Fabric,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BuildingLookVisual? Look);

/// <summary>Um prédio: o tipo (<see cref="Kind"/>, índice em <see cref="FarCity.Kinds"/>), a célula dele, os andares, o material da maior parte da parede e a planta do
/// térreo em retângulos <c>[x, y, largura, fundura]</c> a partir dela.</summary>
public sealed record FarBuilding(long Id, int Kind, int X, int Y, int Floors, int Wall, IReadOnlyList<int[]> Plan)
{
    /// <summary>A abertura da porta: <c>[ax, ay, bx, by, dx, dy]</c>, a aresta em cantos de célula e o lado para onde abre.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int[]? Door { get; init; }

    /// <summary>Milésimos da estrutura destruída por poder e do que o fogo levou, em degraus de 125; ausentes no prédio inteiro.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? DamagePm { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? BurntPm { get; init; }

    /// <summary>Canteiro: os décimos já erguidos (0 a 10); ausente no prédio pronto.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Work { get; init; }
}

/// <summary>#1600: monta o retrato sob pedido, do mesmo lugar que o escopo da cidade (planta, lote, função e luz), e só lê: nada aqui roda por tick, entra no mundo
/// ou no save.</summary>
public static class FarCities
{
    private const int Step = 125; // o ferimento anda em degraus, para a versão não mudar a cada golpe

    private sealed record Kept(long Key, FarCity City);

    private static readonly ConditionalWeakTable<WorldState, Dictionary<Guid, Kept>> Ready = new();

    /// <param name="gate">A trava do mundo: tomada uma cidade por vez, para a primeira leitura de um mundo grande não segurar o tick e os outros pedidos.</param>
    /// <param name="known">As versões que quem pede já tem, por cidade.</param>
    /// <param name="viewer">O corpo com que se olha (#1371): o lugar escondido não vai a quem não o acha. Sem dizer, nenhum escondido vai; −1, de quem só assiste, todos.</param>
    public static FarCitiesView Of(WorldHost host, object gate, PresentationNameResolver names, IReadOnlyDictionary<Guid, string>? known = null, long? viewer = null)
    {
        WorldState world;
        List<CityId> ids;
        bool night;
        lock (gate)
        {
            world = host.Current;
            ids = world.ActiveCities().Select(city => city.Id).OrderBy(id => id.Value).ToList();
            night = ObservableProjector.IsNight(world);
        }

        var cities = new List<FarCity>(ids.Count);
        foreach (var id in ids)
            lock (gate)
                if (world.FindActiveCity(id) is { } city)
                    cities.Add(Of(world, names, city, known?.GetValueOrDefault(id.Value), night, viewer));
        return new FarCitiesView(night, cities);
    }

    private static FarCity Of(WorldState world, PresentationNameResolver names, City city, string? had, bool night, long? viewer)
    {
        IReadOnlyList<StudyHidden> hidden = viewer is null ? world.Extraordinary.Study?.Hidden ?? [] : ScopeVeil.PlacesFor(world, viewer);
        FarCity whole;
        if (hidden.Count > 0) whole = Draw(new ScopeProjectionFrame(world, names.For(world)), city, hidden); // o que cada um acha não se guarda
        else
        {
            var ready = Ready.GetOrCreateValue(world);
            long key = KeyOf(world, city, night);
            if (!ready.TryGetValue(city.Id.Value, out var kept) || kept.Key != key)
                ready[city.Id.Value] = kept = new Kept(key, Draw(new ScopeProjectionFrame(world, names.For(world)), city, hidden));
            whole = kept.City;
        }

        return whole.Version == had ? whole with { Kinds = null, Buildings = null, Avenues = null } : whole;
    }

    /// <summary>O que pode mudar o retrato desde a última leitura: a hora do mundo (o tick) e o que anda dentro dela, obra, ferimento, fogo e reforma.</summary>
    private static long KeyOf(WorldState world, City city, bool night)
    {
        long key = world.CurrentDate.TotalHours * 2 + (night ? 1 : 0);
        void Mix(long value) => key = unchecked((key ^ value) * 1099511628211L);
        foreach (var building in world.BuildingsIn(city.Id))
        {
            Mix(building.Id.Value);
            Mix((building.DamagePm + 1L) * 65_537 + (building.Edit?.Version ?? 0));
        }

        foreach (var burnt in world.Fire?.Damage ?? []) Mix(burnt.Building * 1001 + burnt.Pm);
        foreach (var work in WorkView.InCity(world, city.Id)) Mix(work.Id * 11 + (long)(work.Progress * 10));
        return key;
    }

    /// <summary><c>id:versão,id:versão</c>; o que não se lê é ignorado (a cidade volta inteira).</summary>
    public static IReadOnlyDictionary<Guid, string> Known(string? text)
    {
        var known = new Dictionary<Guid, string>();
        foreach (string entry in (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
            if (entry.Split(':') is [var id, var version] && Guid.TryParse(id, out var city)) known[city] = version;
        return known;
    }

    private static FarCity Draw(ScopeProjectionFrame frame, City city, IReadOnlyList<StudyHidden> hidden)
    {
        var world = frame.World;
        var standing = new List<Building>();
        var places = new List<(CellCoord At, int Orientation)>();
        if (frame.BoundsOf(city.Id) is { } bounds)
            foreach (var building in world.BuildingsIn(city.Id)) // por id
                if (BuildingPlacementResolver.ResolveLot(building, city, world, bounds) is { } lot && !ScopeVeil.Covers(hidden, lot.Position)
                    && LivingScopeProjector.FitsInside(building, lot.Position, lot.Orientation, bounds))
                {
                    standing.Add(building);
                    places.Add((lot.Position, lot.Orientation));
                }

        var states = ObservableProjector.BuildingStates(frame.Observable, standing);
        var kinds = new List<FarKind>();
        var kindOf = new Dictionary<FarKind, int>();
        var rows = new List<FarBuilding>(standing.Count);
        var lit = new List<long>();
        for (int i = 0; i < standing.Count; i++)
        {
            var (building, state, (at, orientation)) = (standing[i], states[i], places[i]);
            if (state.Lit) lit.Add(building.Id.Value);
            var kind = new FarKind(building.BuildingTypeId, state.Function, state.TypeName, state.LocationTypeName, state.Use?.Name, state.Closed, Parts(state.Fabric), state.Look);
            if (!kindOf.TryGetValue(kind, out int index))
            {
                kindOf[kind] = index = kinds.Count;
                kinds.Add(kind);
            }

            var plan = ObservableProjector.Plan(building, orientation);
            rows.Add(new FarBuilding(building.Id.Value, index, at.X, at.Y, plan.Floors, (int)WallOf(plan), Rectangles(plan.GroundFootprint))
            {
                Door = DoorOf(plan),
                DamagePm = Stepped(building.DamagePm),
                BurntPm = Stepped(state.BurntPm ?? 0),
                Work = WorkView.Of(world, building) is { } work ? (int)Math.Floor(work.Progress * 10) : null,
            });
        }

        var streets = hidden.Count == 0 && AvenueRows.In(world, [city]) is [var paved] ? new FarAvenues(paved.X, paved.Y, paved.Rows) : null;
        string version = VersionOf(kinds, rows, streets);
        return new FarCity(city.Id.Value, version, lit) { Kinds = kinds, Buildings = rows, Avenues = streets };
    }

    /// <summary>Com igualdade por conteúdo, para o tipo repetido ser um só.</summary>
    private static IReadOnlyList<BuildingPartVisual>? Parts(IReadOnlyList<BuildingPartVisual>? made) =>
        made is null ? null : ValueList<BuildingPartVisual>.Of(made.Select(part => part with { DoneTick = 0 }).ToList());

    private static int? Stepped(int pm) => pm <= 0 ? null : Math.Min(1000, (pm + Step - 1) / Step * Step);

    private static BuildingMaterial WallOf(BuildingPlan plan)
    {
        var count = new SortedDictionary<int, int>();
        foreach (var wall in plan.GroundWalls ?? []) count[(int)wall.Material] = count.GetValueOrDefault((int)wall.Material) + 1;
        return count.Count == 0 ? default : (BuildingMaterial)count.MaxBy(entry => entry.Value).Key;
    }

    private static int[]? DoorOf(BuildingPlan plan)
    {
        if (plan.GroundDoors is not [var door, ..]) return null;
        var cells = plan.GroundFootprint.Select(cell => cell.Cell).ToHashSet();
        bool upright = door.A.X == door.B.X; // a aresta corre no y: a porta abre para leste ou oeste
        var (x, y) = (Math.Min(door.A.X, door.B.X), Math.Min(door.A.Y, door.B.Y));
        var (dx, dy) = upright ? (cells.Contains(new CellCoord(x, y)) ? -1 : 1, 0) : (0, cells.Contains(new CellCoord(x, y)) ? -1 : 1);
        return [door.A.X, door.A.Y, door.B.X, door.B.Y, dx, dy];
    }

    /// <summary>A planta em poucos retângulos: cada célula ainda solta, da primeira linha para a última, cresce para o lado e depois para baixo.</summary>
    public static IReadOnlyList<int[]> Rectangles(IReadOnlyList<FootprintCell> footprint)
    {
        var left = footprint.Select(cell => cell.Cell).ToHashSet();
        var found = new List<int[]>();
        foreach (var cell in left.OrderBy(c => c.Y).ThenBy(c => c.X).ToList())
        {
            if (!left.Contains(cell)) continue;
            int wide = 1, deep = 1;
            while (left.Contains(new CellCoord(cell.X + wide, cell.Y))) wide++;
            while (Enumerable.Range(0, wide).All(i => left.Contains(new CellCoord(cell.X + i, cell.Y + deep)))) deep++;
            for (int y = 0; y < deep; y++)
                for (int x = 0; x < wide; x++) left.Remove(new CellCoord(cell.X + x, cell.Y + y));
            found.Add([cell.X, cell.Y, wide, deep]);
        }

        return found;
    }

    /// <summary>FNV-1a do que se desenha.</summary>
    private static string VersionOf(List<FarKind> kinds, List<FarBuilding> rows, FarAvenues? streets)
    {
        ulong hash = 14695981039346656037UL;
        void Mix(long value) => hash = (hash ^ (ulong)value) * 1099511628211UL;
        void Say(string? text)
        {
            foreach (char letter in text ?? "\0") Mix(letter);
            Mix(-1);
        }

        foreach (var kind in kinds)
        {
            Mix(kind.Type);
            Say(kind.Function);
            Say(kind.TypeName);
            Say(kind.PlaceName);
            Say(kind.Name);
            Mix(kind.Closed ? 1 : 0);
            foreach (var part in kind.Fabric ?? [])
            {
                Say(part.Look);
                Mix(part.Level);
            }

            Say(kind.Look?.Form);
            Say(kind.Look?.Color);
        }

        foreach (var row in rows)
        {
            Mix(row.Id);
            Mix(row.Kind);
            Mix(((long)row.X << 32) ^ (uint)row.Y);
            Mix(row.Floors * 8 + row.Wall);
            foreach (var box in row.Plan)
                foreach (int side in box) Mix(side);
            foreach (int side in row.Door ?? []) Mix(side);
            Mix((row.DamagePm ?? 0) * 100_000L + (row.BurntPm ?? 0) * 50L + (row.Work ?? 11));
        }

        foreach (string row in streets?.Rows ?? []) Say(row);
        return hash.ToString("x16");
    }
}
