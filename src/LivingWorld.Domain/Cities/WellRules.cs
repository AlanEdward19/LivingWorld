namespace LivingWorld.Domain.Cities;

/// <summary>#194: poço e chafariz como obra decidida. Nenhum número aqui faz um poço nascer: ele nasce quando o tempo que a casa (ou a
/// cidade) deixa de gastar buscando água, em <see cref="StreetRules.PaybackYears"/> anos, vale mais que a obra, e quando alguém do lugar
/// sabe cavar (tecnologia de categoria <c>well</c>). Fontes e contas em <c>docs/domain/wells.md</c>.</summary>
public sealed record WellRules
{
    public static WellRules Default { get; } = new();

    // ---------------------------------------------------------------- a obra

    /// <summary>Metros até a água debaixo do chão no nível da nascente, e quantos a mais por degrau de altitude acima dela.</summary>
    public int BaseDepthM { get; init; } = 4;
    public int DepthPerAltitudeM { get; init; } = 1;
    public int MaxDepthM { get; init; } = 12;

    /// <summary>Horas-homem de cavar, içar a terra e escorar um metro de poço.</summary>
    public int HoursPerMeter { get; init; } = 20;

    /// <summary>Unidades do material de obra (o da casa: madeira) para escorar um metro.</summary>
    public int MaterialPerMeter { get; init; } = 1;

    /// <summary>Chafariz: horas do tanque, horas de vala e cano por célula de rota desde a nascente e material (tanque; por 10 células).</summary>
    public int FountainHours { get; init; } = 160;
    public int ConduitHoursPerCell { get; init; } = 3;
    public int FountainMaterial { get; init; } = 8;
    public int ConduitMaterialPer10Cells { get; init; } = 2;

    /// <summary>Eixo de habilidade da técnica a partir do qual a cidade sabe levar a água por cano (o chafariz).</summary>
    public int FountainSkillAxis { get; init; } = 5;

    /// <summary>Horas a mais do primeiro poço (tentativa e erro: ninguém sabe ainda), em milésimos da obra.</summary>
    public int TrialExtraPm { get; init; } = 500;

    /// <summary>Meses que quem encomendou espera, por obra seguida largada sem mão, antes de encomendar outra: quem chamou e ninguém veio não
    /// chama de novo no mês seguinte.</summary>
    public int RetryMonths { get; init; } = 6;

    // ---------------------------------------------------------------- o tempo que ele poupa

    /// <summary>Horas de encher o cântaro na nascente (concha, esperar a água assentar), num poço (içar o balde) e na bica do chafariz.</summary>
    public double SpringDrawHours { get; init; } = 0.10;
    public double WellDrawHours { get; init; } = 0.05;
    public double SpoutDrawHours { get; init; } = 0.03;

    /// <summary>Horas de fila por ida para cada casa que tira água na mesma fonte.</summary>
    public double QueueHoursPerHouse { get; init; } = 0.00125;

    // ---------------------------------------------------------------- a água

    /// <summary>Unidades que a fonte dá por dia com a condição cheia e fora da seca, e quantas cabem nela.</summary>
    public int WellUnitsPerDay { get; init; } = 500;
    public int WellCapacity { get; init; } = 400;
    public int FountainUnitsPerDay { get; init; } = 5000;
    public int FountainCapacity { get; init; } = 1500;

    /// <summary>A parte da água da região (0–1, <c>WeatherNow.SpringYield</c>) abaixo da qual um poço de 0 m seca, e quanto cada metro cavado
    /// desce esse ponto: o raso seca na estiagem forte, o fundo não.</summary>
    public double DryAtSurface { get; init; } = 0.45;
    public double DryPerMeter { get; init; } = 0.05;

    // ---------------------------------------------------------------- cuidar dele

    /// <summary>Milésimos de condição que o poço (escora, borda, limo) e o chafariz (cano) perdem por ano sem cuidado.</summary>
    public int WellDecayPmPerYear { get; init; } = 70;
    public int FountainDecayPmPerYear { get; init; } = 100;

    /// <summary>Condição abaixo da qual o dono pensa em consertar, e a parte da obra nova que o conserto da condição toda custa (‰).</summary>
    public int RepairBelowPm { get; init; } = 650;
    public int RepairCostPm { get; init; } = 500;

    /// <summary>Quanto a borda ruim deixa entrar da sujeira da volta: a sujeira da fonte cresce até este tanto com a condição em zero.</summary>
    public double FoulWhenWorn { get; init; } = 1.0;

    // ---------------------------------------------------------------- os vizinhos

    /// <summary>Generosidade (0–100) a partir da qual o dono deixa tirar de graça, e abaixo da qual não deixa ninguém tirar.</summary>
    public int FreeAltruism { get; init; } = 45;
    public int PrivateAltruism { get; init; } = 25;

    /// <summary>Preço de um cântaro no poço de quem cobra, em milésimos do jornal do dia (ao menos uma moeda).</summary>
    public int PricePmOfDayWage { get; init; } = 100;
}

// Parte de StreetRules — poço e chafariz (#194).
public sealed partial record StreetRules
{
    /// <summary>#194: poço e chafariz como obra decidida; nulo (<c>LW_194=off</c>): só a água da natureza, como antes.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WellRules? Wells { get; init; }
}
