using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Atmosphere;

/// <summary>#311: a temperatura do planeta pelo balanço de energia em duas dimensões com estação (North, Cahalan e Coakley 1981;
/// North, Mengel e Short 1983): sol absorvido − onda longa (A + B·T) + transporte de calor, com o mar guardando ~20 vezes mais calor
/// que a terra (daí o clima marítimo e o continental) e devolvendo ao ar o que a corrente trouxe (#312). Implícito por direções
/// alternadas na forma de correção: o equilíbrio é exato, sem iterar por passo.</summary>
internal sealed class EnergyBalance
{
    /// <summary>Passos por ano da estação e anos que ela corre sobre a média anual já em equilíbrio.</summary>
    private const int StepsPerYear = 24, Years = 2;
    private const double SeaWaterHeat = 4.1e6; // J/m³/°C

    private readonly PlanetGeography _g;
    private readonly AtmosphereRules _r;
    private readonly PlanetRules _planet;
    private readonly double _yearSeconds, _longwaveA;

    /// <summary>Transporte de calor no centro e na borda norte de cada linha (W/m²/°C): forte nos trópicos, fraco no polo.</summary>
    private readonly double[] _transport, _transportEdge;
    private readonly double[] _capacity, _airFromWest, _airFromEast;
    private readonly double[]? _fromSea;

    /// <param name="fromSea">Calor que o mar dá ao ar (W/m²; negativo onde a água é fria): a corrente e a ressurgência.</param>
    /// <param name="zonalWind">Vento médio de cada linha (m/s, para leste).</param>
    public EnergyBalance(PlanetGeography g, PlanetRules planet, AtmosphereRules r, double mixedLayerM, double[]? fromSea, double[]? zonalWind)
    {
        _g = g; _r = r; _planet = planet; _fromSea = fromSea;
        _yearSeconds = planet.YearDays * planet.DayHours * 3600;
        _longwaveA = r.LongwaveAtZeroCWm2 - 5.35 * DeterministicMath.Log(r.Co2Ppm / 280.0);
        // o ar leva o calor: transporte proporcional à massa da coluna (pressão ÷ gravidade), relativo à Terra; num raio maior o
        // mesmo gradiente por grau é menor por km
        double earth = 6.371e6;
        double transport = r.HeatTransportWm2PerC * (r.SurfacePressureHPa / 1013.25) * (9.81 / r.GravityMs2) * (earth * earth / (g.RadiusM * g.RadiusM));
        _transport = new double[g.Height]; _transportEdge = new double[g.Height + 1];
        for (int row = 0; row < g.Height; row++)
        {
            _transport[row] = transport * Shape(r, g.Cos[row]);
            _transportEdge[row] = transport * Shape(r, g.CosEdge[row]) * g.CosEdge[row];
        }
        _capacity = new double[g.Count];
        _airFromWest = new double[g.Height];
        _airFromEast = new double[g.Height];
        double air = r.SurfacePressureHPa * 100 / r.GravityMs2 * 1004 * r.HeatAdvectionShare; // J/m²/°C que andam com o vento
        for (int row = 0; row < g.Height && zonalWind is not null; row++)
        {
            double wind = zonalWind[row] * Math.Min(1, g.Cos[row] / 0.35) / g.Dx[row];
            _airFromWest[row] = air * Math.Max(0, wind);
            _airFromEast[row] = air * Math.Max(0, -wind);
        }
        for (int i = 0; i < g.Count; i++) _capacity[i] = g.Land[i] ? r.LandHeatCapacityMj * 1e6 : SeaWaterHeat * mixedLayerM;
    }

    /// <summary>O transporte perde <see cref="AtmosphereRules.HeatTransportPolarDrop"/> do equador ao polo (North, Mengel e Short 1983).</summary>
    private static double Shape(AtmosphereRules r, double cos) => 1 - r.HeatTransportPolarDrop * (1 - cos * cos);

    /// <summary>Sol médio do dia no topo do ar (W/m²) na latitude da linha, na fração do ano (0 = 1º de janeiro).</summary>
    public static double Insolation(PlanetRules planet, double solarConstant, double latDeg, double yearFraction)
    {
        const int days = 360;
        double day = yearFraction * days;
        double decl = PlanetAstronomy.DeclinationTurns(planet, day, days), lat = Math.Clamp(latDeg, -89.9, 89.9) / 360.0;
        double hours = PlanetAstronomy.DaylightHours(planet, latDeg, day, days);
        double halfDay = Math.PI * hours / 24.0;
        double sinH = DeterministicMath.SinTurns(hours / 48.0);
        double q = halfDay * DeterministicMath.SinTurns(lat) * DeterministicMath.SinTurns(decl)
            + DeterministicMath.CosTurns(lat) * DeterministicMath.CosTurns(decl) * sinH;
        double distance = 1;
        if (planet.Eccentricity > 0)
        {
            double e = planet.Eccentricity, mean = (yearFraction * planet.YearDays - planet.PerihelionDay) / planet.YearDays;
            double anomaly = mean + (2 * e * DeterministicMath.SinTurns(mean) + 1.25 * e * e * DeterministicMath.SinTurns(2 * mean)) / (2 * Math.PI);
            distance = (1 + e * DeterministicMath.CosTurns(anomaly)) / (1 - e * e);
        }
        return solarConstant / Math.PI * distance * distance * Math.Max(0, q);
    }

