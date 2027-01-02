using System.Runtime.CompilerServices;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Objects;

/// <summary>#1417: o caminho a pé dá a volta nos carros parados, com a mesma pegada que barra o corpo do jogador (<see cref="ParkedCars"/>). As vagas são lugar fixo (<see cref="CarBays"/>) e quem anda não passa por elas
/// nem com o carro fora: assim ninguém muda de rumo no meio da ida quando um carro sai ou chega, e a volta de cada rota é achada uma vez só. O carro largado fora de vaga entra na conta enquanto está ali. A volta é
/// curta (uma ou duas células de lado) e a chegada não muda de hora; se ela passa de um terço do caminho, a ida leva o tempo dela (<see cref="Longer"/>). Mundo sem carro no dado não paga nada.</summary>
internal static class CarWalk
{
    private const double LongerFrom = 4.0 / 3; // a volta que passa de um terço do caminho leva o tempo dela
    private const int Widen = 8; // quantas vezes se alarga o trecho em que se procura a volta, se de perto não há
    private const int Margin = 5, Lead = 2; // células em volta do trecho em que se procura a volta, e quantas antes e depois do carro ela começa e acaba

    /// <summary>Os carros largados fora de vaga (<see cref="WorldState.CarsStray"/>), refeitos quando algum muda de lugar.</summary>
    internal sealed class Strays(CarBays.Lot lot, HashSet<CellCoord> cells, List<(Building Home, CellCoord At, (int X, int Y) Axis)> cars)
    {
        public readonly CarBays.Lot Lot = lot;
        public readonly HashSet<CellCoord> Cells = cells;
        public readonly List<(Building Home, CellCoord At, (int X, int Y) Axis)> Cars = cars;
        public readonly ConditionalWeakTable<IReadOnlyList<CellCoord>, IReadOnlyList<CellCoord>> Walks = new();
        private (long Stamp, List<Building> Homes)? _loose;

        /// <summary>#1367 (custo): os prédios cujo carro pode não estar na vaga que as buscas já contam: o que saiu, o deixado noutro ponto e o de quem não tem vaga só sua. Valem até algum carro ou prédio mudar.</summary>
        public List<Building> Loose(WorldState world)
        {
            if (_loose is { } known && known.Stamp == world.BuildingsStamp) return known.Homes;
            var (homes, first) = (new List<Building>(), new Dictionary<CellCoord, int>());
            foreach (var bay in Lot.Of.Values) first[bay.At] = first.GetValueOrDefault(bay.At) + 1;
            foreach (var building in world.Buildings)
                if (building.Position is not null && (building.Edit is { } edit && (edit.Trip is not null || edit.Car is not null)
                    || !Lot.Of.TryGetValue(building.Id.Value, out var bay) || first[bay.At] > 1 || Lot.BayAt(bay.At) < 0)) homes.Add(building);
            _loose = (world.BuildingsStamp, homes);
            return homes;
        }

        private readonly Dictionary<long, bool> _leaves = []; // #1426: a mesma casa pergunta dezenas de vezes no mesmo instante (cada loja, cada hora de acordar)
        private (long Ms, long Homes, long Residents) _asked;

        /// <summary>O que já se respondeu agora sobre o carro desta casa sair da vaga com estes largados. Vale enquanto o relógio não anda, ninguém muda de casa e nenhum carro muda de lugar (aí este objeto é outro).</summary>
        public bool? Leaves(WorldState world, Building home, out (long Ms, long Homes, long Residents) asked)
        {
            asked = (world.CurrentDate.TotalMilliseconds, LivingWorld.Domain.Population.Family.Household.LocationVersion, LivingWorld.Domain.Population.Family.Household.ResidentsVersion);
            lock (_leaves)
            {
                if (_asked != asked) { _asked = asked; _leaves.Clear(); }
                return _leaves.TryGetValue(home.Id.Value, out bool leaves) ? leaves : null;
            }
        }

        /// <summary>Guarda a resposta, se nada mudou desde a pergunta (<paramref name="asked"/>).</summary>
        public bool Keep(Building home, (long Ms, long Homes, long Residents) asked, bool leaves)
        {
            lock (_leaves)
                if (_asked == asked) _leaves[home.Id.Value] = leaves;
            return leaves;
        }
    }

