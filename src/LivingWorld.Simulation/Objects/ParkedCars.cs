using System.Runtime.CompilerServices;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Mining;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Objects;

/// <summary>#1361: o carro parado é obstáculo para o corpo no chão, andando ou correndo, como a parede: as células da pegada dele (<see cref="HomeFreight.ParkCells"/>), na vaga de casa, no destino ou onde o
/// largaram. Quem já está dentro da pegada (o carro acabou de parar ali) sai; a soleira de uma porta nunca é tapada, nem o carro que fecharia a saída de uma casa ou um pedaço de rua barra alguém. Só lê; mundo sem
/// carro no dado (<see cref="DailyCar.RulesOf"/>) não paga nada. As células ficam guardadas com a foto dos prédios (<see cref="BuildingGroundIndex"/>) e se refazem quando um carro é largado ou volta, ou o monte da
/// mina cresce; se o carro está na vaga, pergunta-se na hora.</summary>
internal readonly struct ParkedCars
{
    internal const double HighM = 1.4; // quem passa mais alto que isto passa por cima
    private const int StreetCells = 400; // quem alcança tantas células de rua não está preso
    private static readonly ConditionalWeakTable<object, Holder> Lots = new();

    private sealed class Holder { public volatile Lot? Now; }

    /// <summary>Um carro largado fora da vaga: a casa dona, a célula e o eixo do comprimento.</summary>
    private readonly record struct Left(Building Home, CellCoord At, bool AlongX);

    /// <summary>As células dos carros com os mesmos prédios, a mesma mina e os mesmos carros largados. Não muda depois de pronto.</summary>
    private sealed record Lot(long Mines, object? Bays, Dictionary<CellCoord, List<Building>> Spots, Left[] Cars, HashSet<CellCoord>? Away);

    private readonly WorldState? _world;
    private readonly Dictionary<CellCoord, List<Building>>? _spots;
    private readonly HashSet<CellCoord>? _away;

    private readonly Npc? _npc;
    private readonly Dictionary<Building, bool>? _known; // a vaga já perguntada nesta leitura

    private ParkedCars(WorldState world, Npc npc, Dictionary<CellCoord, List<Building>> spots, HashSet<CellCoord>? away, bool many) =>
        (_world, _npc, _spots, _away, _known) = (world, npc, spots, away, many ? [] : null);

    /// <summary>Os carros parados agora, para quem anda no térreo; nenhum barra quem está num deles. <paramref name="many"/>: vão perguntar por muitas células (a máscara, uma busca).</summary>
    internal static ParkedCars Of(WorldState world, Npc npc, bool many = false)
    {
        if (DailyCar.RulesOf(world) is null || BuildingGroundIndex.CurrentShape(world) is not { } cover) return default;
        var lot = LotOf(world, Lots.GetValue(cover, static _ => new Holder()));
        return new(world, npc, lot.Spots, lot.Away, many);
    }

    private static Lot LotOf(WorldState world, Holder holder)
    {
        long mines = world.Mines is null ? 0 : MineSpoil.ShapeOf(world); // o monte cresce sem mudar prédio nenhum
        object? bays = CarBays.Of(world); // #1418: a vaga também segue os quintais
        var known = holder.Now is { } held && held.Mines == mines && ReferenceEquals(held.Bays, bays) ? held : null;
        if (known is not null && SameCars(world, known.Cars)) return known;
        var spots = known?.Spots ?? SpotsOf(world);
        var cars = new List<Left>();
        foreach (var home in world.Buildings) if (LeftBy(world, home) is { } car) cars.Add(car);
        return holder.Now = new Lot(mines, bays, spots, [.. cars], AwayFrom(world, spots, cars));
    }

    private static bool SameCars(WorldState world, Left[] cars)
    {
        int i = 0;
        foreach (var home in world.Buildings)
            if (LeftBy(world, home) is { } car && (i >= cars.Length || cars[i++] != car)) return false;
        return i == cars.Length;
    }

    /// <summary>Pode haver carro parado neste mundo?</summary>
    internal bool Any => _spots is not null && (_spots.Count > 0 || _away is not null);

    /// <summary>Um carro parado tapa o passo de <paramref name="from"/> a <paramref name="to"/>?</summary>
    internal bool Bar(CellCoord from, CellCoord to) => _spots is not null && At(to) && !At(from);

    /// <summary>Há um carro parado em <paramref name="cell"/>?</summary>
    internal bool At(CellCoord cell)
    {
        if (_spots is null) return false;
        if (_away?.Contains(cell) == true) return !InOne();
        if (!_spots.TryGetValue(cell, out var homes)) return false;
        foreach (var home in homes)
        {
            bool there = false;
            if (_known?.TryGetValue(home, out there) != true)
            {
                there = InSpot(_world!, home);
                _known?.Add(home, there);
            }
            if (there) return !InOne();
        }
        return false;
    }

    /// <summary>A célula é de alguma vaga, ou de um carro largado: como se todos os carros estivessem parados.</summary>
    internal bool Full(CellCoord cell) => _away?.Contains(cell) == true || _spots?.ContainsKey(cell) == true;

    /// <summary>A própria pessoa está num carro: só se pergunta quando há um no caminho.</summary>
    private bool InOne() => _npc!.BodyTask is { } task && HomeHaulTrip.InCar(task) || DailyCar.OnRoad(_world!, _npc);

    /// <summary>O carro desta casa está na vaga: mora gente nela, ninguém saiu com ele, nem o deixou noutro lugar, nem o dirige agora.</summary>
    private static bool InSpot(WorldState world, Building home)
    {
        if (home.Edit?.Car is not null || home.Edit?.Trip is { } trip && !DailyCar.InPark(trip, world.CurrentDate.TotalMilliseconds)) return false;
        bool lived = false;
        foreach (var npc in world.AliveNpcIndex.LivingIn(home.City))
        {
            if (npc.BodyTask is { Building: { } id } task && id == home.Id.Value && HomeHaulTrip.InCar(task)) return false;
            lived = lived || npc.Household is { } house && world.FindHousehold(house)?.Dwelling == home.Id;
        }
        return lived;
    }

    /// <summary>O carro de <paramref name="home"/> parado fora da vaga dela; nulo se está nela, andando ou fora do mapa.</summary>
    private static Left? LeftBy(WorldState world, Building home)
    {
        if (home.Edit is not { } edit || edit.Car is null && edit.Trip is null || edit.Car?.By is not null) return null; // #1369: erguido, não barra ninguém
        if (edit.Trip is not { } trip) return Driven(world, home) ? null : new(home, new CellCoord(edit.Car!.X, edit.Car.Y), HomeFreight.HeadingAt(home).X != 0);
        long now = world.CurrentDate.TotalMilliseconds;
        if (trip.Off || DailyCar.InPark(trip, now) || DailyCar.Spot(trip, now) is not null) return null;
        return new(home, trip.Route[^1], trip.EndHeading.X != 0);
    }

    /// <summary>As células dos carros largados; nulo sem nenhum. O que fecharia uma porta ou um pedaço de rua não barra ninguém.</summary>
    private static HashSet<CellCoord>? AwayFrom(WorldState world, Dictionary<CellCoord, List<Building>> spots, List<Left> cars)
    {
        HashSet<CellCoord>? away = null;
        foreach (var car in cars)
        {
            var cells = new HashSet<CellCoord>();
            foreach (var cell in HomeFreight.Covered(world, car.At, car.AlongX ? (1, 0) : (0, 1), car.AlongX ? (0, 1) : (1, 0), car.Home))
                if (BuildingGroundIndex.Covering(world, cell) is null && !IsDoorstep(world, cell)) cells.Add(cell);
            var others = away;
            bool Other(CellCoord c) => others?.Contains(c) == true || spots.TryGetValue(c, out var homes) && homes.Exists(h => !cars.Exists(o => ReferenceEquals(o.Home, h)));
            var street = new ParkedStreet(world, StreetCells);
            bool shuts = false;
            foreach (var cell in cells)
                foreach (var start in street.Around(cell))
                    shuts = shuts || !cells.Contains(start) && !Other(start) && !street.Leads(start, c => cells.Contains(c) || Other(c)) && new ParkedStreet(world, StreetCells).Leads(start, Other);
            if (!shuts) (away ??= []).UnionWith(cells);
        }
        return away;
    }

    private static bool Driven(WorldState world, Building home)
    {
        foreach (var npc in world.AliveNpcIndex.LivingIn(home.City))
            if (npc.BodyTask is { Building: { } id } task && id == home.Id.Value && HomeHaulTrip.InCar(task)) return true;
        return false;
    }

    /// <summary>A célula fica à frente de uma porta? Só as vizinhas de um prédio podem.</summary>
    private static bool IsDoorstep(WorldState world, CellCoord cell)
    {
        for (int i = 0; i < 4; i++)
        {
            var beside = new CellCoord(cell.X + (i == 0 ? 1 : i == 1 ? -1 : 0), cell.Y + (i == 2 ? 1 : i == 3 ? -1 : 0));
            if (BuildingGroundIndex.Covering(world, beside) is { } building && PlayerGround.DoorOf(building)?.Doorstep == cell) return true;
        }
        return false;
    }

    /// <summary>As células que o carro de cada casa cobre na vaga dela, só pelos prédios e pelo dado.</summary>
    private static Dictionary<CellCoord, List<Building>> SpotsOf(WorldState world)
    {
        var spots = new Dictionary<CellCoord, List<Building>>();
        var steps = new List<CellCoord>();
        var parked = new List<(Building Home, IReadOnlyList<CellCoord> Cells)>();
        long now = world.CurrentDate.TotalHours;
        foreach (var building in world.Buildings)
        {
            if (building.Position is null || building.CompletedAtTick > now || PlayerGround.DoorOf(building) is not { } door) continue;
            steps.Add(door.Doorstep);
            if (HomeFreight.ParkCells(world, building) is not { } cells) continue;
            parked.Add((building, cells));
            foreach (var cell in cells)
                if (spots.TryGetValue(cell, out var known)) known.Add(building);
                else spots[cell] = [building];
        }
        foreach (var step in steps) spots.Remove(step);
        var street = new ParkedStreet(world, StreetCells);
        foreach (var (_, cells) in parked)
            foreach (var cell in cells)
                foreach (var start in street.Around(cell))
                    if (!spots.ContainsKey(start)) Open(street, start, null, spots);
        foreach (var (home, cells) in parked) // e a vaga que ficou vazia entre as cheias
            foreach (var cell in cells)
                if (spots.TryGetValue(cell, out var homes) && homes.TrueForAll(h => ReferenceEquals(h, home))) Open(street, cell, home, spots);
        return spots;
    }

    /// <summary>De <paramref name="start"/> se chega à rua com todos os carros na vaga (menos o de <paramref name="gone"/>); senão, deixa de barrar quem fecha a saída: um só, se um só basta.</summary>
    private static void Open(ParkedStreet street, CellCoord start, Building? gone, Dictionary<CellCoord, List<Building>> spots)
    {
        var free = new HashSet<Building>();
        if (gone is not null) free.Add(gone);
        var met = new List<Building>();
        bool Shut(CellCoord cell)
        {
            if (!spots.TryGetValue(cell, out var homes)) return false;
            bool shut = false;
            foreach (var home in homes)
            {
                if (free.Contains(home)) continue;
                shut = true;
                if (!met.Contains(home)) met.Add(home);
            }
            return shut;
        }
        while (!street.Leads(start, Shut))
        {
            if (met.Count == 0) return; // fechado mesmo sem carro nenhum: não é deles
            var tried = met.ToArray();
            var pick = tried[0];
            foreach (var home in tried)
            {
                free.Add(home);
                bool opens = street.Leads(start, Shut);
                free.Remove(home);
                if (opens) { pick = home; break; }
            }
            free.Add(pick);
            met.Clear();
        }
        foreach (var (cell, homes) in spots.ToList())
            if (homes.RemoveAll(h => !ReferenceEquals(h, gone) && free.Contains(h)) > 0 && homes.Count == 0) spots.Remove(cell);
    }
}

