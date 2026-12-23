using System.Globalization;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Layout;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Tests.Shared.Cities;

/// <summary>#659 (AD-421): a planta como rua, quintal e largo. <see cref="RowGaps"/> conta os pares de prédios em que a frente ou o fundo
/// de um olha para o outro (as plantas se sobrepõem na projeção ao longo da rua) a menos de <c>minGap</c> células: o beco entre
/// fileiras. O vão de lado entre vizinhos da mesma fileira (parede-meia, beiral) não conta. <see cref="NarrowFronts"/> conta as portas
/// cuja rua da frente tem menos de 2 células de largura (viela), <see cref="WithYard"/> as casas com quintal atrás e
/// <see cref="SquareOpen"/> diz quantas células do largo ficam livres de prédio.</summary>
public sealed record StreetLayoutStats(int Buildings, int RowGaps, int NarrowFronts, int Dwellings, int WithYard, int SquareCells, int SquareOpen,
    int Unreachable, string Worst)
{
    private sealed record Box(long Id, int X0, int Y0, int X1, int Y1, CellCoord Facing, CellCoord Doorstep, int Croft, bool Dwelling);

    public static StreetLayoutStats Measure(WorldState world, int minGap = 2)
    {
        var boxes = new List<Box>();
        int rowGaps = 0, narrow = 0, dwellings = 0, withYard = 0, squareCells = 0, squareOpen = 0, unreachable = 0;
        string worst = "";
        var occupied = new HashSet<CellCoord>();
        var byCity = new Dictionary<Guid, List<Box>>();
        foreach (var city in world.ActiveCities().OrderBy(c => c.Id.Value))
        {
            var network = CityStreets.Of(world, city);
            var cityBoxes = new List<Box>();
            foreach (var (building, o, croft) in CityStreets.Placed(world, city))
            {
                var footprint = BuildingFootprintGenerator.Generate(building);
                var (door, facing) = LotGeometry.DoorOf(footprint);
                var cells = footprint.Select(c => new CellCoord(c.Cell.X + o.X, c.Cell.Y + o.Y)).ToList();
                occupied.UnionWith(cells);
                bool dwelling = CityOccupancy.IsDwelling(world, building.BuildingTypeId);
                var box = new Box(building.Id.Value, cells.Min(c => c.X), cells.Min(c => c.Y), cells.Max(c => c.X), cells.Max(c => c.Y), facing,
                    new CellCoord(door.X + o.X + facing.X, door.Y + o.Y + facing.Y), croft, dwelling);
                cityBoxes.Add(box);
                if (dwelling)
                {
                    dwellings++;
                    if (croft > 0) withYard++;
                }
                // a rua da frente: da soleira, reto para fora, a primeira célula de rua e quantas seguem na mesma direção
                int width = 0;
                for (int j = 0; j <= LotGeometry.MaxReach + 1 && width == 0; j++)
                {
                    var at = new CellCoord(box.Doorstep.X + facing.X * j, box.Doorstep.Y + facing.Y * j);
                    if (!network.Contains(at)) continue;
                    while (network.Contains(at)) { width++; at = new CellCoord(at.X + facing.X, at.Y + facing.Y); }
                }
                if (width > 0 && width < 2) narrow++;
            }
            for (int i = 0; i < network.Count; i++)
                if (network.InSquare(i))
                {
                    squareCells++;
                    if (!occupied.Contains(network.Cells[i])) squareOpen++;
                }
            boxes.AddRange(cityBoxes);
            byCity[city.Id.Value] = cityBoxes;
        }

        for (int i = 0; i < boxes.Count; i++)
            for (int j = i + 1; j < boxes.Count; j++)
            {
                var a = boxes[i];
                var b = boxes[j];
                bool overlapX = a.X0 <= b.X1 && b.X0 <= a.X1, overlapY = a.Y0 <= b.Y1 && b.Y0 <= a.Y1;
                int gap;
                bool rows;
                if (overlapX && !overlapY)
                {
                    gap = Math.Max(a.Y0, b.Y0) - Math.Min(a.Y1, b.Y1) - 1;
                    rows = a.Facing.Y != 0 || b.Facing.Y != 0; // a frente ou o fundo de um olha para o outro
                }
                else if (overlapY && !overlapX)
                {
                    gap = Math.Max(a.X0, b.X0) - Math.Min(a.X1, b.X1) - 1;
                    rows = a.Facing.X != 0 || b.Facing.X != 0;
                }
                else continue;
                if (!rows || gap >= minGap) continue;
                rowGaps++;
                if (worst.Length < 200) worst += $" {a.Id}|{b.Id}:{gap}";
            }

        // caminho a pé: toda soleira liga ao largo por células sem prédio nem água
        var map = world.Map;
        foreach (var city in world.ActiveCities())
        {
            var start = city.Location;
            var seen = new HashSet<CellCoord>();
            var queue = new Queue<CellCoord>();
            foreach (var n in (CellCoord[])[start, .. CityLayoutStats.Neighbors4(start)])
                if (!occupied.Contains(n) && seen.Add(n)) queue.Enqueue(n);
            while (queue.Count > 0)
                foreach (var n in CityLayoutStats.Neighbors4(queue.Dequeue()))
                    if (n.X >= 0 && n.Y >= 0 && n.X < map.Width && n.Y < map.Height && !occupied.Contains(n)
                        && !(map.TryGetCell(n, out var m) && m.HasWater) && seen.Add(n)) queue.Enqueue(n);
            unreachable += byCity[city.Id.Value].Count(b => !seen.Contains(b.Doorstep));
        }
        return new StreetLayoutStats(boxes.Count, rowGaps, narrow, dwellings, withYard, squareCells, squareOpen, unreachable, worst.Trim());
    }

    public string Line(string label) => string.Create(CultureInfo.InvariantCulture,
        $"{label} predios={Buildings} vaoFileira<2={RowGaps} portaEmViela={NarrowFronts} casas={Dwellings} comQuintal={WithYard} largo={SquareOpen}/{SquareCells} semCaminho={Unreachable} piores={Worst}");

    /// <summary>Onde cada prédio está, com a porta e o quintal: uma linha por prédio, para comparar duas plantas.</summary>
    public static string[] LotLines(WorldState world) =>
        [.. world.ActiveCities().SelectMany(city => CityStreets.Placed(world, city)).Select(p =>
        {
            var door = LotGeometry.DoorOf(BuildingFootprintGenerator.Generate(p.Building)).Door;
            return $"{p.Building.Id.Value} {p.Origin.X},{p.Origin.Y} porta {door.X},{door.Y} quintal {p.Croft}";
        })];
}
