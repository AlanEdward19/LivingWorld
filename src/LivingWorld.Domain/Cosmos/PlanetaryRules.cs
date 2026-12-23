using System.Text.Json.Serialization;
namespace LivingWorld.Domain.Cosmos;

public enum BodyKind { Rocky, Dwarf, GasGiant, IceGiant, Moon, Asteroid, Comet }

/// <summary>Camada da atmosfera: da altura <see cref="FromKm"/> até <see cref="ToKm"/>, com a temperatura média dela.</summary>
public sealed record AtmosphereLayer(string Id, double FromKm, double ToKm, double TempK);

public sealed record GasShare(string Gas, double Share);

/// <summary>Atmosfera de um corpo. Pressão em kPa na superfície (gigante: no nível de 1 bar). <see cref="Colors"/>: zênite, horizonte e
/// crepúsculo (<c>#rrggbb</c>), para o espalhamento do cliente.</summary>
public sealed record Atmosphere(
    double PressureKPa, double SurfaceTempK, double ScaleHeightKm, IReadOnlyList<GasShare> Composition, IReadOnlyList<string> Colors,
    IReadOnlyList<AtmosphereLayer> Layers);

/// <summary>Tipo de atmosfera que a geração pode dar a um corpo, por classe e temperatura de equilíbrio.</summary>
public sealed record AtmosphereType
{
    public required string Id { get; init; }
    public required IReadOnlyList<BodyKind> Kinds { get; init; }
    public double MinTempK { get; init; }
    public double MaxTempK { get; init; } = 1e6;
    public double Weight { get; init; } = 1;
    public double MinPressureKPa { get; init; }
    public double MaxPressureKPa { get; init; }

    /// <summary>Massa molar média (g/mol): decide a altura de escala e se a gravidade segura o gás.</summary>
    public required double MolarMassG { get; init; }

    /// <summary>Aquecimento estufa (K) a 100 kPa; cresce com a raiz cúbica da pressão.</summary>
    public double GreenhouseK { get; init; }
    public required IReadOnlyList<GasShare> Composition { get; init; }
    public required IReadOnlyList<string> Colors { get; init; }
}

/// <summary>Altura de uma camada em alturas de escala, e a temperatura dela em relação à da superfície.</summary>
public sealed record LayerProfile(string Id, double UpToScaleHeights, double TempRatio);

/// <summary>Anéis: raios em km a partir do centro do corpo.</summary>
public sealed record RingSystem(double InnerKm, double OuterKm, double Opacity, string Color, uint Seed);

/// <summary>Cinturão: faixa, contagem e semente; o cliente semeia as pedras, a rota nunca as lista.</summary>
public sealed record AsteroidBelt(string Id, string Kind, double InnerKm, double OuterKm, double InclinationDeg, int Count, uint Seed);

/// <summary>Uma faixa de sorteio do dado.</summary>
public readonly record struct Span(double Min, double Max);

/// <summary>#688: o ajuste fino de <see cref="PlanetaryRules"/>: rotação, eixo, luas, anéis, cinturões e cometas.</summary>
public sealed record PlanetaryDetail
{
    internal static readonly PlanetaryDetail Default = new();

    public Span GasRadiusSpread { get; init; } = new(0.85, 1.15);
    public Span IceRadiusSpread { get; init; } = new(0.9, 1.1);

    /// <summary>O anão tem a órbita mais solta: tantas vezes a excentricidade e a inclinação dos outros.</summary>
    public double DwarfOrbitLooseness { get; init; } = 2;

    /// <summary>Rotação (horas); o rochoso mais perto que <see cref="TidalLockAu"/> × massa da estrela tem um lado só virado para ela.</summary>
    public Span SpinHours { get; init; } = new(8, 60);
    public double TidalLockAu { get; init; } = 0.25;

    /// <summary>Inclinação do eixo (graus), e a dos poucos que uma colisão tombou.</summary>
    public Span TiltDeg { get; init; } = new(0, 35);
    public double ToppledChance { get; init; } = 0.1;
    public Span ToppledTiltDeg { get; init; } = new(45, 178);
    public double RockyMoonMassRatioMax { get; init; } = 0.02;

    /// <summary>Primeira lua (raios do planeta), a razão entre luas vizinhas e a maior excentricidade.</summary>
    public Span FirstMoonRadii { get; init; } = new(4, 9);
    public Span MoonSpacing { get; init; } = new(1.45, 2.1);
    public double MoonMaxEccentricity { get; init; } = 0.03;