    internal static Strays StraysOf(WorldState world, CarBays.Lot lot)
    {
        if (world.CarsStray is Strays known && ReferenceEquals(known.Lot, lot)) return known;
        var cells = new HashSet<CellCoord>();
        var cars = new List<(Building Home, CellCoord At, (int X, int Y) Axis)>();
        foreach (var home in world.Buildings)
        {
            if (home.Edit is not { } edit) continue;
            if (edit.Trip is { Lost: true, Off: false } trip && trip.Route.Count > 0)
            {
                Cover(trip.Route[^1], trip.EndHeading.X != 0 ? (1, 0) : (0, 1), home);
            }
            else if (edit is { Trip: null, Car: { By: null } car }) Cover(new CellCoord(car.X, car.Y), HomeFreight.HeadingAt(home), home);
        }
        var fresh = new Strays(lot, cells, cars);
        world.CarsStray = fresh;
        return fresh;

        void Cover(CellCoord at, (int X, int Y) axis, Building home)
        {
            cars.Add((home, at, axis));
            foreach (var cell in HomeFreight.Covered(world, at, axis, (axis.Y, axis.X), home))
                if (!lot.Steps.Contains(cell) && !BuildingGroundIndex.Covered(world, cell)) cells.Add(cell);
        }
    }

    /// <summary>Há algum carro largado fora de vaga?</summary>
    internal static bool AnyStray(WorldState world) => CarBays.Of(world) is { } lot && StraysOf(world, lot).Cells.Count > 0;

    /// <summary>As células com carro parado (ou vaga), para quem pergunta várias de uma vez no passo quente: não aloca nada, e sem carro no mundo responde sempre que não.</summary>
    internal readonly struct Parked(HashSet<CellCoord>? bays, HashSet<CellCoord>? strays)
    {
        public bool Contains(CellCoord cell) => bays is not null && (bays.Contains(cell) || strays!.Contains(cell));
    }

    internal static Parked Taken(WorldState world) => CarBays.Of(world) is { } lot ? new Parked(lot.Cells, StraysOf(world, lot).Cells) : default;

    /// <summary>As mesmas células num conjunto, para uma busca de caminho; nulo sem carro no mundo.</summary>
    internal static IReadOnlySet<CellCoord>? Cells(WorldState world)
    {
        if (CarBays.Of(world) is not { } lot) return null;
        var strays = StraysOf(world, lot).Cells;
        return strays.Count == 0 ? lot.Cells : new HashSet<CellCoord>([.. lot.Cells, .. strays]);
    }

    /// <summary>A rota <paramref name="path"/> com a volta em cada carro parado; a mesma lista se nenhum está no caminho.</summary>
    internal static IReadOnlyList<CellCoord> Round(WorldState world, IReadOnlyList<CellCoord> path)
    {
        if (path.Count < 3 || CarBays.Of(world) is not { } lot) return path;
        var strays = StraysOf(world, lot);
        var walks = strays.Cells.Count == 0 ? lot.Walks : strays.Walks;
        if (walks.TryGetValue(path, out var known)) return known;
        known = Go(world, lot, strays.Cells, path);
        walks.AddOrUpdate(path, known);
        return known;
    }

    /// <summary>Quantas vezes a ida demora mais pela volta nos carros: 1 até <see cref="LongerFrom"/>, e daí para cima a proporção dos dois caminhos. Conta só as vagas, que são lugar fixo: a hora da chegada
    /// não muda no meio da ida porque um carro largado saiu do lugar.</summary>
    internal static double Longer(WorldState world, IReadOnlyList<CellCoord> path)
    {
        if (path.Count < 3 || CarBays.Of(world) is not { } lot) return 1;
        if (!lot.Walks.TryGetValue(path, out var walk)) lot.Walks.AddOrUpdate(path, walk = Go(world, lot, [], path));
        if (ReferenceEquals(walk, path)) return 1;
        double longer = StreetRoutes.Length(walk) / StreetRoutes.Length(path);
        return longer > LongerFrom ? longer : 1;
    }

