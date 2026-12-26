using System.Text.Json.Serialization;
using LivingWorld.Domain.Cognition;

namespace LivingWorld.Domain.Multiverse.Incursions;

/// <summary>Regras da incursão (#691, ADR-0069): bloco <c>Multiverse.Incursions</c> do cenário. Causa, etapa, remédio e desfecho são listas de
/// dado; o motor conhece só os tipos. Nulo em <see cref="MultiverseRules.Incursions"/> = desligada.</summary>
public sealed record IncursionRules
{
    public static IncursionRules Default { get; } = new();

    /// <summary>Desgaste médio dos dois universos a partir do qual a fronteira cede sozinha.</summary>
    public double Threshold { get; init; } = 0.6;

    /// <summary>Quanto do desgaste (0..1) o tempo devolve por ano do multiverso.</summary>
    public double RecoverPerYear { get; init; } = 0.3;

    /// <summary>A força que ainda junta os dois, abaixo da qual eles se soltam.</summary>
    public double CloseBelow { get; init; } = 0.1;

    /// <summary>O que pode juntar dois universos. Toda incursão aponta para uma destas.</summary>
    public IReadOnlyList<IncursionCause> Causes { get; init; } =
    [
        new() { Id = "travessias", Name = "Travessias demais", Kind = IncursionCauseKind.Wear,
            Acts = new Dictionary<string, double> { ["branched"] = 0.04, ["crossed"] = 0.06 }, ParadoxPerDay = 0.0005,
            Clues = ["A passagem fica mais fácil a cada viagem.", "Quem encontra a si mesmo sente o ar tremer."], Weakness = "Parar de atravessar: o tempo cura a fronteira." },
        new() { Id = "elo-partido", Name = "A morte de quem ligava dois universos", Kind = IncursionCauseKind.Anchor, Wear = 0.25,
            Clues = ["Alguém que não era daqui morreu longe de casa."], Weakness = "Levar o viajante para casa antes da morte dele." },
        new() { Id = "rasgador", Name = "Quem rasga a fronteira", Kind = IncursionCauseKind.Being, Force = 0.6, UsePerYear = 0.25,
            Goal = "Juntar os universos e ficar com o que restar.", Means = "Um poder que rasga a fronteira.",
            Clues = ["Os sinais começam perto de uma mesma pessoa."], Weakness = "Sem a pessoa que o abriu, o rasgo perde a força." },
        new() { Id = "ordem", Name = "Uma ordem de fora do mundo", Kind = IncursionCauseKind.Order, Force = 0.7, Weakness = "Fechar a fenda com um remédio." },
    ];

    /// <summary>As etapas, em ordem; o prazo é a soma dos dias. A última é a sobreposição: daí em diante, soltar deixa cicatriz.</summary>
    public IReadOnlyList<IncursionStage> Stages { get; init; } =
    [
        new() { Id = "approach", Name = "Aproximação", Days = 10, Sky = 0.3, Dread = 0.35 },
        new() { Id = "contact", Name = "Contato", Days = 10, Sky = 0.7, Dread = 0.7, Radius = 16, Fall = 0.01, CrossPerDay = 0.25 },
        new() { Id = "overlap", Name = "Sobreposição", Days = 10, Sky = 1, Dread = 1, Radius = 40, Fall = 0.03, Burn = 0.01, CrossPerDay = 0.5 },
    ];

    public IncursionRelief Relief { get; init; } = new();

    public IncursionHarm Harm { get; init; } = new();

    public IncursionDebt Debt { get; init; } = new();

    public IncursionFlight Flight { get; init; } = new();

    /// <summary>Desfechos. <c>Averted</c> e <c>Scarred</c> valem quando a força acaba antes ou durante a última etapa; no prazo vale o primeiro da
    /// lista (menos <c>Averted</c>) cujas condições batem.</summary>
    public IReadOnlyList<IncursionOutcomeRule> Outcomes { get; init; } =
    [
        new() { Id = "evitada", Name = "Os universos se afastam", Kind = IncursionOutcomeKind.Averted },
        new() { Id = "cicatriz", Name = "Separados, com uma cicatriz", Kind = IncursionOutcomeKind.Scarred, MaxGrip = 0.3 },
        new() { Id = "aniquilacao", Name = "Os dois acabam", Kind = IncursionOutcomeKind.Annihilated, MinGrip = 1.2 },
        new() { Id = "fusao", Name = "Dois povos num mundo só", Kind = IncursionOutcomeKind.Merged, SharedOrigin = true, Escape = 1 },
        new() { Id = "destruicao", Name = "Um dos universos acaba", Kind = IncursionOutcomeKind.Destroyed, Escape = 0.3 },
    ];

