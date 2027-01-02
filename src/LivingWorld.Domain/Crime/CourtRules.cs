namespace LivingWorld.Domain.Crime;

/// <summary>Como a cidade escolhe quem preside a corte (#165).</summary>
public enum JudgeChoice
{
    /// <summary>Segue <see cref="JusticeRules.Authority"/>: a assembleia escolhe o mais respeitado; o senhor é o mais rico, e o herdeiro o sucede.</summary>
    ByAuthority = 0,
    MostRespected = 1,
    Richest = 2,
    Eldest = 3,
}

/// <summary>A corte como gente e a pena proporcional (#165): quem julga é uma pessoa, com parentes, afetos, mágoas e medo; a guarda é um
/// ofício da cidade, pago pelo caixa dela; o acusado espera preso ou solto por fiança; a pena cresce com o dano e a reincidência e
/// cai com a fome; há perdão, apelação, asilo e o banido que volta escondido; a vítima que calou pode denunciar depois; a má fama
/// pesa no emprego, no casamento e na ajuda. Nulo em <see cref="CrimeRules.Court"/> = o mundo de antes, com o mesmo hash.
/// Números sem fonte firme: precisam de conferência (<c>docs/domain/court-and-prison.md</c>).</summary>
public sealed record CourtRules
{
    public bool Enabled { get; init; } = true;

    public JudgeChoice Judge { get; init; } = JudgeChoice.ByAuthority;

    /// <summary>Quanto o que o juiz sente pesa na condenação (0 = juiz imparcial; 1 = o peso inteiro dos quatro abaixo).</summary>
    public double Partiality { get; init; } = 1.0;

    /// <summary>Somas à chance de condenar: parente do acusado (tira) ou da vítima (põe), afeto pelo acusado (tira), mágoa dele (põe) e
    /// medo da fama violenta dele (tira).</summary>
    public double KinBias { get; init; } = 0.35;
    public double AffectionBias { get; init; } = 0.15;
    public double GrudgeBias { get; init; } = 0.25;
    public double FearBias { get; init; } = 0.2;

    /// <summary>Guardas que a cidade quer por 100 moradores, a parte do menor salário que cada um recebe por mês do caixa dela e de quantos
    /// em quantos dias o posto é revisto e pago. Sem caixa para pagar, não há guarda.</summary>
    public double GuardsPerHundred { get; init; } = 1.0;
    public double GuardWageShare { get; init; } = 0.25;
    public int GuardReviewDays { get; init; } = 30;

    /// <summary>#1504: os lugares da polícia (<c>Workplaces[].LocationTypeId</c>). A cidade que tem um deles tem por guarda quem tem cargo lá, pago pelo cargo. Nulo = só a regra de cima.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<int>? GuardPlaces { get; init; }

    /// <summary>Com 1 guarda por 100 moradores: quanto cai o sucesso do furto, a chance de a ronda passar na hora do crime (testemunha e
    /// aparta a briga) e a de prender o denunciado que não foi pego no ato. Crescem com a densidade, até <see cref="GuardCeiling"/>.</summary>
    public double GuardTheftEffect { get; init; } = 0.2;
    public double RoundChance { get; init; } = 0.15;
    public double GuardArrestChance { get; init; } = 0.6;
    public double GuardCeiling { get; init; } = 0.9;

    /// <summary>Sem guarda por perto, a chance de os vizinhos segurarem o acusado de crime grave que duas ou mais pessoas viram.</summary>
    public double CrowdArrestChance { get; init; } = 0.3;

    /// <summary>Fiança: vezes o que o acusado pode vir a dever (nunca menos que <see cref="BailMinCoin"/>), a chance de a família pagar e a
    /// de quem saiu sob fiança fugir antes da corte (a fiança se perde para a cidade).</summary>
    public double BailMultiple { get; init; } = 2.0;
    public long BailMinCoin { get; init; } = 20;
    public double BailPayChance { get; init; } = 0.7;
    public double BailFleeChance { get; init; } = 0.05;