    private static IReadOnlyList<CellCoord> Go(WorldState world, CarBays.Lot lot, HashSet<CellCoord> strays, IReadOnlyList<CellCoord> path)
    {
        List<CellCoord>? result = null;
        int done = 0; // até onde (exclusive) o caminho de antes já foi copiado
        for (int i = 1; i < path.Count - 1; i++)
        {
            if (!Car(path[i])) continue;
            int last = i;
            while (last + 1 < path.Count && (Car(path[last + 1]) || last + 2 < path.Count && Car(path[last + 2]))) last++; // dois carros seguidos, uma volta só
            int from = i - 1, to = last + 1;
            if (to < path.Count && !Car(path[from]))
            {
                while (from > done && i - from < Lead && Open(path[from - 1])) from--;
                while (to < path.Count - 1 && to - last < Lead && Open(path[to + 1])) to++;
                var (near, far) = (from, to);
                List<CellCoord>? around = null;
                for (int ease = 0; around is null && ease < 3; ease++) // por fora dos prédios; só a rota que já saía pela parede dá a volta por dentro do prédio em que começa ou acaba; por último, pelo quintal sem cerca no meio: melhor que por cima do carro
                {
                    (from, to) = (near, far);
                    around = Detour(world, path[from], path[to], Car, path, ease);
                    for (int wide = 0; around is null && wide < Widen && (from > done || to < path.Count - 1); wide++) // o carro tapa a boca de um vão: sai da rota antes e volta a ela depois
                    {
                        do from = Math.Max(done, from - 1); while (from > done && !Open(path[from]));
                        do to = Math.Min(path.Count - 1, to + 1); while (to < path.Count - 1 && !Open(path[to]));
                        if (!Car(path[from]) && !Car(path[to])) around = Detour(world, path[from], path[to], Car, path, ease);
                    }
                }

                if (around is not null)
                {
                    result ??= new List<CellCoord>(path.Count + 8);
                    for (int k = done; k < from; k++) result.Add(path[k]);
                    result.AddRange(around);
                    done = to + 1;
                }
            }
            i = Math.Max(last, done - 1);
        }
        if (result is null) return path;
        for (int k = done; k < path.Count; k++) result.Add(path[k]);
        return result;

        bool Car(CellCoord cell) => lot.Cells.Contains(cell) || strays.Contains(cell);
        bool Open(CellCoord cell) => !Car(cell) && !BuildingGroundIndex.Covered(world, cell);
    }

    /// <summary>A volta mais curta de <paramref name="from"/> a <paramref name="to"/> (as duas inclusive) por chão livre, sem carro, prédio, água, cerca nem quina cortada, e por quintal só com <paramref name="ease"/> em 2; nula sem ela na janela.</summary>
    private static List<CellCoord>? Detour(WorldState world, CellCoord from, CellCoord to, Func<CellCoord, bool> car, IReadOnlyList<CellCoord> path, int ease)
    {
        var (inside, into) = ease > 0 ? (BuildingGroundIndex.Covering(world, from), BuildingGroundIndex.Covering(world, to)) : default;
        int x0 = Math.Min(from.X, to.X) - Margin, y0 = Math.Min(from.Y, to.Y) - Margin;
        int w = Math.Max(from.X, to.X) + Margin - x0 + 1, h = Math.Max(from.Y, to.Y) + Margin - y0 + 1;
        var cost = new int[w * h];
        var back = new int[w * h];
        var free = new sbyte[w * h];
        Array.Fill(cost, int.MaxValue);
        int goal = At(to), start = At(from), turn = 0;
        var open = new PriorityQueue<int, long>();
        cost[start] = 0;
        open.Enqueue(start, 0);
        while (open.TryDequeue(out int at, out _))
        {
            if (at == goal)
            {
                var cells = new List<CellCoord>();
                for (int c = goal; ; c = back[c])
                {
                    cells.Add(new CellCoord(x0 + c % w, y0 + c / w));
                    if (c == start) break;
                }
                cells.Reverse();
                return cells;
            }
            int ax = at % w, ay = at / w, spent = cost[at];
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = ax + dx, y = ay + dy, next = y * w + x;
                    if (dx == 0 && dy == 0 || x < 0 || y < 0 || x >= w || y >= h || spent + (dx != 0 && dy != 0 ? 14 : 10) is var total && total >= cost[next] || !Free(next)) continue;
                    if (dx != 0 && dy != 0 && (!Free(ay * w + x) || !Free(y * w + ax))) continue;
                    if (StreetRoutes.FenceBetween(world, new CellCoord(x0 + ax, y0 + ay), new CellCoord(x0 + x, y0 + y))) continue;
                    cost[next] = total;
                    back[next] = at;
                    int left = Math.Max(Math.Abs(x + x0 - to.X), Math.Abs(y + y0 - to.Y)) * 10 + Math.Min(Math.Abs(x + x0 - to.X), Math.Abs(y + y0 - to.Y)) * 4;
                    open.Enqueue(next, ((long)(total + left) << 24) + turn++); // o empate é de quem entrou antes
                }
        }
        return null;

        int At(CellCoord c) => (c.Y - y0) * w + c.X - x0;
        bool Free(int i)
        {
            if (i == goal || i == start) return true;
            if (free[i] != 0) return free[i] > 0;
            var cell = new CellCoord(x0 + i % w, y0 + i / w);
            bool ok = world.Map.TryGetCell(cell, out var ground) && !ground.HasWater && !car(cell) && (BuildingGroundIndex.Covering(world, cell) is not { } building || building == inside || building == into || path.Contains(cell)) && (ease > 1 || StreetRoutes.YardOwnerAt(world, cell) is null);
            free[i] = ok ? (sbyte)1 : (sbyte)-1;
            return ok;
        }
    }
}
