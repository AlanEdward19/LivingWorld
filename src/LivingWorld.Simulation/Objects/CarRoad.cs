using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities.Layout;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Objects;

/// <summary>#1418: por onde um carro vai: pela rua, com curva aberta, saindo da vaga e entrando nela ao comprido. Fora da rua só se não há outro jeito. #1432: só por onde a lataria inteira cabe, também na curva (<see cref="CarGround"/>).
/// A linha é de pontos a meia célula um do outro (x e y em meias células: o meio da célula 3 é 7).</summary>
internal static class CarRoad
{
    private const int Street = 1, Paved = 8, Rough = 24, Wild = 120; // o peso de uma célula: a rua, a calçada a beira de terra rente à rua, e o que não encosta nela longe das pontas
    private const int Yard = 5; // a quantas células da vaga a meia-volta pela terra ainda conta como beira: numa rua estreita ela não cabe, e dá-la mais adiante só alonga a ida
    private const int TurnCost = 6, BendCost = 12; // por oitavo de volta, e a mais se há outro logo em seguida
    private const double Fine = 0.25; // de quanto em quanto passo se confere a lataria
    private static readonly (int X, int Y)[] Ways = [(1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1), (0, -1), (1, -1)];

    /// <summary>Uma manobra: as voltas (em oitavos) e os passos de cada trecho reto. A primeira é seguir em frente.</summary>
    private static readonly (int Turn, int Steps, int Then)[] Moves =
        [(0, 1, 0), .. new[] { 1, -1 }.SelectMany(t => new[] { (t, 0, 0), (t, 1, -t), (t, 2, -t), (t, 3, -t), (t, 2, t), (t, 3, t) })];

    private readonly record struct Pose(double X, double Y, double Cos, double Sin);

    private sealed record Move((int X, int Y)[] Steps, int Way, Pose[] Poses, int Cost);

    /// <summary>As manobras de cada rumo, com a lataria de um tamanho de carro: feitas uma vez por tamanho.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(double Axle, int Settled), Move[][]> Made = new();

    private static int Settle(double axle) => (int)Math.Ceiling(axle); // os passos retos da saída da vaga e da chegada a ela: os dois eixos ao comprido

    private static Move[][] MovesOf(double axle, bool settled) => Made.GetOrAdd((axle, settled ? 1 : 0), _ =>
    {
        var all = new Move[8][];
        for (int way = 0; way < 8; way++)
            all[way] = [.. Moves.Select(m =>
            {
                var steps = new List<(int X, int Y)>();
                int now = way;
                void Go(int count) { for (int i = 0; i < count; i++) steps.Add(Ways[now]); }
                now = (now + m.Turn + 8) % 8;
                Go(m.Steps);
                now = (now + m.Then + 8) % 8;
                Go(settled ? Settle(axle) : m.Turn == 0 ? 0 : (int)Math.Ceiling(2 * axle)); // reto até a curva seguinte não mexer nesta
                int Lead = (int)Math.Ceiling(2 * axle) + 1;
                var line = new List<(double X, double Y)>();
                for (int i = -Lead; i <= 0; i++) line.Add((Ways[way].X * i / 2.0, Ways[way].Y * i / 2.0));
                foreach (var (x, y) in steps) line.Add((line[^1].X + x / 2.0, line[^1].Y + y / 2.0));
                var poses = new List<Pose>();
                double end = Lead + steps.Count - (settled ? 0 : axle); // o resto confere quem vem depois
                for (double s = Lead - axle; s < end + Fine; s += Fine) { var p = CarGround.PoseOn(line, Math.Min(s, end), axle); poses.Add(new Pose(p.X, p.Y, p.Cos, p.Sin)); }
                return new Move([.. steps], now, [.. poses], TurnCost * (Math.Abs(m.Turn) + Math.Abs(m.Then)) + (m.Then != 0 ? BendCost : 0));
            })];
        return all;
    });

    /// <summary>As contas de uma busca, reaproveitadas pela seguinte.</summary>
    private sealed class Book(int states, int cells)
    {
        private int _turn;
        public readonly int[] Turn = new int[states], Cost = new int[states], By = new int[states], Seen = new int[cells];
        public readonly byte[] Move = new byte[states], Weight = new byte[cells];
        public readonly PriorityQueue<int, long> Open = new();
        public int Last => _turn;
        public int Next() => ++_turn;
    }

    [ThreadStatic] private static Book? _book;

    /// <summary>O começo de uma série de buscas nesta linha de execução.</summary>
    internal static int Series => (_book?.Last ?? 0) + 1;

