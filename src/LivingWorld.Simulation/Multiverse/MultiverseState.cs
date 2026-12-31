using System.Text.Json.Serialization;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Multiverse.Incursions;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>O que um universo sabe do multiverso (ADR-0068), parte do estado canônico só quando o cenário liga o bloco
/// <c>Multiverse</c>: as regras, a linhagem (nula na raiz), quem veio de fora, quem está fora e as travessias pedidas que o
/// hospedeiro ainda não atendeu. O registro dos outros universos (relógio, âncora, coleta) NÃO mora aqui: a mãe não guarda nada da
/// filha.</summary>
public sealed class MultiverseState
{
    private readonly List<TravelerLink> _travelers;
    private readonly List<AbsentPerson> _absent;
    private readonly List<CrossingRequest> _requests;
    private readonly List<Recollection> _recollections;
    private readonly List<WaitingKnowledge> _waiting;
    private readonly List<OngoingCrossing> _ongoing;
    private readonly List<GroundMark> _marks;
    private readonly List<NpcId> _undated;
    private readonly Dictionary<NpcId, PassageEnd> _ends = [];
    private readonly List<StayedBehind> _stays;
    private readonly List<WorldPortal> _portals;
    private readonly List<PersonSignature> _signatures;
    private readonly List<SelfMeeting> _meetings;
    private List<WorldIncursion>? _incursions;
    private List<IncursionDeed>? _deeds;

    public MultiverseState(MultiverseRules rules, UniverseLineage? lineage = null, IReadOnlyList<TravelerLink>? travelers = null,
        IReadOnlyList<AbsentPerson>? absent = null, IReadOnlyList<CrossingRequest>? requests = null, long nextCrossing = 0,
        IReadOnlyList<Recollection>? recollections = null, IReadOnlyList<WaitingKnowledge>? waiting = null,
        IReadOnlyList<OngoingCrossing>? ongoing = null, IReadOnlyList<GroundMark>? marks = null, IReadOnlyList<NpcId>? undated = null,
        IReadOnlyList<WorldIncursion>? incursions = null, IReadOnlyList<IncursionDeed>? deeds = null, IReadOnlyList<StayedBehind>? stays = null, long acts = 0,
        IReadOnlyList<WorldPortal>? portals = null, IReadOnlyList<PersonSignature>? signatures = null, AlterationLedger? alteration = null, GuardianLedger? guardian = null, IReadOnlyList<SelfMeeting>? meetings = null)
    {
        Rules = rules;
        Lineage = lineage;
        _travelers = [.. travelers ?? []];
        _absent = [.. absent ?? []];
        _requests = [.. requests ?? []];
        _recollections = [.. recollections ?? []];
        _waiting = [.. waiting ?? []];
        _ongoing = [.. ongoing ?? []];
        _marks = [.. marks ?? []];
        _undated = [.. undated ?? []];
        _stays = [.. stays ?? []];
        _portals = [.. portals ?? []];
        NextCrossing = nextCrossing;
        Acts = acts;
        _signatures = [.. signatures ?? []];
        _meetings = [.. meetings ?? []];
        Alteration = alteration;
        Guardian = guardian;
        _incursions = incursions is { Count: > 0 } ? [.. incursions] : null;
        _deeds = deeds is { Count: > 0 } ? [.. deeds] : null;
    }

