using LivingWorld.Domain.Astronomy;

namespace LivingWorld.Domain.Climate;

/// <summary>Tempo de verdade (AD-180): climatologia do lugar do cenário e o gerador do tempo diário por região. Padrão: Inglaterra
/// baixa (Oxford, 51,8° N). Médias mensais da Central England Temperature 1961–1990 (Parker et al. 1992), amplitude diária, dias de
/// chuva (≥ 1 mm) e chuva mensal de Oxford (Met Office, normais 1981–2010); o medieval fica dentro de ±0,5 °C disso (Lamb 1982).
/// Meses são índices 0..11 do calendário (0 = janeiro). Persistência do tempo: cadeia de Markov da chuva (Richardson 1981) e AR(1)
/// diário da anomalia de temperatura. Números sem fonte firme estão marcados "escolhido" no doc de domínio (docs/domain/climate.md).</summary>
public sealed record WeatherRules
{
    public bool Enabled { get; init; } = true;

    /// <summary>Latitude em graus (negativa = hemisfério sul: as estações invertem e a luz do dia também).</summary>
    public double LatitudeDeg { get; init; } = 51.8;

    /// <summary>#309 (ADR-0062): o planeta do mundo (corpo, órbita, lua). Nulo = <see cref="PlanetRules.Default"/>, a Terra com as
    /// constantes de antes (e some do snapshot: hash igual). Declarado no cenário em <c>Climate.Weather.Planet</c>.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PlanetRules? Planet { get; init; }

    /// <summary>#311, #312 (ADR-0071): o lugar da cidade no planeta, preenchido pelo carregador quando o planeta tem atmosfera. Nulo =
    /// a climatologia é a escrita aqui (e some do snapshot).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LivingWorld.Domain.Atmosphere.PlanetSite? Site { get; init; }

    /// <summary>#1504: os pedaços do mapa com tempo próprio. Nulo = o mesmo clima no mapa inteiro (e some do snapshot).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<WeatherPlace>? Places { get; init; }

    /// <summary>O planeta declarado ou o padrão.</summary>
    public PlanetRules PlanetOrDefault() => Planet ?? PlanetRules.Default;

    /// <summary>Temperatura-base da célula (bioma/altitude) em que a climatologia vale; as outras células ficam acima ou abaixo dela.</summary>
    public double ReferenceBaseC { get; init; } = 12;

    /// <summary>Quanto da diferença de temperatura-base entre a célula e o lugar da climatologia vale: o mapa dá 1 °C por unidade de
    /// altitude; o gradiente real é 6,5 °C/km (atmosfera padrão, alta confiança) e a unidade de altitude foi tomada como 50 m
    /// (escolhido), então 0,325.</summary>
    public double CellOffsetScale { get; init; } = 0.325;

    public IReadOnlyList<double> MeanTempC { get; init; } = [3.8, 3.8, 5.7, 7.9, 11.2, 14.2, 16.1, 15.8, 13.6, 10.6, 6.5, 4.6];
    public IReadOnlyList<double> DiurnalRangeC { get; init; } = [6.0, 6.7, 7.9, 9.4, 10.0, 10.0, 10.3, 10.1, 9.2, 7.6, 6.5, 5.8];
    public IReadOnlyList<double> WetDaysPerMonth { get; init; } = [11.4, 9.1, 10.0, 9.1, 9.4, 8.7, 8.1, 8.6, 9.0, 11.0, 10.9, 10.9];
    public IReadOnlyList<double> RainMmPerMonth { get; init; } = [56, 41, 46, 47, 54, 47, 51, 56, 54, 69, 63, 60];

    /// <summary>Desvio-padrão da anomalia diária da média (°C) por mês: maior no inverno (CET diária).</summary>
    public IReadOnlyList<double> AnomalySdC { get; init; } = [3.2, 3.0, 2.4, 2.0, 1.9, 1.9, 1.8, 1.8, 1.9, 2.2, 2.6, 3.0];

    /// <summary>Chance de chover amanhã dado que choveu hoje (frentes: dias de chuva seguidos).</summary>
    public double WetAfterWet { get; init; } = 0.65;

    /// <summary>Autocorrelação diária da anomalia de temperatura (ondas de frio e calor de vários dias).</summary>
    public double AnomalyPersistence { get; init; } = 0.8;

    /// <summary>Parte do tempo comum a todas as regiões (a frente passa por todas); o resto é local.</summary>
    public double SharedShare { get; init; } = 0.85;