    /// <summary>Os pontos de <paramref name="from"/> até <paramref name="to"/> (as pontas inclusive); nulos sem passagem em que o carro caiba. <paramref name="leaves"/> e <paramref name="enters"/> são os eixos das vagas das pontas (nulo:
    /// qualquer rumo e, na chegada, também a célula ao lado: é a saída do mapa). <paramref name="parked"/>: onde o meio do carro não passa, por um carro largado fora de vaga. Os das vagas o <see cref="CarBays.Lot"/> já conta.
    /// <paramref name="since"/> (<see cref="Series"/>): a busca faz parte de uma série com os mesmos carros e a mesma chegada, em que as de antes falharam: por onde elas passaram não há saída.
    /// <paramref name="away"/> (#1369): só se quer saber se há saída. O peso do chão escolhe o caminho, não se ele existe: a resposta é a mesma, e a busca desce por estas distâncias (<see cref="Away"/>) em vez de varrer um mapa de quilômetros.</summary>
    internal static List<CellCoord>? Find(WorldState world, StreetNetwork net, CarBays.Lot lot, CellCoord from, (int X, int Y)? leaves, CellCoord[] to, (int X, int Y)? enters, IReadOnlySet<CellCoord> parked, int since = int.MaxValue, int[]? away = null)
    {
        var ground = lot.Ground;
        double axle = ground.Car.Axle * 2;
        var (moves, last) = (MovesOf(axle, false), MovesOf(axle, true));
        int w = world.Map.Width * 2 + 1, h = world.Map.Height * 2 + 1;
        int own = lot.BayAt(from), aim = enters is null ? -1 : lot.BayAt(to[0]);
        if (lot.Known.Length == 0) lot.Known = new byte[h][];
        var book = _book is { } kept && kept.Cost.Length >= w * h * 8 ? kept : _book = new Book(w * h * 8, world.Map.Width * world.Map.Height);
        int turn = book.Next();
        var open = book.Open;
        open.Clear();
        int entered = 0, settle = Settle(axle), start = (from.Y * 2 + 1) * w + from.X * 2 + 1;
        for (int d = 0; d < 8; d++)
        {
            if (leaves is { } axis && (Ways[d].X * axis.Y != 0 || Ways[d].Y * axis.X != 0)) continue;
            int x = start % w + Ways[d].X * settle, y = start / w + Ways[d].Y * settle;
            bool free = true;
            for (double s = 0; free && s <= settle - axle + Fine; s += Fine) free = Fits(start % w + Ways[d].X * s, start / w + Ways[d].Y * s, d);
            if (free) Push(x, y, d, 0, settle * 5, -1, d);
        }

        while (open.TryDequeue(out int at, out long rank))
        {
            int spent = book.Cost[at];
            int node = at / 8, way = at % 8, ax = node % w, ay = node / w;
            if (away is null && (int)(rank >> 28) != spent + Left(ax, ay)) continue;
            if (enters is null && Near(ax, ay) && Ends(ax, ay, way)) return Path(at, null);
            for (int k = 0; k < Moves.Length; k++)
            {
                var move = moves[way][k];
                if (enters is { } end && Arrives(ax, ay, last[way][k], end) && Clear(ax, ay, last[way][k])) return Path(at, last[way][k]);
                var row = lot.Known[ay] ??= new byte[w * 8 * Moves.Length];
                ref byte known = ref row[(ax * 8 + way) * Moves.Length + k];
                if (known == 0) known = Stands(ax, ay, move) ? (byte)1 : (byte)2;
                if (known == 2) continue;
                if (ground.BayNear(CellOf(world, ax, ay)))
                {
                    if (!lot.Room.TryGetValue(((long)at << 5) | (uint)k, out int hit)) lot.Room[((long)at << 5) | (uint)k] = hit = Blocker(ax, ay, move);
                    if (hit == -2 || hit >= 0 && hit != own && hit != aim) continue;
                }
                int x = ax, y = ay, cost = spent + move.Cost;
                bool passes = true;
                foreach (var (sx, sy) in move.Steps)
                {
                    (x, y) = (x + sx, y + sy);
                    int weigh = x < 0 || y < 0 || x >= w || y >= h ? 0 : Weigh(x, y);
                    if (weigh == 0) { passes = false; break; }
                    cost += (sx != 0 && sy != 0 ? 7 : 5) * weigh;
                }
                if (passes) Push(x, y, move.Way, cost, 0, at, k);
            }
        }
        return null;

        bool Ends(int ax, int ay, int way) // o carro inteiro cabe também parado no ponto de saída
        {
            for (double s = -axle; s <= 0; s += Fine) if (!Fits(ax + Ways[way].X * s, ay + Ways[way].Y * s, way)) return false;
            return Fits(ax, ay, way);
        }

        void Push(int x, int y, int way, int cost, int more, int by, int move)
        {
            int state = (y * w + x) * 8 + way;
            cost += more;
            if (book.Turn[state] == turn ? away is not null || book.Cost[state] <= cost : book.Turn[state] >= since) return;
            (book.Turn[state], book.Cost[state], book.By[state], book.Move[state]) = (turn, cost, by, (byte)move);
            open.Enqueue(state, ((long)(away?[CellOf(world, x, y) is var at ? at.Y * world.Map.Width + at.X : 0] ?? cost + Left(x, y)) << 28) + entered++);
        }

        bool Fits(double hx, double hy, int way)
        {
            double unit = Ways[way].X != 0 && Ways[way].Y != 0 ? Math.Sqrt(0.5) : 1;
            return ground.Clear(hx / 2, hy / 2, Ways[way].X * unit, Ways[way].Y * unit) && Mine(ground.Bay(hx / 2, hy / 2, Ways[way].X * unit, Ways[way].Y * unit));
        }

        bool Mine(int bay) => bay == -1 || bay >= 0 && (bay == own || bay == aim);

        bool Stands(int ax, int ay, Move move)
        {
            foreach (var p in move.Poses) if (!ground.Clear(ax / 2.0 + p.X, ay / 2.0 + p.Y, p.Cos, p.Sin)) return false;
            return true;
        }

        int Blocker(int ax, int ay, Move move)
        {
            int only = -1;
            foreach (var p in move.Poses)
            {
                int hit = ground.Bay(ax / 2.0 + p.X, ay / 2.0 + p.Y, p.Cos, p.Sin);
                if (hit == -2 || hit >= 0 && only >= 0 && hit != only) return -2;
                if (hit >= 0) only = hit;
            }
            return only;
        }

        bool Clear(int ax, int ay, Move move)
        {
            foreach (var p in move.Poses) if (!Mine(ground.Bay(ax / 2.0 + p.X, ay / 2.0 + p.Y, p.Cos, p.Sin))) return false;
            return Stands(ax, ay, move);
        }

        bool Arrives(int x, int y, Move move, (int X, int Y) axis)
        {
            if (Ways[move.Way].X * axis.Y != 0 || Ways[move.Way].Y * axis.X != 0) return false; // para ao comprido
            foreach (var (sx, sy) in move.Steps) (x, y) = (x + sx, y + sy);
            return x == to[0].X * 2 + 1 && y == to[0].Y * 2 + 1;
        }

        bool Near(int x, int y)
        {
            foreach (var end in to)
                if (Math.Abs(x - end.X * 2 - 1) <= 2 && Math.Abs(y - end.Y * 2 - 1) <= 2 && (end.X != 0 && end.X != world.Map.Width - 1 || x / 2 == end.X || end.Y == 0 || end.Y == world.Map.Height - 1)
                    && (end.Y != 0 && end.Y != world.Map.Height - 1 || y / 2 == end.Y || end.X == 0 || end.X == world.Map.Width - 1)) return true;
            return false;
        }

        int Left(int x, int y)
        {
            int least = int.MaxValue;
            foreach (var end in to)
            {
                int dx = Math.Abs(x - end.X * 2 - 1), dy = Math.Abs(y - end.Y * 2 - 1);
                least = Math.Min(least, 5 * Math.Max(dx, dy) + 2 * Math.Min(dx, dy));
            }
            return Math.Max(0, least - 14);
        }

        int Weigh(int x, int y)
        {
            var cell = CellOf(world, x, y);
            int key = cell.Y * world.Map.Width + cell.X;
            if (book.Seen[key] == turn) return book.Weight[key];
            book.Seen[key] = turn;
            return book.Weight[key] = (byte)(parked.Contains(cell) && cell != from && !to.Contains(cell) ? 0
                : away is not null || net.Contains(cell) ? Street : !Beside(cell) && !AtEnd(cell) ? Wild : world.Ground?.PavingAt(cell.Y * world.Map.Width + cell.X) is { } paving && paving != GroundSurface.None ? Paved : Rough);
        }

        bool AtEnd(CellCoord c)
        {
            if (Math.Max(Math.Abs(c.X - from.X), Math.Abs(c.Y - from.Y)) <= Yard) return true;
            foreach (var end in to) if (Math.Max(Math.Abs(c.X - end.X), Math.Abs(c.Y - end.Y)) <= Yard) return true;
            return false;
        }

        bool Beside(CellCoord c) // a roda na beira da rua não é o mesmo que cortar pelo terreno
        {
            for (int k = 0; k < 9; k++) if (net.Contains(new CellCoord(c.X + k % 3 - 1, c.Y + k / 3 - 1))) return true;
            return false;
        }

        List<CellCoord> Path(int at, Move? into)
        {
            var steps = new List<(int X, int Y)>();
            if (into is not null) steps.AddRange(into.Steps.Reverse());
            for (int s = at; ; s = book.By[s])
            {
                int by = book.By[s], move = book.Move[s];
                if (by < 0) { for (int i = 0; i < settle; i++) steps.Add(Ways[move]); break; }
                steps.AddRange(moves[by % 8][move].Steps.Reverse());
            }
            steps.Reverse();
            var line = new List<CellCoord>(steps.Count + 1) { new(from.X * 2 + 1, from.Y * 2 + 1) };
            foreach (var (x, y) in steps) line.Add(new CellCoord(line[^1].X + x, line[^1].Y + y));
            return line;
        }
    }

