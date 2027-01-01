using System.Text.Json.Serialization;
using LivingWorld.Domain.Geography;

namespace LivingWorld.Domain.Extraordinary;

/// <summary>#1371: a sociedade do povo que estuda poder (bloco opcional <c>Extraordinary.Study.Society</c>): linhagem, dinheiro, escolas com casas, provas, jogo, conselho, círculo
/// que usa o proibido, maldições do corpo, passagens, a peça que escolhe o dono e o jornal. Cada parte é opcional, e nome nenhum está no motor.</summary>
public sealed record StudySociety(
    IReadOnlyList<StudySchool> Schools, IReadOnlyList<StudyCurse> Curses,
    StudyKin? Kin = null, StudyCoin? Coin = null, StudyExams? Exams = null, StudyMatch? Match = null, StudyCouncil? Council = null, StudyCircle? Circle = null,
    StudyPassages? Passages = null, StudyWands? Wands = null, StudyPaper? Paper = null, StudyFounding? Founding = null, StudyLine? Line = null,
    StudyWardrobe? Robes = null, StudyRelics? Relics = null, StudyFigures? Figures = null,
    StudyTrades? Trades = null, IReadOnlyList<StudyCraft>? Crafts = null, StudyPortkeys? Portkeys = null, StudyJourney? Journey = null, StudyGallery? Gallery = null)
{
    public StudySchool? School(string? id)
    {
        for (int i = 0; id is not null && i < Schools.Count; i++) if (Schools[i].Id == id) return Schools[i];
        return null;
    }

    public StudyCurse? Curse(string? id)
    {
        for (int i = 0; id is not null && i < Curses.Count; i++) if (Curses[i].Id == id) return Curses[i];
        return null;
    }

    public StudyCraft? Craft(string artifact)
    {
        for (int i = 0; Crafts is not null && i < Crafts.Count; i++) if (Crafts[i].Artifact == artifact) return Crafts[i];
        return null;
    }

    /// <summary>A escola dona desta turma; nula se a turma é de todos.</summary>
    public StudySchool? OwnerOf(string lesson)
    {
        for (int i = 0; i < Schools.Count; i++) if (Schools[i].Classes.Contains(lesson, StringComparer.Ordinal)) return Schools[i];
        return null;
    }
}

/// <summary>De que família se vem: os dois pais do povo, um só, ou nenhum. <see cref="OldPm"/> e <see cref="MixedPm"/>: a parte (‰) de cada um entre os adultos de quem o mundo não
/// diz os pais. <see cref="ScornPm"/>: a chance por dia (‰) de quem é de família antiga, e é dado a isso, humilhar um colega que não é.</summary>
public sealed record StudyKin(string Old, string Mixed, string First, string Outside, int OldPm, int MixedPm, int ScornPm);

/// <summary>O dinheiro próprio. <see cref="PerCoin"/>: quantas da peça menor vale uma moeda comum. <see cref="Place"/>: o tipo de lugar que troca, e cujo cofre guarda a moeda comum
/// que lastreia a outra. <see cref="FeePm"/>: o que o lugar fica de cada troca.</summary>
public sealed record StudyCoin(IReadOnlyList<StudyPiece> Pieces, int PerCoin, int Place, int FeePm);

/// <summary>Uma peça do dinheiro e quantas da menor ela vale.</summary>
public sealed record StudyPiece(string Name, string Plural, int Worth);

/// <summary>Uma escola: o tipo de lugar, a carta que chama, as casas e as turmas que são só dela.</summary>
public sealed record StudySchool(string Id, string Name, int Place, string Letter, IReadOnlyList<StudyHouse> Houses, IReadOnlyList<string> Classes)
{
    /// <summary>A cidade da que foi fundada no jogo (<see cref="Place"/> é então o lugar dela, com sinal trocado); nula para a do dado, que serve a todas.</summary>
    [JsonIgnore] public string? City { get; init; }

    /// <summary>O prédio veio abaixo: fechada até o conserto.</summary>
    [JsonIgnore] public bool Ruined { get; init; }
}

/// <summary>Quando nasce uma escola: quantas crianças sem vaga na cidade fazem alguém se mexer (0 = nunca), a idade de quem funda, o preço em moeda comum e os dias de obra.</summary>
public sealed record StudyFounding(int Pupils, int FromAgeYears, long Cost, int BuildDays)
{
    /// <summary>O que vale no mundo que não diz.</summary>
    public static readonly StudyFounding Default = new(6, 30, 300, 20);
}

