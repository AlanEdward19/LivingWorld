namespace LivingWorld.Domain.Cities;

/// <summary>#242: depois do turno (e no tempo livre de quem não trabalha) a pessoa decide pelo estado dela aonde ir: casa, largo, mercado,
/// casa de quem conhece ou um passeio curto, e a viagem é de verdade (metros reais), em vez de ficar à toa onde o turno acabou.
/// Desligada (<c>LW_AD192=nooutings</c>) vale o passeio de um passo a cada 3 h de antes, para o pareado.</summary>
public sealed partial record StreetRules
{
    public bool AfterWorkOutings { get; init; } = true;

    /// <summary>Primeira e última hora (inclusive) em que a pessoa sai; fora delas fica onde está (a noite é de casa).</summary>
    public int OutingFromHour { get; init; } = 6;
    public int OutingUntilHour { get; init; } = 20;

    /// <summary>Horas que uma escolha dura (a mesma sorte vale o bloco todo, então quem chegou fica).</summary>
    public int OutingBlockHours { get; init; } = 6;

    /// <summary>Fração das vezes em que quem quer conversar e já tem gente por perto fica onde está (a conversa não vira viagem).</summary>
    public double OutingStayWithCompany { get; init; } = 0.5;

    /// <summary>O passeio curto: de tantas a tantas células (de 1,5 m) da casa.</summary>
    public int OutingStrollMinCells { get; init; } = 3;
    public int OutingStrollMaxCells { get; init; } = 8;

    /// <summary>A partir desta hora a casa pesa mais na escolha (o fim do dia).</summary>
    public int OutingHomewardHour { get; init; } = 19;

    /// <summary>#398 (AD-319): a saída para ver gente pelo que a pessoa sabe e vê (<see cref="LivingWorld.Domain.Objects.OutingRules"/>, os mesmos números do <c>Social.rules.outing</c> do sandbox) no mundo
    /// sem catálogo <c>Social</c> (a vila de código): a ida atrás de companhia vai pelo costume lembrado do largo e da casa do conhecido àquela hora, não pela verdade (ele em casa, gente no largo),
    /// e quem chega e não vê ninguém ao alcance desiste e volta. Com o catálogo, vale o bloco dele. Nulo (<c>LW_AD192=nosight</c>): a regra de antes, para o pareado.</summary>
    public LivingWorld.Domain.Objects.OutingRules? SightOuting { get; init; } = new(AloneGiveUpMin: 20, EmptyMemoryHours: 168, EmptyHourSpan: 2, EmptyFactor: 0.15);

    /// <summary>#441 (AD-350): na vila de código o destino da saída que trouxe a pessoa (o passeio curto, a célula guardada no intento <c>Socialize</c>) também é sair para ver gente: quem chega e
    /// não vê ninguém ao alcance desiste e volta, como no sandbox (#297, AD-327). Desligada (<c>LW_AD192=nowentout</c>): só o largo, o mercado e a casa do conhecido, para o pareado.</summary>
    public bool SightAtOutingDestination { get; init; } = true;

    /// <summary>#488 (AD-354): quem sai de onde está deixa só quem esperava gente ali com ela como a única companhia: a espera sozinha começa na partida e o despertar dele vem na hora da
    /// desistência (o evento, não um olhar por hora). Vale com o catálogo <c>Social</c> e sem ele. Desligada (<c>LW_AD192=noleftalone</c>): percebe no despertar seguinte, para o pareado.</summary>
    public bool CompanyLeavingWakes { get; init; } = true;
}
