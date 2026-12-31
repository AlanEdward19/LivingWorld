namespace LivingWorld.Domain.Population;

/// <summary>Posse comum como disputa de vontade, estranhamento de quem convive e reação (AD-197f, decisão do dono de 2026-11-23:
/// "ela tem que ser mais forte que o controle da pessoa"; "conduta e estranhamento real"; "nada hardcoded"). Dado de cenário. Os
/// números são escolhas do modelo, sem fonte; a forma é a que o dono pediu. Cada regra tem chave própria para o pareado
/// (<c>LW_AD197F=off|nowill|nostrange|noreact</c>).</summary>
public sealed record PossessionRules
{
    /// <summary>Disputa de vontade na posse comum (recusa por valores, cansaço, persuasão, expulsão, impedir a entrada).</summary>
    public bool WillContest { get; init; } = true;

    /// <summary>Quem convive estranha a conduta do corpo, o boato corre e, com evidência e crença do lugar, conclui possessão.</summary>
    public bool Strangeness { get; init; } = true;

    /// <summary>Quem conclui reage: apoia a pessoa (fortalece a vontade dela), vigia, ou ataca o corpo.</summary>
    public bool Reaction { get; init; } = true;

    // --- força do controle (jogador): cresce com o tempo de posse, a perícia de conduzir aquele corpo ---
    public double ControlBase { get; init; } = 40;
    public double ControlGrowth { get; init; } = 30;
    public int ControlGrowthHours { get; init; } = 168;

    // --- vontade e cansaço ---
    /// <summary>Resistência perdida por hora sob controle de força <see cref="ControlBase"/> (proporcional à força do controle).</summary>
    public double DrainPerHour { get; init; } = 0.5;

    /// <summary>Resistência recuperada por hora fora do controle, até a força de vontade.</summary>
    public double RecoverPerHour { get; init; } = 1.0;

    /// <summary>Peso do altruísmo no quanto ferir qualquer pessoa vai contra os valores (altruísmo 90 → 72).</summary>
    public double AltruismHarmWeight { get; init; } = 0.8;

    /// <summary>Recusa quando resistência × peso da ordem / 100 passa deste múltiplo da força do controle.</summary>
    public double RefuseFactor { get; init; } = 0.5;

    /// <summary>Vontade a partir deste múltiplo da força inicial do controle impede a entrada.</summary>
    public double PreventFactor { get; init; } = 2.2;

    /// <summary>Resistência acima deste múltiplo do controle em <see cref="ExpelChecks"/> checagens seguidas expulsa a posse.</summary>
    public double ExpelFactor { get; init; } = 1.6;
    public int ExpelChecks { get; init; } = 3;
    public int CheckEveryHours { get; init; } = 6;

    /// <summary>#63 (AD-366): resistência mínima para a pessoa retomar o próprio corpo quando o jogador sai. Abaixo dela a posse a
    /// esgotou: o corpo fica à toa, sem escolha (atordoada), até a vontade voltar a isso na checagem da posse. Um décimo da escala:
    /// escolha do modelo; o cenário troca.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? ResumeWillValue { get; init; }

    [System.Text.Json.Serialization.JsonIgnore] public double ResumeWill => Math.Clamp(ResumeWillValue ?? 10, 0, 100);

    /// <summary>Resistência que uma persuasão tira (na escala da amabilidade da pessoa), no máximo uma por hora.</summary>
    public double PersuadeAmount { get; init; } = 8;

    // --- estranhamento e descoberta ---
    /// <summary>Desvio de uma ação pedida fora do costume da pessoa naquela hora (rotina do ofício e da idade).</summary>
    public double OffRoutineDeviation { get; init; } = 15;

    /// <summary>Desvio mínimo de um golpe (cresce com o quanto ferir vai contra os valores da pessoa).</summary>
    public double StrikeDeviation { get; init; } = 30;

