namespace LivingWorld.Domain.Cities;

/// <summary>#218: uma parte do prédio que a técnica pode melhorar, declarada em dado: o que cada nível dá e quanto custa fazê-lo.
/// Nenhuma parte tem época: o nível chega quando a cidade o inventa ou aprende.</summary>
/// <param name="Key">Nome da parte (o dado escolhe).</param>
/// <param name="Look">O que o cliente desenha com ela: <c>wall</c>, <c>roof</c>, <c>window</c>, <c>hearth</c> ou <c>drain</c>.</param>
/// <param name="ShelterPm">Quanto do frio e do calor ela tira de quem mora, por nível, em milésimos.</param>
/// <param name="AirPm">Quanto da sujeira da casa ela tira (fumaça, umidade, despejo), por nível, em milésimos.</param>
/// <param name="Floors">Andares a mais que ela aguenta, por nível.</param>
/// <param name="Hours">Horas de obra por nível.</param>
/// <param name="Units">Unidades do material da casa por nível.</param>
public sealed record BuildingPart(string Key, string Look, int ShelterPm, int AirPm, int Floors, int Hours, int Units);

/// <summary>#218: a cidade evolui com o que inventa. A mesma conta (o que a parte vale para quem mora contra o que custa) leva a
/// inventar, a construir com a técnica nova e a reformar a casa velha. Ver <c>docs/domain/building-crafts.md</c>.</summary>
public sealed record BuildingCraftRules
{
    public IReadOnlyList<BuildingPart> Parts { get; init; } =
    [
        new("parede", "wall", 80, 20, 1, 320, 14),
        new("telhado", "roof", 100, 40, 0, 200, 10),
        new("abertura", "window", 40, 80, 0, 96, 5),
        new("fogo", "hearth", 90, 90, 0, 160, 8),
        new("escoamento", "drain", 0, 150, 0, 160, 6),
    ];

    /// <summary>Quantos níveis uma parte tem.</summary>
    public int Levels { get; init; } = 3;
    /// <summary>Horas a mais da primeira obra com a técnica (tentativa e erro), em milésimos.</summary>
    public int TrialExtraPm { get; init; } = 1000;
    /// <summary>Chance por ano de cada pessoa hábil do lugar ter a ideia do primeiro nível de uma parte que vale muito a pena; o nível N é
    /// N² vezes mais raro. Lugar com mais gente hábil inventa mais.</summary>
    public double IdeaPerMasterYear { get; init; } = 0.0015;
    /// <summary>Habilidade a mais que cada nível acima do primeiro pede de quem o inventa (0–100).</summary>
    public int SkillPerLevel { get; init; } = 15;
    /// <summary>Anos que a parte dura por nível: depois disso rende <see cref="WornPm"/> do que rendia nova.</summary>
    public int LifeYears { get; init; } = 30;
    public int WornPm { get; init; } = 300;
    /// <summary>A parte só é refeita com a mesma técnica quando rende menos que isto do que rendia nova, em milésimos.</summary>
    public int RepairBelowPm { get; init; } = 600;
    /// <summary>O que vale morar abrigado de todo o frio do lugar mais duro, e sem nenhuma sujeira, em dias de jornal por ano e morador.</summary>
    public int ShelterDaysPerYear { get; init; } = 20;
    public int AirDaysPerYear { get; init; } = 15;
    /// <summary>O que vale um andar a mais para a casa apertada, em dias de jornal por ano e por morador acima do que cabe.</summary>
    public int RoomDaysPerYear { get; init; } = 30;
    public double CrowdPerFloor { get; init; } = 5;
    /// <summary>Média mensal, em °C, dentro da qual o tempo não pesa em ninguém, e quantos graus fora dela dão o lugar mais duro.</summary>
    public double ComfortLowC { get; init; } = 14;
    public double ComfortHighC { get; init; } = 26;
    public double HarshC { get; init; } = 15;
    /// <summary>Parte máxima do frio, do calor e da sujeira que a casa tira.</summary>
    public int MaxShelterPm { get; init; } = 700;
    public int MaxAirPm { get; init; } = 700;
    /// <summary>Chance por mês de a família que vê vantagem encomendar a reforma, com todo o ganho e nenhum medo do risco.</summary>
    public double MonthlyChance { get; init; } = 0.03;
}

public sealed partial record StreetRules
{
    /// <summary>#218: a técnica de construção que se inventa; nulo = as casas ficam como sempre foram.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BuildingCraftRules? Crafts { get; init; }
}
