using System.Runtime.CompilerServices;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Transit;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Layout;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Transit;

/// <summary>#1367: por onde o ônibus passa. O trajeto é a rua mais comprida que atravessa a cidade de uma ponta do mapa a outra e em que ele cabe (a mesma busca do carro, com o tamanho dele); as paradas ficam na calçada, fora
/// do caminho dos carros. Guardado no mundo, e refeito só quando uma obra o fecha.</summary>
internal static class TransitRoutes
{
    private const int Tries = 8;     // quantos pares de saídas se tentam
    private const int MostStops = 12;
    private const int StopReach = 3; // até que distância do ponto, além da lataria, fica a parada
    private const int MouthCells = 12; // o quanto a rua vem reta de dentro para contar como boca
    private const int Shift = 10;    // quanto o ponto da parada anda no trajeto à procura de calçada livre (meias células)

    internal static CarGround.Body? BodyOf(WorldState world, TransitLine line) => CarGround.Body.Of(world, VehicleOf(world, line));

    internal static HomeVehicle? VehicleOf(WorldState world, TransitLine line) => world.TransitRules?.Vehicles?.FirstOrDefault(v => v.Id == line.Vehicle);

    /// <summary>O trajeto da linha nesta cidade, conferido uma vez por dia. Nulo: não há por onde.</summary>
    internal static TransitRoute? Of(WorldState world, TransitLine line, Domain.Cities.City city, long day)
    {
        var known = world.Transit!.RouteOf(line.Id, city.Id.Value);
        if (known is not null && (known.Day == day || known.Points.Count > 0 && world.Transit.RunOf(line.Id, city.Id.Value) is not null)) return known.Points.Count > 0 ? known : null;
        if (CarBays.Of(world) is not { } lot || BodyOf(world, line) is not { } body) return null;
        var route = known is { Points.Count: > 0 } && Passes(lot, body, known) ? known with { Day = day } : Make(world, line, city, lot, body) with { Day = day };
        world.SetTransit(world.Transit!.Put(route));
        return route.Points.Count > 0 ? route : null;
    }

    /// <summary>Nada que não sai do lugar fechou o caminho, e as paradas continuam de pé na rua.</summary>
    private static bool Passes(CarBays.Lot lot, CarGround.Body body, TransitRoute route)
    {
        if (Passed.TryGetValue(route.Points, out var seen) && ReferenceEquals(seen.Lot, lot) && seen.Body == body) return true; // o mesmo chão de ontem
        if (!Fits(lot, body, route)) return false;
        Passed.AddOrUpdate(route.Points, new Seen(lot, body));
        return true;
    }

    private sealed record Seen(CarBays.Lot Lot, CarGround.Body Body);

    private static readonly ConditionalWeakTable<IReadOnlyList<CellCoord>, Seen> Passed = new();

    private static bool Fits(CarBays.Lot lot, CarGround.Body body, TransitRoute route)
    {
        lock (lot.Gate)
        {
            var ground = lot.FitOf(body).Ground;
            foreach (var (x, y, cos, sin) in PosesOf(route, body))
                if (!ground.Clear(x, y, cos, sin) || ground.Bay(x, y, cos, sin) != -1) return false;
            return route.Stops.All(s => ground.Open(s.X, s.Y));
        }
    }

    private static readonly ConditionalWeakTable<IReadOnlyList<CellCoord>, (double X, double Y, double Cos, double Sin)[]> Poses = new();

    /// <summary>O meio e o rumo da lataria em cada ponto do trajeto.</summary>
    internal static (double X, double Y, double Cos, double Sin)[] PosesOf(TransitRoute route, CarGround.Body body) => Poses.GetValue(route.Points, points =>
    {
        var line = points.Select(p => (p.X / 2.0, p.Y / 2.0)).ToList();
        return [.. Enumerable.Range(0, line.Count).Select(i => CarGround.PoseOn(line, i, body.Axle * 2))];
    });