    /// <summary>Regime do ano (AR(1) anual com <see cref="RegimePersistence"/> e a parte comum do <see cref="ClimateRules"/>; escolhido
    /// para a safra repetir a autocorrelação ~0,3 da AD-135 — anos chuvosos em série, como 1315–1317): por desvio-padrão do
    /// regime, a chance de chuva muda nesta fração e a temperatura neste tanto de °C (ano chuvoso e frio × seco e quente).</summary>
    public double RegimePersistence { get; init; } = 0.7;
    public double RegimeRainShare { get; init; } = 0.15;
    public double RegimeTempC { get; init; } = -0.4;

    public double SnowAtOrBelowC { get; init; } = 1.0;
    public double SnowMeltMmPerDegDay { get; init; } = 4.0;
    public double StormAtOrAboveMm { get; init; } = 15;
    public double HailAtOrAboveMm { get; init; } = 20;
    public double HailMinMeanC { get; init; } = 12;
    public double FrostBelowC { get; init; } = 0;
    public double HeatWaveMaxC { get; init; } = 27;
    public double ColdWaveMeanC { get; init; } = -2;
    public int WaveDays { get; init; } = 3;

    /// <summary>Vento médio (m/s) por mês e o de tempestade.</summary>
    public IReadOnlyList<double> WindMs { get; init; } = [5.5, 5.3, 5.2, 4.6, 4.2, 3.9, 3.8, 3.8, 4.1, 4.6, 5.0, 5.3];
    public double StormWindMs { get; init; } = 14;

    /// <summary>AD-189: rosa dos ventos do lugar, frequência de onde o vento vem em 8 setores a partir do norte (N, NE, E, SE, S, SW,
    /// W, NW). Padrão: Inglaterra baixa, vento dominante de sudoeste e oeste (Met Office, rosa anual do sul da Inglaterra; números
    /// de memória, conferir). Hemisfério sul ou outro lugar: o cenário troca a lista.</summary>
    public IReadOnlyList<double> WindRoseFrom { get; init; } = [7, 9, 8, 7, 12, 24, 19, 14];

    /// <summary>AD-189: chance de a direção de ontem continuar hoje (o sistema de pressão dura dias; escolhido, ordem de grandeza da
    /// persistência dos tipos de tempo de Lamb, 2–4 dias); quando continua, gira até <see cref="WindVeerDeg"/> para um lado ou outro.</summary>
    public double WindDirectionPersistence { get; init; } = 0.65;
    public double WindVeerDeg { get; init; } = 30;

    /// <summary>AD-189: advecção — o ar chega com a temperatura de onde veio. Por mês, quanto (°C) o vento da direção quente
    /// (<see cref="WarmWindFromDeg"/>) esquenta e o da oposta esfria, em relação à média da rosa (a média do mês não muda). No inverno
    /// o vento de sudoeste (Atlântico) é ameno e o de leste/nordeste (continente) gelado; no verão o de sudeste traz calor. Forma: tipos
    /// de tempo de Lamb (1972) e a CET, média; amplitudes escolhidas. A variância do dia fica a da fonte: o ruído AR(1) perde a parte
    /// que a advecção explica.</summary>
    public IReadOnlyList<double> WindAdvectionC { get; init; } = [2.4, 2.2, 1.4, 0.8, 0.6, 0.8, 1.0, 1.0, 0.8, 1.0, 1.6, 2.2];
    public IReadOnlyList<double> WarmWindFromDeg { get; init; } = [225, 225, 225, 200, 160, 135, 135, 135, 160, 200, 225, 225];

    /// <summary>AD-189: folhagem das árvores e do pasto (decíduas da Inglaterra baixa: carvalho, freixo, faia). Brota com o calor acumulado
    /// (grau-dia acima de <see cref="LeafBaseC"/> desde janeiro): começa em <see cref="BudburstDegreeDays"/> e fica cheia
    /// <see cref="LeafOutDegreeDays"/> depois (meados de abril a fim de maio em Oxford). Cai quando a luz do dia já encurtou abaixo de
    /// <see cref="SenescenceDaylightHours"/> e o frio acumula (grau-dia abaixo de <see cref="SenescenceBaseC"/>) até
    /// <see cref="LeafFallColdDegreeDays"/>; despenca em <see cref="LeafFallDays"/> dias (outubro e novembro). Forma: modelos de
    /// grau-dia de brotação (Cannell &amp; Smith 1983) e de senescência por fotoperíodo e frio (Delpierre et al. 2009), média; números
    /// escolhidos para as datas do carvalho na Inglaterra (Sparks &amp; Carey 1995, de memória, conferir).</summary>
    public bool FoliageEnabled { get; init; } = true;
    public double LeafBaseC { get; init; } = 5;
    public double BudburstDegreeDays { get; init; } = 120;
    public double LeafOutDegreeDays { get; init; } = 220;
    public double SenescenceDaylightHours { get; init; } = 12.5;
    public double SenescenceBaseC { get; init; } = 14;
    public double LeafFallColdDegreeDays { get; init; } = 110;
    public int LeafFallDays { get; init; } = 30;