    /// <summary>Dias em que a cicatriz se vê e assusta, e o desgaste que ela deixa nos dois lados.</summary>
    public int ScarDays { get; init; } = 720;
    public double ScarWear { get; init; } = 0.2;

    /// <summary>O que se sente ao ver a etapa virar e ao estar onde o chão cede (vezes o <c>Dread</c> da etapa).</summary>
    public LifeEventImpact Seen { get; init; } = new(60, Fear: 0.6);
    public LifeEventImpact Struck { get; init; } = new(90, Grief: 0.2, Fear: 0.9);

    public IncursionCause? CauseOf(string id) => Causes.FirstOrDefault(c => c.Id == id);

    public string? Validate()
    {
        const string At = "Multiverse.Incursions";
        if (!(Threshold is > 0 and <= 1)) return $"{At}.Threshold: maior que 0, até 1";
        if (!(RecoverPerYear is >= 0 and <= 100)) return $"{At}.RecoverPerYear: de 0 a 100";
        if (!(CloseBelow is >= 0 and < 1)) return $"{At}.CloseBelow: de 0 a menos de 1";
        if (ScarDays is < 0 or > 360_000) return $"{At}.ScarDays: de 0 a 360000";
        if (!(ScarWear is >= 0 and <= 1)) return $"{At}.ScarWear: de 0 a 1";
        if (Causes is not { Count: > 0 }) return $"{At}.Causes: ao menos uma causa";
        for (int i = 0; i < Causes.Count; i++)
        {
            if (Causes[i] is not { } cause) return $"{At}.Causes[{i}]: objeto";
            if (cause.Validate($"{At}.Causes[{i}]") is { } error) return error;
            if (Causes.Take(i).Any(c => c.Id == cause.Id)) return $"{At}.Causes[{i}].Id: repetido";
        }
        if (Stages is not { Count: >= 2 and <= 12 }) return $"{At}.Stages: de 2 a 12 etapas";
        for (int i = 0; i < Stages.Count; i++)
        {
            if (Stages[i] is not { } stage) return $"{At}.Stages[{i}]: objeto";
            if (stage.Validate($"{At}.Stages[{i}]") is { } error) return error;
            if (Stages.Take(i).Any(s => s.Id == stage.Id)) return $"{At}.Stages[{i}].Id: repetido";
        }
        if (Relief is null) return $"{At}.Relief: objeto obrigatório quando declarado";
        if (Relief.Validate($"{At}.Relief") is { } relief) return relief;
        if (Harm is null) return $"{At}.Harm: objeto obrigatório quando declarado";
        if (Harm.Validate($"{At}.Harm") is { } harm) return harm;
        if (Debt is null) return $"{At}.Debt: objeto obrigatório quando declarado";
        if (Debt.Validate($"{At}.Debt") is { } debt) return debt;
        if (Flight is null) return $"{At}.Flight: objeto obrigatório quando declarado";
        if (Flight.Validate($"{At}.Flight") is { } flight) return flight;
        if (Outcomes is not { Count: > 0 }) return $"{At}.Outcomes: lista";
        for (int i = 0; i < Outcomes.Count; i++)
        {
            if (Outcomes[i] is not { } outcome) return $"{At}.Outcomes[{i}]: objeto";
            if (outcome.Validate($"{At}.Outcomes[{i}]") is { } error) return error;
            if (Outcomes.Take(i).Any(o => o.Id == outcome.Id)) return $"{At}.Outcomes[{i}].Id: repetido";
        }
        if (Outcomes.All(o => o.Kind != IncursionOutcomeKind.Averted)) return $"{At}.Outcomes: falta um desfecho Averted";
        if (Outcomes.All(o => o.Kind != IncursionOutcomeKind.Scarred)) return $"{At}.Outcomes: falta um desfecho Scarred";
        if (!Outcomes.Any(o => o is { Kind: not IncursionOutcomeKind.Averted, MinGrip: null, MaxGrip: null, SharedOrigin: null }))
            return $"{At}.Outcomes: falta um desfecho sem condição, para quando nenhum outro servir";
        return null;
    }

    /// <summary>O desfecho no prazo: o primeiro cujas condições batem. <paramref name="grip"/>: a força que sobrou.</summary>
    public IncursionOutcomeRule AtDeadline(double grip, bool sharedOrigin) =>
        Outcomes.First(o => o.Kind != IncursionOutcomeKind.Averted && (o.MinGrip is not { } min || grip >= min) && (o.MaxGrip is not { } max || grip <= max)
            && (o.SharedOrigin is not { } shared || shared == sharedOrigin));