    private static TransitRoute Make(WorldState world, TransitLine line, Domain.Cities.City city, CarBays.Lot lot, CarGround.Body body)
    {
        var net = CityStreets.Of(world, city);
        int w = world.Map.Width, h = world.Map.Height;
        var (x, y, reach) = (city.Location.X, city.Location.Y, line.ReachCells);
        var box = reach == 0 ? (0, 0, w - 1, h - 1) : (Math.Max(0, x - reach), Math.Max(0, y - reach), Math.Min(w - 1, x + reach), Math.Min(h - 1, y + reach));
        if (box != (0, 0, w - 1, h - 1)) return Between(Mouths(net, box, reach / 2), new Outside(box), middle: true) ?? new TransitRoute(line.Id, city.Id.Value, [], []);
        return Between(CarRoad.Exits(net, w, h), NoCars) ?? Between(Mouths(net, box, 0), NoCars) ?? new TransitRoute(line.Id, city.Id.Value, [], []);

        TransitRoute? Between(IReadOnlyList<CellCoord> ends, IReadOnlySet<CellCoord> closed, bool middle = false) // middle: entre ruas do mesmo tamanho, a que passa mais perto do meio da cidade
        {
            foreach (var (a, b) in (from a in ends
                                    from b in ends
                                    where a != b
                                    orderby Far(a, b) descending, middle ? Math.Abs(a.X + b.X - 2 * x) + Math.Abs(a.Y + b.Y - 2 * y) : 0, a.Y, a.X, b.Y, b.X
                                    select (a, b)).Take(Tries).ToList())
            {
                List<CellCoord>? points;
                lock (lot.Gate) points = CarRoad.Find(world, net, lot, body, a, null, [b], null, closed);
                if (points is null || points.Count < 4) continue;
                var route = new TransitRoute(line.Id, city.Id.Value, points, []);
                var stops = StopsOn(world, line, net, lot, body, route);
                if (stops.Count > 0) return route with { Stops = stops };
            }

            return null;
        }
    }

    /// <summary>Onde a rua corre colada à borda do mapa, a saída dos carros é o meio dela, e o ônibus pode não chegar lá. Estas são as bocas: onde uma rua vem de dentro direto até a borda.
    /// Num mapa maior que a cidade a borda é a do alcance da linha, e cada lado entra até <paramref name="inward"/> células à procura de rua.</summary>
    private static List<CellCoord> Mouths(StreetNetwork net, (int Left, int Top, int Right, int Bottom) box, int inward)
    {
        var mouths = new List<CellCoord>();
        var (w, h) = (box.Right - box.Left + 1, box.Bottom - box.Top + 1);
        Reach(h, i => new CellCoord(box.Left, box.Top + i), 1, 0);
        Reach(h, i => new CellCoord(box.Right, box.Top + i), -1, 0);
        Reach(w, i => new CellCoord(box.Left + i, box.Top), 0, 1);
        Reach(w, i => new CellCoord(box.Left + i, box.Bottom), 0, -1);
        return mouths;

        void Reach(int length, Func<int, CellCoord> at, int dx, int dy)
        {
            int had = mouths.Count;
            for (int d = 0; d <= inward && mouths.Count == had; d++)
            {
                int step = d;
                Side(length, i => new CellCoord(at(i).X + dx * step, at(i).Y + dy * step), dx, dy);
            }
        }

        void Side(int length, Func<int, CellCoord> at, int dx, int dy)
        {
            for (int i = 0, first = -1; i <= length; i++)
            {
                bool mouth = i < length && Enumerable.Range(0, MouthCells).All(k => net.Contains(new CellCoord(at(i).X + dx * k, at(i).Y + dy * k)));
                if (mouth && first < 0) first = i;
                if (mouth || first < 0) continue;
                mouths.Add(at((first + i - 1) / 2));
                first = -1;
            }
        }
    }

    private static readonly IReadOnlySet<CellCoord> NoCars = new HashSet<CellCoord>();

    /// <summary>Fora do alcance da linha: por ali o trajeto não passa, e a busca não olha as cidades vizinhas quando um par de bocas não tem caminho (no mapa de quatro cidades isso custava 50 s na abertura).</summary>
    private sealed class Outside((int Left, int Top, int Right, int Bottom) box) : IReadOnlySet<CellCoord>
    {
        public bool Contains(CellCoord c) => c.X < box.Left || c.Y < box.Top || c.X > box.Right || c.Y > box.Bottom;
        public int Count => throw new NotSupportedException();
        public IEnumerator<CellCoord> GetEnumerator() => throw new NotSupportedException();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public bool IsProperSubsetOf(IEnumerable<CellCoord> other) => throw new NotSupportedException();
        public bool IsProperSupersetOf(IEnumerable<CellCoord> other) => throw new NotSupportedException();
        public bool IsSubsetOf(IEnumerable<CellCoord> other) => throw new NotSupportedException();
        public bool IsSupersetOf(IEnumerable<CellCoord> other) => throw new NotSupportedException();
        public bool Overlaps(IEnumerable<CellCoord> other) => throw new NotSupportedException();
        public bool SetEquals(IEnumerable<CellCoord> other) => throw new NotSupportedException();
    }

