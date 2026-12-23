using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Atmosphere;

/// <summary>#311 e #312: o lugar da cidade no planeta, guardado com as regras do tempo (<c>WeatherRules.Site</c>) quando a climatologia
/// vem da física. <see cref="CycloneShare"/>: por mês, parte dos dias com um ciclone por perto (a chuva dos dias com e sem ele tem de
/// somar a do mês). <see cref="FisheryFactor"/>: peixe da água da cidade em relação à costa comum; 1 longe do mar.</summary>
public sealed record PlanetSite
{
    public double LatitudeDeg { get; init; }
    public double LongitudeDeg { get; init; }
    public double ElevationM { get; init; }
    public bool Coastal { get; init; }
    public double SpringTideRangeM { get; init; }
    public double FisheryFactor { get; init; } = 1;
    public IReadOnlyList<double> CycloneShare { get; init; } = [];

    /// <summary>A média de temperatura veio da física, que já tem a inclinação do eixo: o tempo da cidade não escala a estação de novo.</summary>
    public bool SeasonsFromPlanet { get; init; }
}

/// <summary>#311: a climatologia que o gerador do tempo da cidade lê, tirada do planeta para um lugar: 12 meses a partir do começo do
/// ano do calendário. A média vem da circulação; o que ela não resolve (dias de chuva, variação do dia, rosa dos ventos) sai de
/// relações simples com o que ela resolve, conferidas em Oxford, Cairo, Mumbai e Singapura (<c>docs/domain/planet-atmosphere.md</c>).</summary>
public sealed record SiteClimatology(double[] MeanTempC, double[] DiurnalRangeC, double[] WetDaysPerMonth, double[] RainMmPerMonth,
    double[] AnomalySdC, double[] WindMs, double[] WindRoseFrom, double[] WindAdvectionC, double[] WarmWindFromDeg)
{
    /// <param name="calendar">O gerador lê a chuva e os dias de chuva do mês como 1/<c>MonthsPerYear</c> de 365 dias, e sorteia um dia do
    /// mundo por vez: as duas contas saem do calendário, senão o ano de poucos meses choveria uma fração do que o planeta chove.</param>
    public static SiteClimatology Of(PlanetClimate climate, double latDeg, double lonDeg, double elevationM, WorldCalendar calendar)
    {
        double monthDays = 365.0 / calendar.MonthsPerYear, dayShare = calendar.HoursPerDay / 24.0;
        var g = climate.Geography;
        double[] New() => new double[12];
        double[] mean = New(), range = New(), wet = New(), rain = New(), sd = New(), wind = New(), advection = New(), warm = New(), rose = new double[8];
        int cell = g.IndexOf(latDeg, lonDeg), row = cell / g.Width, col = cell % g.Width;
        int north = Math.Max(0, row - 2) * g.Width + col, south = Math.Min(g.Height - 1, row + 2) * g.Width + col;
        int east = row * g.Width + g.East(g.East(col)), west = row * g.Width + g.West(g.West(col));
        Span<double> sector = stackalloc double[8];
        for (int m = 0; m < 12; m++)
        {
            var t = climate.SeaLevelC[m];
            mean[m] = Interpolated(g, t, latDeg, lonDeg) - climate.Atmosphere.LapseRateCPerKm * Math.Max(0, elevationM) / 1000;
            double storminess = climate.Storminess[m][cell], humidity = climate.Humidity[m][cell];

            // chuva: quanto chove num dia de chuva cresce com a água que cabe no ar; o resto é número de dias
            double daily = Math.Max(0, climate.RainMmPerDay[m][cell]) * dayShare;
            double perWetDay = 1.5 + 0.1 * MoistureTransport.SaturatedColumnMm(mean[m]), x = daily / perWetDay;
            rain[m] = daily * monthDays;
            wet[m] = monthDays * Math.Min(0.95, x / (1 + 0.9 * x));

            // amplitude do dia: o sol do mês, menos o que a umidade e a nuvem seguram
            double sun = EnergyBalance.Insolation(climate.Planet, climate.Atmosphere.SolarConstantWm2, latDeg, (m + 0.5) / 12);
            range[m] = 3 + 0.018 * sun * Math.Clamp(1.25 - humidity, 0.2, 1.25);

            // vento: a média e a variação dos sistemas de pressão que passam
            double u = climate.U[m][cell], v = climate.V[m][cell], gusts = 2.5 + 3 * storminess;
            wind[m] = Math.Sqrt(u * u + v * v + gusts * gusts);
            double speed = Math.Sqrt(u * u + v * v), from = StormTracks.Heading(-u, -v), steadiness = speed / gusts;
            double total = 0;
            for (int k = 0; k < 8; k++)
                total += sector[k] = DeterministicMath.Exp(1.2 * steadiness * DeterministicMath.CosTurns((k * 45 - from) / 360));
            for (int k = 0; k < 8; k++) rose[k] += 100.0 / 12 * sector[k] / total;

            // advecção: o ar chega com a temperatura de ~300 km a montante, na direção em que esquenta mais
            double gx = (t[east] - t[west]) / (4 * g.Dx[row]), gy = (t[north] - t[south]) / (4 * g.Dy), gradient = Math.Sqrt(gx * gx + gy * gy);
            sd[m] = 0.9 + 2.2 * storminess + 1.0e5 * gradient;
            advection[m] = Math.Min(0.75 * sd[m], gradient * 3.0e5);
            warm[m] = StormTracks.Heading(gx, gy);
        }
        return new SiteClimatology(mean, range, wet, rain, sd, wind, rose, advection, Unwrapped(warm));
    }

    /// <summary>Os meses na ordem que <c>WeatherRules.Interpolate</c> espera: no hemisfério sul ele adianta seis meses a lista, então ela
    /// entra girada.</summary>
    public static double[] CalendarOrder(double[] months, double latitudeDeg) =>
        latitudeDeg >= 0 ? months : [.. Enumerable.Range(0, 12).Select(m => months[(m + 6) % 12])];

    /// <summary>Direções vizinhas sem salto de 360°: o gerador interpola entre os meses.</summary>
    private static double[] Unwrapped(double[] degrees)
    {
        for (int m = 1; m < 12; m++) degrees[m] = degrees[m - 1] + Storm.Wrap(degrees[m] - degrees[m - 1]);
        return degrees;
    }

    private static double Interpolated(PlanetGeography g, double[] f, double lat, double lon)
    {
        double y = Math.Clamp((90 - lat) * g.Height / 180.0 - 0.5, 0, g.Height - 1), x = (Storm.Wrap(lon) + 180) * g.Width / 360.0 - 0.5;
        int r0 = (int)y, r1 = Math.Min(r0 + 1, g.Height - 1), c0 = (int)Math.Floor(x);
        double fy = y - r0, fx = x - c0;
        c0 = (c0 + g.Width) % g.Width;
        int c1 = g.East(c0);
        return (f[r0 * g.Width + c0] * (1 - fx) + f[r0 * g.Width + c1] * fx) * (1 - fy) + (f[r1 * g.Width + c0] * (1 - fx) + f[r1 * g.Width + c1] * fx) * fy;
    }

    /// <summary>O lugar com o mar dele: se a célula de terra encosta no mar, a maré, a ressurgência e o peixe são os da melhor água
    /// vizinha.</summary>
    public static PlanetSite SiteOf(PlanetClimate climate, double latDeg, double lonDeg, double elevationM, IReadOnlyList<double> cycloneShare)
    {
        var g = climate.Geography;
        int cell = g.IndexOf(latDeg, lonDeg), row = cell / g.Width, col = cell % g.Width;
        bool coastal = false;
        double tide = 0, fish = 1;
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (row + dy < 0 || row + dy >= g.Height) continue;
                int i = (row + dy) * g.Width + (col + dx + g.Width) % g.Width;
                if (g.Land[i]) continue;
                coastal = true;
                if (climate.Ocean is null) continue;
                tide = Math.Max(tide, climate.SpringTideRangeM(i));
                fish = Math.Max(fish, climate.FisheryFactor(i));
            }
        return new PlanetSite
        {
            LatitudeDeg = latDeg,
            LongitudeDeg = lonDeg,
            ElevationM = elevationM,
            Coastal = coastal,
            SpringTideRangeM = tide,
            FisheryFactor = fish,
            CycloneShare = cycloneShare,
            SeasonsFromPlanet = true,
        };
    }
}
