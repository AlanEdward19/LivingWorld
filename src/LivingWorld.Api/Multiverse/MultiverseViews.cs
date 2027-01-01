using System.Text.Json.Serialization;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.History.Queries;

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

/// <summary>Um fato notável da linha; <c>Inherited</c>: aconteceu antes da divergência, na história comum.
/// <c>Names</c>: de quem dos participantes o mundo aberto ainda sabe o nome (vazio na linha parada).</summary>
public sealed record TimelineFact(long Id, long AtMs, string Kind, string Label, double Significance, IReadOnlyList<long> Participants, bool Inherited, IReadOnlyList<string> Names);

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

/// <summary><c>Elsewhere</c>: o que houve com a mesma pessoa do outro lado: dead, away (está em outra linha, ou veio de uma)
/// ou neverBorn. <c>Known</c>: quem joga conhece; os conhecidos vêm primeiro. Os outros só vão a quem administra (#1064).</summary>
public sealed record DiffPerson(long NpcId, string Name, int AgeYears, string Elsewhere, bool Known);

public sealed record DiffFact(long AtMs, string Kind, string Label, IReadOnlyList<long> Participants, bool Known);

/// <summary>Resposta de <c>GET /admin/diff</c>: a comparação do jogo e, de cada lado, os fatos que o outro não viveu.</summary>
public sealed record AdminDiffView(DiffView Lines, AdminDiffFacts InA, AdminDiffFacts InB);

/// <summary>Os fatos só deste lado, os mais marcantes primeiro. <c>Total</c> conta todos; <c>Items</c> é cortado no limite do pedido.</summary>
public sealed record AdminDiffFacts(int Total, IReadOnlyList<TruthFactView> Items);

/// <summary>Resposta de <c>GET /multiverse/preview</c>: o que se acha ao voltar a <c>AtMs</c> (o instante gravado que vale para o pedido) e o que a
/// passagem custa. <c>Gone</c>: quem vivia lá e já não vive aqui (primeiro quem o viajante conhece); <c>NotBorn</c>: quem vive aqui e lá ainda não
/// existia. <c>HomeId</c>: o universo de onde é quem viaja, quando está longe dele. Ao perguntar por um universo não há instante nem gente. <c>Full</c>: já não
/// cabe outra linha (a frase da recusa); nulo = cabe. <c>DiedIn</c> (#1463, omitido se não há): ao olhar para casa, a linha em que ele morreu; quem
/// pergunta é o que seguia vivo antes disso, e pode voltar. <c>Unbuilt</c> (#1453): os prédios de agora, na cidade de quem viaja, que naquele
/// instante ainda não estavam de pé; omitido = nenhum.</summary>
public sealed record PreviewView(
    Guid UniverseId, long? AtMs, long Population, long PopulationNow, int GoneCount, IReadOnlyList<PreviewPerson> Gone,
    int NotBornCount, IReadOnlyList<PreviewPerson> NotBorn, Guid? HomeId, PassageView? Passage, string? Full = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DiedIn = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<long>? Unbuilt = null);

public sealed record PreviewPerson(long NpcId, string Name, int AgeYears, bool Known);

/// <summary>Com o que o corpo do jogador atravessa e o risco. <c>Means</c>: power, object ou none; <c>Refusal</c>: por que não dá (nulo = dá).
/// As quatro chances somam 1; <c>MayFizzle</c>: o próprio poder pode falhar antes da passagem. <c>Injury</c> é a saúde que a falha custa (a crítica, o
/// dobro) e <c>DriftDays</c> o quanto a chegada torta erra. <c>Steps</c>: as etapas que a passagem leva (#1167). <c>Costs</c> e <c>Price</c>
/// (#1158, omitido no poder que não cobra do corpo) são os da travessia inteira. <c>PortalMs</c> (#1453): quanto o portal fica aberto
/// à espera de quem o abriu; o que se pagou por ele não volta se ninguém o atravessar. Omitido: a passagem leva a pessoa de onde está.</summary>
public sealed record PassageView(
    string Means, string? Name, bool Consumed, IReadOnlyList<string> Costs, bool MayFizzle, long? ReachMs, string? Refusal,
    int Difficulty, double Success, double Partial, double Failure, double Critical, int Injury, int DriftDays, IReadOnlyList<PassageStepView> Steps,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PowerPriceView? Price = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? PortalMs = null);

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
/// <param name="AsPlayer">O pedido vale como o do jogador (paga e rola), mesmo vindo com o token de admin: quem joga sozinho tem os dois.</param>
/// <param name="PowerId">O poder com que quem joga vai (#1167); nulo = o melhor que o corpo tem.</param>
/// <param name="SeenDeathPercent">O <c>price.deathPercent</c> que ele leu (#1158); se o risco já subiu, a recusa é 409.</param>
/// <param name="LookX">Para onde quem joga olha, e de onde: do olho dele (a câmera) até o corpo, em centésimos de célula. O portal se abre ali, à vista. Nulo = não se sabe.</param>
/// <param name="LookY">A outra metade de <paramref name="LookX"/>.</param>
public sealed record JumpRequest(long ToMs, bool Enter = true, string? Name = null, long? NpcId = null, string? PlayerId = null, bool AsPlayer = false, string? PowerId = null, double? SeenDeathPercent = null, int? LookX = null, int? LookY = null);

