using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Core;

/// <summary>NPCs vivos em ordem de id, mais um índice por célula — derivado, fora do hash canônico.
/// O índice espacial é mantido por <see cref="Npc.LocationObserver"/> (único mutador de posição:
/// <see cref="Npc.MoveTo"/>), então consultas de vizinhança custam O(janela) em vez de O(população).</summary>
public sealed class AliveNpcIndex
{
    private readonly List<Npc> _alive;
    private readonly Dictionary<CellCoord, List<Npc>> _byCell = new();

    // AD-197h: no passo fino, quem viaja está na célula da rota em que a pose de agora o põe (TravelPose), não na origem: percepção,
    // testemunha e encontro (tudo que pergunta "quem está aqui?") o veem no caminho. Vazio de hora em hora: At é o de sempre.
    private readonly Dictionary<long, CellCoord> _pose = new();
    private readonly Dictionary<CellCoord, List<Npc>> _byPose = new();
    private readonly Dictionary<long, Npc> _posed = new(); // AD-197l: quem tem pose, para soltar sem varrer os vivos
    private readonly List<Npc> _unpose = [];

    // AD-197l: os viajantes em ordem de id, mantidos pelo aviso do NPC só enquanto o passo fino precisa deles (de hora em hora o aviso
    // fica desligado e nada é mantido)
    private readonly SortedDictionary<long, Npc> _travellers = new();
    private bool _tracking;

    // #353: de hora em hora, só quem saiu numa ida de mais de uma hora (a perna gravada na saída) tem pose: uma lista curta, na ordem das
    // saídas, sem ligar o aviso de todo viajante (o nó por saída e chegada da lista em ordem de id custava alocação no mundo grande)
    private readonly List<Npc> _hourlyLegs = [];

    /// <summary>#353: quem saiu de hora em hora numa ida de horas (com perna) e ainda pode estar no caminho. A pose passa por aqui.</summary>
    public List<Npc> HourlyLegs => _hourlyLegs;

    /// <summary>#353: há ida de horas a acompanhar de hora em hora.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasHourlyLegs => _hourlyLegs.Count > 0;

    /// <summary>#353: a saída de hora em hora gravou a perna de uma ida de horas.</summary>
    public void NoteHourlyLeg(Npc npc)
    {
        if (!_hourlyLegs.Contains(npc)) _hourlyLegs.Add(npc);
    }

    // #281 (17d): quem está dentro de cada prédio (a posição de quem dorme, trabalha ou entra), em ordem de id. Ligado na primeira
    // pergunta (#290): só o ruído pergunta, e o mundo grande sem ruído não paga o nó por entrada e saída do prédio. Ligado, é mantido
    // pelo aviso do NPC; ao carregar o índice é refeito e a primeira pergunta o liga de novo do estado.
    private readonly Dictionary<long, SortedDictionary<long, Npc>> _inside = new();
    private bool _trackingInside;

    /// <summary>Quem está dentro do prédio (<see cref="Npc.Interior"/>), em ordem de id; nulo se ninguém. Liga o acompanhamento na primeira vez (uma varredura dos vivos).</summary>
    public IReadOnlyCollection<Npc>? InsideOf(long building)
    {
        if (!_trackingInside) StartTrackingInside();
        return _inside.TryGetValue(building, out var set) && set.Count > 0 ? set.Values : null;
    }

    /// <summary>O índice de quem está dentro dos prédios está ligado (alguém já perguntou). Fora do JSON.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool TrackingInside => _trackingInside;

    // #353 (custo): quem tem Interior, por prédio (listas sem ordem), ligado na primeira pergunta como o de cima. O alcance da conversa de hora em hora olha só as
    // células perto de quem procura e, dos que estão dentro de prédio (a pose sai da planta: origem do prédio + célula local), estes grupos
    private readonly Dictionary<long, InteriorGroup> _interiorByBuilding = [];
    private readonly List<InteriorGroup> _interiorGroups = [];
    private bool _trackingInterior;

    /// <summary>#353: quem está dentro de um prédio, com a origem do prédio guardada por quem pergunta (<see cref="OriginStamp"/>: a origem vale enquanto o
    /// conjunto de prédios do mundo não muda). Derivado, fora do hash.</summary>
    public sealed class InteriorGroup(long building)
    {
        public long Building { get; } = building;
        public List<Npc> People { get; } = [];
        public long OriginStamp { get; set; } = -1;
        public CellCoord? Origin { get; set; }
    }

