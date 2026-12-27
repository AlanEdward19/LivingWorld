using System.Text.Json.Serialization;
using LivingWorld.Domain.Cognition;

namespace LivingWorld.Domain.Population;

/// <summary>Pontos por traço, na ordem de <see cref="Personality"/>.</summary>
public sealed record TraitShift(
    double Extroversion = 0, double Agreeableness = 0, double Conscientiousness = 0, double EmotionalStability = 0, double Openness = 0,
    double Ambition = 0, double Loyalty = 0, double Altruism = 0, double Impulsivity = 0, double RiskAversion = 0)
{
    public double this[int trait] => trait switch
    {
        0 => Extroversion,
        1 => Agreeableness,
        2 => Conscientiousness,
        3 => EmotionalStability,
        4 => Openness,
        5 => Ambition,
        6 => Loyalty,
        7 => Altruism,
        8 => Impulsivity,
        _ => RiskAversion,
    };
}

/// <summary>Um nó da curva de maturação: quanto o traço médio mudou, em pontos, desde os 18 anos até <paramref name="Age"/>.</summary>
public readonly record struct MaturationNode(int Age, TraitShift Shift);

/// <summary>#150: como a personalidade nasce, amadurece e muda com a vida. É dado do cenário; nulo = <see cref="Default"/> e fora do snapshot.
/// <see cref="Disabled"/> volta ao de antes: traço uniforme ao nascer, fixo depois (fora a marca do AD-138).
/// <para>Fontes: o nascimento centrado segue o desvio dos inventários (BFI em adultos, 0,65–0,8 numa escala de 1 a 5, ou 16–20 em 100: Srivastava et al.
/// 2003). A curva por idade segue a meta-análise de Roberts, Walton e Viechtbauer (2006) para os cinco grandes (d × desvio), Josef et al. (2016) para o gosto
/// pelo risco e Sparrow et al. (2021) para o altruísmo. Ambição e lealdade são estimativa. O tamanho das marcas da vida é pequeno, como em Specht et
/// al. (2011) e Bleidorn et al. (2018).</para></summary>
public sealed record PersonalityRules
{
    /// <summary>Desvio-padrão, em pontos, de cada traço ao nascer, em torno de 50. 0 = o sorteio uniforme em [0,100] de antes.</summary>
    public double BirthSpread { get; init; } = 18;

    /// <summary>A mudança média por idade; vazio desliga. Entre dois nós, reta; depois do último, parada.</summary>
    public IReadOnlyList<MaturationNode> Maturation { get; init; } = DefaultMaturation;

    /// <summary>Quanto uma pessoa amadurece a mais ou a menos que a média (1 = de nada a duas vezes a curva; 0 = todos iguais).</summary>
    public double MaturationSpread { get; init; } = 1;

    /// <summary>O que cada acontecimento muda, para sempre; vazio desliga.</summary>
    public IReadOnlyDictionary<LifeEventKind, TraitShift> LifeShifts { get; init; } = DefaultLifeShifts;

    /// <summary>Negócio próprio que abre (sucesso no ofício) e que quebra.</summary>
    public TraitShift VentureOpened { get; init; } = new(Conscientiousness: 1, EmotionalStability: 1, Ambition: 2, RiskAversion: -1);
    public TraitShift VentureFailed { get; init; } = new(EmotionalStability: -2, Openness: -1, Ambition: -2, RiskAversion: 3);

    /// <summary>Ter crescido numa casa violenta (a lembrança viva de violência ao virar adulto, AD-154), além da marca de cada vez que apanhou ou viu.</summary>
    public TraitShift ViolentHome { get; init; } = new(Agreeableness: -4, EmotionalStability: -5, Loyalty: -2, Impulsivity: 4);

    /// <summary>Força (0–100) da lembrança de violência, ao virar adulto, a partir da qual a casa foi violenta.</summary>
    public double ViolentHomeMemory { get; init; } = 30;

    /// <summary>O que só um traço faz. Consciencioso aprende mais com a mesma prática (Barrick e Mount 1991); leal deixa o vínculo esfriar mais devagar;
    /// ambicioso paga mais treino do próprio ofício (Judge e Kammeyer-Mueller 2012); aberto passeia mais por onde não precisa ir; avesso ao risco guarda mais
    /// dias de comida (poupança por precaução, Kimball 1990); e a farra do dia do pagamento é do impulsivo, não de quem só desconta o futuro. O número é
    /// quanto o efeito varia de 50 a 100 (fração do valor médio); 0 desliga.</summary>
    public double ConscientiousLearning { get; init; } = 0.4;
    public double LoyalBonds { get; init; } = 0.8;
    public double AmbitiousTraining { get; init; } = 1;
    public double OpenStrolls { get; init; } = 1;
    public double CautiousPantry { get; init; } = 0.5;
    public bool ImpulsiveSplurge { get; init; } = true;

