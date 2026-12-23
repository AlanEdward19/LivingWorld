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
        new() { Milestone = "famine", Weight = 0.75, MinPerYear = 3 },
        new() { Milestone = "thirst", Weight = 0.75, MinPerYear = 3 },
        new() { Milestone = "emigration", Weight = 0.55, MinPerYear = 3 },
    ];

    public static TownHistoryRules Default { get; } = new();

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
            if (Events[i].Problem() is { } wrong) return $"Events[{i}].{wrong}";
            if (Of(Events[i].Milestone) != Events[i]) return $"Events[{i}].Milestone: '{Events[i].Milestone}' repetido";
        }
        return null;
    }
}

/// <summary>Um marco de cidade que vira fato. <see cref="Milestone"/>: o nome dele no registro de marcos. <see cref="Weight"/>: o quanto pesa, de 0 a 1,
/// comparado com <see cref="HistoryRules.SkeletonSignificanceThreshold"/>. No que vem em série (fome, sede, partidas), o ano inteiro é um
/// fato só, com a contagem, e só a partir de <see cref="MinPerYear"/> casos; quanto maior a parte da cidade atingida, mais pesa.</summary>
public sealed record TownEventRule
{
    public string Milestone { get; init; } = "";
    public double Weight { get; init; }
    public int MinPerYear { get; init; } = 1;

    /// <summary>O primeiro campo errado, com o que se espera; nulo = tudo certo.</summary>
    public string? Problem() =>
        string.IsNullOrWhiteSpace(Milestone) ? "Milestone: não pode ficar vazio"
        : Weight is not (>= 0 and <= 1) ? "Weight: de 0 a 1"
        : MinPerYear is < 1 or > 100_000 ? "MinPerYear: de 1 a 100000" : null;
}