    /// <summary>Estranhamento a partir do qual o observador comenta (o boato chega a quem convive com ele, pela metade).</summary>
    public double RumorAt { get; init; } = 40;

    /// <summary>Estranhamento para concluir possessão em quem crê plenamente nela; dividido pela crença de quem estranha (#208: ela sai
    /// dos valores da pessoa, o alvo <c>belief.possession</c> da cultura).</summary>
    public double ConcludeAt { get; init; } = 100;

    /// <summary>Resíduo do mundo salvo antes da #208, que gravava aqui a crença do lugar: guardado só para ele abrir com o mesmo hash.
    /// Ninguém lê, e cenário que o declare é recusado: a crença é a da cultura (<c>belief.possession</c>).</summary>
    public double? Belief { get; init; }

    // --- reação ---
    /// <summary>Quem conclui e se importa com a pessoa a partir disto apoia: a resistência dela sobe <see cref="SupportBoost"/>.</summary>
    public double HelpCare { get; init; } = 50;
    public double SupportBoost { get; init; } = 15;

    /// <summary>Quem conclui sem se importar e com propensão à violência a partir disto ataca o corpo (briga e justiça de sempre).</summary>
    public double ViolentPropensity { get; init; } = 1.5;

    /// <summary>#954: por quantos minutos quem vai bater no corpo o procura antes de desistir e ficar de vigia (1 a 60). Dez: escolha do modelo;
    /// o cenário troca. Nulo no JSON enquanto vale o padrão.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? PursuitMinutesValue { get; init; }

    [System.Text.Json.Serialization.JsonIgnore] public int PursuitMinutes => PursuitMinutesValue ?? 10;

    /// <summary>#1059: por quantos minutos vale o lugar em que o corpo foi visto por último (1 a 1440); depois disso, quem o procura vai aonde ele costuma
    /// estar nessa hora: o trabalho ou a casa. Sessenta: escolha do modelo; o cenário troca. Nulo no JSON enquanto vale o padrão.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? SightingMinutesValue { get; init; }

    [System.Text.Json.Serialization.JsonIgnore] public int SightingMinutes => SightingMinutesValue ?? 60;

    /// <summary>#209: o que quem possui não sabe da vida da pessoa e quanto cada lacuna desvia. Nulo = a regra não existe neste mundo.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PossessionKnowledge? Knowledge { get; init; }

    /// <summary>#208: o ofício de tratar possessão e o ritual. Nulo = ninguém trata.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PossessionRite? Rite { get; init; }

    // --- ordens contra o que a pessoa valoriza (AD-197d) ---
    // Nulos no JSON enquanto valem o padrão: o mundo com regras de jogador declaradas guarda os bytes (e o hash) de antes.

    /// <summary>O quanto perder a casa fere cada um que mora nela (0..1), na conta do cuidado com cada um.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? HomeLossHarm { get; init; }

    /// <summary>Peso da aversão a risco (o apego à segurança do teto) quando a ordem tira a casa da pessoa (aversão 90 → 72).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? HomeValueWeight { get; init; }

    /// <summary>Sem preço do imóvel no cenário (<c>Pricing</c>), a parte da carteira do chefe que a casa compradora oferece (0..1).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? HouseOfferShare { get; init; }

    [System.Text.Json.Serialization.JsonIgnore] public double HomeLoss => HomeLossHarm ?? 0.8;
    [System.Text.Json.Serialization.JsonIgnore] public double HomeValue => HomeValueWeight ?? 0.8;
    [System.Text.Json.Serialization.JsonIgnore] public double OfferShare => HouseOfferShare ?? 0.5;

    /// <summary>#207: as frases e o vocabulário da pessoa presa; nulo = os padrão. Só apresentação.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PossessionMind? Mind { get; init; }

    public static readonly PossessionRules Default = new();

    public static readonly PossessionRules Off = new() { WillContest = false, Strangeness = false, Reaction = false };
}
