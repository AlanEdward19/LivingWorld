using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Objects;

/// <summary>#1432: o chão visto pelo carro: onde a lataria inteira cabe, com o comprimento e a largura do dado, e não só a célula do meio dela. Prédio, quintal, água sem ponte, chão de mina, poço, tronco, poste da porta e vaga de
/// outra casa não deixam passar. As medidas são em células; o carro anda por pontos a meia célula um do outro, e assim passa no meio de uma rua de duas.</summary>
internal sealed class CarGround
{
    /// <summary>O corpo de um veículo, em células: meio comprimento, meia largura e a distância do meio a cada eixo.</summary>
    internal readonly record struct Body(double Half, double Side, double Axle)
    {
        /// <summary>O único lugar de onde sai o tamanho de quem anda na rua: <c>sizeM</c> do veículo (comprimento, largura).</summary>
        public static Body? Of(WorldState world, Domain.Objects.HomeVehicle? vehicle) =>
            vehicle is { SizeM: { Count: >= 2 } size } && Math.Max(0.1, world.Players.CellM) is var cell ? new Body(size[0] / cell / 2, size[1] / cell / 2, size[0] / cell * AxleShare) : null;
    }

    /// <summary>#1426: o corpo do veículo desta casa; sem casa, ou antes de ela ter o seu, o do primeiro da frota.</summary>
    internal static Body? BodyOf(WorldState world, Domain.Cities.Buildings.Building? home) => HomeFreight.HaulOf(world) is { } haul ? Body.Of(world, Vehicles.Of(haul, home)) : null;

    internal const double AxleShare = 0.31; // do comprimento, do meio a cada eixo: o cliente desenha com a mesma conta (car_book.gd)
    private const double Gap = 0.03; // a folga mínima entre a lataria e o resto, em células
    private const double Trunk = 0.15; // meio tronco de árvore
    private const double PostDeep = 0.17, PostWide = 0.55; // a faixa da fachada em que fica o poste do lampião (lamp_posts.gd): da parede para fora, e do eixo da porta para cada lado

    private readonly record struct Block(double X, double Y, double Cos, double Sin, double Half, double Side, int Bay);

    private readonly WorldState _world;
    private readonly int _width, _height;
    private readonly byte[] _solid; // 0: ainda não olhada; 1: livre; 2: não passa; 3: tem um poste; 4: tem um tronco (e talvez um poste)
    private readonly HashSet<CellCoord> _water = [];
    private readonly Dictionary<CellCoord, List<Block>> _posts = [], _bays = [];
    private readonly byte[] _near; // quantas vagas há ao alcance de uma manobra que começa nesta célula
    private readonly int _reach; // em células: a manobra mais comprida deste carro e meio do maior parado
    public Body Car { get; }

    public CarGround(WorldState world, Body car, IEnumerable<(CellCoord Door, CellCoord Doorstep)> doors, Func<CellCoord, bool> street)
    {
        (_world, Car, _width, _height) = (world, car, world.Map.Width, world.Map.Height);
        _solid = new byte[_width * _height];
        _near = new byte[_width * _height];
        _reach = (int)Math.Ceiling(1.5 + 2 * car.Axle + car.Half); // três meios passos e a reta até a curva seguinte (CarRoad)
        Street = street;
        foreach (var well in world.Ground?.Wells ?? []) _water.Add(new CellCoord(well.X, well.Y));
        foreach (var (door, step) in doors)
        {
            int fx = step.X - door.X, fy = step.Y - door.Y;
            Add(_posts, new Block(door.X + 0.5 + fx * (0.5 + PostDeep / 2), door.Y + 0.5 + fy * (0.5 + PostDeep / 2), fx, fy, PostDeep / 2, PostWide, -1));
        }
    }

    public Func<CellCoord, bool> Street { get; }

    /// <summary>A vaga <paramref name="bay"/> passa a ter carro: ninguém mais passa por ela.</summary>
    public void Park(CellCoord at, (int X, int Y) axis, int bay, Body body)
    {
        Add(_bays, new Block(at.X + 0.5, at.Y + 0.5, axis.X, axis.Y, body.Half, body.Side, bay));
        Mark(at, body, 1);
    }