    /// <summary>Quem não segura o dinheiro: acima de <see cref="RecklessFrom"/> de impulsividade a reserva que a pessoa respeita encolhe, e em <see cref="RecklessAt"/>
    /// não sobra nenhuma: ela gasta até o fim, e quem quebra segue pelo fiado, pela dívida, pelo despejo e pelo favor que o mundo já tem. O número é quantos salários cabem, no
    /// máximo, na farra de um pagamento (quem herdou muito leva anos para acabar com tudo); 0 desliga. Sem número publicado: escolha do modelo.</summary>
    public double RecklessWagesPerPayday { get; init; } = 5;
    public int RecklessFrom { get; init; } = 60;
    public int RecklessAt { get; init; } = 85;

    /// <summary>0 em quem segura o dinheiro, 1 em quem gasta tudo.</summary>
    public double RecklessnessOf(Personality p) => RecklessWagesPerPayday == 0 ? 0 : Math.Clamp((p.Impulsivity - RecklessFrom) / (double)(RecklessAt - RecklessFrom), 0, 1);

    /// <summary>Quanto esticar a diferença entre duas pessoas para comparar com a de duas do sorteio uniforme, em que a semelhança que faz alguém gostar do outro
    /// foi calibrada: ali dois ao acaso diferem 33 pontos por traço; em sino, 1,13 desvio. Sem isto todos se pareciam, e todos se gostavam mais
    /// e acordavam à mesma hora.</summary>
    [JsonIgnore]
    public double GapScale => BirthSpread > 0 ? 100 / 3.0 / (1.1284 * BirthSpread) : 1;

    /// <summary>1 no traço médio; <paramref name="weight"/> a mais em 100 e a menos em 0.</summary>
    public static double Lean(double weight, int trait) => 1 + weight * (trait - 50) / 50.0;

    /// <summary>Teto, em pontos, do quanto um traço se afasta do de nascimento.</summary>
    public int MaxDrift { get; init; } = 30;

    [JsonIgnore]
    public bool Drifts => Maturation.Count > 0 || LifeShifts.Count > 0;

    public static IReadOnlyList<MaturationNode> DefaultMaturation { get; } =
    [
        new(18, new()),
        new(22, new(Extroversion: 2, Agreeableness: 1, Conscientiousness: 1, EmotionalStability: 2, Openness: 5, Ambition: 2, Impulsivity: -2)),
        new(30, new(Extroversion: 3, Agreeableness: 2, Conscientiousness: 5, EmotionalStability: 6, Openness: 6, Ambition: 3, Loyalty: 1, Altruism: 1, Impulsivity: -5, RiskAversion: 2)),
        new(40, new(Extroversion: 3, Agreeableness: 3, Conscientiousness: 9, EmotionalStability: 10, Openness: 6, Ambition: 2, Loyalty: 2, Altruism: 2, Impulsivity: -7, RiskAversion: 4)),
        new(60, new(Extroversion: 1, Agreeableness: 8, Conscientiousness: 13, EmotionalStability: 12, Openness: 5, Ambition: -4, Loyalty: 3, Altruism: 5, Impulsivity: -9, RiskAversion: 8)),
        new(75, new(Extroversion: -1, Agreeableness: 9, Conscientiousness: 14, EmotionalStability: 12, Openness: 1, Ambition: -8, Loyalty: 3, Altruism: 6, Impulsivity: -10, RiskAversion: 11)),
    ];

    public static IReadOnlyDictionary<LifeEventKind, TraitShift> DefaultLifeShifts { get; } = new Dictionary<LifeEventKind, TraitShift>
    {
        [LifeEventKind.Married] = new(Agreeableness: 1, Conscientiousness: 1, Loyalty: 2, Impulsivity: -1),
        [LifeEventKind.ChildBorn] = new(Conscientiousness: 1, Altruism: 1, RiskAversion: 1),
        [LifeEventKind.InventionWorked] = new(Openness: 2, Ambition: 1),
        [LifeEventKind.Famine] = new(Openness: -1, Altruism: -2, EmotionalStability: -1, RiskAversion: 2),
        [LifeEventKind.Violence] = new(Extroversion: -1, Agreeableness: -1, EmotionalStability: -2, RiskAversion: 1),
        [LifeEventKind.SexualAssault] = new(Extroversion: -3, Agreeableness: -1, EmotionalStability: -4, RiskAversion: 3),
        [LifeEventKind.Kidnapped] = new(Extroversion: -2, EmotionalStability: -3, RiskAversion: 3),
        [LifeEventKind.Punished] = new(Agreeableness: -1, EmotionalStability: -1, Loyalty: -1, RiskAversion: 2),
        [LifeEventKind.WronglyPunished] = new(Agreeableness: -3, EmotionalStability: -2, Loyalty: -3),
        [LifeEventKind.Betrayed] = new(Agreeableness: -1, Loyalty: -2),
        [LifeEventKind.AidReceived] = new(Altruism: 1),
    };

    public static PersonalityRules Default { get; } = new();

    public static PersonalityRules Disabled { get; } = new()
    {
        BirthSpread = 0,
        Maturation = [],
        LifeShifts = new Dictionary<LifeEventKind, TraitShift>(),
        VentureOpened = new(),
        VentureFailed = new(),
        ViolentHome = new(),
        ConscientiousLearning = 0,
        LoyalBonds = 0,
        AmbitiousTraining = 0,
        OpenStrolls = 0,
        CautiousPantry = 0,
        ImpulsiveSplurge = false,
        RecklessWagesPerPayday = 0,
    };

