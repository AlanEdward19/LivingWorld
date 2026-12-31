namespace LivingWorld.Domain.Crime;

/// <summary>#164: o deslocamento real do crime. O ladrão anda até o alvo e pode ser visto no caminho; a família anda de casa em casa atrás de
/// quem foi levado; o espólio de que se ouviu falar e a peça inventada de outra casa entram entre os alvos. Nulo = o ato abstrato de antes.</summary>
public sealed record JourneyRules
{
    public bool Enabled { get; init; } = true;

    /// <summary>Até quantas horas de caminho (só a ida) o ladrão anda até um alvo.</summary>
    public double MaxTheftHours { get; init; } = 3;

    /// <summary>A que distância do caminho (células) alguém acordado pode notar quem passa, e a chance de notar.</summary>
    public int SightCells { get; init; } = 6;
    public double NoticeChance { get; init; } = 0.35;

    /// <summary>Sem testemunha do ato: chance de cada um que o viu no caminho ligar a passagem ao furto e apontá-lo.</summary>
    public double SightingSuspicion { get; init; } = 0.5;

    /// <summary>A busca a pé: horas por dia de cada parente, minutos em cada casa, chance de dar com o cativo na casa certa e idade mínima.</summary>
    public double SearchHoursPerDay { get; init; } = 2;
    public double SearchMinutesPerHouse { get; init; } = 20;
    public double SpotChance { get; init; } = 0.35;
    public int SearcherMinAgeYears { get; init; } = 14;

    /// <summary>O espólio no chão (AD-168) de que se sabe, por ver ou por ouvir (chance por dia de quem sabe contar a um conhecido), é alvo.</summary>
    public bool KnownLeavings { get; init; } = true;
    public double LeavingRumorPerDay { get; init; } = 0.2;

    /// <summary>A peça inventada de outra casa (AD-141) é alvo do furto de oportunidade; quanto vale, em moeda, a que não tem preço.</summary>
    public bool CraftedItems { get; init; } = true;
    public long CraftedItemValue { get; init; } = 15;

    /// <summary>O animal do rebanho de outra casa (#179) é alvo do furto de oportunidade. Vale o preço de venda, mas é vivo, grande e todos sabem de
    /// quem é: na escolha do alvo só esta parte do valor pesa. Na justiça vale inteiro.</summary>
    public bool Livestock { get; init; } = true;
    public double LivestockLure { get; init; } = 0.1;

    public string? Invalid() =>
        !(MaxTheftHours > 0) ? "MaxTheftHours: deve ser positivo"
        : SightCells < 0 ? "SightCells: deve ser >= 0"
        : ConductChecks.Chance(NoticeChance, nameof(NoticeChance)) ?? ConductChecks.Chance(SightingSuspicion, nameof(SightingSuspicion))
        ?? (!(SearchHoursPerDay > 0) ? "SearchHoursPerDay: deve ser positivo" : null)
        ?? (!(SearchMinutesPerHouse > 0) ? "SearchMinutesPerHouse: deve ser positivo" : null)
        ?? ConductChecks.Chance(SpotChance, nameof(SpotChance))
        ?? (SearcherMinAgeYears < 0 ? "SearcherMinAgeYears: deve ser >= 0" : null)
        ?? ConductChecks.Chance(LeavingRumorPerDay, nameof(LeavingRumorPerDay))
        ?? (CraftedItemValue < 1 ? "CraftedItemValue: deve ser >= 1" : null)
        ?? ConductChecks.Chance(LivestockLure, nameof(LivestockLure));
}

/// <summary>#164: o que a violência faz depois, na casa e na vila: a fuga de quem apanha, a agressividade aprendida na infância, a reação à
/// gravidez que veio de violência e, onde a norma permite, o casamento imposto a quem foi levado. Só estado e consequência. Nulo = como antes.</summary>
public sealed record AftermathRules
{
    public bool Enabled { get; init; } = true;

    /// <summary>Fuga de casa (filho, velho ou outro morador; o cônjuge tem a separação): chance por agressão no medo médio, teto, idade
    /// mínima e idade para partir sozinho para outro povoado. A agressão grave e a repetida pesam <see cref="FleeWorseFactor"/> cada.</summary>
    public double FleeChance { get; init; } = 0.15;
    public double FleeMaxChance { get; init; } = 0.6;
    public double FleeWorseFactor { get; init; } = 1.5;
    public int FleeMinAgeYears { get; init; } = 7;
    public int FleeAwayMinAgeYears { get; init; } = 16;

