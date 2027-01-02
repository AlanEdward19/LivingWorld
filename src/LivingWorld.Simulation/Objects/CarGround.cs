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

    internal readonly record struct Block(double X, double Y, double Cos, double Sin, double Half, double Side, int Bay);

    private readonly int _width, _height;
    private readonly Land _land;
    private readonly int _round; // em células: nenhum canto deste carro passa disto, contado da célula do meio
    private readonly Dictionary<CellCoord, List<Block>> _bays = [];
    private readonly byte[] _bay; // quantos carros parados tocam esta célula
    private readonly byte[] _near; // quantas vagas há ao alcance de uma manobra que começa nesta célula
    private readonly int _reach; // em células: a manobra mais comprida deste carro e meio do maior parado
    public Body Car { get; }

    /// <summary>O que não sai do lugar, igual para todo tamanho de carro: cada célula é olhada uma vez só, e <see cref="_far"/> diz a quantas células está a mais perto em que algo atrapalha. Longe de tudo, o carro cabe sem conferir
    /// canto por canto. Sem isto cada modelo de veículo olhava a cidade inteira de novo, e a primeira saída dele parava o mundo.</summary>
    internal sealed class Land
    {
        private const int MostCells = 1 << 18; // num mapa maior, só as células que alguém pergunta
        private readonly WorldState _world;
        private readonly Func<CellCoord, bool> _street;
        private readonly int _width, _height;
        private readonly HashSet<CellCoord> _water = [];
        private readonly Dictionary<CellCoord, (double X, double Y)> _trees = [];
        private readonly byte[] _solid; // 0: ainda não olhada; 1: livre; 2: não passa; 3: tem um poste; 4: tem um tronco (e talvez um poste); 5: não é parede, e falta olhar se tem árvore
        private readonly byte[]? _far;
        public readonly Dictionary<CellCoord, List<Block>> Posts = [];
        public int Looks { get; private set; } // quantas células já foram olhadas

        public Land(WorldState world, IEnumerable<(CellCoord Door, CellCoord Doorstep)> doors, Func<CellCoord, bool> street)
        {
            (_world, _street, _width, _height) = (world, street, world.Map.Width, world.Map.Height);
            _solid = new byte[_width * _height];
            foreach (var well in world.Ground?.Wells ?? []) _water.Add(new CellCoord(well.X, well.Y));
            foreach (var (door, step) in doors)
            {
                int fx = step.X - door.X, fy = step.Y - door.Y;
                Add(Posts, new Block(door.X + 0.5 + fx * (0.5 + PostDeep / 2), door.Y + 0.5 + fy * (0.5 + PostDeep / 2), fx, fy, PostDeep / 2, PostWide, -1));
            }

            if (_solid.Length > MostCells) return;
            _far = new byte[_solid.Length];
            for (int i = 0; i < _far.Length; i++) _far[i] = Solid(new CellCoord(i % _width, i / _width)) == 1 ? byte.MaxValue : (byte)0;
            for (int y = 0; y < _height; y++) for (int x = 0; x < _width; x++) { Nearer(x, y, -1, 0); for (int dx = -1; dx <= 1; dx++) Nearer(x, y, dx, -1); }
            for (int y = _height - 1; y >= 0; y--) for (int x = _width - 1; x >= 0; x--) { Nearer(x, y, 1, 0); for (int dx = -1; dx <= 1; dx++) Nearer(x, y, dx, 1); }

            void Nearer(int x, int y, int dx, int dy)
            {
                int nx = x + dx, ny = y + dy;
                if (nx < 0 || ny < 0 || nx >= _width || ny >= _height) return; // fora do mapa nada atrapalha
                ref byte own = ref _far[y * _width + x];
                int by = _far[ny * _width + nx] + 1;
                if (by < own) own = (byte)by;
            }
        }

        /// <summary>Nada atrapalha até <paramref name="cells"/> células desta? Falso também quando não se sabe.</summary>
        public bool Open(int x, int y, int cells) => _far is not null && x >= 0 && y >= 0 && x < _width && y < _height && _far[y * _width + x] > cells;

        private byte[]? _tight; // #1585: 0: ainda não olhada; 1: folgada; 2: rente a algo. Cada cidade pergunta do mapa inteiro

        public bool Tight(int x, int y)
        {
            ref byte known = ref (_tight ??= new byte[_solid.Length])[y * _width + x];
            if (known == 0) known = Wall(x - 1, y) || Wall(x + 1, y) || Wall(x, y - 1) || Wall(x, y + 1) ? (byte)2 : (byte)1;
            return known == 2;

            bool Wall(int cx, int cy) => cx >= 0 && cy >= 0 && cx < _width && cy < _height && Shut(new CellCoord(cx, cy));
        }

        public (double X, double Y) Tree(CellCoord cell) => _trees[cell];

        public int Solid(CellCoord cell)
        {
            if (Shut(cell)) return 2;
            ref byte known = ref _solid[cell.Y * _width + cell.X];
            if (known != 5) return known;
            if (PlayerNature.TreeAt(_world, cell) is not { } tree) return known = Posts.ContainsKey(cell) ? (byte)3 : (byte)1;
            _trees[cell] = (tree.FineX / (double)Domain.Population.FinePose.PerCell, tree.FineY / (double)Domain.Population.FinePose.PerCell);
            return known = 4;
        }

        /// <summary>O carro não passa ali de jeito nenhum? #1585: sem olhar se há árvore, que custa mais e o guia das saídas não pergunta.</summary>
        public bool Shut(CellCoord cell)
        {
            ref byte known = ref _solid[cell.Y * _width + cell.X];
            if (known != 0) return known == 2;
            Looks++;
            bool shut = !_world.Map.TryGetCell(cell, out var land) || land.HasWater && !_street(cell) || BuildingGroundIndex.Covering(_world, cell) is not null
                || StreetRoutes.YardOwnerAt(_world, cell) is not null || _water.Contains(cell) || _world.Mines?.Keeps(cell) == true;
            known = shut ? (byte)2 : (byte)5;
            return shut;
        }
    }

    public CarGround(WorldState world, Body car, Land land)
    {
        (Car, _land, _width, _height) = (car, land, world.Map.Width, world.Map.Height);
        _round = (int)Math.Ceiling(Math.Sqrt((car.Half + Gap) * (car.Half + Gap) + (car.Side + Gap) * (car.Side + Gap)));
        _near = new byte[_width * _height];
        _bay = new byte[_width * _height];
        _reach = (int)Math.Ceiling(1.5 + 2 * car.Axle + car.Half); // três meios passos e a reta até a curva seguinte (CarRoad)
    }

    /// <summary>A vaga <paramref name="bay"/> passa a ter carro: ninguém mais passa por ela.</summary>
    public void Park(CellCoord at, (int X, int Y) axis, int bay, Body body)
    {
        var car = new Block(at.X + 0.5, at.Y + 0.5, axis.X, axis.Y, body.Half, body.Side, bay);
        Add(_bays, car);
        Count(car);
        Mark(at, body, 1);
    }

    /// <summary>A vaga <paramref name="bay"/>, que era em <paramref name="at"/>, mudou de lugar: ali já se passa.</summary>
    public void Leave(CellCoord at, (int X, int Y) axis, int bay, Body body)
    {
        var car = new Block(at.X + 0.5, at.Y + 0.5, axis.X, axis.Y, body.Half, body.Side, bay);
        foreach (var cell in Under(car)) if (_bays.TryGetValue(cell, out var list)) list.RemoveAll(b => b.Bay == bay);
        Count(car);
        Mark(at, body, -1);
    }

    private void Count(Block car) // #1585: só as células dele mudaram; contar as de todos os carros a cada um custava o quadrado deles
    {
        foreach (var cell in Under(car))
            if (_bays.TryGetValue(cell, out var list) && cell.X >= 0 && cell.Y >= 0 && cell.X < _width && cell.Y < _height) _bay[cell.Y * _width + cell.X] = (byte)Math.Min(byte.MaxValue, list.Count);
    }

    /// <summary>Uma célula que a lataria toca em algum ponto de uma manobra, contada da célula em que ela começa; <paramref name="Shuts"/>: se ela é parede, a manobra não passa.</summary>
    internal readonly record struct Foot(int X, int Y, bool Shuts);

    /// <summary>As células que a lataria toca ao longo de <paramref name="poses"/>, com o começo em (<paramref name="fx"/>, <paramref name="fy"/>) dentro da célula.</summary>
    public Foot[] FeetOf(double fx, double fy, IReadOnlyList<(double X, double Y, double Cos, double Sin)> poses)
    {
        double half = Car.Half + Gap, side = Car.Side + Gap;
        var feet = new SortedDictionary<(int Y, int X), bool>();
        foreach (var p in poses)
        {
            double x = fx + p.X, y = fy + p.Y, ex = Math.Abs(p.Cos) * half + Math.Abs(p.Sin) * side, ey = Math.Abs(p.Sin) * half + Math.Abs(p.Cos) * side;
            for (int cy = (int)Math.Floor(y - ey); cy <= y + ey; cy++)
                for (int cx = (int)Math.Floor(x - ex); cx <= x + ex; cx++)
                    feet[(cy, cx)] = feet.GetValueOrDefault((cy, cx)) || Cross(x, y, p.Cos, p.Sin, half, side, cx + 0.5, cy + 0.5, 1, 0, 0.5, 0.5);
        }
        return [.. feet.Select(f => new Foot(f.Key.X, f.Key.Y, f.Value))];
    }

    /// <summary>O mesmo que <see cref="Clear"/> em cada ponto da manobra, mas olhando cada célula dela uma vez só; só o tronco e o poste, mais finos que a célula, se conferem ponto por ponto.</summary>
    public bool Passes(int cx, int cy, double fx, double fy, Foot[] feet, IReadOnlyList<(double X, double Y, double Cos, double Sin)> poses)
    {
        bool thin = false;
        foreach (var foot in feet)
        {
            int x = cx + foot.X, y = cy + foot.Y;
            if (x < 0 || y < 0 || x >= _width || y >= _height) continue;
            int kind = _land.Solid(new CellCoord(x, y));
            if (kind == 2 && foot.Shuts) return false;
            thin |= kind > 2;
        }
        if (!thin) return true;
        double half = Car.Half + Gap, side = Car.Side + Gap;
        foreach (var foot in feet)
        {
            var cell = new CellCoord(cx + foot.X, cy + foot.Y);
            if (cell.X < 0 || cell.Y < 0 || cell.X >= _width || cell.Y >= _height || _land.Solid(cell) is not (> 2 and var kind)) continue;
            if (kind == 4 && _land.Tree(cell) is var (tx, ty) && Hits(new Block(tx, ty, 1, 0, Trunk, Trunk, -1))) return false;
            if (_land.Posts.TryGetValue(cell, out var posts)) foreach (var post in posts) if (Hits(post)) return false;
        }
        return true;

        bool Hits(Block b)
        {
            double wide = b.Half + b.Side;
            for (int i = 0; i < poses.Count; i++)
            {
                var (px, py, cos, sin) = poses[i];
                double x = cx + fx + px, y = cy + fy + py, dx = b.X - x, dy = b.Y - y;
                if (Math.Abs(dx * cos + dy * sin) <= half + wide && Math.Abs(dy * cos - dx * sin) <= side + wide && Cross(x, y, cos, sin, half, side, b.X, b.Y, b.Cos, b.Sin, b.Half, b.Side)) return true;
            }
            return false;
        }
    }

    /// <summary>O mesmo que <see cref="Bay"/> ao longo da manobra: em que carro parado ela esbarra. -1: em nenhum; -2: em mais de um.</summary>
    public int BayOn(int cx, int cy, double fx, double fy, Foot[] feet, IReadOnlyList<(double X, double Y, double Cos, double Sin)> poses)
    {
        int only = -1;
        double half = Car.Half + Gap, side = Car.Side + Gap;
        foreach (var foot in feet)
        {
            int x = cx + foot.X, y = cy + foot.Y;
            if (x < 0 || y < 0 || x >= _width || y >= _height || _bay[y * _width + x] == 0) continue;
            foreach (var b in _bays[new CellCoord(x, y)])
            {
                if (b.Bay == only) continue;
                double wide = b.Half + b.Side;
                for (int i = 0; i < poses.Count; i++)
                {
                    var (px, py, cos, sin) = poses[i];
                    double ox = cx + fx + px, oy = cy + fy + py, dx = b.X - ox, dy = b.Y - oy;
                    if (Math.Abs(dx * cos + dy * sin) > half + wide || Math.Abs(dy * cos - dx * sin) > side + wide || !Cross(ox, oy, cos, sin, half, side, b.X, b.Y, b.Cos, b.Sin, b.Half, b.Side)) continue;
                    if (only >= 0) return -2;
                    only = b.Bay;
                    break;
                }
            }
        }
        return only;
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
        foreach (var cell in Under(block)) (to.TryGetValue(cell, out var list) ? list : to[cell] = []).Add(block);
    }

    private static IEnumerable<CellCoord> Under(Block block)
    {
        double ex = Math.Abs(block.Cos) * block.Half + Math.Abs(block.Sin) * block.Side, ey = Math.Abs(block.Sin) * block.Half + Math.Abs(block.Cos) * block.Side;
        for (int y = (int)Math.Floor(block.Y - ey); y <= block.Y + ey; y++)
            for (int x = (int)Math.Floor(block.X - ex); x <= block.X + ex; x++)
                yield return new CellCoord(x, y);
    }

    /// <summary>O carro com o meio em (<paramref name="x"/>, <paramref name="y"/>) e virado para (<paramref name="cos"/>, <paramref name="sin"/>) não encosta em nada que não sai do lugar?</summary>
    public bool Clear(double x, double y, double cos, double sin)
    {
        if (_land.Open((int)Math.Floor(x), (int)Math.Floor(y), _round)) return true;
        double half = Car.Half + Gap, side = Car.Side + Gap;
        double ex = Math.Abs(cos) * half + Math.Abs(sin) * side, ey = Math.Abs(sin) * half + Math.Abs(cos) * side;
        for (int cy = (int)Math.Floor(y - ey); cy <= y + ey; cy++)
            for (int cx = (int)Math.Floor(x - ex); cx <= x + ex; cx++)
            {
                if (cx < 0 || cy < 0 || cx >= _width || cy >= _height) continue; // a borda do mapa é por onde se sai
                var cell = new CellCoord(cx, cy);
                int kind = _land.Solid(cell);
                if (kind == 1) continue;
                if (kind == 2 && Cross(x, y, cos, sin, half, side, cx + 0.5, cy + 0.5, 1, 0, 0.5, 0.5)) return false;
                if (kind < 3) continue;
                if (kind == 4 && _land.Tree(cell) is var (tx, ty) && Cross(x, y, cos, sin, half, side, tx, ty, 1, 0, Trunk, Trunk)) return false;
                if (_land.Posts.TryGetValue(cell, out var posts))
                    foreach (var b in posts) if (Cross(x, y, cos, sin, half, side, b.X, b.Y, b.Cos, b.Sin, b.Half, b.Side)) return false;
            }
        return true;
    }

    /// <summary>Nada que não sai do lugar ocupa a célula inteira? Fora do mapa também é aberto: é por onde se sai.</summary>
    internal bool Open(int x, int y) => x < 0 || y < 0 || x >= _width || y >= _height || !_land.Shut(new CellCoord(x, y));

    /// <summary>Encosta em parede, prédio ou água?</summary>
    internal bool Tight(int x, int y) => _land.Tight(x, y);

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
