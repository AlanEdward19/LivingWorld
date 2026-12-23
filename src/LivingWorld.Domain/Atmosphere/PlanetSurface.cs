using LivingWorld.Domain.Tectonics;

namespace LivingWorld.Domain.Atmosphere;

/// <summary>#311: água na célula da superfície do planeta. O id é contrato da rota <c>/planet/{bodyId}/surface</c>.</summary>
public enum SurfaceWater : byte
{
    Land = 0,
    Sea = 1,
    SeaIce = 2,
}

/// <summary>#311 e #312: a superfície do planeta na grade da tectônica (a mais fina que há): altitude, água, temperatura e chuva do
/// ano e bioma. O clima vem da grade dele por interpolação; a altitude da própria célula corrige a temperatura, então a serra
/// estreita aparece fria no meio da planície.</summary>
public sealed class PlanetSurface
{
    public int Width { get; }
    public int Height { get; }
    public readonly double[] ElevationM, TemperatureC, RainMm;
    public readonly SurfaceWater[] Water;
    public readonly Biome[] Biomes;

    /// <summary>Impressão digital de tudo o que está aqui: mudou o planeta, mudou a versão.</summary>
    public ulong Version { get; }

    private PlanetSurface(int width, int height)
    {
        Width = width; Height = height;
        int n = width * height;
        ElevationM = new double[n]; TemperatureC = new double[n]; RainMm = new double[n]; Water = new SurfaceWater[n]; Biomes = new Biome[n];
    }

    private PlanetSurface(PlanetSurface s, ulong version)
    {
        Width = s.Width; Height = s.Height; ElevationM = s.ElevationM; TemperatureC = s.TemperatureC; RainMm = s.RainMm;
        Water = s.Water; Biomes = s.Biomes; Version = version;
    }

    public static PlanetSurface Of(TectonicMap map, PlanetClimate climate)
    {
        var s = new PlanetSurface(map.Width, map.Height);
        var g = climate.Geography;
        Span<double> t = stackalloc double[12], p = stackalloc double[12];
        ulong hash = 14695981039346656037UL;
        void Mix(int v) { for (int b = 0; b < 4; b++) { hash ^= (uint)(v >> (8 * b)) & 0xFF; hash *= 1099511628211UL; } }
        for (int row = 0; row < map.Height; row++)
        {
            double y = Math.Clamp((90 - map.LatitudeOf(row)) * g.Height / 180.0 - 0.5, 0, g.Height - 1);
            int r0 = Math.Min((int)y, g.Height - 1), r1 = Math.Min(r0 + 1, g.Height - 1);
            double fy = y - r0;
            for (int col = 0; col < map.Width; col++)
            {
                double x = (map.LongitudeOf(col) + 180) * g.Width / 360.0 - 0.5;
                int c0 = (int)Math.Floor(x);
                double fx = x - c0;
                c0 = (c0 + g.Width) % g.Width;
                int c1 = g.East(c0), a = r0 * g.Width + c0, b = r0 * g.Width + c1, c = r1 * g.Width + c0, d = r1 * g.Width + c1;
                int i = row * map.Width + col;
                double height = map.ElevationM(i), cooler = climate.Atmosphere.LapseRateCPerKm * Math.Max(0, height) / 1000, year = 0, rain = 0;
                for (int m = 0; m < 12; m++)
                {
                    double At(double[] f) => (f[a] * (1 - fx) + f[b] * fx) * (1 - fy) + (f[c] * (1 - fx) + f[d] * fx) * fy;
                    t[m] = At(climate.SeaLevelC[m]) - cooler;
                    p[m] = At(climate.RainMmPerDay[m]) * 365 / 12;
                    year += t[m] / 12; rain += p[m];
                }
                bool land = map.IsLand(i), ice = !land && year < PlanetClimate.FreezingSeaC;
                s.ElevationM[i] = height; s.TemperatureC[i] = year; s.RainMm[i] = rain;
                s.Water[i] = land ? SurfaceWater.Land : ice ? SurfaceWater.SeaIce : SurfaceWater.Sea;
                s.Biomes[i] = land ? BiomeClassifier.OfLand(t, p) : ice ? Biome.SeaIce : Biome.Ocean;
                Mix((int)Math.Round(height)); Mix((int)Math.Round(year * 10)); Mix((int)Math.Round(rain)); Mix((int)s.Water[i] << 8 | (int)s.Biomes[i]);
            }
        }
        return new PlanetSurface(s, hash);
    }
}
