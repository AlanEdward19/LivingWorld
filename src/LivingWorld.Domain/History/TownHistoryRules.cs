namespace LivingWorld.Domain.History;

/// <summary>O que acontece com uma cidade e os moradores passam a contar (issue #827). Pesa pelo que muda na cidade, não por quantas pessoas o
/// evento cita. Nulo em <see cref="HistoryRules.Towns"/> = mundo salvo antes: a conta é só a das pessoas.</summary>
public sealed record TownHistoryRules
{
    public IReadOnlyList<TownEventRule> Events { get; init; } =
    [
        new() { Milestone = "founded", Weight = 0.9 },
        new() { Milestone = "absorbed", Weight = 0.9 },
        new() { Milestone = "outbreak_started", Weight = 0.7 },
        new() { Milestone = "technology_discovered", Weight = 0.6 },
        new() { Milestone = "famine", Weight = 0.75, MinPerYear = 3, MinShare = 0.02 },
        new() { Milestone = "thirst", Weight = 0.75, MinPerYear = 3, MinShare = 0.02 },
        new() { Milestone = "emigration", Weight = 0.55, MinPerYear = 3, MinShare = 0.05 },
    ];

    /// <summary>#987: o que o morador faz com a história que a cidade conta. Nulo = nada (mundo salvo antes).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public TownMemoryRules? Memory { get; init; }

    public static TownHistoryRules Default { get; } = new() { Memory = new() };

    /// <summary>A regra deste marco, ou nulo: a cidade não o conta.</summary>
    public TownEventRule? Of(string milestone)
    {
        for (int i = 0; i < Events.Count; i++)
            if (Events[i].Milestone == milestone) return Events[i];
        return null;
    }

    /// <summary>O primeiro campo errado, com o que se espera; nulo = tudo certo.</summary>
    public string? Problem()
    {
        if (Events is null || Events.Count > 50) return "Events: até 50 itens";
        for (int i = 0; i < Events.Count; i++)
        {
            if (Events[i] is null) return $"Events[{i}]: vazio";
            if (Events[i].Problem() is { } wrong) return $"Events[{i}].{wrong}";
            if (Of(Events[i].Milestone) != Events[i]) return $"Events[{i}].Milestone: '{Events[i].Milestone}' repetido";
        }
        return Memory?.Problem() is { } broken ? $"Memory.{broken}" : null;
    }
}

/// <summary>#987: quanto pesa, na escolha de ficar ou mudar de cidade, o que se conta dela. Suposições, sem fonte: a ordem de grandeza é a dos outros
/// pesos da mudança (o medo da doença, a estranheza de cultura). <see cref="DreadWeight"/>: a pior fome, sede ou surto que se conta (não a soma), que perde metade da
/// força a cada <see cref="DreadHalfLifeYears"/> anos. <see cref="PrideWeight"/>: a própria cidade que conta que nasceu ali e passou por uma crise.
/// <see cref="GrudgeWeight"/>: a cidade conta crime de alguém que mora lá, um ou dez. <see cref="TellAffection"/>: o afeto a partir do qual um
/// conhecido conta.</summary>
public sealed record TownMemoryRules
{
    /// <remarks>Medido com <c>civ-report</c> no <c>test-civilization</c> (3 vilas, 10 anos, sementes 1 a 6), mudanças por pessoa ao ano: 0,56 sem os contos,
    /// 0,75 com 0,3 e 0,96 com 1; ficou o menor dos dois. Acima de 0,32 o medo vence sozinho a margem de ida e volta da mudança (1,15 × 1,15).</remarks>
    public double DreadWeight { get; init; } = 0.3;
    public double DreadHalfLifeYears { get; init; } = 5;
    public double PrideWeight { get; init; } = 0.15;
    public double GrudgeWeight { get; init; } = 0.3;
    public double TellAffection { get; init; } = 20;

    /// <summary>O primeiro campo errado, com o que se espera; nulo = tudo certo.</summary>
    public string? Problem() =>
        DreadWeight is not (>= 0 and <= 10) ? "DreadWeight: de 0 a 10"
        : DreadHalfLifeYears is not (> 0 and <= 1000) ? "DreadHalfLifeYears: acima de 0, até 1000"
        : PrideWeight is not (>= 0 and <= 10) ? "PrideWeight: de 0 a 10"
        : GrudgeWeight is not (>= 0 and <= 10) ? "GrudgeWeight: de 0 a 10"
        : TellAffection is not (>= 0 and <= 100) ? "TellAffection: de 0 a 100" : null;
}

/// <summary>Um marco de cidade que vira fato. <see cref="Milestone"/>: o nome dele no registro de marcos. <see cref="Weight"/>: o quanto pesa, de 0 a 1,
/// comparado com <see cref="HistoryRules.SkeletonSignificanceThreshold"/>. No que vem em série (fome, sede, partidas), o ano inteiro é um
/// fato só, com a contagem, e só a partir de <see cref="MinPerYear"/> casos (nunca menos de dois) que sejam ao menos <see cref="MinShare"/> da cidade (de 0 a 1): três mortes são
/// fome numa aldeia, não numa capital. Quanto maior a parte atingida, mais pesa.</summary>
public sealed record TownEventRule
{
    public string Milestone { get; init; } = "";
    public double Weight { get; init; }
    public int MinPerYear { get; init; } = 1;
    public double MinShare { get; init; }

    /// <summary>O primeiro campo errado, com o que se espera; nulo = tudo certo.</summary>
    public string? Problem() =>
        string.IsNullOrWhiteSpace(Milestone) ? "Milestone: não pode ficar vazio"
        : Weight is not (>= 0 and <= 1) ? "Weight: de 0 a 1"
        : MinPerYear is < 1 or > 100_000 ? "MinPerYear: de 1 a 100000"
        : MinShare is not (>= 0 and <= 1) ? "MinShare: de 0 a 1" : null;
}