    /// <summary>#353: os vivos dentro de algum prédio (<see cref="Npc.Interior"/>), por prédio, sem ordem (há grupos vazios). Liga o acompanhamento na primeira vez
    /// (uma varredura dos vivos).</summary>
    public IReadOnlyList<InteriorGroup> InteriorGroups()
    {
        if (!_trackingInterior)
        {
            _trackingInterior = true;
            foreach (var group in _interiorGroups) group.People.Clear();
            foreach (var npc in _alive)
            {
                npc.InteriorObserver = OnInteriorChanged;
                if (npc.Interior is { } inside) AddInterior(inside.Building.Value, npc);
            }
        }
        return _interiorGroups;
    }

    /// <summary>#353: os vivos cuja <see cref="Npc.CurrentLocation"/> é <paramref name="cell"/>, sem as poses de viagem (o balde de <see cref="At"/> antes da troca pela pose).</summary>
    public IReadOnlyList<Npc> LocatedAt(CellCoord cell) =>
        _byCell.TryGetValue(cell, out var found) ? found : Array.Empty<Npc>();

    private void AddInterior(long building, Npc npc)
    {
        if (!_interiorByBuilding.TryGetValue(building, out var group))
        {
            _interiorByBuilding[building] = group = new InteriorGroup(building);
            _interiorGroups.Add(group);
        }
        if (!group.People.Contains(npc)) group.People.Add(npc);
    }

    private void RemoveInterior(long building, Npc npc)
    {
        if (!_interiorByBuilding.TryGetValue(building, out var group)) return;
        var people = group.People;
        int i = people.IndexOf(npc);
        if (i < 0) return;
        people[i] = people[^1];
        people.RemoveAt(people.Count - 1);
    }

    private void StartTrackingInside()
    {
        _trackingInside = true;
        _inside.Clear();
        foreach (var npc in _alive)
        {
            npc.InteriorObserver = OnInteriorChanged;
            if (npc.Interior is { } inside) AddInside(inside.Building.Value, npc);
        }
    }

    private AliveNpcIndex(List<Npc> alive)
    {
        _alive = alive;
        foreach (var npc in alive)
        {
            Track(npc);
            // #353: o mundo reaberto no meio de uma ida de horas (a perna é canônica) segue com a pose no caminho
            if (npc.CurrentAction == LivingWorld.Domain.Behavior.ActionType.Travel && npc.TravelLegTo is not null) _hourlyLegs.Add(npc);
        }
    }

    public IReadOnlyList<Npc> Alive => _alive;

    /// <summary>Muda a cada entrada ou saída de vivo: chave dos caches derivados dos vivos (AD-156, portadores vivos).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public long Version { get; private set; }

    /// <summary>Vivos com saúde ≤ <see cref="EndangeredHealth"/> (perigo observável). Mantido por
    /// <see cref="Npc.HealthObserver"/>: zero na imensa maioria dos ticks, e então nenhuma varredura de
    /// vizinhança pode encontrar ameaça.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int EndangeredCount { get; private set; }

    public const int EndangeredHealth = 1;

    /// <summary>NPCs vivos na célula (ordem do bucket não especificada). Vazio se nenhum. AD-197h: com poses de viagem no passo fino,
    /// quem viaja conta na célula da pose, não na da origem.</summary>
    public IReadOnlyList<Npc> At(CellCoord cell)
    {
        var bucket = _byCell.TryGetValue(cell, out var found) ? found : (IReadOnlyList<Npc>)Array.Empty<Npc>();
        if (_pose.Count == 0) return bucket;
        bool moved = false;
        for (int i = 0; i < bucket.Count && !moved; i++) moved = _pose.ContainsKey(bucket[i].Id.Value);
        bool arriving = _byPose.TryGetValue(cell, out var passing);
        if (!moved && !arriving) return bucket;
        var merged = new List<Npc>(bucket.Count + (passing?.Count ?? 0));
        foreach (var npc in bucket)
            if (!_pose.ContainsKey(npc.Id.Value)) merged.Add(npc);
        if (passing is not null) merged.AddRange(passing);
        return merged;
    }

    /// <summary>Há alguma pose de viagem em vigor. Fora do JSON: o hash volátil do índice fica o de antes.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasPoses => _pose.Count > 0;