    public MultiverseRules Rules { get; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public UniverseLineage? Lineage { get; }

    /// <summary>Quem está aqui e veio de outro universo, na ordem de chegada.</summary>
    public IReadOnlyList<TravelerLink> Travelers => _travelers;

    /// <summary>Quem é daqui e está em outro universo.</summary>
    public IReadOnlyList<AbsentPerson> Absent => _absent;

    /// <summary>Travessias que um poder ou artefato abriu e o hospedeiro ainda não levou adiante.</summary>
    public IReadOnlyList<CrossingRequest> Requests => _requests;

    /// <summary>As lembranças daqui que foram vividas em outro universo; nulo = nenhuma.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<Recollection>? Recollections => _recollections.Count == 0 ? null : _recollections;

    /// <summary>O que cada um sabe e aqui não existe (#756), seja visitante ou daqui; nulo = nada.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<WaitingKnowledge>? Waiting => _waiting.Count == 0 ? null : _waiting;

    /// <summary>As travessias em curso (#1166), na ordem em que começaram; nulo = nenhuma.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<OngoingCrossing>? Ongoing => _ongoing.Count == 0 ? null : _ongoing;

    /// <summary>As marcas que as passagens deixaram no chão daqui (#1166); nulo = nenhuma.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<GroundMark>? Marks => _marks.Count == 0 ? null : _marks;

    /// <summary>Quem caiu aqui de outro tempo e ainda não sabe que dia é (#1167, <see cref="LostInTime"/>); nulo = ninguém.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<NpcId>? Undated => _undated.Count == 0 ? null : _undated;

    /// <summary>Quem abriu ou pegou uma passagem que não levou a lugar nenhum, e por quê (#691); nulo = ninguém.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<StayedBehind>? Stays => _stays.Count == 0 ? null : _stays;

    /// <summary>Os portais abertos aqui (#1453), na ordem em que se abriram; nulo = nenhum.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<WorldPortal>? Portals => _portals.Count == 0 ? null : _portals;

    /// <summary>Alguém atravessa, ou há um portal aberto: pode haver quem deixou a rotina por causa disso.</summary>
    [JsonIgnore]
    public bool Moving => _ongoing.Count > 0 || _portals.Count > 0;

    /// <summary>Os pares da mesma pessoa que convivem aqui (#1453, <see cref="SelfMeetings"/>); nulo = nenhum.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<SelfMeeting>? Meetings => _meetings.Count == 0 ? null : _meetings;

    public SelfMeeting? MeetingOf(NpcId body) => _meetings.Find(m => m.Body == body);

    public WorldPortal? PortalOf(long number) => _portals.Find(p => p.Number == number);

    /// <summary>Quem não é inteiramente daqui, ou ainda se cura de ter estado longe (#1172, <see cref="Signatures"/>); nulo = ninguém.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PersonSignature>? Signatures => _signatures.Count == 0 ? null : _signatures;

    public PersonSignature? SignatureOf(NpcId npc) => _signatures.Find(s => s.Npc == npc);

    /// <summary>O rastro de quem é de fora e mexeu na história daqui (#1173, <see cref="Alterations"/>); nulo = nada.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AlterationLedger? Alteration { get; private set; }

    internal void Altered(AlterationLedger ledger) => Alteration = ledger;

    /// <summary>O que o guardião deste jogo fez aqui (#1174, <see cref="Guardians"/>); nulo = nada.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GuardianLedger? Guardian { get; private set; }

    internal void Guarded(GuardianLedger ledger) => Guardian = ledger;

    /// <summary>Como acabou a última travessia de quem alguém conduz, para a tela dizer (#1167). Não se grava, e nada do mundo a lê.</summary>
    public PassageEnd? EndOf(NpcId npc) => _ends.GetValueOrDefault(npc);

    /// <summary>Alguém passou por uma passagem em etapas e só falta o hospedeiro levá-lo: ele não espera a virada do dia.</summary>
    [JsonIgnore]
    public bool PassageOpen
    {
        get
        {
            foreach (var request in _requests)
                if (request.Rolled is not null) return true;
            return false;
        }
    }

    public OngoingCrossing? OngoingOf(NpcId npc)
    {
        foreach (var crossing in _ongoing)
            if (crossing.Npc == npc) return crossing;
        return null;
    }

    /// <summary>Número da próxima travessia que sai daqui (parte do id dela).</summary>
    public long NextCrossing { get; private set; }

    /// <summary>As colisões que este mundo sente ou sentiu (#691), como se veem daqui. Nulo sem nenhuma.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<WorldIncursion>? Incursions => _incursions;

    /// <summary>O que se fez aqui com a fronteira e o hospedeiro ainda não levou ao registro (na próxima virada de dia).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<IncursionDeed>? Deeds => _deeds;

    /// <summary>Quantos atos sobre a fronteira já se fizeram aqui: o número do último (<see cref="IncursionDeed.Number"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long Acts { get; private set; }

    /// <summary>De onde é o corpo <paramref name="body"/>, se veio de fora.</summary>
    public TravelerLink? LinkOf(NpcId body) => _travelers.Find(t => t.Body == body);

    /// <summary>O que o corpo <paramref name="body"/> sabe e aqui não existe.</summary>
    public ForeignKnowledge? WaitingOf(NpcId body) => _waiting.Find(w => w.Body == body)?.Knowledge;

    /// <summary>A pessoa daqui está em outro universo (ou a caminho): o corpo dela espera, e só a volta dela o retoma.</summary>
    public bool IsAbsent(NpcId home) => _absent.Exists(a => a.Home == home);

    internal long TakeCrossingNumber() => NextCrossing++;
    internal void Arrived(TravelerLink link)
    {
        _travelers.RemoveAll(t => t.Body == link.Body);
        _travelers.Add(link);
    }
    internal void Awaits(NpcId body, ForeignKnowledge? knowledge)
    {
        _waiting.RemoveAll(w => w.Body == body);
        if (knowledge is not null) _waiting.Add(new WaitingKnowledge(body, knowledge));
    }
    internal void Left(AbsentPerson person) => _absent.Add(person);
    internal void Bind(NpcId home, CrossingRequest request)
    {
        int at = _absent.FindIndex(a => a.Home == home);
        _absent[at] = _absent[at] with { Bound = request };
    }
    internal void CameBack(NpcId home) => _absent.RemoveAll(a => a.Home == home);
    internal void Settle(string crossingId)
    {
        int at = _absent.FindIndex(a => a.CrossingId == crossingId);
        if (at >= 0) _absent[at] = _absent[at] with { InTransit = null };
    }
    /// <summary>O hospedeiro disse a que universo chega quem saiu sem que o registro pudesse ouvir (<see cref="AbsentPerson.Bound"/>).</summary>
    internal void Routed(string crossingId, ulong toSeed)
    {
        int at = _absent.FindIndex(a => a.CrossingId == crossingId);
        if (at >= 0) _absent[at] = _absent[at] with { ToSeed = toSeed, Bound = null };
    }
    internal void Recalled(Recollection recollection) => _recollections.Add(recollection);
    internal void Forgot(IReadOnlySet<long> kept) => _recollections.RemoveAll(r => !kept.Contains(r.Memory));
    internal void Request(CrossingRequest request) => _requests.Add(request);
    /// <summary>O poder que abriu a passagem de <paramref name="npc"/> cobrou isto.</summary>
    internal void Charged(NpcId npc, string source, IReadOnlyList<string> costs)
    {
        int at = _requests.FindLastIndex(r => r.Npc == npc && r.Source == source && r.Costs is null);
        if (at >= 0) _requests[at] = _requests[at] with { Costs = costs };
        if (OngoingOf(npc) is { } begun && begun.Source == source) Put(begun with { Costs = [.. costs, .. begun.Costs ?? []] });
    }

    internal void Put(OngoingCrossing crossing)
    {
        int at = _ongoing.FindIndex(o => o.Npc == crossing.Npc);
        if (at >= 0) _ongoing[at] = crossing; else _ongoing.Add(crossing);
    }

    internal void Put(WorldPortal portal)
    {
        int at = _portals.FindIndex(p => p.Number == portal.Number);
        if (at >= 0) _portals[at] = portal; else _portals.Add(portal);
    }

    internal void Put(SelfMeeting meeting)
    {
        int at = _meetings.FindIndex(m => m.Body == meeting.Body);
        if (at >= 0) _meetings[at] = meeting; else _meetings.Add(meeting);
    }

    internal void Closed(long portal) => _portals.RemoveAll(p => p.Number == portal);

    internal void Tell(NpcId npc, PassageEnd end) => _ends[npc] = end;
    internal void LostTrack(NpcId npc)
    {
        if (!_undated.Contains(npc)) _undated.Add(npc);
    }
    internal void FoundDate(NpcId npc) => _undated.Remove(npc);

    /// <summary>Só as últimas de cada um: é lembrança, não livro.</summary>
    internal void Stayed(StayedBehind stay)
    {
        if (_stays.Count(s => s.Npc == stay.Npc) >= StaysKept) _stays.RemoveAt(_stays.FindIndex(s => s.Npc == stay.Npc));
        _stays.Add(stay);
    }

    private const int StaysKept = 8;

    internal void Signed(PersonSignature signature)
    {
        int at = _signatures.FindIndex(s => s.Npc == signature.Npc);
        if (at >= 0) _signatures[at] = signature; else _signatures.Add(signature);
    }

    internal void Unsigned(NpcId npc) => _signatures.RemoveAll(s => s.Npc == npc);

    internal void Ended(NpcId npc) => _ongoing.RemoveAll(o => o.Npc == npc);

    /// <summary>Uma marca por célula: a nova toma o lugar da que havia.</summary>
    internal void Marked(GroundMark mark)
    {
        _marks.RemoveAll(m => m.Cell == mark.Cell);
        _marks.Add(mark);
    }

    internal void Faded(long nowMs) => _marks.RemoveAll(m => m.UntilMs <= nowMs);
    internal void Answered(CrossingRequest request) => _requests.Remove(request);
    internal void Deed(IncursionDeed deed) => (_deeds ??= []).Add(deed with { Number = ++Acts });
    internal IReadOnlyList<IncursionDeed> TakeDeeds()
    {
        var taken = _deeds ?? [];
        _deeds = null;
        return taken;
    }
    internal void Reflect(WorldIncursion incursion)
    {
        int at = (_incursions ??= []).FindIndex(i => i.Id == incursion.Id);
        if (at >= 0) _incursions[at] = incursion;
        else _incursions.Add(incursion);
    }
}

/// <summary>Um viajante: o corpo daqui (<paramref name="Body"/>, identidade nova), de onde ele é (seed, linhagem e pessoa) e, se a mesma
/// pessoa já existia aqui, quem ela é (<paramref name="Counterpart"/>). Os dois coexistem; o vínculo é explícito. Quando ele parte, o
/// vínculo fica: se voltar, é o mesmo corpo que o povo daqui conheceu. Ramificar uma linha com um visitante dentro faz
/// dele dois, com a mesma casa: <paramref name="SplitAt"/> (a seed da linha onde ele se separou; nulo = o original) diz qual é qual.
/// <paramref name="Stranger"/>: veio do céu antes (#1040), e este mundo não tem céu simulado que guarde isso. <paramref name="LeftAtMs"/>: a data de lá quando ele saiu (#1453).
/// <paramref name="Spot"/>: onde ele pôs os pés ao chegar (#1463, <see cref="WayHome"/>).</summary>
public sealed record TravelerLink(
    NpcId Body, string CrossingId, ulong HomeSeed, NpcId Home, long ArrivedAtMs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NpcId? Counterpart = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] UniverseLineage? HomeLineage = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ulong? SplitAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Cosmos.Stranger? Stranger = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? LeftAtMs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CellCoord? Spot = null);

