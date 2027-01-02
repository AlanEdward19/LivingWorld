using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Population;

/// <summary>#1191: o impacto que move o corpo, igual para golpe, disparo, explosão, corpo rápido, veículo, vento e desabamento. Quem empurra dá um
/// impulso (N·s); dividido pela massa vira velocidade, e a velocidade decide: balança, dá passos, cai ou é lançado. Bloco <c>Players.Impact</c>;
/// ausente, o golpe só tira saúde, no mesmo lugar.</summary>
public sealed record BodyImpactRules
{
    /// <summary>#1383: o que um mundo novo completa no bloco: o golpe comum não faz ninguém voar, e o idoso se firma menos.</summary>
    public BodyImpactRules ForNewWorld() => this with { BlowMps = BlowMps ?? 3.2, ElderFooting = ElderFooting ?? 0.8 };

    /// <summary>Impulso (N·s) por ponto de dano do golpe e do disparo: o soco comum (uns 18) faz dar um passo; o de quem é três vezes mais forte lança.</summary>
    public double MomentumPerHarm { get; init; } = 5;

    /// <summary>#1383: o mais rápido (m/s) que o golpe de uma pessoa leva outra: a mão e o tronco de quem bate não andam mais que isto. A força de um poder multiplica.
    /// Nulo (fora do JSON: o mundo salvo antes abre com o mesmo hash) = sem esse limite.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? BlowMps { get; init; }

    /// <summary>#1383: quanto do apoio de um adulto sobra a um idoso (0 a 1); nulo = todo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? ElderFooting { get; init; }

    /// <summary>O mesmo para o estouro, que empurra o corpo inteiro.</summary>
    public double BlastMomentumPerHarm { get; init; } = 12;

    /// <summary>A velocidade (m/s) a partir da qual um corpo de pé e firme balança, dá passos, cai e sai do chão.</summary>
    public double StaggerMps { get; init; } = 0.6;
    public double StepMps { get; init; } = 1.2;
    public double FallMps { get; init; } = 2.4;
    public double ThrowMps { get; init; } = 4;

    /// <summary>O mais rápido que um impulso leva um corpo (m/s).</summary>
    public double MaxMps { get; init; } = 40;

    /// <summary>Quanto da velocidade de quem é lançado vai para cima, para cada parte que vai para a frente.</summary>
    public double Lift { get; init; } = 0.45;

    /// <summary>Atrito do corpo que desliza no chão.</summary>
    public double Friction { get; init; } = 0.6;

    /// <summary>O choque até esta velocidade (m/s) não fere; acima, fere pela energia: tantos pontos por (m/s)² a mais.</summary>
    public double SafeMps { get; init; } = 3.5;
    public double HarmPerEnergy { get; init; } = 0.35;

    /// <summary>A parte do choque que a água deixa passar.</summary>
    public double WaterShare { get; init; } = 0.3;

    /// <summary>A partir deste choque (m/s) a pessoa pode desmaiar (certo no dobro dele), por este tempo.</summary>
    public double FaintMps { get; init; } = 7;
    public double FaintSeconds { get; init; } = 45;

    /// <summary>O tempo no chão até começar a se levantar: o mínimo e o que cada m/s de choque acrescenta (ms).</summary>
    public int DownMs { get; init; } = 1500;
    public int DownMsPerMps { get; init; } = 250;

    /// <summary>Até quantas vezes o raio do dano a explosão ainda empurra.</summary>
    public double BlastReach { get; init; } = 2;

    /// <summary>De até quantos metros alguém corre para acudir quem ficou desacordado (0 = ninguém).</summary>
    public double HelpMeters { get; init; } = 20;

    /// <summary>Quantos segundos da rajada um corpo aguenta antes de se segurar: o impulso do vendaval é a força do vento vezes isto.</summary>
    public double GustSeconds { get; init; } = 1;

    /// <summary>A massa (kg) do que cai em quem está no prédio que desaba.</summary>
    public double RubbleKg { get; init; } = 60;