    /// <summary>Borda de dentro e de fora do anel (raios do planeta; o limite de Roche fica perto de 2,4), opacidade e cor.</summary>
    public Span RingInnerRadii { get; init; } = new(1.2, 1.5);
    public Span RingOuterRadii { get; init; } = new(1.8, 2.4);
    public Span RingOpacity { get; init; } = new(0.1, 0.9);
    public string GasRingColor { get; init; } = "#d8c7a3";
    public string IceRingColor { get; init; } = "#9aa7b0";

    /// <summary>O cinturão de asteroides vai de tantas vezes a órbita de dentro a tantas vezes a do gigante; o de gelo, em vezes a última órbita.</summary>
    public Span AsteroidBeltShare { get; init; } = new(1.1, 0.65);
    public Span IceBeltShare { get; init; } = new(1.2, 2);
    public Span BeltInclinationDeg { get; init; } = new(3, 15);

    /// <summary>Cometas: teto por sistema, periélio e semieixo (UA × √massa da estrela), raio, densidade, inclinação, rotação e a magnitude
    /// absoluta de um núcleo de 1 km (o de Halley, 5,5 km, dá ~5,3).</summary>
    public int MaxComets { get; init; } = 12;
    public Span CometPeriapsisAu { get; init; } = new(0.2, 3);
    public Span CometAxisAu { get; init; } = new(3, 60);
    public Span CometRadiusKm { get; init; } = new(0.5, 12);
    public double CometDensity { get; init; } = 600;
    public double CometMaxInclinationDeg { get; init; } = 175;
    public Span CometSpinHours { get; init; } = new(5, 60);
    public double CometAbsoluteMagnitude { get; init; } = 9;
}

/// <summary>#688 (ADR-0067): como nasce um sistema em volta de uma estrela. Números e fontes em <c>docs/domain/cosmos-physics.md</c>.</summary>
public sealed record PlanetaryRules
{
    /// <summary>Nulo = o padrão, e fora do JSON: o mundo salvo antes de o bloco existir reabre com o mesmo hash.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PlanetaryDetail? Detail { get; init; }

    internal PlanetaryDetail Fine => Detail ?? PlanetaryDetail.Default;

    /// <summary>Planetas por estrela (média de Poisson) e o teto.</summary>
    public double MeanPlanets { get; init; } = 5;
    public int MaxPlanets { get; init; } = 12;

    /// <summary>Primeira órbita (UA, × √massa da estrela) e a razão entre órbitas vizinhas.</summary>
    public double FirstOrbitMinAu { get; init; } = 0.05;
    public double FirstOrbitMaxAu { get; init; } = 0.5;
    public double SpacingMin { get; init; } = 1.35;
    public double SpacingMax { get; init; } = 2.1;

    /// <summary>Linha do gelo (UA) e zona habitável (UA), × √luminosidade.</summary>
    public double SnowLineAu { get; init; } = 2.7;
    public double HabitableInnerAu { get; init; } = 0.95;
    public double HabitableOuterAu { get; init; } = 1.67;

    /// <summary>Além da linha do gelo: chance de gigante gasoso, de gigante de gelo e de anão (o resto é rochoso); aquém, a de gasoso.</summary>
    public double GasGiantChance { get; init; } = 0.35;
    public double IceGiantChance { get; init; } = 0.35;
    public double DwarfChance { get; init; } = 0.15;
    public double HotGiantChance { get; init; } = 0.01;

    /// <summary>Massa (Terras) por tipo, sorteada no logaritmo.</summary>
    public double RockyMinEarths { get; init; } = 0.05;
    public double RockyMaxEarths { get; init; } = 8;
    public double GasMinEarths { get; init; } = 50;
    public double GasMaxEarths { get; init; } = 2000;
    public double IceMinEarths { get; init; } = 10;
    public double IceMaxEarths { get; init; } = 25;
    public double DwarfMinEarths { get; init; } = 1e-4;
    public double DwarfMaxEarths { get; init; } = 3e-3;

    /// <summary>Raio (Terras) = M^expoente até a massa de Netuno; o gigante gasoso fica perto do raio de Júpiter.</summary>
    public double RockyRadiusExponent { get; init; } = 0.27;
    public double GasRadiusEarths { get; init; } = 11;
    public double IceRadiusEarths { get; init; } = 3.9;

    /// <summary>Densidade (kg/m³) dos corpos pequenos de gelo e rocha (anões, luas).</summary>
    public double IcyDensity { get; init; } = 1900;