/// <summary>Quem é daqui e saiu para <paramref name="ToSeed"/>. Enquanto a chegada não é confirmada, <paramref name="InTransit"/> guarda
/// a pessoa e o que ela leva: é a parcela "em trânsito" da conservação, e é dela que se desfaz uma travessia interrompida.
/// <paramref name="InAddedRoom"/>: saiu de dentro de um cômodo acrescentado à casa (#984); a célula sozinha não diz se ele já estava lá.
/// <paramref name="Bound"/>: já passou, no meio de um dia em que o registro é também da fatia ao lado (#691); para onde vai se resolve por este pedido na virada, e até lá
/// <paramref name="ToSeed"/> é zero.</summary>
public sealed record AbsentPerson(
    NpcId Home, string CrossingId, ulong ToSeed, long LeftAtMs, long Coin,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TravelerCapsule? InTransit = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool InAddedRoom = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CrossingRequest? Bound = null);

/// <summary>A passagem de <paramref name="Npc"/> não levou a lugar nenhum em <paramref name="AtMs"/>, por <paramref name="Why"/>. Mora aqui, e não no fato: o fato de uma pessoa só pode pesar
/// pouco demais para o registro, e ela precisa saber por que ficou.</summary>
public sealed record StayedBehind(NpcId Npc, long AtMs, CrossingRefusal Why);