    /// <summary>A curva média de um traço, em pontos desde os 18, na idade dada.</summary>
    public double MeanShiftAt(int trait, double age)
    {
        if (Maturation.Count == 0 || age <= Maturation[0].Age) return 0;
        for (int i = 1; i < Maturation.Count; i++)
        {
            var (from, to) = (Maturation[i - 1], Maturation[i]);
            if (age < to.Age) return from.Shift[trait] + (to.Shift[trait] - from.Shift[trait]) * (age - from.Age) / (to.Age - from.Age);
        }
        return Maturation[^1].Shift[trait];
    }

    /// <summary>A pessoa comparada com a média da idade dela: cada traço sem o que a idade muda em todo mundo; o passo próprio, a marca da vida e o de nascimento ficam.
    /// Para a conta em que a idade já entra pelo corpo (o crime): a mesma idade não pesa duas vezes.</summary>
    public Personality AgainstPeers(Personality p, double age) =>
        Maturation.Count == 0 || age <= Maturation[0].Age ? p : TraitDrift.Map(p, (value, trait) => Math.Clamp((int)Math.Round(value - MeanShiftAt(trait, age)), 0, 100));

    public string? Validate()
    {
        if (BirthSpread is not (>= 0 and <= 30)) return "Psyche.Personality.BirthSpread: fora de [0,30]";
        if (MaturationSpread is not (>= 0 and <= 1)) return "Psyche.Personality.MaturationSpread: fora de [0,1]";
        if (MaxDrift is < 0 or > TraitDrift.Limit) return $"Psyche.Personality.MaxDrift: fora de [0,{TraitDrift.Limit}]";
        if (new[] { ConscientiousLearning, LoyalBonds, AmbitiousTraining, OpenStrolls, CautiousPantry }.Any(w => w is not (>= 0 and <= 1)))
            return "Psyche.Personality: o peso de um traço fica em [0,1]";
        if (RecklessWagesPerPayday is not (>= 0 and <= 100) || RecklessFrom < 0 || RecklessAt <= RecklessFrom) return "Psyche.Personality: quem não segura o dinheiro, faixa inválida";
        for (int i = 1; i < Maturation.Count; i++)
            if (Maturation[i].Age <= Maturation[i - 1].Age) return "Psyche.Personality.Maturation: idades em ordem crescente";
        return null;
    }
}

/// <summary>#150: o quanto cada traço já se afastou do de nascimento, num número só (6 bits por traço, −31 a 31). 0 = ninguém mudou. A personalidade
/// guardada na pessoa é sempre a de agora (leitura direta); a de nascimento, que os filhos herdam, sai da conta.</summary>
public static class TraitDrift
{
    public const int Limit = 31;
    private const int Bits = 6, Mask = 63;

    public static int Of(ulong drift, int trait)
    {
        int raw = (int)(drift >> (trait * Bits)) & Mask;
        return raw > Limit ? raw - 64 : raw;
    }

    public static ulong With(ulong drift, int trait, int value) =>
        drift & ~((ulong)Mask << (trait * Bits)) | (ulong)(value & Mask) << (trait * Bits);

    /// <summary>Os traços de nascimento de quem hoje é <paramref name="now"/>.</summary>
    public static Personality NatureOf(Personality now, ulong drift) => drift == 0 ? now : Map(now, (value, i) => Math.Clamp(value - Of(drift, i), 0, 100));

    /// <summary>Soma pontos inteiros a cada traço, até <paramref name="max"/> longe do de nascimento e dentro de [0,100].</summary>
    public static (Personality Now, ulong Drift) Shift(Personality now, ulong drift, Func<int, int> points, int max)
    {
        ulong moved = drift;
        var changed = Map(now, (value, i) =>
        {
            int had = Of(drift, i), wanted = Math.Clamp(had + points(i), -max, max);
            int next = Math.Clamp(value + wanted - had, 0, 100);
            moved = With(moved, i, had + next - value);
            return next;
        });
        return (changed, moved);
    }

    public static int TraitOf(Personality p, int trait) => trait switch
    {
        0 => p.Extroversion,
        1 => p.Agreeableness,
        2 => p.Conscientiousness,
        3 => p.EmotionalStability,
        4 => p.Openness,
        5 => p.Ambition,
        6 => p.Loyalty,
        7 => p.Altruism,
        8 => p.Impulsivity,
        _ => p.RiskAversion,
    };

    internal static Personality Map(Personality p, Func<int, int, int> of) => new(
        of(p.Extroversion, 0), of(p.Agreeableness, 1), of(p.Conscientiousness, 2), of(p.EmotionalStability, 3), of(p.Openness, 4),
        of(p.Ambition, 5), of(p.Loyalty, 6), of(p.Altruism, 7), of(p.Impulsivity, 8), of(p.RiskAversion, 9));
}
