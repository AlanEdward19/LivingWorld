using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Ocean;

namespace LivingWorld.Domain.Atmosphere;

/// <summary>#311 e #312 (ADR-0071): a climatologia do planeta, por célula e por mês (doze avos do ano, 0 = o começo do ano do
/// calendário). Imutável e recomputável da geografia e das regras, por isso fora do snapshot. O tempo do dia e as tempestades
/// (<see cref="PlanetWeather"/>) e o clima da cidade (<see cref="SiteClimatology"/>) saem daqui.</summary>
public sealed class PlanetClimate
{
    public PlanetGeography Geography { get; }
    public PlanetRules Planet { get; }
    public AtmosphereRules Atmosphere { get; }
    public OceanRules? Ocean { get; }

    /// <summary>Largura da célula de Hadley (graus): a latitude dos desertos.</summary>
    public double HadleyEdgeDeg { get; }

    // [mês][célula]
    internal readonly double[][] SeaLevelC, SurfaceC, RainMmPerDay, Humidity, U, V, PressureHPa, Storminess;
    private readonly double[] _annualC, _annualRainMm;
    private readonly Biome[] _biome;
    private readonly double[] _currentU, _currentV, _upwelling;

    private PlanetClimate(PlanetGeography g, PlanetRules planet, AtmosphereRules atmosphere, OceanRules? ocean, double[][] seaLevel,
        double[][] surface, double[][] rain, double[][] humidity, double[][] u, double[][] v, double[][] pressure, double[][] storminess,
        double[] currentU, double[] currentV, double[] upwelling)
    {
        Geography = g; Planet = planet; Atmosphere = atmosphere; Ocean = ocean;
        HadleyEdgeDeg = Circulation.HadleyEdgeDeg(g, atmosphere);
        SeaLevelC = seaLevel; SurfaceC = surface; RainMmPerDay = rain; Humidity = humidity; U = u; V = v; PressureHPa = pressure; Storminess = storminess;
        _currentU = currentU; _currentV = currentV; _upwelling = upwelling;
        int n = g.Count;
        _annualC = new double[n]; _annualRainMm = new double[n]; _biome = new Biome[n];
        Span<double> t = stackalloc double[12], p = stackalloc double[12];
        for (int i = 0; i < n; i++)
        {
            for (int m = 0; m < 12; m++)
            {
                t[m] = surface[m][i];
                p[m] = rain[m][i] * 365 / 12; // limiares de Köppen são do ano de 365 dias
                _annualC[i] += t[m] / 12;
                _annualRainMm[i] += p[m];
            }
            _biome[i] = g.Land[i] ? BiomeClassifier.OfLand(t, p) : _annualC[i] < FreezingSeaC ? Biome.SeaIce : Biome.Ocean;
        }
    }

    /// <summary>A água do mar gela a −1,8 °C.</summary>
    public const double FreezingSeaC = -1.8;

    /// <summary>Temperatura do chão (no mar, da água) no mês, com a altitude (°C).</summary>
    public double TemperatureC(int cell, int month) => SurfaceC[month][cell];
    public double AnnualTemperatureC(int cell) => _annualC[cell];

    /// <summary>Chuva (mm/dia) no mês e do ano de 365 dias (mm).</summary>
    public double RainMmPerDayAt(int cell, int month) => RainMmPerDay[month][cell];
    public double AnnualRainMm(int cell) => _annualRainMm[cell];
    public (double East, double North) WindMs(int cell, int month) => (U[month][cell], V[month][cell]);
    public double HumidityAt(int cell, int month) => Humidity[month][cell];
    public double PressureAt(int cell, int month) => PressureHPa[month][cell];
    public Biome BiomeAt(int cell) => _biome[cell];

    /// <summary>Corrente do mar (m/s, leste e norte); zero em terra e sem <see cref="OceanRules"/>.</summary>
    public (double East, double North) CurrentMs(int cell) => (_currentU[cell], _currentV[cell]);

    /// <summary>Ressurgência na costa (m² por segundo por metro de costa; Peru e Canárias ~1). Zero longe da costa.</summary>
    public double UpwellingM2PerS(int cell) => _upwelling[cell];

    /// <summary>Maré de sizígia (m, da baixa-mar à preamar) na célula de mar; zero em terra e sem <see cref="OceanRules"/>.</summary>
    public double SpringTideRangeM(int cell) => Ocean is { } sea ? CoastalSea.SpringTideRangeM(Geography, Planet, sea, Atmosphere.GravityMs2, cell) : 0;

    /// <summary>Peixe que a água da célula sustenta, em relação à costa comum (1); a maré que conta é a média da lunação.</summary>
    public double FisheryFactor(int cell) => Ocean is { } sea && !Geography.Land[cell]
        ? CoastalSea.FisheryFactor(sea, _upwelling[cell], 0.75 * SpringTideRangeM(cell)) : 1;

    /// <summary>Blocos <c>Atmosphere</c> e <c>Ocean</c> do planeta: nulo = válidos (ou ausentes), senão o campo e o limite.</summary>
    public static string? Validate(PlanetRules planet)
    {
        if (planet.Atmosphere is { } air)
        {
            if (planet.Tectonics is null) return "Atmosphere: precisa de Tectonics (terra e mar)";
            if (AtmosphereRules.Validate(air) is { } error) return $"Atmosphere.{error}";
        }
        if (planet.Ocean is { } sea)
        {
            if (planet.Atmosphere is null) return "Ocean: precisa de Atmosphere (o vento move o mar)";
            if (OceanRules.Validate(sea) is { } error) return $"Ocean.{error}";
        }
        return null;
    }