    /// <summary>Afeto mínimo (0..100) por quem não é parente para pedir abrigo.</summary>
    public double ShelterAffectionMin { get; init; } = 40;

    /// <summary>Agressividade aprendida: marca (0..100) que cada agressão sofrida ou vista na infância deixa, e quanto a marca cheia
    /// multiplica a propensão do adulto (1 + valor). Widom 1989: ~1,4 a 2 vezes mais crime violento (de memória; precisa de conferência).</summary>
    public int VictimMark { get; init; } = 20;
    public int WitnessMark { get; init; } = 10;
    public double LearnedGain { get; init; } = 1.0;

    /// <summary>Gravidez que veio de violência: quanto a norma culpa a mãe (0..1), chance base de ela não aceitar a criança e idade (dias) em
    /// que se decide. Não aceita, a criança vai para a casa que a acolhe; sem quem acolha, fica.</summary>
    public double ShameNorm { get; init; } = 0.6;
    public double RejectChance { get; init; } = 0.25;
    public int DecideAfterDays { get; init; } = 10;

    /// <summary>A norma manda o autor casar com a vítima (os dois adultos e livres). Desligado no padrão.</summary>
    public bool OffenderMustMarry { get; init; }

    /// <summary>A norma aceita o rapto como caminho para o casamento (os dois adultos e livres). Desligado no padrão. Depois de quantos dias,
    /// a chance por dia de a família ceder, a indenização paga a ela e a mágoa com que essa união começa.</summary>
    public bool BrideAbduction { get; init; }
    public int BrideAfterDays { get; init; } = 5;
    public double FamilyYieldsPerDay { get; init; } = 0.15;
    public long BridePrice { get; init; } = 40;
    public double ImposedUnionGrievance { get; init; } = 60;

    /// <summary>Idade mínima dos dois num casamento imposto: nunca menos de 18 anos, seja qual for a norma do cenário.</summary>
    public int ImposedUnionMinAgeYears { get; init; } = 18;

    public string? Invalid() =>
        ConductChecks.Chance(FleeChance, nameof(FleeChance)) ?? ConductChecks.Chance(FleeMaxChance, nameof(FleeMaxChance))
        ?? (!(FleeWorseFactor >= 1) ? "FleeWorseFactor: deve ser >= 1" : null)
        ?? (FleeMinAgeYears < 0 ? "FleeMinAgeYears: deve ser >= 0" : null)
        ?? (FleeAwayMinAgeYears < FleeMinAgeYears ? "FleeAwayMinAgeYears: deve ser >= FleeMinAgeYears" : null)
        ?? (ShelterAffectionMin is not (>= 0 and <= 100) ? "ShelterAffectionMin: deve estar entre 0 e 100" : null)
        ?? (VictimMark is < 0 or > 100 ? "VictimMark: deve estar entre 0 e 100" : null)
        ?? (WitnessMark is < 0 or > 100 ? "WitnessMark: deve estar entre 0 e 100" : null)
        ?? (!(LearnedGain >= 0) ? "LearnedGain: deve ser >= 0" : null)
        ?? ConductChecks.Chance(ShameNorm, nameof(ShameNorm)) ?? ConductChecks.Chance(RejectChance, nameof(RejectChance))
        ?? (DecideAfterDays < 1 ? "DecideAfterDays: deve ser >= 1" : null)
        ?? (BrideAfterDays < 1 ? "BrideAfterDays: deve ser >= 1" : null)
        ?? ConductChecks.Chance(FamilyYieldsPerDay, nameof(FamilyYieldsPerDay))
        ?? (BridePrice < 0 ? "BridePrice: deve ser >= 0" : null)
        ?? (ImposedUnionGrievance is not (>= 0 and <= 100) ? "ImposedUnionGrievance: deve estar entre 0 e 100" : null)
        ?? (ImposedUnionMinAgeYears < 18 ? "ImposedUnionMinAgeYears: deve ser >= 18" : null);
}

/// <summary>#164: o resgate negociado. O pedido cai com os dias até um piso, a família oferece o que tem, alguém de confiança pode levar a
/// conversa (e ganha uma parte do que foi pago) e há um prazo. Nulo = o tudo ou nada de antes.</summary>
public sealed record RansomTalksRules
{
    public bool Enabled { get; init; } = true;

    /// <summary>Quanto do pedido o sequestrador cede por dia de conversa (o dobro com intermediário) e o mínimo que aceita (fração do pedido).</summary>
    public double ConcessionPerDay { get; init; } = 0.06;
    public double AcceptShareMin { get; init; } = 0.4;

