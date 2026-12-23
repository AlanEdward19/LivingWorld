namespace LivingWorld.Domain.Cosmos;

/// <summary>Trecho de uma lei de potência por massa: vale até <see cref="UpToMass"/> (massas solares).</summary>
public sealed record MassPower(double UpToMass, double Factor, double Exponent);

/// <summary>Classe espectral: vale da temperatura <see cref="MinTempK"/> para cima (a primeira da lista que servir).</summary>
public sealed record SpectralClass(string Name, double MinTempK);

/// <summary>O que sobra de uma estrela que nasceu com até <see cref="UpToMass"/>: massa final = Factor·M + Offset.</summary>
public sealed record StellarRemnant(double UpToMass, StarKind Kind, double Factor, double Offset);

public enum StarKind { Star, WhiteDwarf, Neutron, BlackHole }

/// <summary>#688 (ADR-0067): as estrelas como dado. Padrão com a fonte de cada número em <c>docs/domain/cosmos-physics.md</c>: função de massa
/// inicial de Kroupa (2001), massa–luminosidade e massa–raio da sequência principal, massa final das anãs brancas de Kalirai et al. (2008).</summary>
public sealed record StellarRules
{
    public double MinMass { get; init; } = 0.08;

    /// <summary>Função de massa inicial: dN/dM ∝ M^(−Exponent) em cada trecho (o fator sai da continuidade, o declarado é ignorado).</summary>
    public IReadOnlyList<MassPower> InitialMass { get; init; } = [new(0.5, 1, 1.3), new(120, 1, 2.3)];
    public IReadOnlyList<MassPower> Luminosity { get; init; } = [new(0.43, 0.23, 2.3), new(2, 1, 4), new(55, 1.4, 3.5), new(120, 32_000, 1)];
    public IReadOnlyList<MassPower> Radius { get; init; } = [new(1, 1, 0.8), new(120, 1, 0.57)];
    public IReadOnlyList<SpectralClass> Classes { get; init; } =
        [new("O", 30_000), new("B", 10_000), new("A", 7_500), new("F", 6_000), new("G", 5_200), new("K", 3_700), new("M", 0)];

    /// <summary>Vida na sequência principal de uma estrela de 1 massa solar (bilhões de anos); as outras: × M ÷ L.</summary>
    public double SunLifetimeGyr { get; init; } = 10;

    /// <summary>Idade da estrela mais velha (bilhões de anos): formação constante de lá para cá.</summary>
    public double OldestGyr { get; init; } = 10;

    /// <summary>Fase de gigante: fração da vida, aumento de luminosidade (sorteado no logaritmo e amortecido pela massa) e temperatura.</summary>
    public double GiantLifetimeShare { get; init; } = 0.1;
    public double GiantMinBrightening { get; init; } = 30;
    public double GiantMaxBrightening { get; init; } = 1000;
    public double GiantMassDamping { get; init; } = 1.2;
    public double GiantMinTempK { get; init; } = 3300;
    public double GiantMaxTempK { get; init; } = 5000;

    public IReadOnlyList<StellarRemnant> Remnants { get; init; } =
        [new(8, StarKind.WhiteDwarf, 0.109, 0.394), new(20, StarKind.Neutron, 0, 1.4), new(120, StarKind.BlackHole, 0.3, 0)];

    /// <summary>Anã branca: raio (solares) de uma de 1 massa solar, × M^(−1/3); temperatura com 1 bilhão de anos, × t^(−expoente).</summary>
    public double WhiteDwarfRadius { get; init; } = 0.0106;
    public double WhiteDwarfTempK { get; init; } = 8500;
    public double WhiteDwarfCooling { get; init; } = 0.33;
    public double NeutronRadiusKm { get; init; } = 12;
    public double NeutronTempK { get; init; } = 600_000;

    /// <summary>Chance de um buraco negro estelar ter disco de acreção (companheira que cede gás), taxa de acreção em massas solares
    /// por ano (sorteada no logaritmo) e a borda de fora, em raios do horizonte.</summary>
    public double DiskChance { get; init; } = 0.05;
    public double MinAccretionPerYear { get; init; } = 1e-11;
    public double MaxAccretionPerYear { get; init; } = 1e-8;
    public double DiskOuterHorizons { get; init; } = 1000;
}

/// <summary>#688: a forma da galáxia. Densidade = disco exponencial (raio e altura) + bojo, com braços em espiral logarítmica, ancorada na
/// densidade medida na vizinhança do Sol. Unidades: anos-luz. Fontes: Bland-Hawthorn &amp; Gerhard (2016), RECONS.</summary>
public sealed record GalaxyRules
{
    public string Kind { get; init; } = "barredSpiral";
    public double RadiusLy { get; init; } = 52_000;
    public double DiskScaleLy { get; init; } = 8_500;
    public double DiskHeightLy { get; init; } = 980;

    /// <summary>Estrelas por ano-luz cúbico no plano, à distância <see cref="ReferenceRadiusLy"/> do centro.</summary>
    public double StarsPerCubicLy { get; init; } = 0.004;
    public double ReferenceRadiusLy { get; init; } = 26_700;
    public double BulgeRadiusLy { get; init; } = 2_000;
    public double BulgeStarsPerCubicLy { get; init; } = 0.4;
    public int Arms { get; init; } = 4;
    public double ArmPitchDeg { get; init; } = 12.8;

    /// <summary>Quanto o braço adensa e o vão esvazia (0 = sem braço).</summary>
    public double ArmContrast { get; init; } = 0.4;

    /// <summary>Lado do setor cúbico (anos-luz) e o teto de estrelas geradas num setor.</summary>
    public double SectorLy { get; init; } = 20;
    public int MaxStarsPerSector { get; init; } = 4000;

    /// <summary>Buraco negro do centro (massas solares; Sgr A*: GRAVITY 2019). 0 = sem.</summary>
    public double CentralBlackHoleSolarMasses { get; init; } = 4.15e6;

    /// <summary>Teto de setores à volta do pedido (raio) e de estrelas por resposta da rota.</summary>
    public int MaxQueryRadius { get; init; } = 3;
    public int MaxStarsPerQuery { get; init; } = 20_000;
}
