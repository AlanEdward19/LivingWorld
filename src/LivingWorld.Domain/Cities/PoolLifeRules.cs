using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Cities;

/// <summary>A vida resumida de quem está no agregado de uma cidade (#212): com quem mora e o que a cidade viveu. Cada parte é opcional; sem
/// nenhuma o mundo guarda nulo (fora do snapshot e do hash) e quem sai do agregado chega sozinho, como antes.</summary>
public sealed record PoolLifeRules
{
    public PoolFamilyRules? Families { get; init; }
    public PoolMemoryRules? Memories { get; init; }

    /// <summary>Alguma parte ligada.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Any => Families is not null || Memories is not null;

    public static PoolLifeRules Default { get; } = new() { Families = new PoolFamilyRules(), Memories = new PoolMemoryRules() };

    public static Result<PoolLifeRules> Validate(PoolLifeRules rules) =>
        (rules.Families?.Problem() is { } f ? $"PoolLife.Families.{f}" : rules.Memories?.Problem() is { } m ? $"PoolLife.Memories.{m}" : null) is { } field
            ? Result<PoolLifeRules>.Fail(field) : Result<PoolLifeRules>.Ok(rules);
}

/// <summary>As casas do agregado. Ninguém as guarda nem as visita por tick: a casa de um id reservado sai de uma conta sobre o próprio id, igual
/// toda vez. <see cref="SizeWeights"/>: o peso de cada tamanho de casa, de uma pessoa em diante. <see cref="CoupleShare"/>: das casas de duas
/// pessoas ou mais, quantas têm um casal (nas outras, um pai ou uma mãe com os filhos). A mãe (ou quem cria só) teve os filhos entre
/// <see cref="ParentMinAge"/> e <see cref="ParentMaxAge"/> anos; filho em casa passa de <see cref="ChildMaxAge"/> só quando a mãe já é
/// velha demais para um mais novo. <see cref="SpouseAgeSpread"/>: a maior diferença de idade do casal.</summary>
public sealed record PoolFamilyRules
{
    public IReadOnlyList<double> SizeWeights { get; init; } = [0.12, 0.2, 0.2, 0.18, 0.14, 0.1, 0.06];
    public double CoupleShare { get; init; } = 0.85;
    public int ParentMinAge { get; init; } = 16;
    public int ParentMaxAge { get; init; } = 40;
    public int ChildMaxAge { get; init; } = 22;
    public int SpouseAgeSpread { get; init; } = 5;

    /// <summary>O primeiro campo fora do intervalo, com o intervalo; nulo = tudo certo.</summary>
    public string? Problem() =>
        SizeWeights is not { Count: >= 1 and <= 12 } || SizeWeights.Any(w => !(w >= 0 && w <= 1000)) || SizeWeights.Sum() <= 0
            ? "SizeWeights: de 1 a 12 pesos, nenhum negativo, soma maior que 0"
        : CoupleShare is not (>= 0 and <= 1) ? "CoupleShare: de 0 a 1"
        : ParentMinAge is < 12 or > 30 ? "ParentMinAge: de 12 a 30"
        : ParentMaxAge <= ParentMinAge || ParentMaxAge > 60 ? "ParentMaxAge: maior que ParentMinAge, até 60"
        : ChildMaxAge is < 1 or > 60 ? "ChildMaxAge: de 1 a 60"
        : SpouseAgeSpread is < 0 or > 30 ? "SpouseAgeSpread: de 0 a 30" : null;
}

/// <summary>O que a cidade viveu vira lembrança de quem tinha <see cref="MinAgeYears"/> anos ou mais na época e morava lá. Cada
/// <see cref="PoolMemoryEvent"/> diz que fatos do registro da cidade contam; a pessoa guarda no máximo <see cref="MaxPerPerson"/>, as mais
/// recentes.</summary>
public sealed record PoolMemoryRules
{
    public int MinAgeYears { get; init; } = 7;
    public int MaxPerPerson { get; init; } = 6;

    public IReadOnlyList<PoolMemoryEvent> Events { get; init; } =
    [
        new PoolMemoryEvent { Kind = nameof(WorldEventKind.Starvation), MinPerYear = 3, Feeling = nameof(LifeEventKind.Famine), Text = "viveu a fome do ano {ano} em {cidade}, que matou {n}" },
        new PoolMemoryEvent { Kind = nameof(WorldEventKind.Disease), MinPerYear = 3, Feeling = nameof(LifeEventKind.HouseholdMemberIll), Text = "viveu a doença do ano {ano} em {cidade}, que matou {n}" },
        new PoolMemoryEvent { Kind = nameof(WorldEventKind.Homicide), MinPerYear = 5, Feeling = nameof(LifeEventKind.Violence), Text = "viveu a matança do ano {ano} em {cidade}, de {n} mortos" },
        new PoolMemoryEvent { Kind = nameof(WorldEventKind.AsteroidImpact), Text = "viu cair do céu o que atingiu {cidade} no ano {ano}", Importance = 90 },
    ];

    /// <summary>O primeiro campo errado, com o que se espera; nulo = tudo certo.</summary>
    public string? Problem()
    {
        if (MinAgeYears is < 0 or > 100) return "MinAgeYears: de 0 a 100";
        if (MaxPerPerson is < 1 or > 50) return "MaxPerPerson: de 1 a 50";
        if (Events is not { Count: >= 1 and <= 50 }) return "Events: de 1 a 50 itens";
        for (int i = 0; i < Events.Count; i++)
            if (Events[i].Problem() is { } wrong) return $"Events[{i}].{wrong}";
        return null;
    }
}

/// <summary>Um acontecimento da cidade que fica na memória: pelo menos <see cref="MinPerYear"/> fatos do tipo <see cref="Kind"/> no mesmo ano
/// (o que não tem lugar, como o que cai do céu, é de todas as cidades).
/// <see cref="Text"/> aceita <c>{ano}</c>, <c>{cidade}</c> e <c>{n}</c>; <see cref="Feeling"/> (um tipo de fato da vida) é a marca que ele
/// deixa na pessoa: a fome faz guardar mais comida, a violência traz medo.</summary>
public sealed record PoolMemoryEvent
{
    public string Kind { get; init; } = "";
    public int MinPerYear { get; init; } = 1;
    public string Text { get; init; } = "";
    public string? Feeling { get; init; }
    public int Importance { get; init; } = 75;

    /// <summary>O primeiro campo errado, com o que se espera; nulo = tudo certo.</summary>
    public string? Problem() =>
        !Enum.TryParse<WorldEventKind>(Kind, out _) || long.TryParse(Kind, out _) ? $"Kind: '{Kind}' não é um tipo de evento do mundo"
        : MinPerYear is < 1 or > 100_000 ? "MinPerYear: de 1 a 100000"
        : string.IsNullOrWhiteSpace(Text) || Text.Length > 200 ? "Text: de 1 a 200 letras"
        : Feeling is not null && (!Enum.TryParse<LifeEventKind>(Feeling, out var f) || f == LifeEventKind.None || long.TryParse(Feeling, out _))
            ? $"Feeling: '{Feeling}' não é um tipo de fato da vida"
        : Importance is < 1 or > 100 ? "Importance: de 1 a 100" : null;
}
