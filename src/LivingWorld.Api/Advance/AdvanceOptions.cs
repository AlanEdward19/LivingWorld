using LivingWorld.Domain.History;

namespace LivingWorld.Api.Advance;

/// <summary>#1466: um acontecimento até o qual dá para avançar. <paramref name="Of"/>: de quem ele tem de ser (<see cref="Child"/>: a pessoa é mãe ou pai de quem
/// nasceu; <see cref="Self"/>: é com ela; nulo: de qualquer um). <paramref name="Tip"/> é o que a tela explica.</summary>
public sealed record AdvanceHappening(string Id, string Label, IReadOnlyList<WorldEventKind> Kinds, string? Of = null, string? Tip = null, bool NeedsMultiverse = false)
{
    public const string Child = "child", Self = "self";
}

/// <summary>#1466: uma parada que se liga ou desliga. <paramref name="OfThoseWhoMatter"/>: só a morte de quem importa a quem avança. <paramref name="Danger"/>: o corpo
/// de quem avança (ou da pessoa escolhida) chega ao limite, ou ela é a vítima, a segunda pessoa de <paramref name="Kinds"/>.</summary>
public sealed record AdvanceStop(string Id, string Label, IReadOnlyList<WorldEventKind> Kinds, bool On, bool OfThoseWhoMatter = false, bool Danger = false);

/// <summary>#1466: uma parte do resumo e os acontecimentos que entram nela.</summary>
public sealed record AdvanceSection(string Id, string Label, IReadOnlyList<WorldEventKind> Kinds);

/// <summary>#1466: o que se oferece em «Avançar até» (seção <c>Advance</c> da configuração do servidor). Nada aqui muda o mundo: só quando o avanço para e o que o
/// resumo conta.</summary>
public sealed record AdvanceOptions
{
    /// <summary>Morte de gente, por qualquer causa.</summary>
    public static readonly IReadOnlyList<WorldEventKind> Deaths =
    [
        WorldEventKind.Death, WorldEventKind.Starvation, WorldEventKind.Dehydration, WorldEventKind.Exhaustion, WorldEventKind.Disease, WorldEventKind.MaternalDeath,
        WorldEventKind.Accident, WorldEventKind.OldAge, WorldEventKind.Homicide, WorldEventKind.Executed,
    ];

    private static readonly IReadOnlyList<WorldEventKind> Disasters =
    [
        WorldEventKind.AsteroidImpact, WorldEventKind.HouseDestroyed, WorldEventKind.BuildingBurned, WorldEventKind.GridFailure, WorldEventKind.IncursionStage, WorldEventKind.WorldEnded,
    ];

    public IReadOnlyList<int> Years { get; init; } = [1, 10, 50, 100];

    /// <summary>O máximo de um pedido, e até onde se procura um acontecimento antes de parar sem ele.</summary>
    public int MaxYears { get; init; } = 100;

    public IReadOnlyList<AdvanceHappening> Happenings { get; init; } =
    [
        new("child", "Nascer um filho", [WorldEventKind.Birth], AdvanceHappening.Child),
        new("marriage", "Casar", [WorldEventKind.Marriage], AdvanceHappening.Self),
        new("war", "Haver guerra", [WorldEventKind.IncursionStage], Tip: "As cidades ainda não guerreiam entre si: a guerra que existe é a de outro universo que colide com este.", NeedsMultiverse: true),
        new("invention", "Inventarem algo", [WorldEventKind.TechnologyDiscovered, WorldEventKind.PieceInvented]),
        new("outbreak", "Começar uma epidemia", [WorldEventKind.OutbreakStarted]),
        new("city", "Nascer uma cidade", [WorldEventKind.SettlementFounded]),
    ];

    public IReadOnlyList<AdvanceStop> Stops { get; init; } =
    [
        new("danger", "Meu personagem, ou quem escolhi, correr perigo", [WorldEventKind.Assault, WorldEventKind.DomesticViolence, WorldEventKind.Kidnapped, WorldEventKind.SexualAssault],
            On: true, Danger: true),
        new("someone", "Morrer alguém que importa", Deaths, On: true, OfThoseWhoMatter: true),
        new("hunger", "Alguém morrer de fome", [WorldEventKind.Starvation], On: false),
        new("disaster", "Acontecer um desastre", Disasters, On: false),
    ];

    public IReadOnlyList<AdvanceSection> Sections { get; init; } =
    [
        new("births", "Quem nasceu", [WorldEventKind.Birth]),
        new("deaths", "Quem morreu", Deaths),
        new("families", "Famílias", [WorldEventKind.Marriage, WorldEventKind.UnionEnded]),
        new("works", "Obras", [WorldEventKind.BuildWorkDone, WorldEventKind.StreetWorkDone]),
        new("inventions", "Invenções", [WorldEventKind.TechnologyDiscovered, WorldEventKind.PieceInvented]),
        new("places", "Cidades e grupos", [WorldEventKind.SettlementFounded, WorldEventKind.CityMerged, WorldEventKind.OrganizationFounded]),
        new("crises", "Crises", [WorldEventKind.OutbreakStarted, .. Disasters]),
    ];

    /// <summary>A saúde abaixo da qual um corpo corre perigo. Medido em 218 adultos por um ano: cair abaixo de 50 é raro (0,06 por pessoa-ano), e a fome que já é
    /// perigo para quem espera uma ordem (80 de déficit) acontece uma vez por ano a quem só perdeu uma refeição; por isso, na necessidade, vale o quase no fim.</summary>
    public int DangerHealth { get; init; } = 50;

    /// <summary>Quantas linhas cada parte do resumo guarda dos outros (as de quem importa ficam à parte, no mesmo tanto); a contagem é sempre a inteira.</summary>
    public int EntriesPerSection { get; init; } = 40;

    /// <summary>Quantos pontos o gráfico tem no máximo; passou, os vizinhos se juntam.</summary>
    public int ChartPoints { get; init; } = 120;

    /// <summary>Minutos reais que o mundo espera, parado, por quem não dá mais sinal (avanço em pausa ou resumo aberto).</summary>
    public double SilentMinutes { get; init; } = 10;
}
