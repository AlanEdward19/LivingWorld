using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Atmosphere;

/// <summary>#311: o tempo do planeta numa hora qualquer, em grade grossa: o vento e a nuvem da estação, mais as tempestades daquele
/// momento e a variação de dia para dia. Função pura do planeta, da semente e da hora: perguntar não muda nada e a ordem das
/// perguntas não importa.</summary>
public sealed class PlanetWeather
{
    /// <summary>Grade da rota: 5° × 5°, a escala da tempestade.</summary>
    public const int GridWidth = 72, GridHeight = 36;
    private const long NoiseKey = 0x5702_0312;
    private const double WaveDays = 3;

    private readonly StormTracks? _tracks;
    private readonly StormRules? _rules;
    private readonly WorldRng _noise;
    private readonly double _hoursPerDay, _daysPerYear;

    public PlanetClimate Climate { get; }

    /// <summary>A regra das tempestades em vigor; nulo = sem tempestades.</summary>
    public StormRules? Storms => _rules;

    /// <param name="hoursPerDay">Horas do dia e dias do ano do calendário do mundo: a estação daqui é a mesma da cidade.</param>
    /// <param name="storms">Outra regra de tempestade para o mesmo clima; sem ela, a da atmosfera.</param>
    public PlanetWeather(PlanetClimate climate, ulong seed, double hoursPerDay, double daysPerYear, StormRules? storms = null)
    {
        Climate = climate; _hoursPerDay = hoursPerDay; _daysPerYear = daysPerYear;
        _noise = new WorldRng(seed).Derive(NoiseKey);
        _rules = storms ?? climate.Atmosphere.Storms;
        if (_rules is { } rules) _tracks = new StormTracks(climate, rules, seed, hoursPerDay, daysPerYear);
    }

    /// <summary>Fração do ano (0–1) da hora do mundo.</summary>
    public double YearFraction(double hour)
    {
        double year = hour / _hoursPerDay / _daysPerYear;
        return year - Math.Floor(year);
    }

    /// <summary>Tempestades vivas na hora, com o ponto do caminho: furacão, tempestade tropical, depressão e ciclone, cada tipo da mais
    /// forte para a mais fraca (o cliente desenha as primeiras).</summary>
    public IReadOnlyList<(Storm Storm, StormFix Fix)> StormsAt(double hour)
    {
        if (_tracks is null) return [];
        var alive = new List<(Storm Storm, StormFix Fix)>();
        foreach (var storm in _tracks.Between(hour, hour))
            if (storm.At(hour) is { } fix) alive.Add((storm, fix));
        alive.Sort((a, b) =>
        {
            int kind = b.Storm.KindAt(b.Fix.WindMs, _rules!).CompareTo(a.Storm.KindAt(a.Fix.WindMs, _rules!)); // o enum cresce com o perigo
            int wind = kind != 0 ? kind : b.Fix.WindMs.CompareTo(a.Fix.WindMs);
            return wind != 0 ? wind : a.Storm.Id.CompareTo(b.Storm.Id);
        });
        return alive;
    }

    /// <summary>Tempestades vivas em algum momento do intervalo.</summary>
    public IReadOnlyList<Storm> StormsBetween(double fromHour, double toHour) => _tracks?.Between(fromHour, toHour) ?? [];

    /// <summary>Nascimentos esperados por dia no mês: furacões e afins, ciclones das latitudes médias.</summary>
    public (double Tropical, double Cyclone) ExpectedBirthsPerDay(int month) => _tracks?.ExpectedPerDay(month) ?? (0, 0);