    /// <summary>#1369: de cada célula do mapa, a distância até a saída mais perto por onde o meio de um carro passa; rente a parede ou água conta mais. É só um guia: quem diz se a lataria cabe é a busca.</summary>
    internal static int[] Away(WorldState world, CarGround ground, CellCoord[] exits)
    {
        int width = world.Map.Width, height = world.Map.Height;
        var away = new int[width * height];
        Array.Fill(away, int.MaxValue >> 4);
        var open = new PriorityQueue<int, int>();
        foreach (var end in exits)
        {
            away[end.Y * width + end.X] = 0;
            open.Enqueue(end.Y * width + end.X, 0);
        }

        while (open.TryDequeue(out int at, out int far))
        {
            if (far != away[at]) continue;
            int x = at % width, y = at / width;
            for (int d = 0; d < 8; d += 2)
            {
                int nx = x + Ways[d].X, ny = y + Ways[d].Y;
                if (nx < 0 || ny < 0 || nx >= width || ny >= height || !ground.Open(nx, ny)) continue;
                bool tight = !ground.Open(nx - 1, ny) || !ground.Open(nx + 1, ny) || !ground.Open(nx, ny - 1) || !ground.Open(nx, ny + 1);
                int next = far + (tight ? 4 : 1), to = ny * width + nx;
                if (next >= away[to]) continue;
                away[to] = next;
                open.Enqueue(to, next);
            }
        }
        return away;
    }