    /// <summary>O que está errado, com o campo; nulo se vale.</summary>
    public string? Validate()
    {
        static string? Range(string field, double value, double min, double max) =>
            value >= min && value <= max ? null : FormattableString.Invariant($"Players.Impact.{field}: deve ficar entre {min} e {max}");
        return Range(nameof(MomentumPerHarm), MomentumPerHarm, 0, 10_000) ?? Range(nameof(BlowMps), BlowMps ?? 1, 0.1, 200) ?? Range(nameof(ElderFooting), ElderFooting ?? 1, 0.1, 1) ?? Range(nameof(BlastMomentumPerHarm), BlastMomentumPerHarm, 0, 10_000) ?? Range(nameof(StaggerMps), StaggerMps, 0.05, 50)
            ?? Range(nameof(StepMps), StepMps, StaggerMps, 50) ?? Range(nameof(FallMps), FallMps, StepMps, 50) ?? Range(nameof(ThrowMps), ThrowMps, FallMps, 50)
            ?? Range(nameof(MaxMps), MaxMps, ThrowMps, 200) ?? Range(nameof(Lift), Lift, 0, 3) ?? Range(nameof(Friction), Friction, 0.05, 5)
            ?? Range(nameof(SafeMps), SafeMps, 0, 50) ?? Range(nameof(HarmPerEnergy), HarmPerEnergy, 0, 100) ?? Range(nameof(WaterShare), WaterShare, 0, 1)
            ?? Range(nameof(FaintMps), FaintMps, 0.1, 200) ?? Range(nameof(FaintSeconds), FaintSeconds, 0, 3600) ?? Range(nameof(DownMs), DownMs, 0, 600_000)
            ?? Range(nameof(DownMsPerMps), DownMsPerMps, 0, 60_000) ?? Range(nameof(BlastReach), BlastReach, 1, 10) ?? Range(nameof(HelpMeters), HelpMeters, 0, 200)
            ?? Range(nameof(GustSeconds), GustSeconds, 0, 10) ?? Range(nameof(RubbleKg), RubbleKg, 0, 10_000);
    }
}

/// <summary>#1191: como o corpo respondeu ao impulso.</summary>
public enum ThrownHow { Stagger = 0, Step = 1, Fall = 2, Throw = 3 }

/// <summary>#1191: como o corpo percorre um trecho: no ar, deslizando no chão (freia até parar) ou saindo dali por si (da água, do vão, do telhado).</summary>
public enum ThrownLegKind { Air = 0, Slide = 1, Wade = 2 }

/// <summary>#1191: um trecho do trajeto, até o instante e o ponto (milésimos de célula, centímetros de altura). <see cref="Wall"/>: acaba num choque com
/// parede, telhado ou gente.</summary>
public sealed record ThrownLeg(ThrownLegKind Kind, long EndMs, long X, long Y, int Cm,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int ApexCm = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Wall = false);

/// <summary>#1191: o corpo movido por um impacto, do instante do impulso até se levantar. O trajeto inteiro sai da conta no começo: onde ele está agora é
/// leitura, nada roda por tick. Omitido enquanto ninguém o move.</summary>
public sealed record ThrownBody(ThrownHow How, string Cause, long StartMs, long LandMs, long UpMs, long FromX, long FromY, IReadOnlyList<ThrownLeg> Legs)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int FromCm { get; init; }

    /// <summary>O rumo do impulso, em milésimos (o vetor tem tamanho 1000).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int WayX { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int WayY { get; init; }

    /// <summary>Quem o empurrou; nulo = ninguém (o vento, o desabamento).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? By { get; init; }

    /// <summary>#1361: o mundo sabe quem foi (<see cref="By"/>), e ele não: não viu, não achou pista e ninguém lhe contou.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Unseen { get; init; }

    /// <summary>#1361: o fato que alguém viu e pode contar (a armadilha armada); nulo = ninguém viu.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? News { get; init; }

    /// <summary>#1426: o tipo de dano do disparo que o moveu (<see cref="ElementRules.Looks"/>); nulo fora disso. Só para dizer o que foi.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Element { get; init; }

    /// <summary>A velocidade que o impulso deu e a soma do que os choques do caminho ferem.</summary>
    public int Cmps { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Harm { get; init; }

    /// <summary>O choque mais forte (cm/s) e o prédio em que bateu.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int ShockCmps { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? Building { get; init; }

    /// <summary>Quem o empurrou se defendia: o que o choque faz não abre caso.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Defended { get; init; }

    /// <summary>Ficou desacordado.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Out { get; init; }

    /// <summary>Já parou, e o que o choque fez já foi feito.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Landed { get; init; }
}
