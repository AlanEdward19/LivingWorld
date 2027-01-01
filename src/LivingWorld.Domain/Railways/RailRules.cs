using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Railways;

/// <summary>#1505: uma parada: o nome e a célula do chão onde se embarca e se desce. O ponto do trilho é o mais perto dela.</summary>
public sealed record RailStop(string Name, IReadOnlyList<int> At)
{
    /// <summary>Até quantos metros do meio do trilho vai a plataforma: menos onde a rua é apertada.</summary>
    public double EdgeM { get; init; } = 6.4;
}

/// <summary>#1505: uma linha de trem do cenário: o trilho (<see cref="Path"/>, em células), as paradas na ordem do trilho e como ele corre. O trem vai e volta sem parar; onde ele está sai só do relógio
/// do mundo, e quem desenha faz a mesma conta (<see cref="RailTimes"/>).</summary>
public sealed record RailLine(string Id, string Name, IReadOnlyList<IReadOnlyList<double>> Path, IReadOnlyList<RailStop> Stops)
{
    /// <summary>A velocidade de cruzeiro (m/s), quanto ganha e perde por segundo (m/s²), a altura do trilho (m), quanto fica em cada parada (s) e quantos trens há na linha.</summary>
    public double Mps { get; init; } = 80;
    public double Accel { get; init; } = 1.6;
    public double HeightM { get; init; } = 7;
    public int DwellSeconds { get; init; } = 20;
    public int Trains { get; init; } = 1;

    /// <summary>A passagem, que vai para o cofre da cidade em que se embarca.</summary>
    public int Price { get; init; } = 3;

    /// <summary>A quantas células da parada ainda se embarca.</summary>
    public int ReachCells { get; init; } = 8;

    /// <summary>A cor do trem e a da faixa, em 6 dígitos hexadecimais.</summary>
    public IReadOnlyList<string> Colors { get; init; } = ["eef2f4", "c8321e"];

    /// <summary>Onde o viaduto pisa: [metros do começo, 1 se é um pórtico por cima de uma rua]. Quem preenche é quem mostra (<see cref="RailTimes.Pillars"/>), pelas ruas do mundo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<IReadOnlyList<double>>? Pillars { get; init; }
}

/// <summary>#1505: as linhas de trem do mundo (bloco opcional <c>Railways</c>; ausente = nada muda no mundo nem no hash) e o passeio dos moradores: no dia livre, com dinheiro, vão ver um parente de
/// outra cidade ou às lojas dela, e voltam no mesmo dia.</summary>
public sealed record RailRules
{
    public bool Enabled { get; init; } = true;
    public IReadOnlyList<RailLine> Lines { get; init; } = [];

    /// <summary>Quantos passeios por ano faz quem tem curiosidade média, quantas horas fica, quanto gasta lá e até quantas células da parada é perto.</summary>
    public double TripsPerYear { get; init; } = 10;
    public int StayHours { get; init; } = 3;
    public int Spend { get; init; } = 8;
    public int WorthCells { get; init; } = 260;

    public string? Problem()
    {
        if (TripsPerYear is < 0 or > 365 || StayHours is < 1 or > 10 || Spend < 0 || WorthCells < 1) return "Railways: TripsPerYear 0–365, StayHours 1–10, Spend a partir de 0 e WorthCells a partir de 1";
        if (Lines.Count > 8) return "Railways.Lines: no máximo 8 linhas";
        foreach (var line in Lines)
        {
            string at = $"Railways.Lines '{line.Id}'";
            if (string.IsNullOrWhiteSpace(line.Id) || line.Id.AsSpan().ContainsAny("|:") || string.IsNullOrWhiteSpace(line.Name)) return "Railways.Lines: cada linha tem Id (sem | nem :) e Name";
            if (line.Path is not { Count: >= 2 and <= 400 } || line.Path.Any(p => p is not { Count: 2 })) return $"{at}.Path: de 2 a 400 pontos [x, y]";
            if (line.Stops is not { Count: >= 2 and <= 20 } || line.Stops.Any(s => string.IsNullOrWhiteSpace(s.Name) || s.At is not { Count: 2 } || s.EdgeM is < 4 or > 20)) return $"{at}.Stops: de 2 a 20 paradas com Name, At [x, y] e EdgeM 4–20";
            if (line.Mps is < 5 or > 300 || line.Accel is < 0.2 or > 10 || line.HeightM is < 0 or > 60 || line.DwellSeconds is < 5 or > 600 || line.Trains is < 1 or > 6 || line.Price < 0 || line.ReachCells is < 2 or > 40)
                return $"{at}: Mps 5–300, Accel 0,2–10, HeightM 0–60, DwellSeconds 5–600, Trains 1–6, Price a partir de 0 e ReachCells 2–40";
            if (line.Colors is not { Count: 2 } || line.Colors.Any(c => c.Length != 6 || !c.All(char.IsAsciiHexDigit))) return $"{at}.Colors: duas cores de 6 dígitos hexadecimais";
            var marks = new RailTimes(line, 1).MarksM;
            for (int i = 1; i < marks.Count; i++) if (marks[i] - marks[i - 1] < 10) return $"{at}.Stops: as paradas seguem a ordem do trilho, longe uma da outra ('{line.Stops[i].Name}')";
        }
        return Lines.GroupBy(l => l.Id).Any(g => g.Count() > 1) ? "Railways.Lines: Id repetido" : null;
    }
}

