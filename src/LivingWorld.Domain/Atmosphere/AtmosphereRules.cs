namespace LivingWorld.Domain.Atmosphere;

/// <summary>#311 (ADR-0071): a atmosfera do planeta como dado do cenário (<c>Climate.Weather.Planet.Atmosphere</c>). Nulo = sem
/// atmosfera declarada: o clima da cidade segue autorado e nada muda. Os padrões são a Terra pré-industrial, com ordem de grandeza
/// publicada (fontes em <c>docs/domain/planet-atmosphere.md</c>). Nada daqui entra no tick: a climatologia é recomputável da
/// tectônica, da semente e destas regras.</summary>
public sealed record AtmosphereRules
{
    /// <summary>Energia da estrela na distância média da órbita (W/m²; Terra: 1.361, Kopp e Lean 2011).</summary>
    public double SolarConstantWm2 { get; init; } = 1361;

    /// <summary>Pressão ao nível do mar (hPa) e massa molar do ar (g/mol): a densidade (vento) e quanto calor o ar leva aos polos.</summary>
    public double SurfacePressureHPa { get; init; } = 1013.25;
    public double MolarMassGPerMol { get; init; } = 28.96;

    /// <summary>CO₂ (ppm): efeito estufa pela forçante de Myhre et al. (1998), 5,35·ln(C/280) W/m².</summary>
    public double Co2Ppm { get; init; } = 280;

    /// <summary>Gravidade (m/s²): largura da célula de Hadley e onda da maré na plataforma.</summary>
    public double GravityMs2 { get; init; } = 9.81;

    /// <summary>Queda da temperatura com a altitude (°C/km; 5–6 medidos no chão das serras, Minder et al. 2010; o ar livre da
    /// atmosfera padrão dá 6,5).</summary>
    public double LapseRateCPerKm { get; init; } = 5.5;

    /// <summary>Balanço de energia (North, Cahalan e Coakley 1981): onda longa A + B·T (W/m², W/m²/°C), transporte de calor D
    /// (W/m²/°C), absorção média, a queda dela para o polo (coeficiente do 2º polinômio de Legendre) e a do gelo.</summary>
    public double LongwaveAtZeroCWm2 { get; init; } = 199.8;
    public double LongwavePerCWm2 { get; init; } = 2.09;
    public double HeatTransportWm2PerC { get; init; } = 0.835;
    public double HeatTransportPolarDrop { get; init; } = 0.85;
    public double Coalbedo { get; init; } = 0.697;
    public double CoalbedoPoleward { get; init; } = -0.059;
    public double IceCoalbedo { get; init; } = 0.38;

    /// <summary>Parte do calor da coluna de ar que o vento médio leva de leste a oeste pela superfície: a costa a sotavento do mar tem
    /// inverno ameno (Europa), a que fica a sotavento do continente, inverno frio (leste da Ásia).</summary>
    public double HeatAdvectionShare { get; init; } = 0.457;

    /// <summary>Calor que a coluna de terra e ar guarda (MJ/m²/°C): pequeno, por isso o continente tem verão e inverno fortes.</summary>
    public double LandHeatCapacityMj { get; init; } = 8;

    /// <summary>Quanto a temperatura do chão varia com a estação para cada °C da coluna de ar em cima dele (em terra a camada junto ao
    /// chão é rasa: a amplitude na superfície é 1,3 a 2 vezes a de 5 km de altura).</summary>
    public double LandSeasonGain { get; init; } = 1.4;

    /// <summary>Célula de Hadley (Held e Hou 1980): altura da tropopausa (km) e contraste relativo de temperatura equador–polo. A
    /// largura sai deles, da gravidade, do raio e da rotação: planeta que gira devagar tem célula larga.</summary>
    public double TropopauseKm { get; init; } = 11.5;
    public double EquatorPoleContrast { get; init; } = 0.333;

    /// <summary>Cinturões de pressão (hPa sobre a média): baixa equatorial, alta subtropical, baixa subpolar, alta polar.</summary>
    public double EquatorialLowHPa { get; init; } = -1.5;
    public double SubtropicalHighHPa { get; init; } = 9.5;
    public double SubpolarLowHPa { get; init; } = -13;
    public double PolarHighHPa { get; init; } = 1;

    /// <summary>Pressão por °C de anomalia zonal (baixa térmica no continente quente, alta no frio): é a monção (hPa/°C).</summary>
    public double ThermalPressureHPaPerC { get; init; } = 0.3;

    /// <summary>Atrito da camada de baixo (1/s, ×10⁻⁵) no mar e na terra: põe o vento atravessando as isóbaras.</summary>
    public double OceanDragPer100Ks { get; init; } = 3.3;
    public double LandDragPer100Ks { get; init; } = 3.55;

    /// <summary>Evaporação (coeficiente de transferência, ×10⁻³) e quanto o chão molhado e a mata evaporam em relação ao mar aberto.</summary>
    public double EvaporationCoefficient { get; init; } = 1.6;
    public double LandEvaporationShare { get; init; } = 1;

    /// <summary>Chuva (mm/dia) quando a coluna chega à umidade relativa <see cref="RainOnsetHumidity"/>; cresce com a 8ª potência
    /// da razão (Bretherton, Peters e Back 2004: a chuva dispara com a saturação da coluna).</summary>
    public double RainAtOnsetMmPerDay { get; init; } = 0.44;
    public double RainOnsetHumidity { get; init; } = 0.663;