    public double MaxEccentricity { get; init; } = 0.15;
    public double MaxInclinationDeg { get; init; } = 4;
    public double Albedo { get; init; } = 0.3;

    /// <summary>Luas maiores: média do rochoso e do gigante, teto, e massa em relação ao planeta.</summary>
    public double RockyMeanMoons { get; init; } = 0.4;
    public double GiantMeanMoons { get; init; } = 5;
    public int MaxMoons { get; init; } = 10;
    public double MoonMassRatioMin { get; init; } = 1e-7;
    public double MoonMassRatioMax { get; init; } = 2e-4;

    /// <summary>Lua mais longe que esta fração do raio de Hill escapa.</summary>
    public double HillShare { get; init; } = 0.4;
    public double RingChance { get; init; } = 0.5;
    public double BeltChance { get; init; } = 0.6;
    public int BeltMaxCount { get; init; } = 4000;
    public double MeanComets { get; init; } = 3;

    /// <summary>A gravidade segura um gás se a velocidade de escape é esta vez a velocidade térmica dele.</summary>
    public double RetentionFactor { get; init; } = 9;

    /// <summary>Perfil das camadas em alturas de escala; o padrão reproduz a atmosfera padrão da Terra (12, 50, 85, 600 e 10.000 km).</summary>
    public IReadOnlyList<LayerProfile> Layers { get; init; } =
        [new("troposphere", 1.43, 0.87), new("stratosphere", 5.93, 0.85), new("mesosphere", 10.1, 0.76), new("thermosphere", 71.2, 3.0), new("exosphere", 1187, 3.5)];

    public IReadOnlyList<AtmosphereType> Atmospheres { get; init; } = DefaultAtmospheres;

    private static readonly IReadOnlyList<BodyKind> Solid = [BodyKind.Rocky, BodyKind.Moon];
    private static readonly IReadOnlyList<BodyKind> Giants = [BodyKind.GasGiant, BodyKind.IceGiant];

    private static IReadOnlyList<AtmosphereType> DefaultAtmospheres { get; } =
    [
        new() { Id = "temperate", Kinds = Solid, MinTempK = 230, MaxTempK = 320, MolarMassG = 28.97, MinPressureKPa = 40, MaxPressureKPa = 250, GreenhouseK = 33,
            Composition = [new("N2", 0.78), new("O2", 0.21), new("Ar", 0.01)], Colors = ["#3a6fd8", "#a9c9f5", "#f2a36b"] },
        new() { Id = "thin-dust", Kinds = Solid, MinTempK = 120, MaxTempK = 320, Weight = 2, MolarMassG = 43.3, MinPressureKPa = 0.3, MaxPressureKPa = 5, GreenhouseK = 10,
            Composition = [new("CO2", 0.95), new("N2", 0.03), new("Ar", 0.02)], Colors = ["#c98f62", "#e3b98c", "#7fa6c9"] },
        new() { Id = "runaway", Kinds = Solid, MinTempK = 260, MaxTempK = 700, Weight = 2, MolarMassG = 43.4, MinPressureKPa = 1000, MaxPressureKPa = 15_000, GreenhouseK = 110,
            Composition = [new("CO2", 0.965), new("N2", 0.035)], Colors = ["#e0b45c", "#f3dc9a", "#c77b3a"] },
        new() { Id = "haze", Kinds = Solid, MinTempK = 60, MaxTempK = 130, Weight = 2, MolarMassG = 27.9, MinPressureKPa = 20, MaxPressureKPa = 200, GreenhouseK = 10,
            Composition = [new("N2", 0.95), new("CH4", 0.05)], Colors = ["#c98a2e", "#e8b860", "#8a5a24"] },
        new() { Id = "hydrogen-warm", Kinds = Giants, MinTempK = 90, MolarMassG = 2.3, MinPressureKPa = 100, MaxPressureKPa = 100,
            Composition = [new("H2", 0.9), new("He", 0.1)], Colors = ["#c9a77d", "#e8d5b5", "#a3674a"] },
        new() { Id = "hydrogen-cold", Kinds = Giants, MaxTempK = 90, MolarMassG = 2.6, MinPressureKPa = 100, MaxPressureKPa = 100,
            Composition = [new("H2", 0.8), new("He", 0.18), new("CH4", 0.02)], Colors = ["#5f9fd6", "#a6dbe6", "#35589e"] },
    ];
}