/// <summary>O que o corpo <paramref name="Body"/> daqui sabe e só vale em outro mundo.</summary>
public sealed record WaitingKnowledge(NpcId Body, ForeignKnowledge Knowledge);

/// <summary>A lembrança <paramref name="Memory"/> daqui é a <paramref name="FromId"/> do universo <paramref name="FromSeed"/>, onde foi vivida.</summary>
public sealed record Recollection(long Memory, ulong FromSeed, long FromId);

/// <summary>Travessia pedida dentro do mundo (efeito de poder). <paramref name="ToMs"/> = volta no tempo; nulo = a outro universo, que
/// o hospedeiro escolhe (a casa de quem está fora; senão o mais próximo). <paramref name="Costs"/>: o que o poder já cobrou, para
/// devolver se o hospedeiro recusar.
/// Os outros só vêm de uma travessia em etapas (#1166): <paramref name="Rolled"/>, o que a história já respondeu; <paramref name="ToSeed"/>, o universo
/// escolhido; <paramref name="LineName"/>, o nome pedido para a linha; <paramref name="Spent"/>, o objeto que se gastou; <paramref name="Passage"/>, por
/// onde vai; <paramref name="Crooked"/>, levado à força; <paramref name="With"/>, quem passa junto.
/// <paramref name="RiftTo"/> não é escolha de ninguém: a fenda de uma incursão (#691) o levou para esse universo, sem meio, sem preço e sem rolagem. <paramref name="Portal"/>: o portal que atravessou (#1453).</summary>
public sealed record CrossingRequest(
    NpcId Npc, long AtMs, string Source, long? ToMs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Costs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CrossingAttempt? Rolled = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ulong? ToSeed = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LineName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Spent = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Passage = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Crooked = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<NpcId>? With = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ulong? RiftTo = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? Portal = null)
{
    /// <summary>O que devolver a quem não foi.</summary>
    [JsonIgnore] public CrossingPrice Paid => new(Costs ?? [], Spent is { } resource ? new Domain.Geography.ResourceType(resource) : null);
}