    /// <summary>A célula da pose de viagem do NPC, se houver (no passo fino, longe da origem).</summary>
    public CellCoord? PoseOf(Npc npc) => _pose.TryGetValue(npc.Id.Value, out var cell) ? cell : null;

    /// <summary>Põe (ou tira, com nulo ou a própria célula do NPC) a pose de viagem.</summary>
    public void SetPose(Npc npc, CellCoord? cell)
    {
        long id = npc.Id.Value;
        bool had = _pose.TryGetValue(id, out var old);
        if (cell is not { } at || at == npc.CurrentLocation)
        {
            if (!had) return;
            _pose.Remove(id);
            _posed.Remove(id);
            RemoveFrom(_byPose, npc, old);
            return;
        }
        if (had && old == at) return;
        if (had) RemoveFrom(_byPose, npc, old);
        _pose[id] = at;
        _posed[id] = npc;
        AddTo(_byPose, npc, at);
    }

    public void ClearPoses()
    {
        _pose.Clear();
        _posed.Clear();
        _byPose.Clear();
    }

    /// <summary>AD-197l: quem viaja agora, em ordem de id. Liga o acompanhamento na primeira vez (uma varredura dos vivos); depois o
    /// NPC avisa ao começar ou deixar de viajar.</summary>
    public IReadOnlyCollection<Npc> Travellers()
    {
        {
            if (!_tracking)
            {
                _tracking = true;
                _travellers.Clear();
                foreach (var npc in _alive)
                {
                    npc.TravelObserver = OnTravelChanged;
                    if (npc.CurrentAction == LivingWorld.Domain.Behavior.ActionType.Travel) _travellers[npc.Id.Value] = npc;
                }
            }
            return _travellers.Values;
        }
    }

    /// <summary>Os viajantes estão sendo acompanhados (passo fino).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool TrackingTravellers => _tracking;

    /// <summary>Desliga o acompanhamento dos viajantes (de volta de hora em hora).</summary>
    public void StopTrackingTravellers()
    {
        if (!_tracking) return;
        _tracking = false;
        _travellers.Clear();
        foreach (var npc in _alive) npc.TravelObserver = null;
    }

    private void OnTravelChanged(Npc npc)
    {
        if (npc.CurrentAction == LivingWorld.Domain.Behavior.ActionType.Travel && npc.IsAlive) _travellers[npc.Id.Value] = npc;
        else _travellers.Remove(npc.Id.Value);
    }

    /// <summary>AD-197l: solta a pose de quem já não viaja com perna (chegou, mudou de ação), olhando só quem tem pose.</summary>
    public void PrunePoses()
    {
        if (_posed.Count == 0) return;
        _unpose.Clear();
        foreach (var npc in _posed.Values)
            if (!npc.IsAlive || npc.CurrentAction != LivingWorld.Domain.Behavior.ActionType.Travel || npc.TravelLegTo is null)
                _unpose.Add(npc);
        foreach (var npc in _unpose) SetPose(npc, null);
    }

    public static AliveNpcIndex RebuildFrom(WorldState world)
    {
        var alive = world.Npcs.Where(n => n.IsAlive).OrderBy(n => n.Id.Value).ToList();
        return new AliveNpcIndex(alive);
    }

    public void OnBorn(Npc npc)
    {
        if (!npc.IsAlive) return;
        int i = _alive.BinarySearch(npc, Comparer<Npc>.Create((a, b) => a.Id.Value.CompareTo(b.Id.Value)));
        if (i < 0)
        {
            _alive.Insert(~i, npc);
            Track(npc);
            Version++;
        }
    }

    public void OnDied(Npc npc)
    {
        for (int i = 0; i < _alive.Count; i++)
        {
            if (_alive[i].Id == npc.Id)
            {
                _alive.RemoveAt(i);
                Untrack(npc);
                Version++;
                return;
            }
        }
    }