/// <summary>#1361: o chão da rua em volta dos carros parados: de uma célula se chega à rua, ou ela é um bolso fechado?</summary>
internal sealed class ParkedStreet(WorldState world, int enough)
{
    private readonly HashSet<CellCoord> _street = []; // já se sabe que daqui se sai: carro que deixa de barrar só abre mais
    private readonly Dictionary<CellCoord, PlayerGround.Spot?> _spots = [];

    private PlayerGround.Spot? At(CellCoord cell) => _spots.TryGetValue(cell, out var spot) ? spot : _spots[cell] = PlayerGround.At(world, cell);

    /// <summary>As vizinhas de <paramref name="cell"/> que são chão de rua.</summary>
    internal IEnumerable<CellCoord> Around(CellCoord cell)
    {
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if ((dx != 0 || dy != 0) && new CellCoord(cell.X + dx, cell.Y + dy) is var next && world.Map.TryGetCell(next, out _) && At(next) is null) yield return next;
    }

    /// <summary>Andando de <paramref name="start"/> sem pisar no que <paramref name="barred"/> diz, alcançam-se <c>enough</c> células de rua?</summary>
    internal bool Leads(CellCoord start, Func<CellCoord, bool> barred)
    {
        if (_street.Contains(start)) return true;
        var seen = new HashSet<CellCoord> { start };
        var queue = new Queue<CellCoord>([start]);
        while (queue.Count > 0)
        {
            var cell = queue.Dequeue();
            foreach (var next in Around(cell))
            {
                if (seen.Contains(next) || PlayerGround.GroundRefusal(world, 0, null, cell, next, At) is not null || barred(next)) continue;
                if (!_street.Contains(next))
                {
                    seen.Add(next);
                    queue.Enqueue(next);
                    if (seen.Count < enough) continue;
                }
                _street.UnionWith(seen);
                return true;
            }
        }
        return false;
    }
}