public sealed record EnterRequest(Guid UniverseId, long? NpcId = null, string? PlayerId = null, bool AsPlayer = false, string? PowerId = null, double? SeenDeathPercent = null, int? LookX = null, int? LookY = null);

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

/// <summary>#1166: as passagens em etapas de quem joga. <c>Mine</c>: a que ele abre (nulo = nenhuma); <c>Near</c>: as que ele percebe; <c>Marks</c>: onde o
/// chão à vista dele ainda guarda a de alguém. <c>UniverseId</c> e <c>NpcId</c>: onde e em que corpo ele está agora. <c>Leaving</c>: já passou, e o mundo de lá
/// está sendo aberto; <c>DateKnown</c> falso: caiu de outro tempo e ainda não sabe que dia é (#1167); <c>Last</c>: como acabou deste lado a última que ele abriu; <c>Slowed</c> (#1453): o tempo corria depressa e voltou ao normal por causa dela.</summary>
public sealed record PassagesView(long AtMs, PassageCrossingView? Mine, IReadOnlyList<PassageNearView> Near, IReadOnlyList<GroundMarkView> Marks,
    Guid UniverseId, long NpcId, bool Leaving, bool DateKnown, PassageEndView? Last, IReadOnlyList<PortalView> Portals,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WayHomeView? WayHome = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Slowed = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SignatureView? Signature = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ReadSignatureView>? Strangers = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AlteredView? Altered = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GuardianView? Guardian = null);

/// <summary>#1463: ele não tem mais com que voltar para casa: a célula onde chegou, e o instante a partir do qual ela se abre quando ele a pisa.</summary>
public sealed record WayHomeView(int X, int Y, long FromMs);

/// <summary>#1453: um portal aberto que ele vê (ou o que ele mesmo abriu). <c>Mine</c>: foi ele quem o abriu; <c>Used</c>: já o atravessaram, e fecha-se logo.
/// <c>ToMs</c>: volta no tempo ainda por fazer; nulo = dá para outra linha.</summary>
public sealed record PortalView(long Number, int X, int Y, int Floor, long OpenedMs, long ClosesMs, bool Mine, bool Used, long? ToMs);

/// <summary>#1174: quem zela pela história já o alcançou. <c>Step</c>: warn, intercept, charge, capture; <c>AgentId</c> e <c>AgentName</c>: quem veio, se está à vista; <c>Name</c>: em nome de quem, vazio para quem só o pressentiu;
/// <c>Answers</c>: o que ele pode responder agora (return, mend, serve, leave, refuse); <c>Deal</c>: o que combinou. Antes de ser alcançado, nada disto vem: ele não sabe que o procuram.</summary>
public sealed record GuardianView(string Step, string Name, string Says, IReadOnlyList<string> Answers,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? AgentId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AgentName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Deal = null);

/// <summary>#1174: a resposta de quem joga ao guardião.</summary>
public sealed record GuardianAnswerRequest(string? PlayerId, string? Answer);

/// <summary>#1173: o que sente da história alterada quem tem o poder de sentir. <c>Size</c>: 1 a 3. <c>X</c>, <c>Y</c> e <c>Who</c> só vêm depois, quando o rastro se define.</summary>
public sealed record AlteredView(int Year, string? City, int Size,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? X = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Y = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Who = null);