    /// <summary>O desfecho de quando a força acaba antes do prazo.</summary>
    public IncursionOutcomeRule Released(bool overlapping) =>
        Outcomes.First(o => o.Kind == (overlapping ? IncursionOutcomeKind.Scarred : IncursionOutcomeKind.Averted));
}

/// <summary>O que o motor sabe procurar. <see cref="Wear"/>: atos do diário e viajante que convive com quem ele é aqui. <see cref="Being"/>: quem tem o
/// poder de rasgar. <see cref="Artifact"/>: um objeto carregado. <see cref="Machine"/>: um prédio de pé. <see cref="Anchor"/>: a morte de quem veio de fora.
/// <see cref="Order"/>: o comando do administrador.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum IncursionCauseKind { Wear, Being, Artifact, Machine, Anchor, Order }

/// <summary>Uma causa declarada. <see cref="Force"/> é a força da incursão que ela abre por vontade; <see cref="Wear"/> e <see cref="WearPerDay"/> desgastam
/// a fronteira. Objetivo, meios, fraqueza e pistas são o que o jogador descobre.</summary>
public sealed record IncursionCause
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public IncursionCauseKind Kind { get; init; }
    public double Force { get; init; }
    /// <summary>Desgaste de uma vez, quando a causa acontece (a morte do elo).</summary>
    public double Wear { get; init; }
    /// <summary>Desgaste por dia enquanto existe (cada máquina, cada portador).</summary>
    public double WearPerDay { get; init; }
    /// <summary>Chance por ano de quem a tem usá-la (vezes a ambição e o impulso da pessoa). 0 = só o jogador usa.</summary>
    public double UsePerYear { get; init; }
    public int? ResourceId { get; init; }
    public int? BuildingTypeId { get; init; }
    /// <summary>O poder do ser; nulo = qualquer um com o efeito <c>multiverse.tear</c>.</summary>
    public string? PowerId { get; init; }
    /// <summary>Desgaste por ato do diário do multiverso (<c>branched</c>, <c>crossed</c>).</summary>
    public IReadOnlyDictionary<string, double>? Acts { get; init; }
    /// <summary>Desgaste por dia de cada viajante que convive com quem ele é aqui.</summary>
    public double ParadoxPerDay { get; init; }
    public string? Goal { get; init; }
    public string? Means { get; init; }
    public string? Weakness { get; init; }
    public IReadOnlyList<string> Clues { get; init; } = [];

    internal string? Validate(string at)
    {
        if (string.IsNullOrWhiteSpace(Id) || Id.Contains('|')) return $"{at}.Id: texto obrigatório, sem '|'";
        if (string.IsNullOrWhiteSpace(Name)) return $"{at}.Name: texto obrigatório";
        if (!Enum.IsDefined(Kind)) return $"{at}.Kind: tipo desconhecido";
        if (!(Force is >= 0 and <= 5)) return $"{at}.Force: de 0 a 5";
        if (!(Wear is >= 0 and <= 1)) return $"{at}.Wear: de 0 a 1";
        if (!(WearPerDay is >= 0 and <= 1)) return $"{at}.WearPerDay: de 0 a 1";
        if (!(UsePerYear is >= 0 and <= 360)) return $"{at}.UsePerYear: de 0 a 360";
        if (!(ParadoxPerDay is >= 0 and <= 1)) return $"{at}.ParadoxPerDay: de 0 a 1";
        if (Kind == IncursionCauseKind.Artifact && ResourceId is not > 0) return $"{at}.ResourceId: inteiro positivo";
        if (Kind == IncursionCauseKind.Machine && BuildingTypeId is null) return $"{at}.BuildingTypeId: obrigatório numa máquina";
        if (Kind == IncursionCauseKind.Order && Force <= 0) return $"{at}.Force: a ordem precisa de força";
        if (Acts is { } acts && acts.Any(a => !(a.Value is >= 0 and <= 1))) return $"{at}.Acts: de 0 a 1";
        if (Clues is null) return $"{at}.Clues: lista";
        return null;
    }
}

