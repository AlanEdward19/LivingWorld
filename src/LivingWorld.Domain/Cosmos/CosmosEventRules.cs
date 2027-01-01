using System.Text.Json.Serialization;
using LivingWorld.Domain.Cognition;

namespace LivingWorld.Domain.Cosmos;

/// <summary>#688: o que acontece no céu, como dado. Padrões com fonte em <c>docs/domain/cosmos-events.md</c>. Tudo é função pura da semente,
/// da geometria e da janela pedida (<see cref="CosmosEvents"/>): nada roda por tick.</summary>
public sealed record CosmosEventRules
{
    /// <summary>Maior janela (dias) que a rota aceita.</summary>
    public double MaxWindowDays { get; init; } = 3660;

    /// <summary>Magnitude mais fraca que o olho vê: abaixo dela o cometa ou a supernova é evento.</summary>
    public double NakedEyeMagnitude { get; init; } = 6;
    public bool Eclipses { get; init; } = true;
    public MeteorShowerRules Showers { get; init; } = new();
    public ImpactRules Impacts { get; init; } = new();
    public SolarStormRules Storms { get; init; } = new();
    public SupernovaRules Supernovae { get; init; } = new();
    public WorldEndRules Ends { get; init; } = new();
    public OmenRules Omens { get; init; } = new();

    /// <summary>#697: quem foge de um mundo que acaba e vem parar neste. Nulo = ninguém vem, e fora do JSON: o mundo salvo antes de o bloco
    /// existir reabre com o mesmo hash e segue como era. Quem lê usa <see cref="Flight"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ExodusRules? Exodus { get; init; }

    [JsonIgnore]
    public ExodusRules Flight => Exodus ?? ExodusRules.Off;

    /// <summary>#697: o que cai perto de gente e quem vai olhar. Nulo = o de costume, e fora do JSON.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FallRules? Falls { get; init; }

    [JsonIgnore]
    public FallRules Falling => Falls ?? FallRules.Default;

    /// <summary>Viagens declaradas entre sistemas: a chegada é um evento, com o lugar onde pousam.</summary>
    public IReadOnlyList<VoyageSpec> Voyages { get; init; } = [];
}

/// <summary>Chuvas de meteoros: a de cada cometa cuja órbita passa perto da do planeta do mundo, mais as declaradas.</summary>
public sealed record MeteorShowerRules
{
    public bool FromComets { get; init; } = true;

    /// <summary>Distância entre as órbitas (UA) até onde há chuva, a taxa horária zenital de um encontro em cheio e a queda dela.</summary>
    public double MaxOrbitDistanceAu { get; init; } = 0.16;
    public double RateAtContact { get; init; } = 100;
    public double RateFalloffAu { get; init; } = 0.1;
    public double HalfWidthDays { get; init; } = 2;
    public IReadOnlyList<ShowerSpec> Declared { get; init; } = [];
}

/// <summary>Chuva declarada: o dia sai da longitude do sol no pico (graus, eclíptica do sistema); o radiante em longitude e latitude.</summary>
public sealed record ShowerSpec
{
    public string Id { get; init; } = "";
    public string? Name { get; init; }
    public double SolarLongitudeDeg { get; init; }
    public double RadiantLonDeg { get; init; }
    public double RadiantLatDeg { get; init; }
    public double Rate { get; init; }
    public double HalfWidthDays { get; init; } = 1;
}

/// <summary>Impactos de asteroide: N(&gt;E) = <see cref="PerYearAbove1Kt"/>·E^(−<see cref="Exponent"/>) por ano na Terra (Brown et al. 2002), escalado
/// pela área e pela gravidade do planeta do mundo, mais os declarados.</summary>
public sealed record ImpactRules
{
    public double PerYearAbove1Kt { get; init; } = 3.7;
    public double Exponent { get; init; } = 0.9;

    /// <summary>Energia (Mt de TNT) do menor impacto que vira evento e o teto do sorteio.</summary>
    public double MinEnergyMt { get; init; } = 0.01;
    public double MaxEnergyMt { get; init; } = 1e8;

    /// <summary>Velocidade longe do planeta (km/s) e densidade (kg/m³) do asteroide típico.</summary>
    public double VelocityKmS { get; init; } = 17;
    public double DensityKgM3 { get; init; } = 3000;

