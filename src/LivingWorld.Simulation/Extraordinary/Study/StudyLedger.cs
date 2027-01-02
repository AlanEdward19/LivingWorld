using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>Um frasco pronto: a poção, a força (‰) e o veneno (‰) da mistura.</summary>
public sealed record StudyVial(string Brew, int StrengthPm, int ToxicityPm);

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

    /// <summary>#1504: atacou de dentro da fumaça e está à vista até aqui.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long SeenUntilMs { get; set; }

    /// <summary>#1504: a última conta do poste aceso, para a célula em que está. Só memória.</summary>
    [JsonIgnore] internal (Domain.Geography.CellCoord At, long AtMs, bool Lit)? LampSeen { get; set; }

    /// <summary>O caldeirão no fogo e quando fica pronto.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Brewing { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long BrewedAtMs { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<StudyVial>? Vials { get; set; }

    /// <summary>A partida em que tem lugar marcado no trem, e até quando está nele.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long BoardsAtMs { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long RidingUntilMs { get; set; }

    // --- a sociedade do povo (Study.Society): tudo ausente sem ela ---

    /// <summary>De que família vem: 1 antiga, 2 um pai só, 3 o primeiro da família.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Kin { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? School { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? House { get; set; }

    /// <summary>O conceito da última prova e quantas já passou.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Grade { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Passed { get; set; }

    /// <summary>O dinheiro próprio que leva, na peça menor.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Purse { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public StudyWand? Wand { get; set; }

    /// <summary>Quantas vezes já lançou o proibido, se é do círculo e se já respondeu ao conselho.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Taint { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Circle { get; set; }

    /// <summary>O mal que muda o corpo com a lua, e até quando a poção o segura.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Curse { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long RemedyUntilMs { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long VeilUntilMs { get; set; }

    /// <summary>#1504: o que o esconde é a sombra: a luz e o ataque o mostram.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Shadow { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long GuardUntilMs { get; set; }

    /// <summary>A veste serve até esta hora do mundo; 0 = não tem.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long RobeUntilTick { get; set; }

    /// <summary>As horas no posto desde o último pagamento, e há quantos dias trabalha sem receber.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Shift { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Unpaid { get; set; }

    /// <summary>A última vez que pediu para entrar, o mestre de quem entrou tarde demais para a escola, a escola em que ensina e quantas aulas seguidas deixou de dar.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long AskedTick { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Master { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Teaches { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Missed { get; set; }
}

/// <summary>A peça que escolheu a pessoa: a madeira, o miolo, quanto combina com ela e quanto lhe é fiel (‰).</summary>
public sealed class StudyWand
{
    public string Wood { get; set; } = "";
    public string Core { get; set; } = "";
    public int Fit { get; set; }
    public int Trust { get; set; }
}

/// <summary>Quem foi visto lançando o proibido e espera o conselho.</summary>
public sealed class StudyCharge
{
    public long Accused { get; set; }
    public string Power { get; set; } = "";
    public int Seers { get; set; }
    public long Tick { get; set; }
}

/// <summary>Uma notícia e, se é de alguém, quem aparece na foto dela.</summary>
public sealed record StudyNews(long Tick, string Text, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? Who = null);

/// <summary>#1371: o que é do povo inteiro: os pontos das casas, as provas já feitas, as acusações e as notícias.</summary>
public sealed class StudyCommons
{
    public SortedDictionary<string, int> Points { get; set => field = new(value, StringComparer.Ordinal); } = new(StringComparer.Ordinal);
    public int Exams { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? CupHouse { get; set; }
    public List<StudyCharge> Charges { get; set; } = [];
    public List<StudyNews> News { get; set; } = [];

    /// <summary>As escolas fundadas no jogo e as que estão no chão (do dado ou fundadas).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<StudyFounded>? Founded { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string>? Fallen { get; set; }

    /// <summary>O grande mestre e quem chefia o círculo (o morto fica até outro tomar o lugar), e se as relíquias já têm dono.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? Head { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? Lord { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Legends { get; set; }

    /// <summary>O que cada oficina tem pronto: a peça e a parte de fera que vai em cada uma.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SortedDictionary<string, List<string>>? Shelves { get; set; }
}

/// <summary>Uma escola que alguém fundou: quem, onde, quando abre, o prédio (-1 = no largo), as casas e as turmas.</summary>
public sealed class StudyFounded
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string City { get; set; } = "";
    public long Founder { get; set; }
    public long OpensTick { get; set; }
    public bool Opened { get; set; }
    public long Workplace { get; set; } = Square;

    /// <summary>Sem prédio: em obra, ou a turma se reúne no largo (o lugar 0 existe).</summary>
    public const long Square = -1;

    /// <summary>O lugar das aulas dela, com sinal trocado para não se confundir com um tipo de lugar; 0 = o largo.</summary>
    [JsonIgnore] public int Place => Workplace > 0 ? -(int)Workplace : 0;
    public List<LivingWorld.Domain.Extraordinary.StudyHouse> Houses { get; set; } = [];
    public List<LivingWorld.Domain.Extraordinary.StudyClass> Classes { get; set; } = [];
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

    /// <summary>No dia de jogo: quem já entrou em campo (ir embora antes do fim não apaga o que ele jogou).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<long>? Came { get; set; }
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

    /// <summary>As turmas do primeiro dia já foram chamadas (o mundo abre no meio da manhã, depois da hora da chamada).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Opened { get; set; }

    public List<StudySecret> Secrets { get; set; } = [];

    /// <summary>#1504: as nuvens de fumaça no ar agora.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<StudySmoke>? Smokes { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public StudyCommons? Commons { get; set; }

    /// <summary>Os vivos que têm pai ou mãe do povo já morto (1 a mãe, 2 o pai): a página do morto sai, e a família do filho não se perde.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SortedDictionary<long, int>? Heirs { get; set; }

    /// <summary>As regras do dado com as escolas de agora: conta guardada, refeita quando uma cai ou nasce. Fora do save.</summary>
    internal LivingWorld.Domain.Extraordinary.PowerStudyRules? Effective, EffectiveOf;
}

/// <summary>#1504: uma nuvem de fumaça: o centro (células), o raio (m), o prédio e o andar em que está (0 = na rua), a altura (m) e quando some.</summary>
public sealed record StudySmoke(double X, double Y, double RadiusM, long Building, int Floor, double HeightM, long UntilMs);