/// <summary>Uma casa da escola e o traço de quem ela recebe (<c>ambition</c>, <c>loyalty</c>...).</summary>
public sealed record StudyHouse(string Id, string Name, string Trait, string Motto)
{
    /// <summary>As duas cores da casa (<c>rrggbb/rrggbb</c>); nula: a da vez em <see cref="StudyWardrobe.Palette"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Colors { get; init; }
}

/// <summary>As provas: de quantos em quantos dias, a nota (‰) que aprova, os conceitos do maior para o menor, quanto a aprovação vale para a casa, e em quantas provas a taça se decide.</summary>
public sealed record StudyExams(int EveryDays, int PassPm, IReadOnlyList<StudyGrade> Grades, int PassPoints, int CupEvery, string Cup);

public sealed record StudyGrade(string Name, int FromPm);

/// <summary>O jogo no ar entre duas casas: a peça de montar que se usa, os dias, a hora, quantos por lado, as idades, quanto vale ganhar e a chance (‰) de cair.</summary>
public sealed record StudyMatch(string Name, string Kit, IReadOnlyList<int> Days, int Hour, int Hours, int Team, int FromAgeYears, int ToAgeYears, int WinPoints, int FallPm);

/// <summary>Quem governa o povo: o que ninguém pode lançar, a hora do julgamento, a pena em dias e o tipo de lugar que serve de prisão.</summary>
public sealed record StudyCouncil(string Name, IReadOnlyList<string> Forbidden, int TrialHour, int JailDays, int Prison, string PrisonName);

/// <summary>O círculo que usa o proibido: quantos cabem, a chance por mês (‰) de quem é ambicioso e pouco se importa com os outros entrar, e a chance por hora (‰) de quem já entrou
/// atacar alguém que está à mão. <see cref="RaidPm"/>: a chance por mês (‰) de dois ou mais deles irem contra uma escola.</summary>
public sealed record StudyCircle(string Name, int Most, int FromAgeYears, int JoinPm, int DeedPm, int RaidPm = 20);

/// <summary>Um mal que muda o corpo com a lua: o poder que o mostra (com uma forma), a claridade da lua (‰) que o acorda, das quantas às quantas horas, o dano e a chance (‰) da mordida
/// passar o mal, a poção que o segura por <see cref="RemedyHours"/> horas, e a parte (‰) dos adultos do povo que já o tem.</summary>
public sealed record StudyCurse(string Id, string Name, string Power, string Form, int MoonPm, int FromHour, int ToHour, int Bite, int BitePm,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Remedy, int RemedyHours, int StartPm);

/// <summary>O pó que leva de uma lareira a outra: o preço (na peça menor do dinheiro próprio, ou em moeda comum) e os tipos de lugar em que se chega. Sai-se de casa ou de um deles.</summary>
public sealed record StudyPassages(string Name, int Price, IReadOnlyList<int> Stops);

/// <summary>A peça que escolhe o dono: as madeiras (cada uma se dá com um traço) e os miolos; quanto (‰) o par certo tira do erro, e a chance (‰) de ela se partir num erro.</summary>
public sealed record StudyWands(string Artifact, IReadOnlyList<StudyWood> Woods, IReadOnlyList<string> Cores, int BestPm, int BreakPm);

public sealed record StudyWood(string Name, string Trait);

/// <summary>O jornal do povo e quantas notícias ele guarda.</summary>
public sealed record StudyPaper(string Name, int Keep);

/// <summary>O trem do povo: sai da plataforma escondida (<see cref="From"/>) para a parada da escola (<see cref="To"/>) e volta, pela linha de <see cref="Start"/> a <see cref="End"/>. Um
/// trem por sentido a cada <see cref="EveryMinutes"/>; <see cref="School"/> é o tipo de lugar a que ele serve. Onde ele está é conta do relógio do mundo, sem estado.
/// <see cref="ReachCells"/>: a que distância da parada se embarca; <see cref="WorthCells"/>: daqui em diante o aluno prefere o trem a ir a pé.</summary>
public sealed record StudyLine(string Name, string Platform, CellCoord From, CellCoord To, CellCoord Start, CellCoord End, int EveryMinutes, int RideSeconds, int Price, int School, int ReachCells = 6, int WorthCells = 20);