    public static PlanetClimate Generate(PlanetGeography g, PlanetRules planet, AtmosphereRules r, OceanRules? ocean)
    {
        int n = g.Count;
        double mixed = ocean?.MixedLayerM ?? OceanRules.Earth.MixedLayerM;
        // primeira passagem, sem vento nem corrente: dá o vento do ano; a segunda leva o calor com eles
        var annual = new EnergyBalance(g, planet, r, mixed, null, null).Annual();
        double[] cu = new double[n], cv = new double[n], upwelling = new double[n];
        double[]? anomaly = null, fromSea = null;
        var yearWind = Circulation.Of(g, r, annual);
        if (ocean is not null)
        {
            double density = r.SurfacePressureHPa * 100 * r.MolarMassGPerMol / 1000 / (8.314 * 288);
            var currents = OceanCirculation.Of(g, ocean, density, yearWind.U, yearWind.V);
            (cu, cv, upwelling) = (currents.U, currents.V, currents.UpwellingM2PerS);
            anomaly = SeaSurface.Anomaly(g, ocean, currents, annual);
            fromSea = new double[n];
            for (int i = 0; i < n; i++) if (!g.Land[i]) fromSea[i] = ocean.AirSeaExchangeWm2PerC * anomaly[i];
        }
        var balance = new EnergyBalance(g, planet, r, mixed, fromSea, g.ZonalMean(yearWind.U));
        annual = balance.Annual(annual);
        var seaLevel = balance.Monthly(annual);
        for (int m = 0; m < 12; m++)
            for (int i = 0; i < n; i++) if (g.Land[i]) seaLevel[m][i] = annual[i] + r.LandSeasonGain * (seaLevel[m][i] - annual[i]);
        // o ar em cima da água tem a temperatura dela: a anomalia entra inteira no mar e, pelo ar marítimo, na costa
        for (int m = 0; m < 12 && anomaly is not null; m++)
            for (int i = 0; i < n; i++) seaLevel[m][i] += anomaly[i];

        double[][] New() => new double[12][];
        double[][] surface = New(), rain = New(), humidity = New(), u = New(), v = New(), pressure = New(), storminess = New();
        var column = new double[n];
        for (int m = 0; m < 12; m++)
        {
            var wind = Circulation.Of(g, r, seaLevel[m]);
            (u[m], v[m], pressure[m]) = (wind.U, wind.V, wind.PressureHPa);
            surface[m] = new double[n];
            for (int i = 0; i < n; i++) surface[m][i] = seaLevel[m][i] - r.LapseRateCPerKm * Math.Max(0, g.ElevationM[i]) / 1000;
            storminess[m] = StorminessOf(g, seaLevel[m]);
        }
        // a água da coluna passa de um mês ao outro; o último mês prepara o primeiro
        MoistureTransport.Month(g, r, seaLevel[11], surface[11], u[11], v[11], storminess[11], column, MoistureTransport.FirstSweeps);
        for (int m = 0; m < 12; m++)
            (rain[m], humidity[m]) = MoistureTransport.Month(g, r, seaLevel[m], surface[m], u[m], v[m], storminess[m], column,
                MoistureTransport.NextSweeps);
        return new PlanetClimate(g, planet, r, ocean, seaLevel, surface, rain, humidity, u, v, pressure, storminess, cu, cv, upwelling);
    }

    /// <summary>Força dos ciclones das latitudes médias (0–1): o contraste norte–sul da temperatura (média da volta e do lugar) e o
    /// giro, que juntos fazem a onda baroclínica (Eady): zero no equador, cheia a partir de ~10 °C por 1.000 km.</summary>
    private static double[] StorminessOf(PlanetGeography g, double[] t)
    {
        var gradient = new double[g.Count];
        for (int row = 1; row < g.Height - 1; row++)
        {
            double spin = Math.Min(1, Math.Abs(g.Coriolis[row]) / 1.0e-4);
            for (int i = row * g.Width; i < (row + 1) * g.Width; i++)
                gradient[i] = spin * Math.Abs(t[i - g.Width] - t[i + g.Width]) / (2 * g.Dy) * 1e6;
        }
        g.Smooth(gradient, 8);
        for (int i = 0; i < gradient.Length; i++)
        {
            double x = Math.Clamp((gradient[i] - 2.5) / 6.5, 0, 1);
            gradient[i] = x * x * (3 - 2 * x);
        }
        return gradient;
    }

    /// <summary>Interpola os meses na fração do ano (o valor do mês m vale no meio dele).</summary>
    internal static double AtYear(double[][] months, int cell, double yearFraction)
    {
        double x = yearFraction * 12 - 0.5, lo = Math.Floor(x), t = x - lo;
        int a = (((int)lo % 12) + 12) % 12, b = (a + 1) % 12;
        return months[a][cell] + (months[b][cell] - months[a][cell]) * t;
    }

    /// <summary>Hash FNV-1a da climatologia (a versão da rota e o teste de determinismo).</summary>
    public ulong ContentHash()
    {
        ulong h = 14695981039346656037UL;
        void Mix(double d)
        {
            ulong x = (ulong)BitConverter.DoubleToInt64Bits(d);
            for (int b = 0; b < 8; b++) { h ^= (x >> (8 * b)) & 0xFF; h *= 1099511628211UL; }
        }
        foreach (double e in Geography.ElevationM) Mix(e);
        for (int m = 0; m < 12; m += 3)
            for (int i = 0; i < Geography.Count; i++) { Mix(SurfaceC[m][i]); Mix(RainMmPerDay[m][i]); Mix(U[m][i]); }
        return h;
    }
}