    /// <summary>Asteroide de pedra menor que isto (m) explode no ar e não abre cratera.</summary>
    public double AirburstBelowM { get; init; } = 60;
    public ImpactEffectRules Effects { get; init; } = new();
    public IReadOnlyList<ImpactSpec> Declared { get; init; } = [];
}

/// <summary>Impacto declarado. A energia sai do diâmetro, da densidade e da velocidade.</summary>
public sealed record ImpactSpec
{
    public string Id { get; init; } = "";
    public string? Name { get; init; }

    /// <summary>Dia do mundo (com fração) em que cai.</summary>
    public double AtDay { get; init; }
    public double Lat { get; init; }
    public double Lon { get; init; }
    public double DiameterM { get; init; }

    /// <summary>Velocidade ao tocar o ar (km/s); nula = a do asteroide típico acelerada pela gravidade do planeta.</summary>
    public double? VelocityKmS { get; init; }
    public double? DensityKgM3 { get; init; }

    /// <summary>Dias de antecedência com que o corpo já se vê chegando.</summary>
    public double WarningDays { get; init; }
}

/// <summary>Um ponto da curva "a partir deste valor, esta fração": entre dois pontos, interpola no logaritmo do valor.</summary>
public sealed record CurvePoint(double At, double Value);

/// <summary>O que um impacto faz por distância. Sobrepressão em kPa, calor em kJ/m² (para 1 Mt; cresce com E^1/6), energia em Mt.</summary>
public sealed record ImpactEffectRules
{
    /// <summary>Fração de mortos por sobrepressão (kPa).</summary>
    public IReadOnlyList<CurvePoint> DeathsByPressure { get; init; } = [new(7, 0), new(14, 0.02), new(34, 0.3), new(55, 0.6), new(83, 0.98), new(200, 1)];

    /// <summary>Fração das casas que caem por sobrepressão (kPa).</summary>
    public IReadOnlyList<CurvePoint> HousesByPressure { get; init; } = [new(7, 0), new(20, 0.2), new(34, 0.8), new(55, 1)];

    /// <summary>Fração de quem está ao ar livre que morre queimado, e das casas que pegam fogo, por calor recebido.</summary>
    public IReadOnlyList<CurvePoint> DeathsByHeat { get; init; } = [new(250, 0), new(420, 0.4), new(800, 0.95), new(1500, 1)];
    public IReadOnlyList<CurvePoint> FiresByHeat { get; init; } = [new(300, 0), new(670, 0.5), new(1200, 1)];

    /// <summary>Quanto a média do planeta esfria (°C) no auge da poeira, pela energia; e os dias para subir e para assentar.</summary>
    public IReadOnlyList<CurvePoint> CoolingByEnergy { get; init; } = [new(200, 0), new(1500, 2), new(1e5, 7), new(1e8, 26)];
    public double DustOnsetDays { get; init; } = 14;
    public double DustDecayDays { get; init; } = 550;

    /// <summary>Fração da energia que vira luz e calor.</summary>
    public double LuminousShare { get; init; } = 0.003;

    /// <summary>#739: quanto da safra se perde por grau a menos na média do ano, onde o tempo do dia está desligado (ligado, a safra já sai dele). Nulo = <see cref="UsualHarvestLoss"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? HarvestLossPerC { get; init; }

    /// <summary>O cereal do clima temperado perde perto de um décimo da colheita a cada grau que falta no verão.</summary>
    public const double UsualHarvestLoss = 0.1;
}

/// <summary>Tempestades solares: N(&gt;|Dst|) = <see cref="PerYear"/>·(|Dst|/<see cref="ReferenceNt"/>)^(−<see cref="Exponent"/>) por ano.</summary>
public sealed record SolarStormRules
{
    public double PerYear { get; init; } = 5;
    public double ReferenceNt { get; init; } = 100;
    public double Exponent { get; init; } = 2.8;

    /// <summary>Menor tempestade que vira evento e teto do sorteio (nT, em módulo).</summary>
    public double MinNt { get; init; } = 250;
    public double MaxNt { get; init; } = 2500;

    /// <summary>Latitude até onde a aurora desce: <c>AuroraLatDeg − AuroraDegPerNt·|Dst|</c>.</summary>
    public double AuroraLatDeg { get; init; } = 60;
    public double AuroraDegPerNt { get; init; } = 0.045;
    public double MeanHours { get; init; } = 24;

