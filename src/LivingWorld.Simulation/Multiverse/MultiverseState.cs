using System.Text.Json.Serialization;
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
    private List<WorldIncursion>? _incursions;
    private List<IncursionDeed>? _deeds;

    public MultiverseState(MultiverseRules rules, UniverseLineage? lineage = null, IReadOnlyList<TravelerLink>? travelers = null,
        IReadOnlyList<AbsentPerson>? absent = null, IReadOnlyList<CrossingRequest>? requests = null, long nextCrossing = 0,
        IReadOnlyList<Recollection>? recollections = null, IReadOnlyList<WaitingKnowledge>? waiting = null,
        IReadOnlyList<WorldIncursion>? incursions = null, IReadOnlyList<IncursionDeed>? deeds = null)
    {
        Rules = rules;
        Lineage = lineage;
        _travelers = [.. travelers ?? []];
        _absent = [.. absent ?? []];
        _requests = [.. requests ?? []];
        _recollections = [.. recollections ?? []];
        _waiting = [.. waiting ?? []];
        NextCrossing = nextCrossing;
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

    /// <summary>Número da próxima travessia que sai daqui (parte do id dela).</summary>
    public long NextCrossing { get; private set; }

    /// <summary>As colisões que este mundo sente ou sentiu (#691), como se veem daqui. Nulo sem nenhuma.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<WorldIncursion>? Incursions => _incursions;

    /// <summary>O que se fez aqui com a fronteira e o hospedeiro ainda não levou ao registro (na próxima virada de dia).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<IncursionDeed>? Deeds => _deeds;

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
    internal void CameBack(NpcId home) => _absent.RemoveAll(a => a.Home == home);
    internal void Settle(string crossingId)
    {
        int at = _absent.FindIndex(a => a.CrossingId == crossingId);
        if (at >= 0) _absent[at] = _absent[at] with { InTransit = null };
    }
    internal void Recalled(Recollection recollection) => _recollections.Add(recollection);
    internal void Forgot(IReadOnlySet<long> kept) => _recollections.RemoveAll(r => !kept.Contains(r.Memory));
    internal void Request(CrossingRequest request) => _requests.Add(request);
    /// <summary>O poder que abriu a passagem de <paramref name="npc"/> cobrou isto.</summary>
    internal void Charged(NpcId npc, string source, IReadOnlyList<string> costs)
    {
        int at = _requests.FindLastIndex(r => r.Npc == npc && r.Source == source && r.Costs is null);
        if (at >= 0) _requests[at] = _requests[at] with { Costs = costs };
    }
    internal void Answered(CrossingRequest request) => _requests.Remove(request);
    internal void Deed(IncursionDeed deed) => (_deeds ??= []).Add(deed);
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
/// dele dois, com a mesma casa: <paramref name="SplitAt"/> (a seed da linha onde ele se separou; nulo = o original) diz qual é qual.</summary>
public sealed record TravelerLink(
    NpcId Body, string CrossingId, ulong HomeSeed, NpcId Home, long ArrivedAtMs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NpcId? Counterpart = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] UniverseLineage? HomeLineage = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ulong? SplitAt = null);

/// <summary>Quem é daqui e saiu para <paramref name="ToSeed"/>. Enquanto a chegada não é confirmada, <paramref name="InTransit"/> guarda
/// a pessoa e o que ela leva: é a parcela "em trânsito" da conservação, e é dela que se desfaz uma travessia interrompida.
/// <paramref name="InAddedRoom"/>: saiu de dentro de um cômodo acrescentado à casa (#984); a célula sozinha não diz se ele já estava lá.</summary>
public sealed record AbsentPerson(
    NpcId Home, string CrossingId, ulong ToSeed, long LeftAtMs, long Coin,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TravelerCapsule? InTransit = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool InAddedRoom = false);

/// <summary>O que o corpo <paramref name="Body"/> daqui sabe e só vale em outro mundo.</summary>
public sealed record WaitingKnowledge(NpcId Body, ForeignKnowledge Knowledge);

/// <summary>A lembrança <paramref name="Memory"/> daqui é a <paramref name="FromId"/> do universo <paramref name="FromSeed"/>, onde foi vivida.</summary>
public sealed record Recollection(long Memory, ulong FromSeed, long FromId);

/// <summary>Travessia pedida dentro do mundo (efeito de poder). <paramref name="ToMs"/> = volta no tempo; nulo = a outro universo, que
/// o hospedeiro escolhe (a casa de quem está fora; senão o mais próximo). <paramref name="Costs"/>: o que o poder já cobrou, para
/// devolver se o hospedeiro recusar. <paramref name="ToSeed"/> = a fenda de uma incursão o levou para esse universo, sem meio nem rolagem.</summary>
public sealed record CrossingRequest(
    NpcId Npc, long AtMs, string Source, long? ToMs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Costs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ulong? ToSeed = null);