    private void Track(Npc npc)
    {
        AddToBucket(npc, npc.CurrentLocation);
        npc.LocationObserver = OnMoved;
        if (_tracking)
        {
            npc.TravelObserver = OnTravelChanged;
            if (npc.CurrentAction == LivingWorld.Domain.Behavior.ActionType.Travel) _travellers[npc.Id.Value] = npc;
        }
        else npc.TravelObserver = null;
        npc.HealthObserver = OnHealthChanged;
        if (_trackingInside || _trackingInterior)
        {
            npc.InteriorObserver = OnInteriorChanged;
            if (_trackingInside && npc.Interior is { } inside) AddInside(inside.Building.Value, npc);
            if (_trackingInterior && npc.Interior is { } entered) AddInterior(entered.Building.Value, npc);
        }
        else npc.InteriorObserver = null; // #290: um índice anterior (reconstruído) não segue avisando este NPC
        if (npc.Health <= EndangeredHealth) EndangeredCount++;
    }

    private void Untrack(Npc npc)
    {
        SetPose(npc, null);
        RemoveFromBucket(npc, npc.CurrentLocation);
        npc.LocationObserver = null;
        npc.TravelObserver = null;
        _travellers.Remove(npc.Id.Value);
        npc.HealthObserver = null;
        npc.InteriorObserver = null;
        if (_trackingInside && npc.Interior is { } inside) RemoveInside(inside.Building.Value, npc);
        if (_trackingInterior && npc.Interior is { } left) RemoveInterior(left.Building.Value, npc);
        if (npc.Health <= EndangeredHealth) EndangeredCount--;
    }

    private void OnInteriorChanged(Npc npc, BuildingId? before)
    {
        if (_trackingInterior)
        {
            if (before is { } was) RemoveInterior(was.Value, npc);
            if (npc.Interior is { } now) AddInterior(now.Building.Value, npc);
        }
        if (!_trackingInside) return;
        if (before is { } b) RemoveInside(b.Value, npc);
        if (npc.Interior is { } inside) AddInside(inside.Building.Value, npc);
    }

    private void AddInside(long building, Npc npc)
    {
        if (!_inside.TryGetValue(building, out var set)) _inside[building] = set = new SortedDictionary<long, Npc>();
        set[npc.Id.Value] = npc;
    }

    private void RemoveInside(long building, Npc npc)
    {
        if (_inside.TryGetValue(building, out var set)) set.Remove(npc.Id.Value);
    }

    private void OnHealthChanged(Npc npc, int previous)
    {
        bool was = previous <= EndangeredHealth;
        bool now = npc.Health <= EndangeredHealth;
        if (was != now) EndangeredCount += now ? 1 : -1;
    }

    private void OnMoved(Npc npc, CellCoord previous)
    {
        if (_pose.Count > 0 && _pose.Remove(npc.Id.Value, out var posed)) // chegou: a pose acaba
        {
            _posed.Remove(npc.Id.Value);
            RemoveFrom(_byPose, npc, posed);
        }
        RemoveFromBucket(npc, previous);
        AddToBucket(npc, npc.CurrentLocation);
    }

    private void AddToBucket(Npc npc, CellCoord cell) => AddTo(_byCell, npc, cell);

    private void RemoveFromBucket(Npc npc, CellCoord cell) => RemoveFrom(_byCell, npc, cell);

    /// <summary>#469: baldes que esvaziaram, para a próxima célula ocupada (vazio, o balde reaproveitado é igual a um novo): na vila em
    /// metros a casa e a rua têm muito mais células, e cada passo para uma célula vazia criava uma lista.</summary>
    private readonly Stack<List<Npc>> _spareBuckets = new();
    private const int MaxSpareBuckets = 4096;

    private void AddTo(Dictionary<CellCoord, List<Npc>> index, Npc npc, CellCoord cell)
    {
        if (!index.TryGetValue(cell, out var bucket))
            index[cell] = bucket = _spareBuckets.Count > 0 ? _spareBuckets.Pop() : new List<Npc>(2);
        bucket.Add(npc);
    }

    private void RemoveFrom(Dictionary<CellCoord, List<Npc>> index, Npc npc, CellCoord cell)
    {
        if (!index.TryGetValue(cell, out var bucket)) return;
        int i = bucket.IndexOf(npc);
        if (i < 0) return;
        // A ordem do balde não é especificada: trocar pelo último evita deslocar centenas de referências
        // (a fazenda concentra o turno inteiro numa célula).
        int last = bucket.Count - 1;
        bucket[i] = bucket[last];
        bucket.RemoveAt(last);
        if (bucket.Count == 0)
        {
            index.Remove(cell);
            if (_spareBuckets.Count < MaxSpareBuckets) _spareBuckets.Push(bucket);
        }
    }
}
