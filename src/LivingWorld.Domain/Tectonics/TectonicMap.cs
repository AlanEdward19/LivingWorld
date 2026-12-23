using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Tectonics;

/// <summary>#310: tipo do limite de placa que passa pela célula (o de maior velocidade relativa entre os vizinhos).</summary>
public enum PlateBoundary : byte
{
    None = 0,
    Convergent = 1,
    Divergent = 2,
    Transform = 3,
}

/// <summary>#310: a forma do relevo em escala de continente, pela causa tectônica.</summary>
public enum Landform : byte
{
    OceanBasin = 0,
    MidOceanRidge = 1,
    Trench = 2,
    ContinentalShelf = 3,
    Lowland = 4,
    MountainBelt = 5,
    VolcanicArc = 6,
    Rift = 7,
    Hotspot = 8,
}

/// <summary>#310: rocha do substrato da região (a #308 tira daí o subsolo e o minério).</summary>
public enum RockType : byte
{
    Igneous = 0,
    Sedimentary = 1,
    Metamorphic = 2,
}

/// <summary>#310: uma placa gerada: centro (vetor unitário), eixo de rotação ω (cm/ano por raio: v = ω × p), se carrega
/// continente e área (km²).</summary>
public sealed record TectonicPlate(int Id, double CenterX, double CenterY, double CenterZ,
    double OmegaX, double OmegaY, double OmegaZ, bool Continental, double AreaKm2);

/// <summary>#310 (ADR-0064): o mapa global da tectônica numa grade de latitude × longitude (índice = linha × largura + coluna;
/// linha 0 no norte, coluna 0 em −180°). Imutável; recomputável de <see cref="TectonicsRules"/> + semente, por isso fora do
/// snapshot. Nível do mar = 0 m (a #312 move o nível do mar).</summary>
public sealed class TectonicMap
{
    public int Width { get; }
    public int Height { get; }
    public double RadiusKm { get; }
    public IReadOnlyList<TectonicPlate> Plates { get; }

    /// <summary>Pontos quentes (vetor unitário do centro da pluma).</summary>
    public IReadOnlyList<(double X, double Y, double Z)> Hotspots { get; }
    private readonly int[] _plate;
    private readonly bool[] _continental;
    private readonly double[] _elevationM;
    private readonly PlateBoundary[] _boundary;
    private readonly double[] _boundaryRate;
    private readonly Landform[] _landform;
    private readonly RockType[] _rock;
    private readonly double[] _rockAgeMyr;
    private readonly bool[] _volcanic;
    private readonly double[] _seismicity;

    internal TectonicMap(int width, int height, double radiusKm, IReadOnlyList<TectonicPlate> plates,
        IReadOnlyList<(double X, double Y, double Z)> hotspots, int[] plate,
        bool[] continental, double[] elevationM, PlateBoundary[] boundary, double[] boundaryRate, Landform[] landform,
        RockType[] rock, double[] rockAgeMyr, bool[] volcanic, double[] seismicity)
    {
        Width = width; Height = height; RadiusKm = radiusKm; Plates = plates; Hotspots = hotspots;
        _plate = plate; _continental = continental; _elevationM = elevationM; _boundary = boundary; _boundaryRate = boundaryRate;
        _landform = landform; _rock = rock; _rockAgeMyr = rockAgeMyr; _volcanic = volcanic; _seismicity = seismicity;
    }

    public int CellCount => Width * Height;

    /// <summary>#312: o mesmo planeta com o mar em <paramref name="seaLevelM"/>: toda altitude passa a contar dali, então a costa
    /// avança ou recua. Zero devolve o próprio mapa.</summary>
    public TectonicMap WithSeaLevel(double seaLevelM)
    {
        if (seaLevelM == 0) return this;
        var elevation = new double[_elevationM.Length];
        for (int i = 0; i < elevation.Length; i++) elevation[i] = _elevationM[i] - seaLevelM;
        return new TectonicMap(Width, Height, RadiusKm, Plates, Hotspots, _plate, _continental, elevation, _boundary, _boundaryRate,
            _landform, _rock, _rockAgeMyr, _volcanic, _seismicity);
    }
    public int PlateOf(int i) => _plate[i];
    public bool IsContinental(int i) => _continental[i];
    public double ElevationM(int i) => _elevationM[i];
    public bool IsLand(int i) => _elevationM[i] > 0;
    public PlateBoundary BoundaryAt(int i) => _boundary[i];

