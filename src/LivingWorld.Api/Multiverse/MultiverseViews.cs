namespace LivingWorld.Api.Multiverse;

/// <summary>Um universo em <c>GET /multiverse/universes</c> (contrato do épico #687). <c>NowMs</c>: que data é lá agora;
/// <c>SimulatedToMs</c>: até onde a história já foi vivida (a próxima visita simula o resto). <c>Seed</c> é texto (64 bits). <c>AnchorKinds</c> diz o que o
/// segura; <c>Collectable</c>: nada o segura e o prazo passou, a próxima coleta pedida o leva. <c>Bytes</c>: quanto ocupa em disco.
/// <c>Ended</c>: como acabou (nulo = existe); ninguém mais entra. <c>CosmosId</c>: o <c>universeId</c> de <c>/cosmos/universe</c>, igual em todas as linhas da mesma origem; nulo sem o bloco <c>Cosmos</c>.</summary>
public sealed record UniverseView(
    Guid Id, Guid? ParentId, string Kind, string Name, long DivergeMs, long NowMs, long SimulatedToMs, string Seed, IReadOnlyList<string> PackIds,
    int Anchors, double Stability, double[] Position, bool IsCurrent, IReadOnlyList<string> AnchorKinds,
    long Bytes, bool Collectable, string? CosmosId, UniverseEndView? Ended = null);

/// <summary>Resposta de <c>GET /multiverse/timeline</c>.</summary>
public sealed record TimelineView(
    Guid UniverseId, Guid? ParentId, string Name, long DivergeMs, long NowMs, long SimulatedToMs, IReadOnlyList<TimelineInstant> Instants,
    IReadOnlyList<TimelineBranch> Branches, IReadOnlyList<TimelineFact> Facts, IReadOnlyList<TimelineEvent> Events);

/// <summary>Um instante a que dá para voltar; <c>UniverseId</c> é a linha que o guarda (a mãe, antes da divergência).</summary>
public sealed record TimelineInstant(long AtMs, Guid UniverseId);

public sealed record TimelineBranch(Guid UniverseId, long AtMs);

/// <summary>Um fato notável da linha; <c>Inherited</c>: aconteceu antes da divergência, na história comum.</summary>
public sealed record TimelineFact(long Id, long AtMs, string Kind, string Label, double Significance, IReadOnlyList<long> Participants, bool Inherited);

/// <summary>Um acontecimento entre universos, com a data desta linha.</summary>
public sealed record TimelineEvent(long Id, string Kind, long AtMs, IReadOnlyList<Guid> Universes, string Payload, long? CauseId);

/// <summary>Resposta de <c>GET /multiverse/diff</c>. <c>SharedUntilMs</c>: até quando a história foi uma só (nulo = universos sem raiz
/// comum, comparados só nos números); <c>SameInBoth</c>: quantas pessoas vivem nos dois lados.</summary>
public sealed record DiffView(Guid A, Guid B, long? SharedUntilMs, DiffSide InA, DiffSide InB, int SameInBoth);

/// <summary>Um lado da comparação. Nascimentos e mortes contam da separação para cá; <c>FirstDivergence</c>: o primeiro fato daqui que
/// o outro lado não viveu; <c>OnlyHere</c> é cortado no limite do pedido, <c>OnlyHereCount</c> não.</summary>
public sealed record DiffSide(
    string Name, long AtMs, long Population, long Births, long Deaths, long Wealth, int Cities, int Technologies, int OnlyHereCount,
    IReadOnlyList<DiffPerson> OnlyHere, DiffFact? FirstDivergence);

/// <summary><c>Elsewhere</c>: o que houve com a mesma pessoa do outro lado: dead, away ou neverBorn.</summary>
public sealed record DiffPerson(long NpcId, string Name, int AgeYears, string Elsewhere);

public sealed record DiffFact(long AtMs, string Kind, string Label, IReadOnlyList<long> Participants);

/// <summary>Andamento de uma travessia ou simulação sob demanda. <c>Done</c> sem <c>Entered</c> e com <c>Partial</c>: o orçamento
/// acabou antes de chegar a agora; o que foi vivido está gravado, é só pedir de novo. <c>NpcId</c>: quem viaja (na chegada, o corpo de
/// lá); <c>Stage</c> cancelled: parou a pedido; refused: a passagem não se abriu (<c>Outcome</c> e <c>Detail</c> dizem como).</summary>
public sealed record MultiverseJobView(
    Guid JobId, Guid UniverseId, string Stage, long FromMs, long AtMs, long ToMs, double Progress, bool Done, bool Entered, bool Partial,
    bool Failed, string Error, long? NpcId = null, string Outcome = "success", string? Detail = null);

/// <summary><c>Outcome</c>: success, partialSuccess, criticalSuccess, failure ou criticalFailure (nas falhas não há <c>Universe</c>: a linha
/// não se abriu). <c>NpcId</c>: o corpo de quem viajou, onde ele estiver agora.</summary>
public sealed record JumpResponse(
    UniverseView? Universe, long AtMs, MultiverseJobView? Job, string Outcome = "success", string? Detail = null, long? NpcId = null);

/// <param name="ToMs">Instante pedido; vale o último gravado até ele. Depois de agora = viver o tempo que falta.</param>
/// <param name="Enter">Falso: só abre a linha, sem ir para ela.</param>
/// <param name="NpcId">Quem viaja (admin); a rota do jogador usa o corpo que ele conduz.</param>
public sealed record JumpRequest(long ToMs, bool Enter = true, string? Name = null, long? NpcId = null, string? PlayerId = null);

public sealed record EnterRequest(Guid UniverseId, long? NpcId = null, string? PlayerId = null);

public sealed record CreateUniverseRequest(string ScenarioJson, string? Name = null, string? PeriodId = null, IReadOnlyList<string>? PackIds = null);

/// <summary>Resposta de <c>POST /multiverse/collect</c>: as linhas apagadas, na ordem.</summary>
public sealed record CollectResponse(IReadOnlyList<Guid> Removed);

public sealed record PinRequest(bool Pinned);

/// <summary>O que uma operação do multiverso devolve: o valor, ou o status HTTP e a frase da recusa.</summary>
public readonly record struct Outcome<T>(T? Value, int Status, string Error) where T : class
{
    public static implicit operator Outcome<T>(T value) => new(value, 200, "");
    public static Outcome<T> Refuse(int status, string error) => new(null, status, error);
    public bool Ok => Value is not null;
}
