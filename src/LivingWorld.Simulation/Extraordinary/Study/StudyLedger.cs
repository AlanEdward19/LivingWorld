using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>Um frasco pronto: a poção, a força (‰) e o veneno (‰) da mistura.</summary>
public sealed record StudyFlask(string Brew, int StrengthPm, int ToxicityPm);

/// <summary>#1371: o que alguém do povo sabe e o que pesa sobre ele agora.</summary>
public sealed class StudyPerson
{
    public long Id { get; set; }

    /// <summary>Quanto treinou (‰) cada feitiço e cada poção.</summary>
    public SortedDictionary<string, int> Skill { get; set => field = new(value, StringComparer.Ordinal); } = new(StringComparer.Ordinal);

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long LitUntilMs { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long WardUntilMs { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int WardPercent { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long DisarmedUntilMs { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long CastAtMs { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long SuspendedUntilMs { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Breaches { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int LessonHours { get; set; }

    /// <summary>O caldeirão no fogo e quando fica pronto.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Brewing { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long BrewedAtMs { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<StudyFlask>? Flasks { get; set; }
}

/// <summary>Uma turma de uma cidade: quem ensina, quem estuda o dia do último chamado e o da última aula.</summary>
public sealed class StudyRoster
{
    public string Class { get; set; } = "";
    public string City { get; set; } = "";
    public long Day { get; set; }
    /// <summary>O último dia em que houve aula de fato.</summary>
    public long HeldDay { get; set; } = -1;
    public long Teacher { get; set; }
    public List<long> Students { get; set; } = [];
}

/// <summary>Alguém de fora que viu (ou ouviu de quem viu) o que não devia: de quem, e desde quando.</summary>
public sealed class StudySecret
{
    public long Witness { get; set; }
    public long About { get; set; }
    public long SinceTick { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Told { get; set; }
}

/// <summary>#1371: o livro do estudo de poderes. Nulo no mundo sem o bloco <c>Study</c>: fora do snapshot e do hash.</summary>
public sealed class StudyLedger
{
    /// <summary>O povo já recebeu o que sabe e as peças do começo.</summary>
    public bool Started { get; set; }

    public SortedDictionary<long, StudyPerson> People { get; set; } = [];
    public List<StudyRoster> Rosters { get; set; } = [];
    public List<StudySecret> Secrets { get; set; } = [];
}
