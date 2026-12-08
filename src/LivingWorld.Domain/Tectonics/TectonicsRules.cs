namespace LivingWorld.Domain.Tectonics;

/// <summary>#310 (ADR-0064): a tectônica do planeta como dado do cenário (<c>Climate.Weather.Planet.Tectonics</c>). Placas
/// sorteadas pela semente do mapa (ou declaradas em <see cref="Plates"/>), crosta continental × oceânica, e o relevo em escala
/// de continente que <see cref="PlanetTectonics.Generate"/> deriva delas numa grade de latitude × longitude. Os padrões são a
/// Terra (ordens de grandeza publicadas; ver <c>docs/domain/planet-tectonics.md</c>). Unidades: km, m, cm/ano, milhões de anos
/// (Ma). Nada daqui entra no tick: o mapa global é recomputável da semente e destas regras.</summary>
public sealed record TectonicsRules
{
    /// <summary>Placas sorteadas (ignorado com <see cref="Plates"/>). Terra: 7 grandes e ~8 médias.</summary>
    public int PlateCount { get; init; } = 12;

    /// <summary>Placas declaradas (centro, velocidade no centro, se carrega continente). Nulo = sorteadas.</summary>
    public IReadOnlyList<PlateRules>? Plates { get; init; }

    /// <summary>Fração das placas sorteadas que carrega um núcleo de continente (Terra: 6 das 7 grandes, ~metade contando as médias).
    /// A crosta continental fica só nessas placas: onde encosta noutra placa continental vira colisão; numa oceânica, subducção.</summary>
    public double ContinentalPlateFraction { get; init; } = 0.55;

    /// <summary>Fração da área do planeta com crosta continental (Terra ≈ 0,40: 29% de terra + plataformas e mares rasos).</summary>
    public double ContinentalFraction { get; init; } = 0.40;

    /// <summary>Velocidade das placas sorteadas no centro, cm/ano (Terra: 1 a 10; a do Pacífico ~10).</summary>
    public double MinPlateSpeedCmPerYear { get; init; } = 1;
    public double MaxPlateSpeedCmPerYear { get; init; } = 10;

    /// <summary>Pontos quentes sorteados (pluma do manto; Havaí, Islândia). Terra: dezenas; os maiores ~12.</summary>
    public int HotspotCount { get; init; } = 10;

    /// <summary>Resolução da grade global: colunas de longitude e linhas de latitude (180 × 90 = células de 2°, ~222 km na Terra).</summary>
    public int GridLongitudeCells { get; init; } = 180;
    public int GridLatitudeCells { get; init; } = 90;

    /// <summary>Longitude (graus) do mapa local no planeta; a latitude é a do tempo (<c>Climate.Weather.LatitudeDeg</c>). Se ali
    /// for mar, o mapa vai para a terra mais próxima na mesma latitude.</summary>
    public double SiteLongitudeDeg { get; init; }

    /// <summary>Altitude média do continente longe das margens (m; Terra: ~400 nas planícies e planaltos baixos).</summary>
    public double ContinentElevationM { get; init; } = 400;

    /// <summary>Relevo do interior do continente (m, amplitude do ruído suave; bacias e planaltos que não vêm de limite de placa).</summary>
    public double InteriorReliefM { get; init; } = 350;

    /// <summary>Profundidade da borda da plataforma (m; Terra ~130) e largura da margem passiva até o interior (km).</summary>
    public double ShelfDepthM { get; init; } = 130;
    public double MarginWidthKm { get; init; } = 800;

    /// <summary>Profundidade do fundo oceânico pela idade (Parsons e Sclater 1977): d = dorsal + k·√idade, até o teto.</summary>
    public double RidgeDepthM { get; init; } = 2500;
    public double SubsidenceMPerSqrtMyr { get; init; } = 350;
    public double MaxOceanDepthM { get; init; } = 6000;

    /// <summary>Idade da crosta oceânica sem dorsal na placa (Ma; a mais velha da Terra ~180–200).</summary>
    public double MaxOceanAgeMyr { get; init; } = 200;

