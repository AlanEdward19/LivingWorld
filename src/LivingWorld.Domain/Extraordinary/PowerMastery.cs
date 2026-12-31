using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Extraordinary;

/// <summary>#1444: um nível de domínio do poder. Chega-se a ele com <see cref="From"/> pontos (0 a 100) e <see cref="Marks"/> marcos diferentes vividos.</summary>
/// <param name="CostPercent">Quanto da energia declarada cada uso cobra neste nível.</param>
/// <param name="CooldownPercent">Quanto da recarga declarada se espera.</param>
/// <param name="SlipPercent">A chance de o poder escapar de quem ainda não o controla, com zero ponto; cai em linha até zero nos pontos do nível seguinte.</param>
public sealed record PowerMasteryLevel(string Id, string Name, string Text, double From, int Marks, double CostPercent = 100, double CooldownPercent = 100, double SlipPercent = 0);

/// <summary>#1444: um marco: algo que se vive com o poder, <see cref="Times"/> vezes. Os ids são os que o motor sabe contar (<see cref="PowerMarks"/>).</summary>
public sealed record PowerMarkRule(string Id, string Name, string How, int Times);

/// <summary>#1444: o que o motor conta como prática.</summary>
public static class PowerMarks
{
    public const string Real = "real", Train = "train", Lesson = "lesson", Scare = "scare";
    public static readonly IReadOnlyList<string> All = [Real, Train, Lesson, Scare];
}

/// <summary>#1444: uma lição de quem sabe mais: quanto ensina, de quanto em quanto tempo e o quanto quem ensina precisa se importar com quem aprende (0 a 100).</summary>
public sealed record PowerLessonRule(double Points, int RestHours, double MinCare);

/// <summary>#1444: o bloco opcional <c>Extraordinary.Mastery</c>: os níveis, os marcos e como se treina. Nulo = mundo de antes: o domínio só soma pontos.</summary>
/// <param name="Seasoned">O nível de quem já vivia com o poder quando o mundo começou.</param>
/// <param name="PerUse">Quanto um uso ensina quando nem o poder nem a reserva dizem.</param>
/// <param name="RealFactor">Quantas vezes mais ensina o uso numa situação de verdade.</param>
/// <param name="SlipFactor">Que parte de um uso ensina a vez em que o poder escapou.</param>
/// <param name="SlipFear">O medo que ela deixa (0 a 1).</param>
public sealed record PowerMasteryRules(
    IReadOnlyList<PowerMasteryLevel> Levels, IReadOnlyList<PowerMarkRule> Marks, PowerLessonRule Lesson,
    string Seasoned, double PerUse, double RealFactor, double SlipFactor, double SlipFear);

/// <summary>#1444: o caminho de uma pessoa com um dos seus poderes: os pontos e o que viveu com ele. Sem caminho para o poder = já vivia com ele antes de o mundo contar.</summary>
public sealed record PowerPath
{
    public string PowerId { get; init; } = "";

    /// <summary>Os pontos neste poder, em milésimos (0 a 100 000).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Milli { get; init; }

    /// <summary>Ganhou o poder há pouco e ainda não o controla: ele pode escapar.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool New { get; init; }

    /// <summary>O nível com que chegou, sem ter vivido os marcos aqui; nulo = o de quem já vivia com o poder (ou nenhum, se <see cref="New"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Known { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Real { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Train { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Lessons { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Scares { get; init; }

    /// <summary>A hora da última lição.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? LessonTick { get; init; }

    /// <summary>O nível mais alto que já virou fato na vida dela (posição na lista).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Told { get; init; }

    public int Of(string mark) => mark switch { PowerMarks.Real => Real, PowerMarks.Train => Train, PowerMarks.Lesson => Lessons, PowerMarks.Scare => Scares, _ => 0 };
}
