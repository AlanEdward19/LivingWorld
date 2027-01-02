using LivingWorld.Domain.Geography;

namespace LivingWorld.Domain.Cognition;

/// <summary>Tipo de lembrança da própria vida (AD-138). Só o motor cria lembranças, a partir dos eventos que já emite.</summary>
public enum LifeEventKind : byte
{
    None = 0,
    ChildBorn = 1,
    ChildDied = 2,
    SpouseDied = 3,
    ParentDied = 4,
    SiblingDied = 5,
    FriendDied = 6,
    StillBirth = 7,
    Famine = 8,
    Betrayed = 9,
    BetrayedSpouse = 10,
    Robbed = 11,
    CaughtStealing = 12,
    AidReceived = 13,
    AidGiven = 14,
    Married = 15,
    Separated = 16,
    Abandoned = 17,
    Hired = 18,
    Fired = 19,
    Evicted = 20,
    TakenIn = 21,
    Violence = 22,
    FellIll = 23,
    HouseholdMemberIll = 24,
    InventionFailed = 25,
    InventionWorked = 26,
    UnwedPregnancy = 27,
    ChildUnwedPregnancy = 28,

    /// <summary>AD-150: condenado e punido pela justiça (multa, castigo); a lembrança dissuade de repetir.</summary>
    Punished = 29,

    /// <summary>AD-150: um parente foi morto por alguém (raiva que pede vingança).</summary>
    KinMurdered = 30,

    /// <summary>AD-150: acusado e condenado sem ter feito.</summary>
    WronglyPunished = 31,

    /// <summary>AD-154: vítima de violência sexual (trauma e medo duradouros; registro abstrato, sem detalhe).</summary>
    SexualAssault = 32,

    /// <summary>AD-154: foi sequestrado e mantido preso.</summary>
    Kidnapped = 33,

    /// <summary>AD-154: soube que um parente próximo sofreu violência sexual ou foi sequestrado.</summary>
    KinAssaulted = 34,

    /// <summary>AD-196: alguém de vínculo próximo sumiu sem deixar rastro (impacto em <c>PlayerRules.KinDisappeared</c>).</summary>
    KinDisappeared = 35,

    /// <summary>AD-196: reencontrou quem estava desaparecido (impacto em <c>PlayerRules.Reunited</c>).</summary>
    Reunited = 36,

    /// <summary>AD-197e: foi possuído por inteiro e viu o corpo fazer o que não queria (impacto em <c>PlayerRules.Possessed</c>).</summary>
    Possessed = 37,

    /// <summary>#259: uma interação social vivida (o impacto vem do catálogo social do cenário; <c>Other</c> é a outra pessoa).</summary>
    Social = 38,

    /// <summary>#688: viu no céu o que não explica: eclipse, cometa, aurora, estrela nova (impacto em <c>Cosmos.Events.Omens</c>).</summary>
    SkySign = 39,

    /// <summary>#688: sentiu cair o que veio do céu (impacto em <c>Cosmos.Events.Omens.Struck</c>).</summary>
    SkyStruck = 40,

    /// <summary>ADR-0073: viu alguém mostrar um poder (o impacto vem da reação da cultura de quem viu; <c>Other</c> é o portador).</summary>
    SawPower = 41,

    /// <summary>#210: escapou de um incêndio ou perdeu a casa para ele (o impacto vem do bloco <c>Fire</c> do cenário).</summary>
    HouseFire = 42,

    /// <summary>#176: viu uma peça inventada em uso ou exposta; <c>Other</c> é o design com o sinal trocado (nunca uma pessoa).</summary>
    SawDesign = 43,

    /// <summary>#217: alguém que tinha morrido está vivo outra vez (impacto em <c>AfterlifeRules</c>).</summary>
    DeadReturned = 44,

    /// <summary>#217: viu ou ouviu um fantasma.</summary>
    SawGhost = 45,

    /// <summary>#217: foi reconhecido por uma criança que diz tê-lo conhecido noutra vida, ou reconheceu alguém assim.</summary>
    PastLifeMet = 46,

    /// <summary>#691: viu o céu ou a terra de outro universo (impacto em <c>Multiverse.Incursions.Seen</c>).</summary>
    RiftSeen = 47,

    /// <summary>#691: estava onde o chão cedeu entre dois universos, ou perdeu o seu (impacto em <c>Multiverse.Incursions.Struck</c>).</summary>
    RiftStruck = 48,

    /// <summary>#148: alcançou o que queria da vida (orgulho).</summary>
    AspirationAchieved = 49,
    /// <summary>#148: desistiu do que queria da vida (frustração).</summary>
    AspirationAbandoned = 50,

