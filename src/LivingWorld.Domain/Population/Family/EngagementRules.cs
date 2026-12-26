using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Population.Family;

/// <summary>A paciência de quem espera o casamento (#1186). <c>UnionRules.EngagementWaitMonths</c> é o centro da faixa: a paciência de cada um é
/// ele vezes <c>e</c> elevado à soma dos pesos daqui, cada um vezes o que a pessoa vive agora (de −1 a 1, ou de 0 a 1). Refaz-se a cada
/// revisão, nunca se sorteia no começo. Bloco opcional <c>Engagement</c> do cenário; nulo em <see cref="FamilyRules.Engagement"/> = o padrão,
/// que não é gravado. Os pesos são escolha do modelo, sem medida publicada: <c>docs/domain/engagement.md</c>.</summary>
public sealed record EngagementRules
{
    /// <summary>Falso = só a norma, mais em quem é leal e menos em quem é impulsivo (#955), e todos desistem calados.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Dias entre uma revisão e outra de quem espera.</summary>
    public int ReviewDays { get; init; } = 7;

    /// <summary>O menor e o maior tempo, em meses, que alguém espera.</summary>
    public double MinMonths { get; init; } = 0.75;
    public double MaxMonths { get; init; } = 120;

    /// <summary>O que alonga: lealdade, afeto pelo outro e estabilidade.</summary>
    public double LoyaltyWeight { get; init; } = 0.7;
    public double AffectionWeight { get; init; } = 1.0;
    public double StabilityWeight { get; init; } = 0.35;

    /// <summary>O que encurta: impulsividade, ambição e a idade (de <see cref="AgeFrom"/> em diante, inteira <see cref="AgeSpanYears"/> anos depois).</summary>
    public double ImpulsivityWeight { get; init; } = 0.7;
    public double AmbitionWeight { get; init; } = 0.35;
    public double AgeWeight { get; init; } = 0.6;
    public int AgeFrom { get; init; } = 20;
    public int AgeSpanYears { get; init; } = 25;

    /// <summary>O momento: o luto adia a decisão; quem está grávida tem pressa (e o noivo da grávida espera mais); a casa em aperto e os pais que
    /// moram junto apressam; a mágoa cansa.</summary>
    public double GriefWeight { get; init; } = 0.5;
    public double PregnancyWeight { get; init; } = 0.8;
    public double PovertyWeight { get; init; } = 0.4;
    public double ParentsWeight { get; init; } = 0.25;
    public double HurtWeight { get; init; } = 1.2;

    /// <summary>Quanto a promessa sagrada (<see cref="PromiseCustom.Sacred"/>) alonga e a que vale pouco encurta.</summary>
    public double SacredWeight { get; init; } = 1.0;

    /// <summary>Parte da paciência gasta em que a pessoa pergunta, cobra, se magoa e dá o ultimato. Desiste na paciência inteira.</summary>
    public double AskAt { get; init; } = 0.25;
    public double PressAt { get; init; } = 0.5;
    public double HurtAt { get; init; } = 0.7;
    public double UltimatumAt { get; init; } = 0.85;

    /// <summary>Dias que o ultimato dá, no mínimo, antes do fim.</summary>
    public int UltimatumDays { get; init; } = 14;

    /// <summary>Mágoa (0 a 100) de quem é deixado esperando e o afeto que ela tira; pesa mais em quem é menos estável.</summary>
    public double HurtBlow { get; init; } = 35;
    public double HurtAffectionLoss { get; init; } = 10;

    /// <summary>Fração da mágoa que passa por mês, e a parte dela que a pessoa leva para o noivado seguinte.</summary>
    public double HurtFadePerMonth { get; init; } = 0.05;
    public double OldHurtShare { get; init; } = 0.6;

    /// <summary>O que a promessa vale para toda cultura sem costume próprio em <see cref="Cultures"/>.</summary>
    public PromiseCustom Common { get; init; } = new();

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PromiseCustom>? Cultures { get; init; }

    public static EngagementRules Default { get; } = new();

    public PromiseCustom Of(int culture)
    {
        foreach (var own in Cultures ?? [])
            if (own.Culture == culture) return own;
        return Common;
    }

