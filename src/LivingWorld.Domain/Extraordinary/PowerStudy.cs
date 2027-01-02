using System.Text.Json.Serialization;
using LivingWorld.Domain.Geography;

namespace LivingWorld.Domain.Extraordinary;

/// <summary>#1371: o poder que se estuda (bloco opcional <c>Extraordinary.Study</c>): quem pode aprender, com que peça na mão, o que se erra, onde se ensina,
/// o que se esconde e o que se prepara no caldeirão. Tudo é dado; nulo = nada disso no mundo.</summary>
public sealed record PowerStudyRules(
    StudyFolk Folk, IReadOnlyList<StudySpell> Spells, IReadOnlyList<StudyKit> Kits, IReadOnlyList<StudyClass> Classes, IReadOnlyList<StudyHidden> Hidden,
    IReadOnlyList<StudyBrew> Brews, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] StudySecrecy? Secrecy = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] StudySociety? Society = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<StudyDesk>? Desks = null)
{
    public StudySpell? Spell(string power)
    {
        for (int i = 0; i < Spells.Count; i++) if (Spells[i].Power == power) return Spells[i];
        return null;
    }

    public StudyBrew? Brew(string id)
    {
        for (int i = 0; i < Brews.Count; i++) if (Brews[i].Id == id) return Brews[i];
        return null;
    }
}

/// <summary>Quem é do povo que estuda: o poder que marca a pessoa. <see cref="Share"/>: num mundo em que ninguém nasce marcado, a parte das casas (‰) que começa assim.
/// <see cref="StartPerYear"/>: quanto (‰) de cada feitiço sabe, por ano desde a idade de aprender, quem já é do povo quando o mundo começa.
/// <see cref="Born"/>: quem do cenário já nasce com cada poder, pelo nome; vale só no mundo em que todos eles existem.</summary>
public sealed record StudyFolk(string Power, int Share, int StartPerYear, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<StudyBorn>? Born = null);

/// <summary>Um poder e as pessoas do cenário que nascem com ele.</summary>
public sealed record StudyBorn(string Power, IReadOnlyList<string> People);

/// <summary>Um feitiço: o poder que ele é, a peça que o conduz (vazio = nenhuma), a palavra e o gesto, a dificuldade (‰ de errar sem treino nenhum), o mínimo que
/// qualquer um erra, quanto ensina cada vez que se lança, a idade de aprender e o que o erro pode fazer ao corpo.</summary>
public sealed record StudySpell(string Power, string Conduit, string Word, string Gesture, int Difficulty, int Floor, int PerCast, int FromAgeYears, IReadOnlyList<StudyBackfire> Backfire);

/// <summary>O que o erro deixa em quem errou (<c>wound|health|sight|hearing:&lt;1-100&gt;</c>), com que chance (‰) e em quantos dias sara.</summary>
public sealed record StudyBackfire(string Harm, int Chance, double CareDays);

/// <summary>A peça que cada um do povo tem a partir de uma idade. <see cref="Shop"/>: o tipo de lugar que a vende por <see cref="Price"/> a quem ficou sem (sem esse lugar no mundo, vem de encomenda).
/// <see cref="SharePm"/>: a parte (‰) das pessoas (ou das casas) que chega a ter uma. <see cref="Look"/>: a forma do bloco <c>Presentation</c> que mostra a peça na mão; <see cref="Ride"/>: só enquanto a pessoa voa com ela.</summary>
public sealed record StudyKit(string Artifact, int FromAgeYears, bool PerHome, int Shop, long Price, string Look, bool Ride, int SharePm = 1000);

/// <summary>Uma turma: a matéria, os dias da semana (0 a 6), a hora e quantas horas, o tipo de lugar, os feitiços e poções que ensina, a faixa de idade, quantos cabem e quanto (‰) cada
/// hora de aula ensina.</summary>
public sealed record StudyClass(string Id, string Name, IReadOnlyList<int> Days, int Hour, int Hours, int Place, IReadOnlyList<string> Teaches, int FromAgeYears, int ToAgeYears, int Size, int PerHour);

/// <summary>Um pedaço do mapa que quem não é do povo não acha. <see cref="Meet"/>: o largo de quem mora ali (nulo: o da cidade).</summary>
public sealed record StudyHidden(string Name, int X, int Y, int Width, int Height, CellCoord? Meet = null)
{
    public bool Has(CellCoord cell) => cell.X >= X && cell.Y >= Y && cell.X < X + Width && cell.Y < Y + Height;
}

/// <summary>O segredo: a multa por testemunha de fora, depois de quantas quebras a peça é suspensa e por quantas horas, em quantas horas alguém do povo pode apagar o que
/// se viu, a que distância (células), e quem faz isso (o feitiço que mais treinou decide).</summary>
public sealed record StudySecrecy(long FinePerWitness, int SuspendAfter, int SuspendHours, int EraseAfterHours, int EraseCells);

/// <summary>Uma poção: as substâncias da química do mundo e as doses, o eixo do corpo que conta, quanto tempo no fogo, a dificuldade (‰) e os efeitos de quem bebe, já na força
/// de um preparado que move 1000 ‰ do eixo.</summary>
public sealed record StudyBrew(string Id, string Name, string Axis, IReadOnlyList<StudyDose> Substances, int Minutes, int Difficulty, int PerBrew, int FromAgeYears, IReadOnlyList<string> Effects);

public sealed record StudyDose(int Substance, int Doses);

/// <summary>Uma peça em que se treina: o uso do objeto, o que ele treina (<c>spell</c> ou <c>brew</c>), quanto (‰) por hora e até que ponto: dali em diante só com aula ou praticando.</summary>
public sealed record StudyDesk(string Use, string Of, int PerHour, int UpTo);
