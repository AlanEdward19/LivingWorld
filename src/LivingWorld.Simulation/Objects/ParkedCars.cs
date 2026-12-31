using System.Runtime.CompilerServices;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Objects;

/// <summary>#1361: o carro parado é obstáculo para o corpo no chão, andando ou correndo, como a parede: as células da pegada dele (<see cref="HomeFreight.ParkCells"/>), na vaga de casa, no destino ou onde o
/// largaram. Quem já está dentro da pegada (o carro acabou de parar ali) sai; a soleira de uma porta nunca é tapada, nem o carro que fecharia a saída de uma casa barra alguém. Só lê; mundo sem carro no dado
/// (<see cref="DailyCar.RulesOf"/>) não paga nada. A vaga de cada casa fica guardada com a foto dos prédios (<see cref="BuildingGroundIndex"/>); se o carro está nela, pergunta-se na hora.</summary>
internal readonly struct ParkedCars
{
    internal const double HighM = 1.4; // quem passa mais alto que isto passa por cima
    private const int DoorReach = 3; // da soleira a tantas células já se está na rua
    private static readonly ConditionalWeakTable<object, Dictionary<CellCoord, List<Building>>> Lots = new();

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
        if (DailyCar.RulesOf(world) is null || BuildingGroundIndex.Current(world) is not { } cover) return default;
        return new(world, npc, Lots.TryGetValue(cover, out var spots) ? spots : Fill(world, cover), AwayFrom(world), many);
    }

    private static Dictionary<CellCoord, List<Building>> Fill(WorldState world, object cover) => Lots.GetValue(cover, _ => SpotsOf(world));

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

    /// <summary>As células dos carros parados fora da vaga da casa deles; nulo sem nenhum.</summary>
    private static HashSet<CellCoord>? AwayFrom(WorldState world)
    {
        HashSet<CellCoord>? away = null;
        long now = world.CurrentDate.TotalMilliseconds;
        foreach (var home in world.Buildings)
        {
            if (home.Edit is not { } edit || edit.Car is null && edit.Trip is null) continue;
            CellCoord at;
            (int X, int Y) heading;
            if (edit.Trip is { } trip)
            {
                if (trip.Off || DailyCar.InPark(trip, now) || DailyCar.Spot(trip, now) is not null) continue; // fora do mapa, na vaga ou andando
                at = trip.Route[^1];
                var before = trip.Route[Math.Max(0, trip.Route.Count - 2)];
                heading = (Math.Sign(at.X - before.X), Math.Sign(at.Y - before.Y));
            }
            else if (Driven(world, home)) continue;
            else (at, heading) = (new CellCoord(edit.Car!.X, edit.Car.Y), HomeFreight.HeadingAt(home));
            foreach (var cell in HomeFreight.Covered(world, at, heading.X != 0 ? (1, 0) : (0, 1), heading.X != 0 ? (0, 1) : (1, 0)))
                if (BuildingGroundIndex.Covering(world, cell) is null && !IsDoorstep(world, cell)) (away ??= []).Add(cell);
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
        long now = world.CurrentDate.TotalHours;
        foreach (var building in world.Buildings)
        {
            if (building.Position is null || building.CompletedAtTick > now || PlayerGround.DoorOf(building) is not { } door) continue;
            steps.Add(door.Doorstep);
            if (HomeFreight.ParkCells(world, building) is not { } cells) continue;
            foreach (var cell in cells)
                if (spots.TryGetValue(cell, out var known)) known.Add(building);
                else spots[cell] = [building];
        }
        foreach (var step in steps) spots.Remove(step);
        foreach (var step in steps) Unlock(world, step, spots);
        return spots;
    }

    /// <summary>Da soleira se chega à rua sem passar por cima de um carro; senão, os que fecham a saída não barram ninguém.</summary>
    private static void Unlock(WorldState world, CellCoord step, Dictionary<CellCoord, List<Building>> spots)
    {
        var seen = new HashSet<CellCoord> { step };
        var queue = new Queue<CellCoord>([step]);
        HashSet<Building>? shut = null;
        while (queue.Count > 0)
        {
            var cell = queue.Dequeue();
            if (Math.Max(Math.Abs(cell.X - step.X), Math.Abs(cell.Y - step.Y)) >= DoorReach) return;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    var next = new CellCoord(cell.X + dx, cell.Y + dy);
                    if (seen.Contains(next) || PlayerGround.At(world, next) is not null || PlayerGround.GroundRefusal(world, 0, null, cell, next, c => PlayerGround.At(world, c)) is not null) continue;
                    if (spots.TryGetValue(next, out var homes))
                    {
                        foreach (var home in homes) (shut ??= []).Add(home);
                        continue;
                    }
                    seen.Add(next);
                    queue.Enqueue(next);
                }
        }
        if (shut is null) return;
        foreach (var (cell, homes) in spots.ToList())
            if (homes.RemoveAll(shut.Contains) > 0 && homes.Count == 0) spots.Remove(cell);
    }
}