/// <summary>Uma etapa. <see cref="Radius"/> maior que zero = os dois mundos se tocam ali: gente passa, casa cai.</summary>
public sealed record IncursionStage
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public int Days { get; init; }
    /// <summary>Quanto o céu do outro mundo aparece (0..1).</summary>
    public double Sky { get; init; }
    /// <summary>Quanto assusta (0..1).</summary>
    public double Dread { get; init; }
    /// <summary>Raio da região sobreposta, em células.</summary>
    public int Radius { get; init; }
    /// <summary>Chance por dia de cada casa da região cair, ou queimar.</summary>
    public double Fall { get; init; }
    public double Burn { get; init; }
    /// <summary>Chance por dia de a fenda levar alguém da região para o outro lado (uma pessoa).</summary>
    public double CrossPerDay { get; init; }

    internal string? Validate(string at)
    {
        if (string.IsNullOrWhiteSpace(Id) || Id.Contains('|')) return $"{at}.Id: texto obrigatório, sem '|'";
        if (string.IsNullOrWhiteSpace(Name)) return $"{at}.Name: texto obrigatório";
        if (Days is < 1 or > 3600) return $"{at}.Days: de 1 a 3600";
        if (Radius is < 0 or > 100_000) return $"{at}.Radius: de 0 a 100000";
        foreach (var (name, value) in new[] { (nameof(Sky), Sky), (nameof(Dread), Dread), (nameof(Fall), Fall), (nameof(Burn), Burn), (nameof(CrossPerDay), CrossPerDay) })
            if (!(value is >= 0 and <= 1)) return $"{at}.{name}: de 0 a 1";
        return null;
    }
}

/// <summary>O que afasta os dois universos.</summary>
public sealed record IncursionRelief
{
    /// <summary>Objetos que fecham a fenda quando gastos nela, e quanto tiram da força.</summary>
    public IReadOnlyList<IncursionRemedy> Remedies { get; init; } = [];
    /// <summary>O que cada curioso aprende por dia na fenda, e o teto disso.</summary>
    public double StudyPerPersonDay { get; init; } = 0.0005;
    public double StudyMax { get; init; } = 0.15;
    /// <summary>Chance por dia de quem tem poder ou remédio usá-lo por conta própria (vezes o altruísmo).</summary>
    public double MendPerDay { get; init; } = 0.1;

    internal string? Validate(string at)
    {
        if (Remedies is null) return $"{at}.Remedies: lista";
        for (int i = 0; i < Remedies.Count; i++)
        {
            if (Remedies[i] is not { ResourceId: > 0 }) return $"{at}.Remedies[{i}].ResourceId: inteiro positivo";
            if (!(Remedies[i].Power is > 0 and <= 5)) return $"{at}.Remedies[{i}].Power: maior que 0, até 5";
        }
        if (!(StudyPerPersonDay is >= 0 and <= 1)) return $"{at}.StudyPerPersonDay: de 0 a 1";
        if (!(StudyMax is >= 0 and <= 5)) return $"{at}.StudyMax: de 0 a 5";
        if (!(MendPerDay is >= 0 and <= 1)) return $"{at}.MendPerDay: de 0 a 1";
        return null;
    }
}

public sealed record IncursionRemedy(int ResourceId, double Power);

/// <summary>O que custa estar numa casa que cai, e quem corre ou vai olhar.</summary>
public sealed record IncursionHarm
{
    public int Injury { get; init; } = 30;
    public double DeathShare { get; init; } = 0.08;
    /// <summary>Coragem (abertura contra aversão ao risco, menos o medo, 0..1): abaixo da primeira foge da região; acima da segunda vai ver.</summary>
    public double FleeBelow { get; init; } = 0.45;
    public double InvestigateFrom { get; init; } = 0.6;

    internal string? Validate(string at)
    {
        if (Injury is < 0 or > 100) return $"{at}.Injury: de 0 a 100";
        if (!(DeathShare is >= 0 and <= 1)) return $"{at}.DeathShare: de 0 a 1";
        if (!(FleeBelow is >= 0 and <= 1)) return $"{at}.FleeBelow: de 0 a 1";
        if (!(InvestigateFrom >= FleeBelow && InvestigateFrom <= 2)) return $"{at}.InvestigateFrom: de FleeBelow a 2";
        return null;
    }
}

/// <summary>Como o povo de um universo que acaba chega ao outro: em levas, na ordem do que é dado, nunca no passo da máquina.</summary>
public sealed record IncursionFlight
{
    /// <summary>Quantas pessoas passam por vez. Família não se divide: a leva fecha com a primeira que não cabe, e uma família maior que isto passa inteira.</summary>
    public int WavePeople { get; init; } = 40;
    /// <summary>Horas entre uma leva e a seguinte.</summary>
    public int WaveHours { get; init; } = 1;

    /// <summary>Em que leva (a partir de 0) passa cada família, dados os tamanhos na ordem em que elas passam.</summary>
    public IReadOnlyList<int> Waves(IReadOnlyList<int> families)
    {
        var waves = new int[families.Count];
        for (int i = 0, wave = 0, people = 0; i < families.Count; i++)
        {
            if (people > 0 && people + families[i] > WavePeople) (wave, people) = (wave + 1, 0);
            waves[i] = wave;
            people += families[i];
        }
        return waves;
    }

