using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Cities;

/// <summary>#205: o corte com ferramenta de verdade. Nulo em <see cref="StreetRules.Felling"/> = o corte de antes (mão sem ferramenta, mesmo tempo
/// para todos). O tempo de cortar uma carga (<c>HouseGatherHours</c>) é o de um adulto comum com ferramenta de metal num carvalho de porte médio; a
/// ferramenta, a prática, o corpo, a espécie e o porte da árvore o mudam. Fontes e escolhas em <c>docs/domain/works-labour.md</c>.</summary>
public sealed record FellingRules
{
    /// <summary>Recurso que é a ferramenta de corte; nulo = a do catálogo da economia (<c>EconomyCatalog.IsTool</c>, a de menor id). Mundo cuja
    /// economia não tem ferramenta nenhuma corta como antes: não há o que ter, emprestar nem comprar.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ToolResourceId { get; init; }

    /// <summary>Quantas vezes mais demora sem ela (pedra lascada, cunha de pau): 5,1, a menor das razões pedra:aço medidas em Saraydar e Shimada (1971).</summary>
    public double UntooledFactor { get; init; } = 5.1;

    /// <summary>Desgaste do corte sobre o do trabalho do campo da mesma ferramenta (<c>ToolUse.WearPerWorkerYear</c> ÷ horas do ano de trabalho).</summary>
    public double WearScale { get; init; } = 1;

    /// <summary>A prática de obra (<see cref="StreetRules.WorkSkillId"/>) tira até esta parte do tempo (o mestre); sem prática nenhuma, o tempo do adulto comum.</summary>
    public double SkillSpan { get; init; } = 0.4;

    /// <summary>Parte do tempo que segue a dureza da madeira (o resto é andar em volta, limpar, virar o tronco).</summary>
    public double HardnessShare { get; init; } = 0.5;

    /// <summary>Dureza Janka de cada espécie (lbf); fora da tabela conta como o carvalho (<see cref="ReferenceHardness"/>).</summary>
    public IReadOnlyDictionary<string, double> Hardness { get; init; } = new Dictionary<string, double>
    {
        ["oak"] = 1120,
        ["beech"] = 1300,
        ["ash"] = 1320,
        ["birch"] = 1210,
        ["pine"] = 540,
        ["alder"] = 590,
        ["maple"] = 950,
    };
    public double ReferenceHardness { get; init; } = 1120;

    /// <summary>Parte do tempo que é derrubar: a seção do tronco cresce com d² e a madeira com d²·altura, então por unidade ela cai com a altura
    /// (referência <see cref="ReferenceHeightMeters"/>); o resto é desgalhar e traçar, que segue a madeira.</summary>
    public double FellShare { get; init; } = 0.4;
    public double ReferenceHeightMeters { get; init; } = 20;

    /// <summary>Só se corta com luz: quem vai à mata sai com folga para a ida, larga a tempo da volta e, com turno, começa mais cedo.</summary>
    public bool Daylight { get; init; } = true;
}

/// <summary>#169: a fila de obras da cidade segue o estado, não a ordem de chegada. Nulo em <see cref="StreetRules.Queue"/> = ordem de chegada.</summary>
public sealed record WorkQueueRules
{
    /// <summary>Peso da urgência da moradia (gente sem lugar ÷ moradores), do trabalho que falta (adultos sem vaga ÷ adultos), da obra pública
    /// (o que serve a todos) e do que já foi pago (parte do material já posta).</summary>
    public double HousingWeight { get; init; } = 3;
    public double JobsWeight { get; init; } = 2;
    public double PublicWeight { get; init; } = 0.5;
    public double PaidWeight { get; init; } = 1;

    /// <summary>A obra em andamento só cede a vez a outra que passe da nota dela por isto (não se troca de canteiro a cada dia).</summary>
    public double SwitchMargin { get; init; } = 0.5;
}

/// <summary>#206: o favor de quem ajuda numa obra. Nulo em <see cref="StreetRules.Favors"/> = ajuda sem memória, como antes.</summary>
public sealed record WorkFavorRules
{
    /// <summary>Dívida (0–100, eixo da relação) que cada hora de ajuda deixa em quem recebeu.</summary>
    public double DebtPerHour { get; init; } = 0.5;