    /// <summary>Pena: as faixas de gravidade (soma do dano, da reincidência e do desconto da fome, vezes o rigor de quem julga) em que a
    /// restituição vira trabalho, o trabalho vira cadeia, a cadeia vira açoite e o açoite vira banimento.</summary>
    public double LabourFrom { get; init; } = 0.8;
    public double JailFrom { get; init; } = 1.6;
    public double FlogFrom { get; init; } = 2.6;
    public double BanishFrom { get; init; } = 3.8;
    public double PriorWeight { get; init; } = 0.6;
    public double HungerMitigation { get; init; } = 1.0;

    /// <summary>Quem furtou por fome nunca passa do trabalho, e o banimento só vem depois de tantas condenações (o ladrão grave).</summary>
    public int BanishAfterConvictions { get; init; } = 4;
    public int LabourDays { get; init; } = 15;
    public int JailDaysMin { get; init; } = 10;
    public int JailDaysMax { get; init; } = 40;

    /// <summary>Dias de comida que a cidade compra para a casa de quem furtou por fome, junto com a sentença (até onde o caixa dá).</summary>
    public int ReliefDays { get; init; } = 14;

    /// <summary>Quanto cada sentença puxa o costume da cidade (o rigor das próximas) para o rigor de quem a deu.</summary>
    public double CustomPull { get; init; } = 0.1;

    /// <summary>Perdão: base, o que o vínculo e a boa fama somam e o que a família paga soma; o perdão troca a pena pela de um degrau abaixo.
    /// Apelação: chance de pedir quando a prova é fraca (no máximo uma testemunha, sem flagrante) e a pena é de cadeia para cima.</summary>
    public double PardonBase { get; init; } = 0.05;
    public double PardonBond { get; init; } = 0.3;
    public double PardonRegard { get; init; } = 0.2;
    public double PardonPaid { get; init; } = 0.25;
    public long PardonFee { get; init; } = 60;
    public double AppealChance { get; init; } = 0.5;

    /// <summary>Tipo de local que dá asilo ao acusado que foge (nulo = o cenário não tem), por quantos dias; depois ele se entrega ou deixa a terra.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? AsylumLocationTypeId { get; init; }
    public int AsylumDays { get; init; } = 40;
    public double AsylumSurrenderChance { get; init; } = 0.5;

    /// <summary>Fora da lei: chance por ano de o banido voltar escondido para a casa dos seus, quantas vezes, a chance por dia de ser
    /// reconhecido e a de o juiz perdoar quem volta (antes do vínculo e da fama).</summary>
    public double OutlawReturnPerYear { get; init; } = 0.15;
    public int OutlawMaxReturns { get; init; } = 1;
    public double OutlawSpottedPerDay { get; init; } = 0.01;
    public double OutlawPardonChance { get; init; } = 0.25;

    /// <summary>Denúncia tardia do crime contra a pessoa: quantos dias o caso calado espera, de quantos em quantos dias a vítima repensa, a
    /// chance de cada vez, quanto o medo que caiu soma e quanto multiplica saber de nova testemunha ou de outra vítima do mesmo autor.</summary>
    public int LateCaseLifeDays { get; init; } = 1095;
    public int LateEveryDays { get; init; } = 30;
    public double LateReportChance { get; init; } = 0.004;
    public double LateCourageGain { get; init; } = 3.0;
    public double LateWitnessFactor { get; init; } = 6.0;

    /// <summary>Peso da má fama (0..1) na vida: o patrão que recusa no mês, o noivado que se desfaz e a ajuda que não vem (quem tem criança em
    /// casa perde metade). A fama violenta conta <see cref="ViolentFameFactor"/> vezes no emprego e no casamento.</summary>
    public double HireRefusal { get; init; } = 0.8;
    public double MarriageRefusal { get; init; } = 0.7;
    public double AidRefusal { get; init; } = 0.6;
    public double ViolentFameFactor { get; init; } = 1.3;

    /// <summary>#1258: o costume de deixar o lactente em casa quando a mãe é presa. Falso (o costume documentado): ele vai com ela para a
    /// cela e volta com ela. Fora do mundo salvo enquanto falso.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool NurslingStaysHome { get; init; }

    /// <summary>#1023: as penas da época; nulo (fora do mundo salvo) = todas, com a cadeia de <see cref="JailDaysMin"/> a <see cref="JailDaysMax"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PenaltyRules? Penalties { get; init; }

    /// <summary>#1022: a visita a quem está preso; nulo (fora do mundo salvo) = ninguém vai, e o preso segue convivendo com a casa à distância.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public VisitRules? JailVisits { get; init; }

