using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population.Family;

namespace LivingWorld.Simulation.Core;

/// <summary>#842: as casas de uma cidade por bloco de células, para achar a mais perto sem ordenar a cidade inteira. Só diz onde as casas
/// estão: se a casa está vazia, sem teto ou sem água, quem pergunta confere na hora. Volátil (fora do estado canônico) e refeito quando uma
/// casa nasce, some, muda de célula ou de cidade (<see cref="WorldStamps.Homes"/>).</summary>
internal sealed class HomeGrid
{
    private readonly Household[] _homes; // por bloco
    private readonly int[] _start;
    private readonly int _shift, _minX, _minY, _wide, _tall;
    private readonly List<(long Distance, Household Home)> _found = [];

    internal long Version { get; }

    /// <summary>#1017: quantas das casas têm gente agora.</summary>
    internal int Inhabited => _homes.Count(static h => !h.IsEmpty);

    internal HomeGrid(long version, List<Household> homes)
    {
        Version = version;
        _homes = new Household[homes.Count];
        if (homes.Count == 0) { _start = [0]; return; }
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
        foreach (var home in homes)
        {
            (x0, y0) = (Math.Min(x0, home.Location.X), Math.Min(y0, home.Location.Y));
            (x1, y1) = (Math.Max(x1, home.Location.X), Math.Max(y1, home.Location.Y));
        }
        // o menor bloco que não passa de um bloco por casa: a volta por blocos vazios nunca custa mais que a volta pelas casas
        while ((((long)x1 >> _shift) - (x0 >> _shift) + 1) * (((long)y1 >> _shift) - (y0 >> _shift) + 1) > Math.Max(4, homes.Count)) _shift++;
        (_minX, _minY) = (x0 >> _shift, y0 >> _shift);
        (_wide, _tall) = ((x1 >> _shift) - _minX + 1, (y1 >> _shift) - _minY + 1);
        _start = new int[_wide * _tall + 1];
        foreach (var home in homes) _start[BlockOf(home) + 1]++;
        for (int i = 1; i < _start.Length; i++) _start[i] += _start[i - 1];
        var next = _start.AsSpan(0, _start.Length - 1).ToArray();
        foreach (var home in homes) _homes[next[BlockOf(home)]++] = home;
    }

    private int BlockOf(Household home) => ((home.Location.Y >> _shift) - _minY) * _wide + (home.Location.X >> _shift) - _minX;

    /// <summary>A primeira casa, da mais perto de <paramref name="at"/> (em células, |dx|+|dy|; no empate, a de menor id) à mais longe, entre as
    /// que <paramref name="asked"/> deixa, em que <paramref name="serves"/> acha alguém. <paramref name="serves"/> é perguntado nessa ordem,
    /// como sobre a cidade ordenada inteira, e as casas além da que serviu não são vistas.</summary>
    internal T? First<T>(CellCoord at, Func<Household, bool> asked, Func<Household, T?> serves) where T : struct
    {
        if (_homes.Length == 0) return null;
        int cx = (at.X >> _shift) - _minX, cy = (at.Y >> _shift) - _minY;
        int ring = Math.Max(0, Math.Max(Math.Max(-cx, cx - _wide + 1), Math.Max(-cy, cy - _tall + 1)));
        int last = Math.Max(Math.Max(Math.Abs(cx), Math.Abs(_wide - 1 - cx)), Math.Max(Math.Abs(cy), Math.Abs(_tall - 1 - cy)));
        var found = _found;
        found.Clear();
        for (; ring <= last; ring++)
        {
            Gather(at, cx, cy, ring, asked, found);
            // fora deste anel toda casa está a mais de ring blocos: só o que está até lá já tem a ordem certa
            long sure = ring == last ? long.MaxValue : (long)ring << _shift;
            if (found.Count == 0) continue;
            found.Sort(static (a, b) => a.Distance != b.Distance ? a.Distance.CompareTo(b.Distance) : a.Home.Id.Value.CompareTo(b.Home.Id.Value));
            int seen = 0;
            for (; seen < found.Count && found[seen].Distance <= sure; seen++)
                if (serves(found[seen].Home) is { } answer) { found.Clear(); return answer; }
            found.RemoveRange(0, seen);
        }
        return null;
    }

    private void Gather(CellCoord at, int cx, int cy, int ring, Func<Household, bool> asked, List<(long, Household)> found)
    {
        int top = Math.Max(0, cy - ring), bottom = Math.Min(_tall - 1, cy + ring);
        for (int y = top; y <= bottom; y++)
        {
            bool edge = y == cy - ring || y == cy + ring; // a linha de cima e a de baixo inteiras; nas do meio, só as duas pontas
            for (int x = edge ? Math.Max(0, cx - ring) : cx - ring; x <= Math.Min(_wide - 1, cx + ring); x += edge ? 1 : Math.Max(1, 2 * ring))
            {
                if (x < 0) continue;
                for (int i = _start[y * _wide + x], end = _start[y * _wide + x + 1]; i < end; i++)
                {
                    var home = _homes[i];
                    if (asked(home)) found.Add((Math.Abs((long)home.Location.X - at.X) + Math.Abs((long)home.Location.Y - at.Y), home));
                }
            }
        }
    }
}