    /// <summary>#1368: passou a ter um poder (<c>Other</c> é ele mesmo; o impacto vem da origem, em <c>powers.json</c>).</summary>
    GainedPower = 51,
    /// <summary>#1368: perdeu um poder que tinha (<c>Other</c> é ele mesmo).</summary>
    LostPower = 52,
    /// <summary>#1444: o próprio poder escapou do controle (<c>Other</c> é ele mesmo; o impacto vem de <c>Extraordinary.Mastery.SlipFear</c>).</summary>
    PowerSlipped = 53,
    /// <summary>#1460: viu alguém ser agredido (<c>Other</c> é quem bateu; o impacto vem do tamanho do que viu).</summary>
    SawViolence = 54,
    /// <summary>#1461: topou com um morto que não era dos seus (<c>Other</c> é quem morreu).</summary>
    SawDeath = 55,

    /// <summary>#1436: interrompeu uma gestação ou não deixou viver um recém-nascido (o impacto vem de <c>CrimeRules.RefusedBirth</c>).</summary>
    RefusedBirth = 56,
}

/// <summary>Uma lembrança episódica: o que aconteceu (<see cref="Kind"/>), com quem (<see cref="Other"/>, 0 = ninguém),
/// quando (<see cref="Tick"/>), quão marcante foi (<see cref="Salience"/>, 0..100) e a última vez que algo relacionado a
/// reavivou (<see cref="RehearsedTick"/>). #145: <see cref="Place"/> é onde foi, só no que põe medo de um lugar, e
/// <see cref="MarkedTick"/> a última vez em que esse mesmo acontecimento se repetiu, ou devastou (nulo = um susto só). A força atual decai a partir do último reforço; ver <c>PsycheRules.StrengthOf</c>.</summary>
public readonly record struct EpisodicMemory(LifeEventKind Kind, long Other, long Tick, int Salience, long RehearsedTick,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] CellCoord? Place = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? MarkedTick = null);

/// <summary>Vida interior do NPC (AD-138): lembranças da própria vida e emoções com duração. As emoções são guardadas em
/// milésimos no tick <see cref="AffectTick"/> e decaem sozinhas com o tempo (meia-vida por emoção), sem passo por tick:
/// quem lê calcula o valor atual. <see cref="CalmFromTick"/> é o tick a partir do qual todas já estão abaixo de 2% (leitura
/// barata). #145: <see cref="Beliefs"/> guarda o que
/// as lembranças fracas e repetidas deixaram ao se fundir. #144: <see cref="Heard"/> é o que ela viu ou ouviu contar da história. #163: <see cref="Prices"/>, os preços que ela conhece. Estado canônico; nulo = nada vivido ainda (snapshot antigo abre com nulo).</summary>
public sealed record PsycheState(
    IReadOnlyList<EpisodicMemory> Memories,
    long AffectTick = 0,
    long CalmFromTick = 0,
    int Grief = 0,
    int Fear = 0,
    int Anger = 0,
    int Joy = 0,
    int Shame = 0,
    int Loneliness = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<PersonalBelief>? Beliefs = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<HeardFact>? Heard = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<KnownPrice>? Prices = null)
{
    public static PsycheState Empty { get; } = new(Array.Empty<EpisodicMemory>());
}

/// <summary>Emoção discreta com duração.</summary>
public enum Emotion : byte
{
    Grief,
    Fear,
    Anger,
    Joy,
    Shame,
    Loneliness,
}

/// <summary>Emoções atuais (0..1), já decaídas para o tick lido.</summary>
public readonly record struct Affect(double Grief, double Fear, double Anger, double Joy, double Shame, double Loneliness)
{
    public static Affect Calm => default;

    public bool IsCalm => Grief <= 0 && Fear <= 0 && Anger <= 0 && Joy <= 0 && Shame <= 0 && Loneliness <= 0;

    /// <summary>Valência (−1..1): agradável menos desagradável.</summary>
    public double Valence => Math.Clamp(Joy - Grief - 0.6 * Fear - 0.4 * Anger - 0.6 * Shame - 0.5 * Loneliness, -1, 1);

    /// <summary>Ativação (0..1): medo, raiva e alegria agitam; tristeza não.</summary>
    public double Arousal => Math.Clamp(Fear + Anger + 0.5 * Joy, 0, 1);

    public double Of(Emotion emotion) => emotion switch
    {
        Emotion.Grief => Grief,
        Emotion.Fear => Fear,
        Emotion.Anger => Anger,
        Emotion.Joy => Joy,
        Emotion.Shame => Shame,
        _ => Loneliness,
    };
}