    /// <summary>A rede elétrica cai a partir daqui (nT), por este tanto de horas (cresce com o quadrado da força), a esta latitude ou mais. Quebec,
    /// 1989: 589 nT, 9 h, 45° N.</summary>
    public double BlackoutNt { get; init; } = 550;
    public double BlackoutHours { get; init; } = 9;
    public double BlackoutMinLatDeg { get; init; } = 40;

    /// <summary>Usos de objeto que param sem a rede (ids de uso ou de liga/desliga do catálogo). Mundo sem eles não sente nada.</summary>
    public IReadOnlyList<string> GridUses { get; init; } = ["light:on"];
}

/// <summary>Supernovas da galáxia: taxa, brilho e a poeira do caminho. Só vira evento a que se vê a olho nu do planeta do mundo.</summary>
public sealed record SupernovaRules
{
    public double PerCentury { get; init; } = 1.9;
    public double AbsoluteMagnitude { get; init; } = -17.5;
    public double ExtinctionPer1000Ly { get; init; } = 0.5;
    public double FadePerDay { get; init; } = 0.018;

    /// <summary>#739: o que a explosão perto demais faz à vida. Nulo = <see cref="NovaRadiation"/> de fábrica.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public NovaRadiation? Radiation { get; init; }
}

/// <summary>#739: a radiação de uma supernova perto come a camada de ozônio, e o sol passa a queimar gente, bicho e lavoura até ela se refazer. A dose cai com o quadrado da
/// distância: a 26 anos-luz, quase metade do ozônio; a 200, nada que se note.</summary>
public sealed record NovaRadiation
{
    public static NovaRadiation Usual { get; } = new();

    /// <summary>A fração do ozônio que some com a explosão a <see cref="AtLy"/> anos-luz (0 = a radiação não faz nada).</summary>
    public double OzoneLoss { get; init; } = 0.47;
    public double AtLy { get; init; } = 26;

    /// <summary>Dias para o ozônio recuperar perto de dois terços do que perdeu.</summary>
    public double RecoveryDays { get; init; } = 1800;

    /// <summary>Com o ozônio todo perdido: quantos de cada cem morrem por ano a mais, e quanto da safra se perde.</summary>
    public double DeathsPerYear { get; init; } = 0.12;
    public double HarvestLoss { get; init; } = 0.5;

    /// <summary>A fração do ozônio que falta logo depois de uma explosão a <paramref name="distanceLy"/>; abaixo de um centésimo ninguém nota, e é zero.</summary>
    public double LossAt(double distanceLy) =>
        Math.Min(0.95, OzoneLoss * AtLy * AtLy / Math.Max(1e-6, distanceLy * distanceLy)) is >= 0.01 and var loss ? loss : 0;

    /// <summary>A que falta <paramref name="days"/> dias depois.</summary>
    public double LossAfter(double peak, double days) => days < 0 ? 0 : peak * CosmosMath.Exp(-days / RecoveryDays);
}

/// <summary>O céu como presságio: quanto cada sinal marca quem o vê (0 = ninguém repara). Escala o medo de <see cref="Sign"/>.</summary>
public sealed record OmenRules
{
    /// <summary>O que um eclipse total faz em quem não o esperava; e o impacto em quem sentiu o chão tremer.</summary>
    public LifeEventImpact Sign { get; init; } = new(45, Fear: 0.5);
    public LifeEventImpact Struck { get; init; } = new(85, Grief: 0.2, Fear: 0.9);
    public double SolarEclipse { get; init; } = 1;
    public double LunarEclipse { get; init; } = 0.4;
    public double Comet { get; init; } = 0.5;
    public double Aurora { get; init; } = 0.6;
    public double Supernova { get; init; } = 0.4;
    public double Approaching { get; init; } = 1;

    /// <summary>Fração do sol coberta em que o dia escurece a olho nu, e a magnitude a partir da qual um astro novo chama atenção.</summary>
    public double MinSunCovered { get; init; } = 0.9;
    public double BrightMagnitude { get; init; } = 2;

    /// <summary>Habilidade que explica o céu (id do cenário) e quanto do medo ela tira no máximo; nula = ninguém sabe explicar.</summary>
    public int? KnowledgeSkill { get; init; }
    public double KnowledgeCalm { get; init; } = 0.9;
}

public enum WorldEndCause { Supernova, StellarExpansion, GiantImpact, TidalBreakup }

