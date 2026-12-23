namespace LivingWorld.Domain.Astronomy;

/// <summary>#309 (ADR-0062): o corpo do planeta e a sua órbita como dado do cenário. Tudo o que o mundo sabe de dia, ano, estação
/// e maré sai daqui por <see cref="PlanetAstronomy"/>; nada disso é constante no código. Unidades: a hora é a hora do motor
/// (3.600.000 ms); <see cref="DayHours"/> é o dia solar (do meio-dia ao meio-dia); <see cref="YearDays"/> é a órbita em dias
/// solares. Datas do ano (<see cref="PerihelionDay"/>, <see cref="SolsticeLeadDays"/>) contam dias solares a partir do 1º dia do
/// ano do calendário. A declinação do sol usa a forma de Cooper (1969), δ = ε·sen(λ), com a longitude verdadeira λ pela equação do
/// centro (Kepler até e²): erro &lt; 0,3° na Terra.</summary>
public sealed record PlanetRules
{
    /// <summary>Raio médio (km). Consumidor: a tectônica (#310): a largura das cordilheiras, margens e fossas é em km, então o
    /// raio decide quantas células da grade global elas ocupam.</summary>
    public double RadiusKm { get; init; } = 6371;

    /// <summary>Duração do dia solar em horas: vira as horas do dia do calendário (arredondado).</summary>
    public double DayHours { get; init; } = 24;

    /// <summary>Período orbital em dias solares: o ano do calendário é uma órbita (meses inteiros; a sobra é absorvida).</summary>
    public double YearDays { get; init; } = 365;

    /// <summary>Inclinação do eixo (graus, 0–90): a estação nasce dela; 0 = sem estação, dia de 12 h em todo lugar o ano todo.</summary>
    public double AxialTiltDeg { get; init; } = 23.44;

    /// <summary>Excentricidade da órbita (0 = círculo): metade do ano do periélio passa mais depressa (estações de durações
    /// diferentes; na Terra o verão do norte tem ~7 dias a mais que o inverno).</summary>
    public double Eccentricity { get; init; }

    /// <summary>Dia do ano do periélio (Terra: 3 de janeiro ≈ 2,5).</summary>
    public double PerihelionDay { get; init; } = 2.5;

    /// <summary>Dias do solstício em que o polo norte está mais longe do sol até o 1º dia do ano (Terra: 21/22 de dezembro ≈ 10),
    /// no tempo médio da órbita.</summary>
    public double SolsticeLeadDays { get; init; } = 10;

    /// <summary>#310 (ADR-0064): placas e relevo de continente. Nulo = planeta sem tectônica declarada: o mapa local é o de sempre
    /// (e o campo some do snapshot).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LivingWorld.Domain.Tectonics.TectonicsRules? Tectonics { get; init; }

    /// <summary>#311 (ADR-0071): ar e circulação; com eles o clima de cada lugar do planeta sai da física. Nulo = a cidade usa a
    /// climatologia escrita no cenário (e o campo some do snapshot). Pede <see cref="Tectonics"/>: o clima precisa de terra e mar.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LivingWorld.Domain.Atmosphere.AtmosphereRules? Atmosphere { get; init; }

    /// <summary>#312 (ADR-0071): correntes, ressurgência, nível do mar e maré na costa. Nulo = mar parado no nível 0. Pede
    /// <see cref="Atmosphere"/>: é o vento que move o mar.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LivingWorld.Domain.Ocean.OceanRules? Ocean { get; init; }

    /// <summary>A lua (nula = planeta sem lua: só a maré do sol, noite sem luar, mês do calendário por convenção).</summary>
    public MoonRules? Moon { get; init; } = new();

    /// <summary>O planeta de um cenário que não declara o seu: a Terra com as constantes que o motor usava antes da #309 (órbita
    /// circular, ano de 365 dias). Mantém o mundo de hora em hora byte-idêntico; a Terra medida é <see cref="Earth"/>.</summary>
    public static PlanetRules Default { get; } = new();

    /// <summary>A Terra (caso de teste do aceite): dia de 24 h, ano de 365,25 d, eixo 23,44°, excentricidade 0,0167 (IAU/NASA,
    /// alta), periélio em 3 de janeiro; lua sinódica de 29,53 d.</summary>
    public static PlanetRules Earth { get; } = new() { YearDays = 365.25, Eccentricity = 0.0167 };
}

/// <summary>#309: a lua do planeta. <see cref="SynodicPeriodDays"/>: de lua nova a lua nova, em dias solares (Terra: 29,530589,
/// alta). <see cref="TideRatio"/>: maré da lua sobre a do sol (Terra: 2,17; Pugh 1987, alta): na lua nova e cheia as duas somam
/// (sizígia), nas quartas se opõem (quadratura). <see cref="PhaseAtEpoch"/>: fase no dia 0 do mundo, em voltas (0 = nova, 0,5 =
/// cheia).</summary>
public sealed record MoonRules
{
    public double SynodicPeriodDays { get; init; } = 29.530589;
    public double TideRatio { get; init; } = 2.17;
    public double PhaseAtEpoch { get; init; }
}