    /// <summary>Média anual em equilíbrio (°C ao nível do mar).</summary>
    public double[] Annual(double[]? start = null)
    {
        int n = _g.Count;
        var mean = new double[_g.Height];
        for (int s = 0; s < StepsPerYear; s++)
            for (int row = 0; row < _g.Height; row++)
                mean[row] += Insolation(_planet, _r.SolarConstantWm2, _g.LatitudeOf(row), (s + 0.5) / StepsPerYear) / StepsPerYear;
        var t = new double[n];
        if (start is not null) Array.Copy(start, t, n);
        else for (int i = 0; i < n; i++) t[i] = 28 - 45 * _g.Sin[i / _g.Width] * _g.Sin[i / _g.Width];
        double[] pseudo = [2.0, 0.5, 0.1, 0.02, 0.004]; // passos (°C·m²/W) que cobrem do planeta à célula
        var step = new double[n];
        for (int cycle = 0; cycle < (start is null ? 10 : 6); cycle++)
        {
            var absorbed = Absorbed(mean, t);
            foreach (double dt in pseudo)
            {
                Array.Fill(step, dt);
                Advance(t, absorbed, step);
            }
        }
        return t;
    }

    /// <summary>Temperatura de cada um dos 12 meses (°C ao nível do mar; o mês é um doze avos do ano, valor no meio dele).</summary>
    public double[][] Monthly(double[] annual)
    {
        int n = _g.Count;
        var t = (double[])annual.Clone();
        var step = new double[n];
        double dt = _yearSeconds / StepsPerYear;
        for (int i = 0; i < n; i++) step[i] = dt / _capacity[i];
        var months = new double[12][];
        for (int m = 0; m < 12; m++) months[m] = new double[n];
        var absorbed = new double[StepsPerYear][];
        var sun = new double[_g.Height];
        for (int s = 0; s < StepsPerYear; s++)
        {
            for (int row = 0; row < _g.Height; row++)
                sun[row] = Insolation(_planet, _r.SolarConstantWm2, _g.LatitudeOf(row), (s + 1.0) / StepsPerYear);
            absorbed[s] = Absorbed(sun, annual);
        }
        var sum = new double[n];
        for (int year = 0; year < Years; year++)
        {
            Array.Clear(sum);
            for (int s = 0; s < StepsPerYear; s++)
            {
                Advance(t, absorbed[s], step);
                for (int i = 0; i < n; i++) sum[i] += t[i];
                // o passo s termina em (s + 1)/24 do ano; o meio do mês m é (2m + 1)/24
                if (s % 2 == 0) Array.Copy(t, months[s / 2], n);
            }
            // o mar leva anos para esquecer o ponto de partida: a média do ano volta para o equilíbrio, que já se conhece
            for (int i = 0; i < n; i++)
            {
                double off = annual[i] - sum[i] / StepsPerYear;
                t[i] += off;
                if (year == Years - 1) for (int m = 0; m < 12; m++) months[m][i] += off;
            }
        }
        return months;
    }

    /// <summary>Sol absorvido menos A, mais o que vem do mar (W/m²): a absorção cai para o polo e onde o ano é de gelo.</summary>
    private double[] Absorbed(double[] sunByRow, double[] annual)
    {
        var q = new double[_g.Count];
        for (int row = 0; row < _g.Height; row++)
        {
            double x = _g.Sin[row], open = _r.Coalbedo + _r.CoalbedoPoleward * (3 * x * x - 1) / 2;
            for (int i = row * _g.Width; i < (row + 1) * _g.Width; i++)
            {
                double surface = annual[i] - _r.LapseRateCPerKm * Math.Max(0, _g.ElevationM[i]) / 1000;
                double ice = Ramp((-6 - surface) / 8); // de −6 a −14 °C de média anual o chão passa a gelo permanente (North: −10)
                q[i] = sunByRow[row] * (open + (Math.Min(open, _r.IceCoalbedo) - open) * ice) - _longwaveA + (_fromSea?[i] ?? 0);
            }
        }
        return q;
    }

    private static double Ramp(double t) => t <= 0 ? 0 : t >= 1 ? 1 : t * t * (3 - 2 * t);