    /// <summary>Dias de conversa até o prazo: passado ele, o sequestrador não negocia mais e o cativeiro segue até o fim.</summary>
    public int DeadlineDays { get; init; } = 12;

    /// <summary>Chance por dia de a família achar quem faça a ponte, a confiança mínima nele (0..100) e a parte do que foi pago que fica com ele.</summary>
    public double BrokerPerDay { get; init; } = 0.2;
    public double BrokerTrustMin { get; init; } = 40;
    public double BrokerShare { get; init; } = 0.05;

    public string? Invalid() =>
        ConductChecks.Chance(ConcessionPerDay, nameof(ConcessionPerDay)) ?? ConductChecks.Chance(AcceptShareMin, nameof(AcceptShareMin))
        ?? (DeadlineDays < 1 ? "DeadlineDays: deve ser >= 1" : null)
        ?? ConductChecks.Chance(BrokerPerDay, nameof(BrokerPerDay))
        ?? (BrokerTrustMin is not (>= 0 and <= 100) ? "BrokerTrustMin: deve estar entre 0 e 100" : null)
        ?? ConductChecks.Chance(BrokerShare, nameof(BrokerShare));
}

/// <summary>#164: de quem a vizinhança foge. Com a regra, também de quem acabou de agredir, e dele foge até quem come ou trabalha. O que se
/// faz diante de quem está à beira da morte é da <see cref="Behavior.DyingInSightRules"/> (#1214). Nulo = só ela.</summary>
public sealed record DangerRules
{
    public bool Enabled { get; init; } = true;

    /// <summary>Por quantas horas depois da agressão quem agrediu é evitado.</summary>
    public int AggressorHours { get; init; } = 2;

    public string? Invalid() => AggressorHours < 1 ? "AggressorHours: deve ser >= 1" : null;
}

/// <summary>#164: a bebida como bem do mundo. O recurso e os lugares que a vendem são os que o cenário declara (a economia dele a produz); quem
/// tem folga sai à noite, paga, bebe e fica embriagado por algumas horas, com mais impulso para brigar. Nulo = mundo sem bebida.</summary>
public sealed record DrinkRules
{
    public bool Enabled { get; init; } = true;

    /// <summary>O recurso que é bebida e os tipos de local que a servem.</summary>
    public int ResourceId { get; init; }
    public IReadOnlyList<int> VenueLocationTypeIds { get; init; } = [];

    /// <summary>Saídas por semana da pessoa comum, quanto bebe em cada uma, quanto tempo fica, idade mínima e a moeda que guarda antes de gastar.</summary>
    public double OutingsPerWeek { get; init; } = 1.0;
    public int UnitsPerOuting { get; init; } = 1;
    public int StayHours { get; init; } = 2;
    public int MinAgeYears { get; init; } = 16;
    public long KeepCoin { get; init; } = 30;

    /// <summary>Horas de embriaguez, quanto ela multiplica a propensão à violência (1 + valor) e a chance de briga por saída (propensão 1).</summary>
    public int DrunkHours { get; init; } = 6;
    public double PropensityGain { get; init; } = 1.0;
    public double BrawlPerOuting { get; init; } = 0.0004;

    public string? Invalid() =>
        ResourceId < 1 ? "ResourceId: deve ser um recurso do cenário (>= 1)"
        : VenueLocationTypeIds is not { Count: > 0 } ? "VenueLocationTypeIds: declare ao menos um tipo de local"
        : !(OutingsPerWeek is >= 0 and <= 7) ? "OutingsPerWeek: deve estar entre 0 e 7"
        : UnitsPerOuting < 1 ? "UnitsPerOuting: deve ser >= 1"
        : StayHours < 1 ? "StayHours: deve ser >= 1"
        : MinAgeYears < 0 ? "MinAgeYears: deve ser >= 0"
        : KeepCoin < 0 ? "KeepCoin: deve ser >= 0"
        : DrunkHours < 1 ? "DrunkHours: deve ser >= 1"
        : !(PropensityGain >= 0) ? "PropensityGain: deve ser >= 0"
        : ConductChecks.Chance(BrawlPerOuting, nameof(BrawlPerOuting));
}

internal static class ConductChecks
{
    internal static string? Chance(double value, string field) => value is >= 0 and <= 1 ? null : $"{field}: deve estar entre 0 e 1";
}