    /// <summary>#1020: o turno e a ronda da guarda no mapa e a hora da corte; nulo (fora do mundo salvo) = a ronda como chance por densidade.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PatrolRules? Patrol { get; init; }

    /// <summary>#1247: a fuga de quem tem um poder que o tira da cela; nulo = <see cref="JailBreakRules.Default"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public JailBreakRules? Breakout { get; init; }

    /// <summary>O primeiro campo fora da faixa, com o nome dele, ou nulo se todos valem.</summary>
    public string? Invalid()
    {
        foreach (var (name, value) in new[]
        {
            (nameof(Partiality), Partiality), (nameof(KinBias), KinBias), (nameof(AffectionBias), AffectionBias), (nameof(GrudgeBias), GrudgeBias),
            (nameof(FearBias), FearBias), (nameof(GuardWageShare), GuardWageShare), (nameof(GuardTheftEffect), GuardTheftEffect),
            (nameof(RoundChance), RoundChance), (nameof(GuardArrestChance), GuardArrestChance), (nameof(GuardCeiling), GuardCeiling), (nameof(CrowdArrestChance), CrowdArrestChance),
            (nameof(BailPayChance), BailPayChance), (nameof(BailFleeChance), BailFleeChance), (nameof(CustomPull), CustomPull),
            (nameof(PardonBase), PardonBase), (nameof(PardonBond), PardonBond), (nameof(PardonRegard), PardonRegard), (nameof(PardonPaid), PardonPaid),
            (nameof(AppealChance), AppealChance), (nameof(AsylumSurrenderChance), AsylumSurrenderChance), (nameof(OutlawReturnPerYear), OutlawReturnPerYear),
            (nameof(OutlawSpottedPerDay), OutlawSpottedPerDay), (nameof(OutlawPardonChance), OutlawPardonChance), (nameof(LateReportChance), LateReportChance),
            (nameof(HireRefusal), HireRefusal), (nameof(MarriageRefusal), MarriageRefusal), (nameof(AidRefusal), AidRefusal),
        })
            if (value is not (>= 0 and <= 1)) return $"{name}: fora de [0,1]";
        if (Breakout?.Invalid() is { } breakout) return $"{nameof(Breakout)}.{breakout}";
        foreach (var (name, value) in new[]
        {
            (nameof(GuardsPerHundred), GuardsPerHundred), (nameof(BailMultiple), BailMultiple), (nameof(LabourFrom), LabourFrom), (nameof(PriorWeight), PriorWeight),
            (nameof(HungerMitigation), HungerMitigation), (nameof(LateCourageGain), LateCourageGain), (nameof(LateWitnessFactor), LateWitnessFactor),
            (nameof(ViolentFameFactor), ViolentFameFactor), (nameof(BailMinCoin), BailMinCoin), (nameof(PardonFee), PardonFee),
            (nameof(LabourDays), LabourDays), (nameof(ReliefDays), ReliefDays), (nameof(OutlawMaxReturns), OutlawMaxReturns), (nameof(BanishAfterConvictions), BanishAfterConvictions),
        })
            if (!(value >= 0 && double.IsFinite(value))) return $"{name}: não pode ser negativo";
        foreach (var (name, value) in new[] { (nameof(GuardReviewDays), GuardReviewDays), (nameof(JailDaysMin), JailDaysMin), (nameof(AsylumDays), AsylumDays), (nameof(LateCaseLifeDays), LateCaseLifeDays), (nameof(LateEveryDays), LateEveryDays) })
            if (value < 1) return $"{name}: deve ser >= 1";
        if (!(JailFrom >= LabourFrom)) return $"{nameof(JailFrom)}: menor que {nameof(LabourFrom)}";
        if (!(FlogFrom >= JailFrom)) return $"{nameof(FlogFrom)}: menor que {nameof(JailFrom)}";
        if (!(BanishFrom >= FlogFrom)) return $"{nameof(BanishFrom)}: menor que {nameof(FlogFrom)}";
        if (JailDaysMax < JailDaysMin) return $"{nameof(JailDaysMax)}: menor que {nameof(JailDaysMin)}";
        return Enum.IsDefined(Judge) ? null : $"{nameof(Judge)}: valor desconhecido";
    }
}