    /// <summary>Erro que cita o campo, ou nulo.</summary>
    public string? Validate()
    {
        if (ReviewDays is < 1 or > 90) return "Engagement.ReviewDays: fora de [1,90]";
        if (!(MinMonths > 0 && MinMonths <= 1200)) return "Engagement.MinMonths: fora de (0,1200]";
        if (!(MaxMonths >= MinMonths && MaxMonths <= 1200)) return "Engagement.MaxMonths: deve estar entre MinMonths e 1200";
        foreach (var (name, weight) in new[]
        {
            (nameof(LoyaltyWeight), LoyaltyWeight), (nameof(AffectionWeight), AffectionWeight), (nameof(StabilityWeight), StabilityWeight),
            (nameof(ImpulsivityWeight), ImpulsivityWeight), (nameof(AmbitionWeight), AmbitionWeight), (nameof(AgeWeight), AgeWeight),
            (nameof(GriefWeight), GriefWeight), (nameof(PregnancyWeight), PregnancyWeight), (nameof(PovertyWeight), PovertyWeight),
            (nameof(ParentsWeight), ParentsWeight), (nameof(HurtWeight), HurtWeight), (nameof(SacredWeight), SacredWeight),
        })
            if (!(weight >= 0 && weight <= 5)) return $"Engagement.{name}: fora de [0,5]";
        if (AgeFrom is < 0 or > 120) return "Engagement.AgeFrom: fora de [0,120]";
        if (AgeSpanYears is < 1 or > 120) return "Engagement.AgeSpanYears: fora de [1,120]";
        double before = 0;
        foreach (var (name, at) in new[] { (nameof(AskAt), AskAt), (nameof(PressAt), PressAt), (nameof(HurtAt), HurtAt), (nameof(UltimatumAt), UltimatumAt) })
        {
            if (!(at >= before && at <= 1)) return $"Engagement.{name}: deve crescer de AskAt a UltimatumAt, em [0,1]";
            before = at;
        }
        if (UltimatumDays is < 0 or > 3650) return "Engagement.UltimatumDays: fora de [0,3650]";
        if (!(HurtBlow >= 0 && HurtBlow <= 100)) return "Engagement.HurtBlow: fora de [0,100]";
        if (!(HurtAffectionLoss >= 0 && HurtAffectionLoss <= 100)) return "Engagement.HurtAffectionLoss: fora de [0,100]";
        if (!(HurtFadePerMonth >= 0 && HurtFadePerMonth <= 1)) return "Engagement.HurtFadePerMonth: fora de [0,1]";
        if (!(OldHurtShare >= 0 && OldHurtShare <= 1)) return "Engagement.OldHurtShare: fora de [0,1]";
        if (Common.Validate("Engagement.Common") is { } common) return common;
        var seen = new HashSet<int>();
        foreach (var own in Cultures ?? [])
        {
            if (own.Culture <= 0) return "Engagement.Cultures: Culture deve ser > 0";
            if (!seen.Add(own.Culture)) return $"Engagement.Cultures: cultura {own.Culture} repetida";
            if (own.Validate($"Engagement.Cultures[{own.Culture}]") is { } error) return error;
        }
        return null;
    }
}

/// <summary>O que a promessa de casamento vale numa cultura (#1186).</summary>
public sealed record PromiseCustom
{
    /// <summary>Cultura a que o costume pertence (0 no comum).</summary>
    public int Culture { get; init; }

    /// <summary>De 0 (promessa se desfaz à toa) a 1 (é sagrada); 0,5 não muda a espera.</summary>
    public double Sacred { get; init; } = 0.5;

    /// <summary>Confiança e respeito (0 a 100) que a família de quem foi deixado perde por quem rompeu, com a promessa sagrada de todo.</summary>
    public double BreakCost { get; init; } = 40;

    internal string? Validate(string field)
    {
        if (!(Sacred >= 0 && Sacred <= 1)) return $"{field}.Sacred: fora de [0,1]";
        if (!(BreakCost >= 0 && BreakCost <= 100)) return $"{field}.BreakCost: fora de [0,100]";
        return null;
    }
}

/// <summary>Até onde foi quem espera (#1186): sobe um degrau por revisão, e o outro vê cada um chegar.</summary>
public enum EngagementStage
{
    Waiting,
    Asked,
    Pressed,
    Hurt,
    Ultimatum,

    /// <summary>Desistiu do noivado.</summary>
    GaveUp,

    /// <summary>O outro cansou de esperar por ele.</summary>
    WasLeft,
}

/// <summary>O que mais pesou em quem desistiu (#1186).</summary>
public enum EngagementMotive
{
    Cansaco,
    PoucoAfeto,
    Temperamento,
    Ambicao,
    Idade,
    Gravidez,
    Aperto,
    Familia,
    Magoa,
}

/// <summary>A espera de uma pessoa pelo casamento (#1186): por quem, os dias já esperados, a mágoa (0 a 100), o degrau e desde quando, a última
/// revisão em que esperava (0 = estava parada) e, no fim, o que mais pesou.</summary>
public sealed record EngagementState(
    long With, int WaitedDays = 0, double Hurt = 0, EngagementStage Stage = EngagementStage.Waiting, long StageTick = 0, long SeenTick = 0,
    EngagementMotive? Motive = null)
{
    [JsonIgnore] public bool Over => Stage is EngagementStage.GaveUp or EngagementStage.WasLeft;
}