/// <summary>#1505: o horário de uma linha, só por conta. O ciclo é a ida, parada por parada, e a volta; em cada trecho o trem arranca, corre e freia.</summary>
public sealed class RailTimes
{
    private readonly RailLine _line;
    private readonly double[] _along; // a quantos metros do começo está cada ponto do trilho
    private readonly double _cellM;
    private readonly long[] _leg; // ms de cada trecho

    public RailTimes(RailLine line, double cellMeters)
    {
        (_line, _cellM) = (line, cellMeters);
        _along = new double[line.Path.Count];
        for (int i = 1; i < _along.Length; i++) _along[i] = _along[i - 1] + Long(line.Path[i - 1], line.Path[i]) * cellMeters;
        MarksM = [.. line.Stops.Select(s => Mark(s.At[0] + 0.5, s.At[1] + 0.5))];
        _leg = new long[line.Stops.Count - 1];
        for (int i = 0; i < _leg.Length; i++) _leg[i] = Math.Max(1, (long)Math.Ceiling(Seconds(MarksM[i + 1] - MarksM[i]) * 1000));
        CycleMs = 2 * (_leg.Sum() + _leg.Length * DwellMs);
    }

    /// <summary>A quantos metros do começo do trilho está cada parada.</summary>
    public IReadOnlyList<double> MarksM { get; }
    public long CycleMs { get; }
    private long DwellMs => _line.DwellSeconds * 1000L;