    /// <summary>A vaga <paramref name="bay"/>, que era em <paramref name="at"/>, mudou de lugar: ali já se passa.</summary>
    public void Leave(CellCoord at, int bay, Body body)
    {
        foreach (var list in _bays.Values) list.RemoveAll(b => b.Bay == bay);
        Mark(at, body, -1);
    }

    private void Mark(CellCoord at, Body body, int by)
    {
        int reach = _reach + (int)Math.Ceiling(body.Half);
        for (int y = Math.Max(0, at.Y - reach); y <= Math.Min(_height - 1, at.Y + reach); y++)
            for (int x = Math.Max(0, at.X - reach); x <= Math.Min(_width - 1, at.X + reach); x++) _near[y * _width + x] = (byte)(_near[y * _width + x] + by);
    }

    /// <summary>Há vaga ao alcance de quem está nesta célula?</summary>
    public bool BayNear(CellCoord cell) => _near[cell.Y * _width + cell.X] > 0;

    private static void Add(Dictionary<CellCoord, List<Block>> to, Block block)
    {
        double ex = Math.Abs(block.Cos) * block.Half + Math.Abs(block.Sin) * block.Side, ey = Math.Abs(block.Sin) * block.Half + Math.Abs(block.Cos) * block.Side;
        for (int y = (int)Math.Floor(block.Y - ey); y <= block.Y + ey; y++)
            for (int x = (int)Math.Floor(block.X - ex); x <= block.X + ex; x++)
                (to.TryGetValue(new CellCoord(x, y), out var list) ? list : to[new CellCoord(x, y)] = []).Add(block);
    }

    /// <summary>O carro com o meio em (<paramref name="x"/>, <paramref name="y"/>) e virado para (<paramref name="cos"/>, <paramref name="sin"/>) não encosta em nada que não sai do lugar?</summary>
    public bool Clear(double x, double y, double cos, double sin)
    {
        double half = Car.Half + Gap, side = Car.Side + Gap;
        double ex = Math.Abs(cos) * half + Math.Abs(sin) * side, ey = Math.Abs(sin) * half + Math.Abs(cos) * side;
        for (int cy = (int)Math.Floor(y - ey); cy <= y + ey; cy++)
            for (int cx = (int)Math.Floor(x - ex); cx <= x + ex; cx++)
            {
                if (cx < 0 || cy < 0 || cx >= _width || cy >= _height) continue; // a borda do mapa é por onde se sai
                int kind = _solid[cy * _width + cx];
                if (kind == 1) continue;
                var cell = new CellCoord(cx, cy);
                if (kind == 0 && (kind = Solid(cell)) == 1) continue;
                if (kind == 2 && Cross(x, y, cos, sin, half, side, cx + 0.5, cy + 0.5, 1, 0, 0.5, 0.5)) return false;
                if (kind < 3) continue;
                if (kind == 4 && PlayerNature.TreeAt(_world, cell) is { } tree
                    && Cross(x, y, cos, sin, half, side, tree.FineX / (double)Domain.Population.FinePose.PerCell, tree.FineY / (double)Domain.Population.FinePose.PerCell, 1, 0, Trunk, Trunk)) return false;
                if (_posts.TryGetValue(cell, out var posts))
                    foreach (var b in posts) if (Cross(x, y, cos, sin, half, side, b.X, b.Y, b.Cos, b.Sin, b.Half, b.Side)) return false;
            }
        return true;
    }

    /// <summary>... e em que carro parado numa vaga? -1: em nenhum; -2: em mais de um; senão, só no daquela vaga.</summary>
    public int Bay(double x, double y, double cos, double sin)
    {
        double half = Car.Half + Gap, side = Car.Side + Gap;
        double ex = Math.Abs(cos) * half + Math.Abs(sin) * side, ey = Math.Abs(sin) * half + Math.Abs(cos) * side;
        int hit = -1;
        for (int cy = (int)Math.Floor(y - ey); cy <= y + ey; cy++)
            for (int cx = (int)Math.Floor(x - ex); cx <= x + ex; cx++)
            {
                if (!_bays.TryGetValue(new CellCoord(cx, cy), out var bays)) continue;
                foreach (var b in bays)
                {
                    if (b.Bay == hit || !Cross(x, y, cos, sin, half, side, b.X, b.Y, b.Cos, b.Sin, b.Half, b.Side)) continue;
                    if (hit >= 0) return -2;
                    hit = b.Bay;
                }
            }
        return hit;
    }