    /// <summary>Vento (m/s, leste e norte) e cobertura de nuvem (0–1) de cada célula da grade grossa.</summary>
    public (double[] WindEast, double[] WindNorth, double[] Cloud) GridAt(double hour)
    {
        int n = GridWidth * GridHeight;
        double[] east = new double[n], north = new double[n], cloud = new double[n];
        var g = Climate.Geography;
        double season = YearFraction(hour), day = hour / _hoursPerDay, radiusKm = g.RadiusM / 1000;
        var storms = StormsAt(hour);
        for (int row = 0; row < GridHeight; row++)
        {
            double lat = 90 - (row + 0.5) * 180.0 / GridHeight;
            for (int col = 0; col < GridWidth; col++)
            {
                double lon = -180 + (col + 0.5) * 360.0 / GridWidth;
                int i = row * GridWidth + col, cell = g.IndexOf(lat, lon);
                double u = PlanetClimate.AtYear(Climate.U, cell, season), v = PlanetClimate.AtYear(Climate.V, cell, season);
                double humid = PlanetClimate.AtYear(Climate.Humidity, cell, season), stormy = PlanetClimate.AtYear(Climate.Storminess, cell, season);
                // ondas de alguns dias que andam com o vento do lugar (células da grade por dia)
                double wave = Noise(col, row, day / WaveDays, u * _hoursPerDay * 3.6 / (radiusKm * 2 * Math.PI) * GridWidth * WaveDays);
                double c = Math.Clamp((humid - 0.25) / 0.6, 0, 1) + (0.35 + 0.25 * stormy) * wave;
                double gust = 1 + 0.35 * wave;
                u *= gust; v *= gust;
                foreach (var (storm, fix) in storms)
                {
                    double reach = fix.RadiusKm * 2, dLat = (lat - fix.LatDeg) * Math.PI / 180 * radiusKm;
                    if (Math.Abs(dLat) > reach) continue;
                    double km = Storm.DistanceKm(fix.LatDeg, fix.LonDeg, lat, lon, radiusKm);
                    if (km > reach) continue;
                    double x = 1 - km / reach, strength = x * x * (3 - 2 * x);
                    double dLon = Storm.Wrap(lon - fix.LonDeg) * Math.PI / 180 * radiusKm * DeterministicMath.CosTurns(lat / 360);
                    // gira em volta da baixa: anti-horário no norte, horário no sul; no centro da célula o vento médio é parte do máximo
                    double spin = fix.LatDeg >= 0 ? 1 : -1, at = Math.Max(km, 1), speed = fix.WindMs * (storm.Tropical ? 0.5 : 0.7) * strength * Math.Min(1, km / (0.15 * reach));
                    u -= spin * speed * dLat / at;
                    v += spin * speed * dLon / at;
                    c += (storm.Tropical ? 1.2 : 0.9) * strength;
                }
                east[i] = u; north[i] = v; cloud[i] = Math.Clamp(c, 0, 1);
            }
        }
        return (east, north, cloud);
    }

    /// <summary>Ruído suave (−1 a 1) em coluna, linha e tempo: valores sorteados nos nós, interpolados; a coluna dá a volta. Cada nó do
    /// tempo é carregado pelo vento só enquanto pesa, então lugares vizinhos com ventos diferentes não se rasgam.</summary>
    private double Noise(double col, double row, double time, double drift)
    {
        const int step = 3, around = GridWidth / step; // nó a cada 15°
        double y = row / step, fy = Math.Floor(y), ty = Smooth(y - fy), ft = Math.Floor(time), sum = 0;
        for (int c = 0; c <= 1; c++)
        {
            double tt = Smooth(time - ft), x = (col - drift * (time - ft - c)) / step, fx = Math.Floor(x), tx = Smooth(x - fx);
            for (int a = 0; a <= 1; a++)
                for (int b = 0; b <= 1; b++)
                {
                    long cx = (((long)fx + a) % around + around) % around;
                    ulong s = _noise.DeriveState((((long)ft + c) * 64 + (long)fy + b) * 64 + cx);
                    sum += (2 * WorldRng.NextDouble(ref s) - 1) * (a == 0 ? 1 - tx : tx) * (b == 0 ? 1 - ty : ty) * (c == 0 ? 1 - tt : tt);
                }
        }
        return sum;
    }

    private static double Smooth(double t) => t * t * (3 - 2 * t);
}