    private static double Long(IReadOnlyList<double> a, IReadOnlyList<double> b) => Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]));

    private double Seconds(double metres)
    {
        metres = Math.Max(0, metres);
        return metres >= _line.Mps * _line.Mps / _line.Accel ? metres / _line.Mps + _line.Mps / _line.Accel : 2 * Math.Sqrt(metres / _line.Accel);
    }

    /// <summary>Quanto já andou (m) num trecho deste tamanho, a tantos segundos da partida.</summary>
    private double Gone(double metres, double s)
    {
        double whole = Seconds(metres);
        if (s >= whole) return metres;
        double rise = Math.Min(_line.Mps / _line.Accel, whole / 2);
        if (s <= rise) return _line.Accel * s * s / 2;
        double top = _line.Accel * rise;
        return s <= whole - rise ? _line.Accel * rise * rise / 2 + top * (s - rise) : metres - _line.Accel * (whole - s) * (whole - s) / 2;
    }

    private double Mark(double x, double y)
    {
        double best = double.MaxValue, at = 0;
        for (int i = 1; i < _along.Length; i++)
        {
            var (a, b) = (_line.Path[i - 1], _line.Path[i]);
            double dx = b[0] - a[0], dy = b[1] - a[1], square = dx * dx + dy * dy;
            double k = square <= 0 ? 0 : Math.Clamp(((x - a[0]) * dx + (y - a[1]) * dy) / square, 0, 1);
            double fx = a[0] + dx * k - x, fy = a[1] + dy * k - y, far = fx * fx + fy * fy;
            if (far < best) (best, at) = (far, _along[i - 1] + Math.Sqrt(square) * k * _cellM);
        }
        return at;
    }

    /// <summary>Em que momento do ciclo o trem larga a parada <paramref name="stop"/>, indo (<paramref name="forward"/>) ou voltando.</summary>
    private long LeavesAt(int stop, bool forward)
    {
        long at = DwellMs;
        if (forward)
        {
            for (int i = 0; i < stop; i++) at += _leg[i] + DwellMs;
            return at;
        }
        at = CycleMs / 2 + DwellMs;
        for (int i = _leg.Length; i > stop; i--) at += _leg[i - 1] + DwellMs;
        return at;
    }

    /// <summary>Daqui a quantos ms sai o próximo trem de <paramref name="from"/> para o lado de <paramref name="to"/>.</summary>
    public long WaitMs(int from, int to, long nowMs)
    {
        long leaves = LeavesAt(from, to > from), best = long.MaxValue;
        for (int k = 0; k < _line.Trains; k++) best = Math.Min(best, ((leaves - Shift(k) - nowMs) % CycleMs + CycleMs) % CycleMs);
        return best;
    }

    private long Shift(int train) => CycleMs * train / _line.Trains;

    /// <summary>Quanto dura a viagem, com as paradas do meio.</summary>
    public long RideMs(int from, int to)
    {
        long ms = 0;
        for (int i = Math.Min(from, to); i < Math.Max(from, to); i++) ms += _leg[i];
        return ms + (Math.Abs(to - from) - 1) * DwellMs;
    }

    /// <summary>A quantos metros do começo do trilho está o trem nesta hora do ciclo.</summary>
    public double MetresAt(long phaseMs)
    {
        long t = (phaseMs % CycleMs + CycleMs) % CycleMs, half = CycleMs / 2;
        bool forward = t < half;
        if (!forward) t -= half;
        for (int n = 0; n < _leg.Length; n++)
        {
            int i = forward ? n : _leg.Length - 1 - n;
            double from = MarksM[forward ? i : i + 1], way = forward ? 1 : -1;
            if (t < DwellMs) return from;
            t -= DwellMs;
            if (t < _leg[i]) return from + way * Gone(MarksM[i + 1] - MarksM[i], t / 1000.0);
            t -= _leg[i];
        }
        return MarksM[forward ? _leg.Length : 0];
    }

    /// <summary>Onde vai (em células) quem saiu de <paramref name="from"/> para <paramref name="to"/> há <paramref name="goneMs"/>.</summary>
    public (double X, double Y) On(int from, int to, long goneMs) => Spot(MetresAt(LeavesAt(from, to > from) + goneMs));

    /// <summary>O ponto do trilho a tantos metros do começo, em células.</summary>
    public (double X, double Y) Spot(double metres)
    {
        int i = 1;
        while (i < _along.Length - 1 && _along[i] < metres) i++;
        double span = _along[i] - _along[i - 1], k = span <= 0 ? 0 : Math.Clamp((metres - _along[i - 1]) / span, 0, 1);
        var (a, b) = (_line.Path[i - 1], _line.Path[i]);
        return (a[0] + (b[0] - a[0]) * k, a[1] + (b[1] - a[1]) * k);
    }

    /// <summary>Os pilares: um a cada 30 m no campo; por cima de uma rua, um pórtico com as pernas nas calçadas, empurrado até sair do cruzamento.</summary>
    public IReadOnlyList<IReadOnlyList<double>> Pillars(Func<int, int, bool> road)
    {
        const double every = 30, step = 3, legs = 2.6;
        var found = new List<IReadOnlyList<double>>();
        for (double at = 4; at < _along[^1]; at += every)
            foreach (double push in (double[])[0, step, -step, 2 * step, -2 * step, 3 * step, -3 * step])
            {
                var (x, y) = Spot(at + push);
                var (fx, fy) = Spot(at + push + 1);
                double long_ = Math.Max(1e-6, Math.Sqrt((fx - x) * (fx - x) + (fy - y) * (fy - y))), nx = -(fy - y) / long_ * legs, ny = (fx - x) / long_ * legs;
                bool On(double ax, double ay) => road((int)Math.Floor(ax), (int)Math.Floor(ay));
                bool middle = On(x, y) || On(x + nx / legs, y + ny / legs) || On(x - nx / legs, y - ny / legs);
                if (middle && (On(x + nx, y + ny) || On(x - nx, y - ny))) continue;
                found.Add([at + push, middle ? 1 : 0]);
                break;
            }
        return found;
    }
}