    /// <summary>Velocidade relativa no limite (cm/ano); 0 longe de limite.</summary>
    public double BoundaryRateCmPerYear(int i) => _boundaryRate[i];
    public Landform LandformAt(int i) => _landform[i];
    public RockType RockAt(int i) => _rock[i];
    public double RockAgeMyr(int i) => _rockAgeMyr[i];

    /// <summary>Onde pode haver vulcão: arco de subducção, rifte, dorsal, ponto quente. Em nenhum outro lugar.</summary>
    public bool IsVolcanic(int i) => _volcanic[i];

    /// <summary>Atividade sísmica 0–1 (velocidade do limite × proximidade). Zero longe de limite de placa.</summary>
    public double Seismicity(int i) => _seismicity[i];

    /// <summary>Latitude do centro da linha (graus).</summary>
    public double LatitudeOf(int row) => 90.0 - (row + 0.5) * 180.0 / Height;

    /// <summary>Longitude do centro da coluna (graus).</summary>
    public double LongitudeOf(int col) => -180.0 + (col + 0.5) * 360.0 / Width;

    /// <summary>Linha da latitude (graus, limitada aos polos).</summary>
    /// <summary>Vetor unitário do centro da célula (para medir distâncias sobre a esfera).</summary>
    public (double X, double Y, double Z) UnitVector(int i)
    {
        double latTurns = LatitudeOf(i / Width) / 360.0, lonTurns = LongitudeOf(i % Width) / 360.0;
        double cosLat = DeterministicMath.CosTurns(latTurns);
        return (cosLat * DeterministicMath.CosTurns(lonTurns), cosLat * DeterministicMath.SinTurns(lonTurns),
            DeterministicMath.SinTurns(latTurns));
    }

    public int RowOf(double latDeg) => Math.Clamp((int)Math.Floor((90.0 - latDeg) * Height / 180.0), 0, Height - 1);

    /// <summary>Coluna da longitude (graus, dá a volta).</summary>
    public int ColumnOf(double lonDeg)
    {
        double u = (lonDeg + 180.0) / 360.0;
        u -= Math.Floor(u);
        return Math.Min(Width - 1, (int)Math.Floor(u * Width));
    }

    public int IndexOf(double latDeg, double lonDeg) => RowOf(latDeg) * Width + ColumnOf(lonDeg);

    /// <summary>Fração da área do planeta acima do mar (cada célula pesa pela área: cos da latitude).</summary>
    public double LandFraction()
    {
        double land = 0, all = 0;
        for (int row = 0; row < Height; row++)
        {
            double w = SphereGrid.RowAreaWeight(row, Height);
            for (int col = 0; col < Width; col++)
            {
                all += w;
                if (IsLand(row * Width + col)) land += w;
            }
        }
        return land / all;
    }

    /// <summary>Hash FNV-1a de tudo o que o mapa guarda (snapshot de determinismo).</summary>
    public ulong ContentHash()
    {
        ulong h = 14695981039346656037UL;
        void Mix(ulong v) { for (int b = 0; b < 8; b++) { h ^= (v >> (8 * b)) & 0xFF; h *= 1099511628211UL; } }
        for (int i = 0; i < CellCount; i++)
        {
            Mix((ulong)_plate[i]);
            Mix((ulong)BitConverter.DoubleToInt64Bits(_elevationM[i]));
            Mix((ulong)BitConverter.DoubleToInt64Bits(_rockAgeMyr[i]));
            Mix((ulong)BitConverter.DoubleToInt64Bits(_seismicity[i]));
            Mix(((ulong)_boundary[i] << 24) | ((ulong)_landform[i] << 16) | ((ulong)_rock[i] << 8)
                | (_volcanic[i] ? 2UL : 0UL) | (_continental[i] ? 1UL : 0UL));
        }
        return h;
    }
}