    /// <summary>AD-189: pasto que o herbívoro acha com a vegetação nua (fração do de folha cheia): no inverno a erva para de crescer e
    /// o broto da moita some (escolhido; o coelho perde peso no inverno, média).</summary>
    public double BareForageShare { get; init; } = 0.5;

    // chão de terra (trilha, terra batida, campo): quanto molha por mm, quanto seca por dia (mais no calor), e as faixas
    public int SoilWetPmPerMm { get; init; } = 60;
    public int SoilDryBasePm { get; init; } = 40;
    public int SoilDryPerDegPm { get; init; } = 8;
    public int WetAbovePm { get; init; } = 150;
    public int MudAbovePm { get; init; } = 400;
    public int HeavyMudAbovePm { get; init; } = 750;

    /// <summary>Passo no chão de terra: molhado, lama, lamaçal (multiplica o tempo da parte sem calçamento da rota).</summary>
    public double WetTravelFactor { get; init; } = 1.05;
    public double MudTravelFactor { get; init; } = 1.2;
    public double HeavyMudTravelFactor { get; init; } = 1.35;

    /// <summary>Neve no chão (cm) atrasa a rota inteira, calçada ou não, até <see cref="MaxSnowTravelFactor"/>.</summary>
    public double SnowTravelPerCm { get; init; } = 0.03;
    public double MaxSnowTravelFactor { get; init; } = 2.5;
    public int CartStopSnowCm { get; init; } = 15;

    /// <summary>Seca: a chuva da janela (média móvel) abaixo desta fração da normal.</summary>
    public int DroughtWindowDays { get; init; } = 60;
    public double DroughtBelowRatio { get; init; } = 0.5;

    // trabalho ao ar livre: para com chuva forte, neve no chão ou chão congelado; a ceifa para com qualquer chuva
    public double HeavyRainMm { get; init; } = 8;
    public double ReapStopsAtOrAboveMm { get; init; } = 1;
    public int FieldSnowCm { get; init; } = 2;
    public double FrozenGroundMeanC { get; init; } = -1;

    /// <summary>Horas de luz que a jornada do campo usa inteira; abaixo, rende na proporção (do nascer ao pôr do sol).</summary>
    public double FieldDayHours { get; init; } = 10;

    /// <summary>Granizo derruba esta parte do grão em pé.</summary>
    public double HailCropLoss { get; init; } = 0.15;

    // safra do ano: índice de estresse de jan–jun (chuva da primavera fora da faixa, frio/calor da primavera, geada tardia,
    // inverno sem neve que mata a semente), padronizado para a média e o DP do fator de safra (AD-135)
    public double CropDryBelowRatio { get; init; } = 0.55;
    public double CropWetAboveRatio { get; init; } = 1.0;
    public double CropDryWeight { get; init; } = 1.0;
    public double CropWetWeight { get; init; } = 1.5;
    public double CropWarmthWeight { get; init; } = 0.3;
    public double CropLateFrostWeight { get; init; } = 0.04;
    public double CropWinterKillWeight { get; init; } = 0.04;
    public double CropIndexMean { get; init; } = -0.2640; // AD-189: recalibrado com a advecção do vento (3.000 anos de weather-diag calib)
    public double CropIndexSd { get; init; } = 0.36;
    public int CropFactorMonth { get; init; } = 6;
    public double CropLowTailShrink { get; init; } = 0.5;
    public double CropFactorMeanShift { get; init; } = -16;

    // corpo: excesso de risco de morte pela anomalia fria/quente do mês e o relento
    public double ColdHazardPerC { get; init; } = 0.03;
    public double ColdHazardPerCOthers { get; init; } = 0.01;
    public double ColdSeasonBelowC { get; init; } = 10;
    public double HeatThresholdMaxC { get; init; } = 24;
    public double HeatHazardPerC { get; init; } = 0.03;
    public double RoughSleepDeathPerDegNight { get; init; } = 0.001;
    public double RoughSleepVulnerableFactor { get; init; } = 3;
    public double RoughSleepHealthPerDegNight { get; init; } = 1;