    /// <summary>Quanto o limiar da chuva sobe por 10⁻⁶/s de divergência do vento (o ar que desce seca) e desce por °C que o chão está
    /// acima da média da latitude (a convecção do verão em terra; Sobel e Bretherton 2000: o ar de cima é quase uniforme).</summary>
    public double SubsidenceDrying { get; init; } = 0.03;
    public double ConvectionPerC { get; init; } = 0.05;

    /// <summary>Quanto do vento norte–sul da superfície carrega a água da coluna: por cima, a célula de Hadley volta com ar seco.</summary>
    public double MeridionalMoistureShare { get; init; } = 0.1;

    /// <summary>O mesmo para o que o vento do lugar desvia da média da latitude: a monção é funda.</summary>
    public double MonsoonMoistureShare { get; init; } = 0.104;

    /// <summary>Quanto a encosta espreme do vapor que sobe por ela numa célula de ~200 km (parte contorna a serra).</summary>
    public double OrographicEfficiency { get; init; } = 0.15;

    /// <summary>Mistura da umidade pelos ciclones das latitudes médias (km²/s).</summary>
    public double EddyMoistureKm2PerS { get; init; } = 0.3;

    /// <summary>As tempestades de grande escala; nulo = sem elas (só climatologia).</summary>
    public StormRules? Storms { get; init; } = new();

    /// <summary>Onde gente funda a vila; nulo = na célula da latitude e longitude pedidas.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SettlementRules? Settlement { get; init; }

    /// <summary>A Terra (os padrões).</summary>
    public static AtmosphereRules Earth { get; } = new();

    /// <summary>Limites do modelo; nulo = válido, senão o campo e o limite.</summary>
    public static string? Validate(AtmosphereRules r)
    {
        foreach (var (name, v, lo, hi) in new[]
        {
            ("SolarConstantWm2", r.SolarConstantWm2, 100.0, 10_000.0), ("SurfacePressureHPa", r.SurfacePressureHPa, 100, 10_000),
            ("MolarMassGPerMol", r.MolarMassGPerMol, 2, 100), ("Co2Ppm", r.Co2Ppm, 1, 1_000_000), ("GravityMs2", r.GravityMs2, 0.5, 50),
            ("LapseRateCPerKm", r.LapseRateCPerKm, 0, 15), ("LongwaveAtZeroCWm2", r.LongwaveAtZeroCWm2, 50, 500),
            ("LongwavePerCWm2", r.LongwavePerCWm2, 0.5, 6), ("HeatTransportWm2PerC", r.HeatTransportWm2PerC, 0.01, 10),
            ("HeatTransportPolarDrop", r.HeatTransportPolarDrop, 0, 0.95), ("HeatAdvectionShare", r.HeatAdvectionShare, 0, 1), ("Coalbedo", r.Coalbedo, 0.05, 1), ("CoalbedoPoleward", r.CoalbedoPoleward, -0.3, 0), ("IceCoalbedo", r.IceCoalbedo, 0.05, 1),
            ("LandSeasonGain", r.LandSeasonGain, 1, 4), ("LandHeatCapacityMj", r.LandHeatCapacityMj, 1, 500), ("TropopauseKm", r.TropopauseKm, 1, 100),
            ("EquatorPoleContrast", r.EquatorPoleContrast, 0.01, 1), ("EquatorialLowHPa", r.EquatorialLowHPa, -50, 0),
            ("SubtropicalHighHPa", r.SubtropicalHighHPa, 0, 50), ("SubpolarLowHPa", r.SubpolarLowHPa, -80, 0),
            ("PolarHighHPa", r.PolarHighHPa, -20, 50), ("ThermalPressureHPaPerC", r.ThermalPressureHPaPerC, 0, 5),
            ("OceanDragPer100Ks", r.OceanDragPer100Ks, 0.1, 20), ("LandDragPer100Ks", r.LandDragPer100Ks, 0.1, 20),
            ("EvaporationCoefficient", r.EvaporationCoefficient, 0, 10), ("LandEvaporationShare", r.LandEvaporationShare, 0, 2),
            ("RainAtOnsetMmPerDay", r.RainAtOnsetMmPerDay, 0.01, 50), ("RainOnsetHumidity", r.RainOnsetHumidity, 0.05, 1),
            ("SubsidenceDrying", r.SubsidenceDrying, 0, 0.2), ("ConvectionPerC", r.ConvectionPerC, 0, 0.1),
            ("MeridionalMoistureShare", r.MeridionalMoistureShare, 0, 1), ("MonsoonMoistureShare", r.MonsoonMoistureShare, 0, 1.5), ("OrographicEfficiency", r.OrographicEfficiency, 0, 1),
            ("EddyMoistureKm2PerS", r.EddyMoistureKm2PerS, 0, 20),
        })
            if (!(v >= lo && v <= hi)) return $"{name}: fora de [{lo}, {hi}]";
        if (r.Settlement is { } settlement && SettlementRules.Validate(settlement) is { } place) return $"Settlement.{place}";
        return r.Storms is { } storms && StormRules.Validate(storms) is { } error ? $"Storms.{error}" : null;
    }
}