    /// <summary>Quanto a dívida cheia soma ao vínculo de quem decide ajudar quem já o ajudou.</summary>
    public double DebtWeight { get; init; } = 1;

    /// <summary>Dias até o favor sem volta começar a esfriar quem o fez, e quanto de afeto e confiança cada mês tira.</summary>
    public int GraceDays { get; init; } = 360;
    public double CoolPerMonth { get; init; } = 2;

    /// <summary>Horas de ajuda abaixo das quais o favor não cobra nada (foi coisa pouca).</summary>
    public int MinHours { get; init; } = 8;

    /// <summary>Quem recebe a ajuda dá de comer: horas no lote que valem uma refeição, da despensa da casa (se tem de sobra); a mesa conta para quem decide ir.</summary>
    public int HoursPerMeal { get; init; } = 6;

    /// <summary>O dia de mutirão é o descanso da cultura (o dia da semana em que os ofícios do cenário param); sem ele, o dia de cada um.</summary>
    public bool RestDay { get; init; } = true;
}

/// <summary>#244: o que a rua ruim custa além do passo em terra seca. Nulo em <see cref="StreetRules.PavingNeed"/> = só o tempo em terra seca.</summary>
public sealed record PavingNeedRules
{
    /// <summary>Conta a lama medida no ano (a mesma que alonga a viagem de verdade).</summary>
    public bool Mud { get; init; } = true;

    /// <summary>Conta o trilho que o tráfego abre: cada <see cref="RutPasses"/> passagens no mês somam este fator, até <see cref="RutMax"/>.</summary>
    public double RutPerPasses { get; init; } = 0.05;
    public int RutPasses { get; init; } = 200;
    public double RutMax { get; init; } = 0.3;

    /// <summary>Horas de assentar um metro quadrado, sem a busca do material. Cascalho (15 cm): abrir a caixa e tirar o cascalho do leito a 3,5 m³
    /// por trabalhador-dia e compactar a 9 m³ (normas da OIT). Pedra: três vezes isso, a razão que a AD-176 já usava. As horas por célula da
    /// AD-176 (40 e 120) eram de uma célula muito maior que a de hoje.</summary>
    public double GravelHoursPerM2 { get; init; } = 0.83;
    public double StoneHoursPerM2 { get; init; } = 2.5;
}

public sealed partial record StreetRules
{
    /// <summary>#205: as regras do trabalho de obra; cada uma nula = como antes (mesmo hash). <c>LW_205=off</c> desliga todas.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public FellingRules? Felling { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WorkQueueRules? Queue { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WorkFavorRules? Favors { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PavingNeedRules? PavingNeed { get; init; }

    /// <summary>#205/#169: a prática de obra (derrubar, levantar parede), uma habilidade própria: cresce por hora trabalhada
    /// (<see cref="WorkSkillPerHour"/>, 10 mil horas para o mestre) e rende até <see cref="WorkSkillGain"/> a mais; nula = sem prática.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? WorkSkillId { get; init; }
    /// <summary>O nome dela na tela, onde o período não dá outro ao mesmo id.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? WorkSkillName { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? WorkSkillPerHour { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? WorkSkillGain { get; init; }

    /// <summary>#205 desligada (<c>LW_205=off</c>, ou uma só: <c>nofelling</c>, <c>noqueue</c>, <c>nofavors</c>, <c>nopaving</c>, <c>noskill</c>).</summary>
    public StreetRules With205Mode(string mode) => mode switch
    {
        "off" => this with { Felling = null, Queue = null, Favors = null, PavingNeed = null, WorkSkillId = null, WorkSkillName = null, WorkSkillPerHour = null, WorkSkillGain = null },
        "nofelling" => this with { Felling = null },
        "noqueue" => this with { Queue = null },
        "nofavors" => this with { Favors = null },
        "nopaving" => this with { PavingNeed = null },
        "noskill" => this with { WorkSkillId = null, WorkSkillName = null, WorkSkillPerHour = null, WorkSkillGain = null },
        _ => this,
    };
}