/// <summary>#1172: o que o corpo de quem joga sente por estar longe do próprio universo. <c>Level</c>: 1 (leve) a 3 (forte), sem o número do motor; <c>Feeling</c>: a frase para a ficha;
/// <c>Why</c>: só quando a pessoa já sabe.</summary>
public sealed record SignatureView(int Level, string Feeling, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Why = null);

/// <summary>Alguém à vista que não é deste universo, para quem sabe ler assinaturas. <c>Far</c>: 1 (quase daqui) a 3 (de muito longe).</summary>
public sealed record ReadSignatureView(long NpcId, string Name, int Far);

/// <summary><c>Cause</c> (como em <c>PassageBreakView</c>) nulo: foi até o fim e a história não cedeu. <c>Injury</c>: a saúde que isso custou.</summary>
public sealed record PassageEndView(long AtMs, string Step, string? Cause, int Injury, bool Refund, bool Paid);

/// <summary>Resposta de <c>GET /multiverse/known</c>: uma linha que o personagem conhece e o que ele lembra de lá.</summary>
public sealed record KnownLineView(Guid Id, string Name, bool IsCurrent, bool IsHome, IReadOnlyList<KnownMemoryView> Memories);

/// <summary><c>AgoMs</c>: há quanto tempo, no tempo de quem lembra.</summary>
public sealed record KnownMemoryView(string Text, long AgoMs);

/// <summary>A etapa de agora (<c>Step</c>: prepare, open, pass, arrive), de <c>SinceMs</c> a <c>EndsMs</c> do relógio do mundo, com todas as etapas do dado. <c>Risk</c>:
/// a chance de a passagem ceder no fim da abertura, contada agora (nulo = já cedeu); <c>Breaks</c>: o que acontece se algo a interromper nesta etapa — a
/// causa que não está na lista não a interrompe; <c>Paid</c>: já cobrou algo, que se devolve ou se perde.</summary>
public sealed record PassageCrossingView(
    string Passage, string Step, long SinceMs, long EndsMs, int X, int Y, long? ToMs, IReadOnlyList<PassageStepView> Steps, PassageRiskView? Risk,
    IReadOnlyList<PassageBreakView> Breaks, IReadOnlyList<PassageWitnessView> Witnesses, bool Paid);

public sealed record PassageStepView(string Step, int Ms, IReadOnlyList<string> Costs, double LightM, double SoundM, double TremorM);

/// <summary>As quatro chances somam 1; <c>Injury</c> é a saúde que a falha custa (a crítica, o dobro).</summary>
public sealed record PassageRiskView(int Difficulty, double Success, double Partial, double Failure, double Critical, int Injury);

/// <summary><c>Cause</c>: injury, held, energy ou giveUp. <c>Swept</c>: é levado assim mesmo, e chega fora do lugar.</summary>
public sealed record PassageBreakView(string Cause, int Injury, bool Refund, bool Swept, int DazeMs);

/// <summary>Alguém que reage à passagem e que ele enxerga. <c>Name</c> nulo: ele não conhece essa pessoa. <c>Doing</c>: watch, flee ou approach; quem se
/// aproxima pode querer impedir ou ir junto, e a tela não sabe qual.</summary>
public sealed record PassageWitnessView(long NpcId, string? Name, string Doing);

/// <summary>A passagem de outra pessoa. <c>NpcId</c> nulo: ele não viu quem é.</summary>
public sealed record PassageNearView(long? NpcId, string Step, long SinceMs, long EndsMs, int X, int Y, double LightM, double SoundM, double TremorM, string Sense);

public sealed record GroundMarkView(int X, int Y, double RadiusM, int Ease, long UntilMs);

/// <summary>Resposta de <c>POST /admin/events/{factId}/rewrite</c>. <c>AtMs</c>: onde a linha nova começa, sempre antes de <c>FactMs</c>.</summary>
public sealed record RewriteResponse(UniverseView Universe, long AtMs, long FactId, string FactKind, long FactMs);

/// <summary>A gênese de uma linha nascida de um fato reescrito: quem mandou, que data era no mundo aberto e qual fato.</summary>
public sealed record RewriteView(
    Guid UniverseId, Guid? ParentId, string Name, long DivergeMs, string Actor, long OrderedAtMs, long FactId, string FactKind, long FactMs);