    // operadores e áreas de trabalho das direções alternadas
    private double[]? _residual, _lower, _diag, _upper, _rhs, _x, _corner;

    /// <summary>Um passo: resíduo R do balanço com a T atual, e a correção (1 − s·Lx)(1 − s·Ly)·Δ = s·R, s = passo ÷ capacidade.</summary>
    private void Advance(double[] t, double[] absorbed, double[] step)
    {
        int w = _g.Width, h = _g.Height, n = _g.Count, longest = Math.Max(w, h);
        _residual ??= new double[n];
        _lower ??= new double[longest]; _diag ??= new double[longest]; _upper ??= new double[longest];
        _rhs ??= new double[longest]; _x ??= new double[longest]; _corner ??= new double[longest];
        double b = _r.LongwavePerCWm2, dTheta = Math.PI / h, dLambda = 2 * Math.PI / w;
        double perTheta = 1 / (dTheta * dTheta);
        for (int row = 0; row < h; row++)
        {
            double kx = _transport[row] / (_g.Cos[row] * _g.Cos[row] * dLambda * dLambda);
            double north = perTheta * _transportEdge[row] / _g.Cos[row], south = perTheta * _transportEdge[row + 1] / _g.Cos[row];
            double ce = _airFromEast[row], cw = _airFromWest[row];
            for (int col = 0, o = row * w; col < w; col++)
            {
                int i = o + col, e = o + _g.East(col), we = o + _g.West(col);
                double r = absorbed[i] - b * t[i] + (kx + ce) * (t[e] - t[i]) + (kx + cw) * (t[we] - t[i]);
                if (row > 0) r += north * (t[i - w] - t[i]);
                if (row < h - 1) r += south * (t[i + w] - t[i]);
                _residual[i] = r;
            }
        }
        // leste–oeste: tridiagonal cíclica por linha
        for (int row = 0; row < h; row++)
        {
            double kx = _transport[row] / (_g.Cos[row] * _g.Cos[row] * dLambda * dLambda), ce = _airFromEast[row], cw = _airFromWest[row];
            for (int col = 0, o = row * w; col < w; col++)
            {
                int i = o + col;
                double s = step[i];
                _lower[col] = -s * (kx + cw);
                _upper[col] = -s * (kx + ce);
                _diag[col] = 1 + s * (b / 2 + 2 * kx + ce + cw);
                _rhs[col] = s * _residual[i];
            }
            SolveCyclic(w);
            Array.Copy(_x, 0, _residual, row * w, w);
        }
        // norte–sul: tridiagonal por coluna
        for (int col = 0; col < w; col++)
        {
            for (int row = 0; row < h; row++)
            {
                int i = row * w + col;
                double s = step[i];
                double north = perTheta * _transportEdge[row] / _g.Cos[row], south = perTheta * _transportEdge[row + 1] / _g.Cos[row];
                _lower[row] = -s * north;
                _upper[row] = -s * south;
                _diag[row] = 1 + s * (b / 2 + north + south);
                _rhs[row] = _residual[i];
            }
            Solve(h, _rhs, _x);
            for (int row = 0; row < h; row++) t[row * w + col] += _x[row];
        }
    }

    /// <summary>Thomas: (_lower, _diag, _upper)·x = rhs.</summary>
    private void Solve(int n, double[] rhs, double[] x)
    {
        var c = _corner!;
        double[] a = _lower!, d = _diag!, u = _upper!;
        double beta = d[0];
        x[0] = rhs[0] / beta;
        for (int k = 1; k < n; k++)
        {
            c[k] = u[k - 1] / beta;
            beta = d[k] - a[k] * c[k];
            x[k] = (rhs[k] - a[k] * x[k - 1]) / beta;
        }
        for (int k = n - 2; k >= 0; k--) x[k] -= c[k + 1] * x[k + 1];
    }

    private double[]? _z, _border;

    /// <summary>Tridiagonal cíclica (a longitude dá a volta) por Sherman–Morrison.</summary>
    private void SolveCyclic(int n)
    {
        double[] a = _lower!, d = _diag!, u = _upper!, x = _x!;
        _z ??= new double[n]; _border ??= new double[n];
        double alpha = u[n - 1], beta = a[0], gamma = -d[0], d0 = d[0], dn = d[n - 1];
        d[0] = d0 - gamma;
        d[n - 1] = dn - alpha * beta / gamma;
        Solve(n, _rhs!, x);
        Array.Clear(_border);
        _border[0] = gamma; _border[n - 1] = alpha;
        Solve(n, _border, _z);
        double factor = (x[0] + beta * x[n - 1] / gamma) / (1 + _z[0] + beta * _z[n - 1] / gamma);
        for (int k = 0; k < n; k++) x[k] -= factor * _z[k];
    }
}