    private static int Far(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    /// <summary>As paradas, espaçadas pelo trajeto: cada uma na calçada mais perto do ponto dela, fora do quintal dos outros, sem ninguém ali ficar no caminho do ônibus nem de uma vaga.</summary>
    private static List<TransitStop> StopsOn(WorldState world, TransitLine line, StreetNetwork net, CarBays.Lot lot, CarGround.Body body, TransitRoute route)
    {
        var poses = PosesOf(route, body);
        var ground = lot.FitOf(body).Ground;
        int count = Math.Clamp(route.Points.Count / (2 * line.StopEveryCells), 1, MostStops);
        var stops = new List<TransitStop>();
        for (int k = 0; k < count; k++)
        {
            int middle = (int)((2L * k + 1) * route.Points.Count / (2 * count));
            for (int d = 0; d <= 2 * Shift; d++)
            {
                int at = middle + (d % 2 == 0 ? d / 2 : -(d / 2 + 1));
                if (at < 1 || at >= poses.Length - 1 || Side(at) is not { } cell) continue;
                stops.Add(new TransitStop(at, cell.X, cell.Y));
                break;
            }
        }

        return stops;

        CellCoord? Side(int at)
        {
            var pose = poses[at];
            int cx = (int)Math.Floor(pose.X), cy = (int)Math.Floor(pose.Y), reach = (int)Math.Ceiling(body.Side) + StopReach;
            (int Street, double Away, CellCoord Cell)? best = null;
            for (int y = cy - reach; y <= cy + reach; y++)
                for (int x = cx - reach; x <= cx + reach; x++)
                {
                    var cell = new CellCoord(x, y);
                    double dx = x + 0.5 - pose.X, dy = y + 0.5 - pose.Y;
                    if (Math.Abs(dx * pose.Cos + dy * pose.Sin) > body.Half * 0.6) continue; // ao lado do ônibus, e não à frente nem atrás
                    if (!HomeFreight.Free(world, cell) || !ground.Open(x, y) || lot.Cells.Contains(cell) || lot.Steps.Contains(cell) || stops.Exists(s => s.Cell == cell)) continue;
                    if (poses.Any(p => Math.Abs(p.X - x) < body.Half + 2 && Math.Abs(p.Y - y) < body.Half + 2 && CarGround.Touch((x + 0.5, y + 0.5, 1, 0), Person, p, body))) continue;
                    var found = (net.Contains(cell) ? 1 : 0, Math.Abs(dx) + Math.Abs(dy), cell);
                    if (best is not { } was || (found.Item1, found.Item2).CompareTo((was.Street, was.Away)) < 0) best = found;
                }
            return best?.Cell;
        }
    }

    private static readonly CarGround.Body Person = new(0.3, 0.3, 0);

    // ---------------- o relógio da linha ----------------

    /// <summary>Quanto o ônibus leva em meio passo de célula: o que a rua deixa, ou o que ele anda.</summary>
    internal static long StepMs(WorldState world, TransitLine line)
    {
        double mps = Math.Min(DailyCar.RulesOf(world)?.StreetMps ?? double.MaxValue, VehicleOf(world, line)?.Mps ?? 6);
        return Math.Max(1, (long)(Math.Max(0.1, world.Players.CellM) * 0.5 / Math.Max(0.5, mps) * 1000));
    }

    private static readonly ConditionalWeakTable<TransitRoute, CarTrip> Shapes = new();

    /// <summary>A viagem como a de um carro: o trajeto, o passo e a espera em cada parada; quem a faz e a hora vêm de <paramref name="run"/>.</summary>
    internal static CarTrip TripOf(WorldState world, TransitLine line, TransitRoute route, TransitRun run) =>
        ShapeOf(world, line, route) with { Driver = run.Driver, OutMs = run.OutMs, HomeMs = run.HomeMs };

    internal static CarTrip ShapeOf(WorldState world, TransitLine line, TransitRoute route) => Shapes.GetValue(route, r =>
    {
        IReadOnlyList<CarWait> waits = [.. r.Stops.Select(s => new CarWait(s.At, line.DwellSec * 1000L))];
        var cells = r.Points.Select(p => CarRoad.CellOf(world, p.X, p.Y)).ToList();
        return new CarTrip(0, 0, 0, StepMs(world, line), cells[0].X, cells[0].Y, cells, true) { Line = r.Points, Waits = waits, WaitsBack = waits };
    });
}