    /// <summary>#167: a estação no corpo: a parte da morte que nenhuma doença nomeada explica cresce tanto por °C que o mês fica abaixo da média do
    /// ano, e cai outro tanto acima dela (a média do ano não muda). Nulo = sem estação, como antes.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? SeasonDeathPerC { get; init; }

    /// <summary>#167: no frio a gente vive junta dentro de casa: a doença que o frio favorece passa tanto mais por °C que o mês fica abaixo da média
    /// do ano. Nulo = só a estação declarada no perfil da doença, como antes.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? IndoorContagionPerC { get; init; }

    /// <summary>#167: em dia de geada, quem dorme ao relento pega as doenças que o frio favorece tantas vezes mais. Nulo = o relento não muda o contágio, como antes.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? RoughSleepContagion { get; init; }

    /// <summary>Seca: a fonte natural dá só esta fração da água por dia de seca severa (a fração de chuva sobre o limiar).</summary>
    public double DroughtSpringFloor { get; init; } = 0.2;

    /// <summary>Neve que tira metade e três quartos do pasto (cm).</summary>
    public int GrazeHalfSnowCm { get; init; } = 5;
    public int GrazeQuarterSnowCm { get; init; } = 15;

    /// <summary>Peso do mau tempo contra sair para conversar e contra a ida não urgente ao mercado.</summary>
    public double OutingWeatherPenalty { get; init; } = 0.5;

    public static WeatherRules Default { get; } = new();

    public static WeatherRules Off { get; } = new() { Enabled = false };

    /// <summary>Ao sul do equador a estação está meio ano à frente do calendário: janeiro é verão.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool SouthernSeasons => LatitudeDeg < 0;

    /// <summary>O dia do ano contado do meio do inverno do lugar (janeiro no norte, julho no sul).</summary>
    public double SeasonalDay(double dayOfYear, int daysInYear) => SouthernSeasons ? (dayOfYear + daysInYear / 2.0) % daysInYear : dayOfYear;

    /// <summary>Valor do mês pelo dia do ano (0..diasNoAno-1), interpolado entre os meios dos meses: a estação muda aos poucos,
    /// não em degrau. O hemisfério sul desloca seis meses.</summary>
    public double Interpolate(IReadOnlyList<double> monthly, double dayOfYear, int daysPerMonth, int monthsPerYear)
    {
        int n = monthly.Count;
        if (n == 0) return 0;
        double month = dayOfYear / daysPerMonth - 0.5 + (SouthernSeasons ? monthsPerYear / 2.0 : 0);
        double scaled = month * n / monthsPerYear;
        int lo = (int)Math.Floor(scaled);
        double t = scaled - lo;
        double a = monthly[((lo % n) + n) % n], b = monthly[(((lo + 1) % n) + n) % n];
        return a + (b - a) * t;
    }

    /// <summary>Horas de sol no dia do ano na latitude do lugar (escala de 24 h), pela astronomia do planeta (#309).</summary>
    public double DaylightHours(double dayOfYear, int daysInYear) =>
        PlanetAstronomy.DaylightHours(PlanetOrDefault(), LatitudeDeg, dayOfYear, daysInYear);

    /// <summary>#309: média do dia pela climatologia (<see cref="MeanTempC"/> interpolada) com a estação do planeta: o desvio da
    /// média anual escala com a inclinação do eixo (<see cref="PlanetAstronomy.SeasonalAmplitude"/>; eixo reto = sem estação). No
    /// planeta da climatologia (amplitude 1) é a interpolação, bit a bit.</summary>
    public double MeanTempAt(double dayOfYear, int daysPerMonth, int monthsPerYear)
    {
        double value = Interpolate(MeanTempC, dayOfYear, daysPerMonth, monthsPerYear);
        double amplitude = Site is { SeasonsFromPlanet: true } ? 1.0 : PlanetAstronomy.SeasonalAmplitude(PlanetOrDefault());
        if (amplitude == 1.0 || MeanTempC.Count == 0) return value;
        double annual = 0;
        for (int i = 0; i < MeanTempC.Count; i++) annual += MeanTempC[i];
        annual /= MeanTempC.Count;
        return annual + (value - annual) * amplitude;
    }
}