    internal string? Validate(string at) =>
        WavePeople is < 1 or > 1_000_000 ? $"{at}.WavePeople: de 1 a 1000000" : WaveHours is < 1 or > 720 ? $"{at}.WaveHours: de 1 a 720" : null;
}

/// <summary>O tempo que um universo parado deve e tem de viver antes do fim.</summary>
public sealed record IncursionDebt
{
    /// <summary>Dias que ele ainda pode dever quando o prazo chega, vividos na véspera, ao lado do mundo aberto, além da fatia dela. O que passa disso é vivido em fatias durante as etapas,
    /// nunca menores que isto (abrir um mundo do disco custa); se não couber, a colisão espera.</summary>
    public int WaitDays { get; init; } = 4;
    /// <summary>O maior trabalho de um dia de etapa, em dias vezes pessoas (medido: menos de 1 s com 100 e com 1.000). É dado, e não o relógio, para a história
    /// ser a mesma em qualquer máquina.</summary>
    public int SlicePersonDays { get; init; } = 7_000;
    /// <summary>Quantas pessoas a mais custa um mundo, seja qual for o tamanho dele (o clima, o campo, os bichos).</summary>
    public int WorldPeople { get; init; } = 170;
    /// <summary>Quantos dias antes do prazo começa a reta final: o mundo parado é montado antes de ter o que viver e fica montado até o fim, sem mudar em que dia vive cada fatia. É
    /// também o prazo de um fim pedido.</summary>
    public int LeadDays { get; init; } = 4;
    /// <summary>Quem deve mais dias que isto só colide se não houver outro par.</summary>
    public int MaxDays { get; init; } = 360;

    /// <summary>Quantos dias cabem numa fatia de um mundo com <paramref name="people"/> pessoas; <paramref name="ceiling"/>: o teto de qualquer simulação sob demanda;
    /// <paramref name="sharing"/>: quantos universos dividem o trabalho do dia. Nunca menos
    /// de 2: um por dia não alcança o relógio, que também anda um.</summary>
    public long SliceDays(long people, long ceiling, int sharing = 1) => Math.Max(2, Math.Min(ceiling, SlicePersonDays / Math.Max(1, sharing) / Math.Max(1, people + WorldPeople)));

    internal string? Validate(string at) =>
        WaitDays is < 1 or > 3600 ? $"{at}.WaitDays: de 1 a 3600" : SlicePersonDays is < 1 or > 1_000_000_000 ? $"{at}.SlicePersonDays: de 1 a 1000000000" : WorldPeople is < 0 or > 1_000_000 ? $"{at}.WorldPeople: de 0 a 1000000" : LeadDays is < 1 or > 360 ? $"{at}.LeadDays: de 1 a 360" : MaxDays is < 0 or > 3_600_000 ? $"{at}.MaxDays: de 0 a 3600000" : null;
}

/// <summary><see cref="Averted"/>: afastados sem dano. <see cref="Scarred"/>: afastados com cicatriz. <see cref="Merged"/>: a gente do menos estável passa toda
/// para o outro, e ele se fecha. <see cref="Destroyed"/>: o menos estável acaba, e parte da gente escapa. <see cref="Annihilated"/>: acabam os dois.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum IncursionOutcomeKind { Averted, Scarred, Merged, Destroyed, Annihilated }

public sealed record IncursionOutcomeRule
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public IncursionOutcomeKind Kind { get; init; }
    public double? MinGrip { get; init; }
    public double? MaxGrip { get; init; }
    /// <summary>Verdadeiro: só entre linhas da mesma história. Falso: só entre universos estranhos.</summary>
    public bool? SharedOrigin { get; init; }
    /// <summary>Parte das famílias do universo que acaba que chega ao outro.</summary>
    public double Escape { get; init; }

    internal string? Validate(string at)
    {
        if (string.IsNullOrWhiteSpace(Id) || Id.Contains('|')) return $"{at}.Id: texto obrigatório, sem '|'";
        if (string.IsNullOrWhiteSpace(Name)) return $"{at}.Name: texto obrigatório";
        if (!Enum.IsDefined(Kind)) return $"{at}.Kind: tipo desconhecido";
        if (!(Escape is >= 0 and <= 1)) return $"{at}.Escape: de 0 a 1";
        if (Kind == IncursionOutcomeKind.Merged && Escape < 1) return $"{at}.Escape: numa fusão todos passam (1)";
        return null;
    }
}
