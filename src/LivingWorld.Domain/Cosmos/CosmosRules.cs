using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Cosmos;

/// <summary>#688 (ADR-0067): o universo do mundo como dado, bloco <c>Cosmos</c> do cenário. Ausente = desligado: nada entra no estado, no hash
/// nem no custo. O planeta do mundo NÃO se declara aqui: raio, dia, ano, eixo e lua saem de <c>Climate.Weather.Planet</c>
/// (<see cref="Astronomy.PlanetRules"/>); aqui só entra o que ele não diz (massa, atmosfera, o corpo da lua, os vizinhos).</summary>
public sealed record CosmosRules
{
    public bool Enabled { get; init; } = true;

    /// <summary>Nome estável do universo; nulo = derivado da semente.</summary>
    public string? UniverseId { get; init; }

    /// <summary>Semente do universo; nula = a do mundo.</summary>
    public ulong? Seed { get; init; }
    public GalaxyRules Galaxy { get; init; } = new();
    public StellarRules Stars { get; init; } = new();
    public PlanetaryRules Planets { get; init; } = new();
    public HomeSystemRules Home { get; init; } = new();

    /// <summary>O que acontece no céu (eclipse, impacto, tempestade…) e a vida em outros mundos.</summary>
    public CosmosEventRules Events { get; init; } = new();
    public LifeRules Life { get; init; } = new();

    /// <summary>Outros sistemas declarados, além do de casa.</summary>
    public IReadOnlyList<DeclaredSystem> Systems { get; init; } = [];
}

/// <summary>Estrela declarada. Só a massa é obrigatória: o que faltar sai das leis de <see cref="StellarRules"/>.</summary>
public sealed record StarSpec
{
    public StarKind Kind { get; init; } = StarKind.Star;
    public double MassSolar { get; init; } = 1;
    public double? RadiusSolar { get; init; }
    public double? TempK { get; init; }
    public double AgeGyr { get; init; } = 4.6;
    public double AccretionPerYear { get; init; }
}

/// <summary>Sistema declarado: estrela, corpos e cinturões. <see cref="Bodies"/> nulo = os corpos saem da semente; vazio = nenhum.</summary>
public record DeclaredSystem
{
    /// <summary>Endereço do sistema: letra minúscula, depois letras, números ou hífen.</summary>
    public string Id { get; init; } = "";
    public string? Name { get; init; }

    /// <summary>Posição (x, y, z) em anos-luz a partir do centro da galáxia.</summary>
    public IReadOnlyList<double> PositionLy { get; init; } = [];
    public StarSpec Star { get; init; } = new();
    public IReadOnlyList<BodySpec>? Bodies { get; init; }
    public IReadOnlyList<BeltSpec> Belts { get; init; } = [];
}

/// <summary>O sistema de casa: o planeta do mundo mais os vizinhos.</summary>
public sealed record HomeSystemRules : DeclaredSystem
{
    public HomeSystemRules()
    {
        Id = "home";
        PositionLy = [26_660, 10, 55];
    }

    public WorldBodySpec World { get; init; } = new();
}

/// <summary>O que o planeta do mundo e a lua dele têm além de <c>PlanetRules</c>. Padrão da lua: a Lua (média J2000, Chapront et al. 2002).</summary>
public sealed record WorldBodySpec
{
    /// <summary>Endereço local do planeta do mundo no sistema de casa (<c>home_world</c>).</summary>
    public string Id { get; init; } = "world";
    public string? Name { get; init; }

    /// <summary>Massa (kg); nula = a de um corpo rochoso com o raio do planeta.</summary>
    public double? MassKg { get; init; }

    /// <summary>Atmosfera; nula = a da Terra na pressão declarada (<see cref="PressureKPa"/>).</summary>
    public Atmosphere? Atmosphere { get; init; }
    public double PressureKPa { get; init; } = 101.325;
    public double SurfaceTempK { get; init; } = 288.15;
    public RingSystem? Rings { get; init; }

    public string? MoonName { get; init; }
    public double MoonMassKg { get; init; } = 7.342e22;
    public double MoonRadiusKm { get; init; } = 1737.4;
    public double MoonEccentricity { get; init; } = 0.0549;
    public double MoonInclinationDeg { get; init; } = 5.145;

    /// <summary>Nodo e argumento do perigeu no dia 0 do mundo; a longitude sai da fase em <c>PlanetRules.Moon</c>.</summary>
    public double MoonNodeDeg { get; init; }
    public double MoonPeriapsisDeg { get; init; }

    /// <summary>Precessão (dias): o nodo da Lua recua uma volta em 18,6 anos, o perigeu avança uma em 8,85. 0 = parado.</summary>
    public double MoonNodePeriodDays { get; init; } = -6793.48;
    public double MoonApsisPeriodDays { get; init; } = 3232.605;
    public Atmosphere? MoonAtmosphere { get; init; }
}

/// <summary>Corpo declarado. O período sai do semieixo e das massas (terceira lei), nunca se declara.</summary>
public sealed record BodySpec
{
    public string Id { get; init; } = "";
    public string? Name { get; init; }
    public BodyKind Kind { get; init; } = BodyKind.Rocky;

    /// <summary>Corpo em volta do qual gira (declarado antes na lista, ou o planeta do mundo); nulo = a estrela.</summary>
    public string? Parent { get; init; }
    public double SemiMajorAxisKm { get; init; }
    public double Eccentricity { get; init; }
    public double InclinationDeg { get; init; }
    public double NodeDeg { get; init; }
    public double PeriapsisDeg { get; init; }

    /// <summary>Anomalia média no dia 0 do mundo.</summary>
    public double MeanAnomalyDeg { get; init; }
    public double MassKg { get; init; }
    public double RadiusKm { get; init; }

    /// <summary>Rotação sideral (horas; negativa = retrógrada); 0 = presa à órbita.</summary>
    public double RotationHours { get; init; }
    public double AxialTiltDeg { get; init; }
    public double AxisAzimuthDeg { get; init; }
    public Atmosphere? Atmosphere { get; init; }
    public RingSystem? Rings { get; init; }

    /// <summary>Cometa: magnitude absoluta total (a 1 UA da estrela e do observador). Quanto menor, mais brilhante.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? AbsoluteMagnitude { get; init; }

    /// <summary>Civilização que vive aqui, como agregado (espécie, população, nível de <see cref="LifeRules.Stages"/>); nula = nenhuma.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Civilization? Civilization { get; init; }
}

public sealed record BeltSpec
{
    public string Id { get; init; } = "";
    public string Kind { get; init; } = "asteroid";
    public double InnerKm { get; init; }
    public double OuterKm { get; init; }
    public double InclinationDeg { get; init; } = 10;
    public int Count { get; init; } = 2000;
}