/// <summary>Fim de um corpo ou de uma estrela: sempre com causa física e aviso. Declarados, mais os que a semente sorteia entre os mundos
/// habitados à volta do sistema de casa.</summary>
public sealed record WorldEndRules
{
    /// <summary>Mundos habitados que acabam por século a até <see cref="WithinLy"/> de casa. É escolha de ficção: ninguém mediu.</summary>
    public double PerCentury { get; init; } = 2;
    public double WithinLy { get; init; } = 500;
    public double MinWarningDays { get; init; } = 30;
    public double MaxWarningDays { get; init; } = 3650;

    /// <summary>Energia por área (J/m²) que esteriliza um mundo inteiro (ferve o oceano da Terra: Zahnle e Sleep).</summary>
    public double SterilizingJPerM2 { get; init; } = 1e13;
    public IReadOnlyList<WorldEndSpec> Declared { get; init; } = [];
}

public sealed record WorldEndSpec
{
    public string Id { get; init; } = "";

    /// <summary>Sistema (a estrela) ou corpo (<c>sistema_corpo</c>) que acaba.</summary>
    public string Target { get; init; } = "";
    public WorldEndCause Cause { get; init; }
    public double AtDay { get; init; }
    public double WarningDays { get; init; } = 365;

    /// <summary>Só no impacto gigante: massa (kg) e velocidade (km/s) do que bate.</summary>
    public double ImpactorMassKg { get; init; }
    public double ImpactorVelocityKmS { get; init; } = 20;

    /// <summary>#1369: quantos saem dali a tempo; nulo = o sorteio de <see cref="ExodusRules.PerEnd"/>. É o que um mundo que começa por uma chegada declara.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Sends { get; init; }
}

/// <summary>Viagem entre sistemas, com aceleração constante até o meio e freio no resto (ou até a velocidade máxima).</summary>
public sealed record VoyageSpec
{
    public string Id { get; init; } = "";
    public string? Name { get; init; }
    public string From { get; init; } = "";

    /// <summary>Corpo de destino; vazio = o planeta do mundo.</summary>
    public string To { get; init; } = "";
    public double DepartDay { get; init; }
    public double AccelerationG { get; init; } = 1;
    public double MaxVelocityC { get; init; } = 0.999;

    /// <summary>Onde pousa; nulo = sorteado pela semente.</summary>
    public double? Lat { get; init; }
    public double? Lon { get; init; }
}

/// <summary>#688 (fase 19): vida inteligente em outros mundos como agregado: uma conta por corpo, sem pessoa nem tick.</summary>
public sealed record LifeRules
{
    /// <summary>Chance de um mundo habitável com ar respirável ter uma civilização. É escolha de ficção: ninguém mediu.</summary>
    public double CivilizationChance { get; init; } = 0.1;

    /// <summary>Idade mínima da estrela (bilhões de anos), temperatura do chão (K) e pressão (kPa) que servem.</summary>
    public double MinAgeGyr { get; init; } = 3;
    public double MinSurfaceTempK { get; init; } = 260;
    public double MaxSurfaceTempK { get; init; } = 315;
    public double MinPressureKPa { get; init; } = 20;
    public double MaxPressureKPa { get; init; } = 1000;

    /// <summary>Gás que a vida respira e a fração mínima dele no ar.</summary>
    public string BreathableGas { get; init; } = "O2";
    public double MinGasShare { get; init; } = 0.1;

    /// <summary>Nível técnico de 0 ao último: o nome e a população (por mundo do tamanho da Terra) que ele sustenta.</summary>
    public IReadOnlyList<TechStage> Stages { get; init; } =
        [new("foraging", 1e5, 1e7), new("farming", 5e6, 5e8), new("industrial", 5e8, 5e9), new("spacefaring", 2e9, 2e10), new("interstellar", 5e9, 1e11)];

    /// <summary>Nível a partir do qual a civilização viaja entre estrelas, e a aceleração e a velocidade das naves.</summary>
    public int InterstellarStage { get; init; } = 4;
    public double ShipAccelerationG { get; init; } = 1;
    public double ShipMaxVelocityC { get; init; } = 0.999;
}

public sealed record TechStage(string Id, double MinPopulation, double MaxPopulation);

/// <summary>Civilização declarada num corpo, ou a que a semente deu.</summary>
public sealed record Civilization(string Species, double Population, int Stage);
