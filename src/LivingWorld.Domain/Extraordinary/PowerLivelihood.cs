using LivingWorld.Domain.Geography;

namespace LivingWorld.Domain.Extraordinary;

/// <summary>#1371: a economia de dentro: os postos dos lugares do povo, o salário de um dia (<see cref="Wage"/>, nunca mais que <see cref="SharePm"/> ‰ do caixa), quanto cada aula paga a quem ensina,
/// a parte (‰ por dia) que a loja com sobra deixa para o conselho, e as miudezas que se compram por gosto.</summary>
public sealed record StudyTrades(long Wage, int SharePm, int LevyPm, long LessonPay, int FromAgeYears, int Council, IReadOnlyList<StudyPost> Posts, IReadOnlyList<StudyWare> Wares)
{
    /// <summary>Quanto de companhia uma hora no posto dá (a freguesia, os colegas), nos mundos em que a vida de casa é contada necessidade a necessidade.</summary>
    public int CompanyPerHour { get; init; }

    public StudyPost? Post(int place)
    {
        for (int i = 0; i < Posts.Count; i++) if (Posts[i].Place == place) return Posts[i];
        return null;
    }
}

/// <summary>Um tipo de lugar em que se trabalha, o traço de quem se dá bem ali, e se quem o sustenta é o conselho.</summary>
public sealed record StudyPost(int Place, string Trait, bool Public);

/// <summary>Uma miudeza: onde se vende, o que é, quanto custa em moeda comum e o traço de quem gosta.</summary>
public sealed record StudyWare(int Place, string Name, long Price, string Trait);

/// <summary>Como se faz uma peça: o lugar, quantas por dia cada pessoa faz, quantas ficam prontas na prateleira, a matéria comum do mundo que gasta (0 = a madeira que se colhe do mato) e as
/// partes, das quais uma vai dentro dela: cada uma vem de uma fera viva.</summary>
public sealed record StudyCraft(string Artifact, int Place, int PerDay, int Keep, int Resource, IReadOnlyList<StudyPart> Parts);

public sealed record StudyPart(string Name, string Beast);

/// <summary>As chaves de portal: objetos velhos que, em certas horas, levam quem encosta neles de um ponto a outro. <see cref="ReachCells"/>: a que distância se encosta.</summary>
public sealed record StudyPortkeys(string Name, IReadOnlyList<int> Hours, int ReachCells, IReadOnlyList<StudyPortkey> Keys);

/// <summary><c>Form</c>: o desenho do objeto na tela (`boot`, `kettle`...); sem ele, uma caixa velha.</summary>
public sealed record StudyPortkey(string Id, string Thing, CellCoord From, string FromName, CellCoord To, string ToName, string? Form = null);

/// <summary>A jornada de quem é de fora: quanta confiança (‰ de 0 a 100) alguém do povo precisa ter nele para lhe abrir a porta, de quantos em quantos dias se pode tentar de novo, a nota (‰) que passa na
/// prova de entrada, o curioso que a pede por conta própria (<see cref="Trait"/>), quanto ensina uma hora com o mestre a quem já passou da idade da escola, e quantas provas fazem um professor.</summary>
public sealed record StudyJourney(int Trust, int RetryDays, int PassPm, string Trait, int MasterPerHour, int MasterHour, int TeachFromAgeYears, int TeachPassed, int TeachSkillPm, int MaxMisses);

/// <summary>As fotos que se mexem: o título do cartaz de quem o conselho procura, os tipos de lugar em cuja porta ele é pregado, e quantos retratos de gente do povo se alternam nas molduras.</summary>
public sealed record StudyGallery(string Wanted, IReadOnlyList<int> Walls, int Portraits);