    /// <summary>A célula de um ponto da linha; o que cai na divisa fica com a de baixo ou da direita.</summary>
    internal static CellCoord CellOf(WorldState world, int x, int y) => new(Math.Min(x / 2, world.Map.Width - 1), Math.Min(y / 2, world.Map.Height - 1));

    /// <summary>Por onde se deixa o mapa: cada rua que chega à borda dele, no meio da largura dela. Sem nenhuma, as duas pontas da rua principal.</summary>
    internal static CellCoord[] Exits(StreetNetwork net, int width, int height)
    {
        var exits = new List<CellCoord>();
        Side(height, i => new CellCoord(0, i));
        Side(height, i => new CellCoord(width - 1, i));
        Side(width, i => new CellCoord(i, 0));
        Side(width, i => new CellCoord(i, height - 1));
        if (exits.Count > 0) return [.. exits];

        CellCoord? west = null, east = null, north = null, south = null;
        for (int i = 0; i < net.Count; i++)
        {
            if (!net.IsMain[i] || net.InSquare(i)) continue;
            var c = net.Cells[i];
            if (west is not { } w || c.X < w.X) west = c;
            if (east is not { } e || c.X > e.X) east = c;
            if (north is not { } n || c.Y < n.Y) north = c;
            if (south is not { } s || c.Y > s.Y) south = c;
        }
        if (west is not { } l || east is not { } r || north is not { } t || south is not { } d) return [];
        return r.X - l.X >= d.Y - t.Y ? [l, r] : [t, d]; // para o lado em que a rua principal corre

        void Side(int length, Func<int, CellCoord> at)
        {
            for (int i = 0, first = -1; i <= length; i++)
            {
                bool street = i < length && net.Contains(at(i));
                if (street && first < 0) first = i;
                if (street || first < 0) continue;
                exits.Add(at((first + i - 1) / 2));
                first = -1;
            }
        }
    }
}