    /// <summary>Um carro parado em <paramref name="a"/> e outro em <paramref name="b"/> se encostam? #1426: cada um com o tamanho dele.</summary>
    public static bool Meet((CellCoord At, (int X, int Y) Axis, Body Body) a, (CellCoord At, (int X, int Y) Axis, Body Body) b) =>
        Cross(a.At.X, a.At.Y, a.Axis.X, a.Axis.Y, a.Body.Half + Gap, a.Body.Side + Gap, b.At.X, b.At.Y, b.Axis.X, b.Axis.Y, b.Body.Half, b.Body.Side);

    private int Solid(CellCoord cell)
    {
        ref byte known = ref _solid[cell.Y * _width + cell.X];
        if (known != 0) return known;
        bool shut = !_world.Map.TryGetCell(cell, out var land) || land.HasWater && !Street(cell) || BuildingGroundIndex.Covering(_world, cell) is not null
            || StreetRoutes.YardOwnerAt(_world, cell) is not null || _water.Contains(cell) || _world.Mines?.Keeps(cell) == true;
        return known = shut ? (byte)2 : PlayerNature.TreeAt(_world, cell) is not null ? (byte)4 : _posts.ContainsKey(cell) ? (byte)3 : (byte)1;
    }

    /// <summary>#1433: dois carros se encostam, cada um com o meio e o rumo dele e a folga <paramref name="pad"/>?</summary>
    public static bool Touch((double X, double Y, double Cos, double Sin) a, Body one, (double X, double Y, double Cos, double Sin) b, Body two, double pad = 0) =>
        Cross(a.X, a.Y, a.Cos, a.Sin, one.Half + pad, one.Side + pad, b.X, b.Y, b.Cos, b.Sin, two.Half, two.Side);

    /// <summary>Dois retângulos se cruzam (nenhum dos eixos dos dois os separa)?</summary>
    private static bool Cross(double ax, double ay, double ac, double an, double ah, double aw, double bx, double by, double bc, double bn, double bh, double bw)
    {
        double dx = bx - ax, dy = by - ay, c = Math.Abs(ac * bc + an * bn), s = Math.Abs(ac * bn - an * bc);
        return Math.Abs(dx * ac + dy * an) < ah + bh * c + bw * s && Math.Abs(dy * ac - dx * an) < aw + bh * s + bw * c
            && Math.Abs(dx * bc + dy * bn) < bh + ah * c + aw * s && Math.Abs(dy * bc - dx * bn) < bw + ah * s + aw * c;
    }

    /// <summary>O meio e o rumo do carro no ponto <paramref name="at"/> (em passos) da linha: os dois eixos rodam em cima dela, e nas pontas ela segue reto. O cliente desenha com a mesma conta (<c>car_book.gd</c>).</summary>
    public static (double X, double Y, double Cos, double Sin) PoseOn(IReadOnlyList<(double X, double Y)> line, double at, double axle)
    {
        var (front, rear) = (On(at + axle), On(at - axle));
        double dx = front.X - rear.X, dy = front.Y - rear.Y, far = Math.Sqrt(dx * dx + dy * dy);
        return ((front.X + rear.X) / 2, (front.Y + rear.Y) / 2, far > 0 ? dx / far : 1, far > 0 ? dy / far : 0);

        (double X, double Y) On(double s)
        {
            int i = Math.Clamp((int)Math.Floor(s), 0, line.Count - 2);
            var (a, b) = (line[i], line[i + 1]);
            return (a.X + (b.X - a.X) * (s - i), a.Y + (b.Y - a.Y) * (s - i));
        }
    }
}
