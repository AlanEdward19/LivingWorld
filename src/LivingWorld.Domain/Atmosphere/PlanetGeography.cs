using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Shared;
using LivingWorld.Domain.Tectonics;

namespace LivingWorld.Domain.Atmosphere;

/// <summary>#311: a forma do planeta que o clima lê: terra, mar e altitude numa grade de latitude × longitude (linha 0 no norte,
/// coluna 0 em −180°), com o tamanho das células e o giro (Coriolis). Vem da tectônica (<see cref="FromTectonics"/>) ou de uma
/// lista de altitudes (a Terra dos testes).</summary>
public sealed class PlanetGeography
{
    /// <summary>Teto da grade do clima: tectônica mais fina é resumida (o clima é suave; o relevo da rota segue o fino).</summary>
    public const int MaxWidth = 180, MaxHeight = 90;

    public int Width { get; }
    public int Height { get; }
    public double RadiusM { get; }

    /// <summary>Altitude média da célula (m sobre o mar; negativa no fundo).</summary>
    public readonly double[] ElevationM;
    public readonly bool[] Land;

    // por linha: seno e cosseno da latitude, Coriolis (1/s), beta (1/m·s), largura da célula leste–oeste (m)
    internal readonly double[] Sin, Cos, Coriolis, Beta, Dx;

    /// <summary>Cosseno na borda norte de cada linha (a de baixo é a da linha seguinte): os fluxos norte–sul.</summary>
    internal readonly double[] CosEdge;
    internal double Dy { get; }

    /// <summary>Giro do planeta (rad/s), do dia sideral: dia solar com uma volta a mais por ano.</summary>
    public double Omega { get; }

    public PlanetGeography(int width, int height, double[] elevationM, PlanetRules planet)
    {
        if (elevationM.Length != width * height) throw new ArgumentException("elevationM: tamanho da grade", nameof(elevationM));
        Width = width; Height = height; ElevationM = elevationM; RadiusM = planet.RadiusKm * 1000;
        Land = new bool[elevationM.Length];
        for (int i = 0; i < Land.Length; i++) Land[i] = elevationM[i] > 0;
        Omega = 2 * Math.PI * (1 + 1 / planet.YearDays) / (planet.DayHours * 3600);
        Sin = new double[height]; Cos = new double[height]; Coriolis = new double[height]; Beta = new double[height]; Dx = new double[height];
        CosEdge = new double[height + 1];
        Dy = Math.PI * RadiusM / height;
        for (int row = 0; row < height; row++)
        {
            double turns = LatitudeOf(row) / 360.0;
            Sin[row] = DeterministicMath.SinTurns(turns);
            Cos[row] = DeterministicMath.CosTurns(turns);
            Coriolis[row] = 2 * Omega * Sin[row];
            Beta[row] = 2 * Omega * Cos[row] / RadiusM;
            Dx[row] = 2 * Math.PI * RadiusM * Cos[row] / width;
            CosEdge[row] = row == 0 ? 0 : DeterministicMath.CosTurns((90.0 - row * 180.0 / height) / 360.0);
        }
    }

    /// <summary>A geografia da tectônica; grade mais fina que o teto é resumida pela média da altitude dos blocos.</summary>
    public static PlanetGeography FromTectonics(TectonicMap map, PlanetRules planet)
    {
        int w = Math.Min(MaxWidth, map.Width), h = Math.Min(MaxHeight, map.Height);
        var elevation = new double[w * h];
        for (int row = 0; row < h; row++)
        {
            int r0 = row * map.Height / h, r1 = Math.Max(r0 + 1, (row + 1) * map.Height / h);
            for (int col = 0; col < w; col++)
            {
                int c0 = col * map.Width / w, c1 = Math.Max(c0 + 1, (col + 1) * map.Width / w);
                double sum = 0;
                for (int r = r0; r < r1; r++) for (int c = c0; c < c1; c++) sum += map.ElevationM(r * map.Width + c);
                elevation[row * w + col] = sum / ((r1 - r0) * (c1 - c0));
            }
        }
        return new PlanetGeography(w, h, elevation, planet);
    }

    public int Count => Width * Height;
    public double LatitudeOf(int row) => 90.0 - (row + 0.5) * 180.0 / Height;
    public double LongitudeOf(int col) => -180.0 + (col + 0.5) * 360.0 / Width;
    public int RowOf(double latDeg) => Math.Clamp((int)Math.Floor((90.0 - latDeg) * Height / 180.0), 0, Height - 1);
    public int ColumnOf(double lonDeg)
    {
        double u = (lonDeg + 180.0) / 360.0;
        u -= Math.Floor(u);
        return Math.Min(Width - 1, (int)Math.Floor(u * Width));
    }
    public int IndexOf(double latDeg, double lonDeg) => RowOf(latDeg) * Width + ColumnOf(lonDeg);

    /// <summary>Coluna a leste e a oeste (a longitude dá a volta).</summary>
    internal int East(int col) => col + 1 == Width ? 0 : col + 1;
    internal int West(int col) => col == 0 ? Width - 1 : col - 1;

    /// <summary>Média do campo pela área (cos da latitude).</summary>
    public double AreaMean(double[] field, Func<int, bool>? only = null)
    {
        double sum = 0, weight = 0;
        for (int i = 0; i < field.Length; i++)
        {
            if (only is not null && !only(i)) continue;
            double w = Cos[i / Width];
            sum += w * field[i]; weight += w;
        }
        return weight > 0 ? sum / weight : 0;
    }

    /// <summary>Média de cada linha.</summary>
    public double[] ZonalMean(double[] field, Func<int, bool>? only = null)
    {
        var mean = new double[Height];
        for (int row = 0; row < Height; row++)
        {
            double sum = 0; int n = 0;
            for (int i = row * Width; i < (row + 1) * Width; i++)
                if (only is null || only(i)) { sum += field[i]; n++; }
            mean[row] = n > 0 ? sum / n : double.NaN;
        }
        return mean;
    }

    /// <summary>Alisa o campo com os vizinhos (1-2-1 nas duas direções), <paramref name="passes"/> vezes.</summary>
    internal void Smooth(double[] field, int passes)
    {
        var temp = new double[field.Length];
        for (int p = 0; p < passes; p++)
        {
            for (int row = 0; row < Height; row++)
                for (int col = 0, o = row * Width; col < Width; col++)
                    temp[o + col] = 0.25 * field[o + West(col)] + 0.5 * field[o + col] + 0.25 * field[o + East(col)];
            for (int row = 0; row < Height; row++)
                for (int col = 0, o = row * Width; col < Width; col++)
                {
                    double up = row > 0 ? temp[o - Width + col] : temp[o + col], down = row < Height - 1 ? temp[o + Width + col] : temp[o + col];
                    field[o + col] = 0.25 * up + 0.5 * temp[o + col] + 0.25 * down;
                }
        }
    }
}