    /// <summary>Crosta oceânica até esta idade é dorsal meso-oceânica (Ma).</summary>
    public double RidgeMaxAgeMyr { get; init; } = 10;

    /// <summary>Colisão continente × continente: soerguimento por cm/ano de convergência (m; Himalaia ~5 cm/ano → ~4.500 m) na
    /// meia-largura da cordilheira (km).</summary>
    public double CollisionUpliftMPerCmPerYear { get; init; } = 900;
    public double CollisionHalfWidthKm { get; init; } = 500;

    /// <summary>Subducção: arco vulcânico na placa de cima (Andes ~7 cm/ano; arcos de ilha do Pacífico), soerguimento por cm/ano
    /// (m) na meia-largura do arco (km); os vulcões ficam entre <see cref="ArcGapKm"/> e <see cref="ArcMaxKm"/> da fossa.</summary>
    public double ArcUpliftMPerCmPerYear { get; init; } = 700;
    public double ArcHalfWidthKm { get; init; } = 400;
    public double ArcGapKm { get; init; } = 60;
    public double ArcMaxKm { get; init; } = 350;

    /// <summary>Fossa na placa que desce (m a mais de fundo; Marianas ~11.000 contra ~5.500 do fundo) e meia-largura (km).</summary>
    public double TrenchDepthM { get; init; } = 3000;
    public double TrenchHalfWidthKm { get; init; } = 200;

    /// <summary>Rifte continental (divergência dentro do continente; África Oriental): afundamento (m) e meia-largura (km).</summary>
    public double RiftDepthM { get; init; } = 1200;
    public double RiftHalfWidthKm { get; init; } = 250;

    /// <summary>Ponto quente: soerguimento no centro (m; Havaí ~9 km do fundo, média da célula bem menos) e raio (km).</summary>
    public double HotspotUpliftM { get; init; } = 5500;
    public double HotspotRadiusKm { get; init; } = 300;

    /// <summary>Soerguimento tectônico (colisão ou arco) a partir do qual a célula é cordilheira (m).</summary>
    public double MountainUpliftM { get; init; } = 1000;

    /// <summary>Teto de altitude (m; Everest 8.849).</summary>
    public double MaxElevationM { get; init; } = 8849;

    /// <summary>Faixa sísmica de cada lado do limite (km) e o peso do limite divergente (dorsal treme menos que fossa e falha).</summary>
    public double SeismicBeltKm { get; init; } = 400;
    public double DivergentSeismicShare { get; init; } = 0.3;

    /// <summary>Escala do ruído das bordas de placa e do contorno dos continentes (km) e quanto ele deforma (0–1).</summary>
    public double NoiseScaleKm { get; init; } = 2500;
    public double BoundaryWarp { get; init; } = 0.12;
    public double CoastWarp { get; init; } = 0.25;

    /// <summary>Idade da rocha no núcleo do continente (cráton, Ma; os escudos da Terra têm 2.500–4.000).</summary>
    public double CratonAgeMyr { get; init; } = 2500;

    /// <summary>Metros de um degrau de altitude do mapa local: o degrau esfria 1 °C a base da célula (<c>MapCell.DeriveBase</c>),
    /// então é o inverso do gradiente térmico da atmosfera padrão (6,5 °C/km → ~154 m).</summary>
    public double AltitudeStepM { get; init; } = 154;

    /// <summary>A Terra como caso de teste (os padrões).</summary>
    public static TectonicsRules Earth { get; } = new();
}

/// <summary>#310: uma placa declarada. Centro em graus; velocidade no centro (cm/ano) e rumo (graus a partir do norte, sentido
/// horário). A placa gira como corpo rígido em torno do eixo que dá essa velocidade no centro (ω = centro × v): longe do centro a
/// velocidade muda de módulo e rumo como numa esfera de verdade. <see cref="Continental"/>: a placa carrega um núcleo de
/// continente no centro.</summary>
public sealed record PlateRules
{
    public double CenterLatDeg { get; init; }
    public double CenterLonDeg { get; init; }
    public double SpeedCmPerYear { get; init; }
    public double HeadingDeg { get; init; }
    public bool Continental { get; init; }
}
