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

    /// <summary>ADR-0073: avisa, no instante em que muda, quem mudou de ação ou de lugar (rua ou prédio): a energia dos poderes rende por isso. Nulo com
    /// os poderes desligados.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    internal Action<Npc>? ConditionObserver { get; private set; }
    private readonly Dictionary<CellCoord, OccupiedCell> _byCell = new(); // #496: a célula guarda o balde e quem ali está fora do turno

    // AD-197h: no passo fino, quem viaja está na célula da rota em que a pose de agora o põe (TravelPose), não na origem: percepção,
    // testemunha e encontro (tudo que pergunta "quem está aqui?") o veem no caminho. Vazio de hora em hora: At é o de sempre.
    private readonly Dictionary<long, CellCoord> _pose = new();
    private readonly Dictionary<CellCoord, List<Npc>> _byPose = new();
    private readonly Dictionary<long, Npc> _posed = new(); // AD-197l: quem tem pose, para soltar sem varrer os vivos
    private readonly List<Npc> _unpose = [];

    // AD-197l: os viajantes em ordem de id, mantidos pelo aviso do NPC só enquanto o passo fino precisa deles (de hora em hora o aviso
    // fica desligado e nada é mantido)
    private readonly SortedDictionary<long, Npc> _travellers = new();
    private Npc[]? _travellerList; // #772 (custo): a mesma lista pronta; o passo fino a percorre a cada tick, e ela só muda quando alguém sai ou chega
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
    private readonly List<InteriorGroup> _interiorGroups = []; // #496: só os grupos com gente (o grupo que esvazia sai, o que ganha gente entra)
    private bool _trackingInterior;

    /// <summary>#353: quem está dentro de um prédio, com a origem do prédio guardada por quem pergunta (<see cref="OriginStamp"/>: a origem vale enquanto o
    /// conjunto de prédios do mundo não muda). Derivado, fora do hash.</summary>
    public sealed class InteriorGroup(long building)
    {
        public long Building { get; } = building;
        public List<Npc> People { get; } = [];
        public long OriginStamp { get; set; } = -1;
        public CellCoord? Origin { get; set; }

        /// <summary>#496: o prédio lido com <see cref="Origin"/> (na mesma marca). Derivado.</summary>
        internal LivingWorld.Domain.Cities.Buildings.Building? Structure;

        /// <summary>#496: relê o prédio e a origem dele, na marca <paramref name="stamp"/>.</summary>
        internal void Refresh(WorldState world, long stamp)
        {
            Structure = world.FindBuilding(new BuildingId(Building));
            Origin = Structure?.Position;
            OriginStamp = stamp;
        }

        /// <summary>#496: a posição do grupo na lista dos grupos com gente (e na das extensões); -1 fora dela.</summary>
        internal int Slot = -1;

        // #496: onde o grupo está entre as regiões (Placed: as regiões que a extensão alcança, R0..R1; Unplaced: sem origem; Pending: a localizar) e a extensão das células
        // locais de quem já esteve dentro (só cresce; Reached: já tem alguma)
        internal PlaceState Place;
        internal CellCoord R0, R1;
        internal int LocalMinX, LocalMinY, LocalMaxX, LocalMaxY;
        internal bool Reached;

        /// <summary>#496: quem de dentro está fora do turno e parado (<see cref="IsOffShift"/>), sem ordem. Quem pergunta só lê.</summary>
        public List<Npc> OffShift { get; } = [];

        /// <summary>#496: a extensão das poses de quem está dentro (<see cref="Origin"/> mais a célula local de cada um), com a marca de prédios em que vale.</summary>
        public GroupBounds BoundsAt(CellCoord origin, long stamp)
        {
            int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
            foreach (var npc in People)
            {
                var local = npc.Interior!.LocalCell;
                minX = Math.Min(minX, local.X);
                maxX = Math.Max(maxX, local.X);
                minY = Math.Min(minY, local.Y);
                maxY = Math.Max(maxY, local.Y);
            }
            return new GroupBounds(origin.X + minX, origin.Y + minY, origin.X + maxX, origin.Y + maxY, stamp);
        }
    }

    /// <summary>#496 (custo): a extensão das poses de quem está dentro de um prédio, guardada por quem pergunta com a marca dos prédios do mundo em que a origem do grupo
    /// foi lida (<see cref="InteriorGroup.OriginStamp"/>); -1, refazer (alguém entrou, saiu ou andou lá dentro). Derivado, fora do hash.</summary>
    public readonly record struct GroupBounds(int MinX, int MinY, int MaxX, int MaxY, long Stamp)
    {
        public static readonly GroupBounds Stale = new(0, 0, 0, 0, -1);

        /// <summary>Ninguém do grupo está a até <paramref name="radius"/> células de <paramref name="at"/>.</summary>
        public bool AllFartherThan(CellCoord at, int radius) =>
            MaxX < at.X - radius || MinX > at.X + radius || MaxY < at.Y - radius || MinY > at.Y + radius;
    }

    internal enum PlaceState { None, Pending, Placed, Unplaced }

    // #496 (custo): os grupos com gente por região de 16×16 células: cada grupo está em toda região que a extensão das poses possíveis de quem está dentro (a origem do prédio
    // mais a extensão das células locais que o grupo já teve, que só cresce) alarga em 3 toca. A origem vale enquanto o conjunto de prédios do mundo não muda (e um prédio sem
    // posição só a ganha uma vez); os sem origem ficam à parte; os que ganharam gente, cresceram ou mudaram de marca, a localizar na próxima pergunta
    private const int RegionShift = 4;
    private const int RegionMargin = 3;
    private readonly ListGrid<InteriorGroup> _groupsByRegion = new();
    private readonly List<InteriorGroup> _pendingGroups = [];
    private readonly List<InteriorGroup> _unplacedGroups = [];
    private long _placedStamp = long.MinValue;
    private static readonly List<InteriorGroup> NoGroups = [];

    /// <summary>#496: os grupos com gente cujo prédio não tem origem (sem posição ou fora do mundo), depois de <see cref="PlaceGroups"/>. Quem pergunta só lê.</summary>
    public List<InteriorGroup> UnplacedGroups() => _unplacedGroups;

    /// <summary>#496: os grupos com gente que podem ter alguém a até 3 células de <paramref name="at"/> (os de origem conhecida), depois de <see cref="PlaceGroups"/>, cada um uma vez.
    /// Quem pergunta só lê.</summary>
    public List<InteriorGroup> GroupsNear(CellCoord at) =>
        _groupsByRegion.Get(at.X >> RegionShift, at.Y >> RegionShift) ?? NoGroups;

    /// <summary>#496: localiza os grupos a localizar (a origem lida como na varredura do alcance: <see cref="InteriorGroup.Origin"/> com a marca dos prédios). Uma marca nova
    /// relocaliza todos; quem está sem origem tenta de novo a cada pergunta (a varredura relia a origem nula a cada vez).</summary>
    public void PlaceGroups(WorldState world)
    {
        long stamp = world.BuildingsStamp;
        if (_placedStamp != stamp)
        {
            foreach (var group in _interiorByBuilding.Values) group.Place = PlaceState.None;
            _groupsByRegion.ClearLists();
            _unplacedGroups.Clear();
            _pendingGroups.Clear();
            foreach (var group in _interiorGroups) { group.Place = PlaceState.Pending; _pendingGroups.Add(group); }
            _placedStamp = stamp;
        }
        if (_unplacedGroups.Count > 0)
        {
            foreach (var group in _unplacedGroups) { group.Place = PlaceState.Pending; _pendingGroups.Add(group); }
            _unplacedGroups.Clear();
        }
        if (_pendingGroups.Count == 0) return;
        foreach (var group in _pendingGroups)
        {
            if (group.Slot < 0) { group.Place = PlaceState.None; continue; }
            if (group.OriginStamp != stamp || group.Origin is null) group.Refresh(world, stamp);
            if (group.Origin is not { } origin)
            {
                group.Place = PlaceState.Unplaced;
                _unplacedGroups.Add(group);
                continue;
            }
            group.Place = PlaceState.Placed;
            group.R0 = new CellCoord((origin.X + group.LocalMinX - RegionMargin) >> RegionShift, (origin.Y + group.LocalMinY - RegionMargin) >> RegionShift);
            group.R1 = new CellCoord((origin.X + group.LocalMaxX + RegionMargin) >> RegionShift, (origin.Y + group.LocalMaxY + RegionMargin) >> RegionShift);
            for (int ry = group.R0.Y; ry <= group.R1.Y; ry++)
                for (int rx = group.R0.X; rx <= group.R1.X; rx++)
                {
                    _groupsByRegion.GetOrAdd(rx, ry).Add(group);
                }
        }
        _pendingGroups.Clear();
    }

    private void Unplace(InteriorGroup group)
    {
        switch (group.Place)
        {
            case PlaceState.Placed:
                for (int ry = group.R0.Y; ry <= group.R1.Y; ry++)
                    for (int rx = group.R0.X; rx <= group.R1.X; rx++)
                        SwapRemove(_groupsByRegion.Get(rx, ry)!, group);
                break;
            case PlaceState.Unplaced:
                SwapRemove(_unplacedGroups, group);
                break;
            case PlaceState.Pending:
                return; // fica na lista a localizar: sem gente, ela o pula (com gente de novo, já está nela)
        }
        group.Place = PlaceState.None;
    }

    private void Pend(InteriorGroup group)
    {
        if (group.Place != PlaceState.None) return;
        group.Place = PlaceState.Pending;
        _pendingGroups.Add(group);
    }

    /// <summary>#496: a célula local de quem está dentro entra na extensão do grupo; se a extensão cresce, o grupo localizado se localiza de novo.</summary>
    private void Reach(InteriorGroup group, Npc npc)
    {
        var local = npc.Interior!.LocalCell;
        if (group.Reached && local.X >= group.LocalMinX && local.X <= group.LocalMaxX && local.Y >= group.LocalMinY && local.Y <= group.LocalMaxY) return;
        if (!group.Reached) (group.LocalMinX, group.LocalMaxX, group.LocalMinY, group.LocalMaxY, group.Reached) = (local.X, local.X, local.Y, local.Y, true);
        group.LocalMinX = Math.Min(group.LocalMinX, local.X);
        group.LocalMaxX = Math.Max(group.LocalMaxX, local.X);
        group.LocalMinY = Math.Min(group.LocalMinY, local.Y);
        group.LocalMaxY = Math.Max(group.LocalMaxY, local.Y);
        if (group.Place == PlaceState.Placed)
        {
            Unplace(group);
            Pend(group);
        }
    }

    /// <summary>#496: a posição do grupo de <paramref name="building"/> em <see cref="InteriorGroups"/> (e em <see cref="InteriorBounds"/>); -1 sem ninguém dentro.</summary>
    public int InteriorSlotOf(long building) => _interiorByBuilding.TryGetValue(building, out var group) ? group.Slot : -1;

    // #496: a extensão de cada grupo com gente, na posição dele em _interiorGroups
    private GroupBounds[] _groupBounds = new GroupBounds[16];

    /// <summary>#496: as extensões dos grupos de <see cref="InteriorGroups"/>, na mesma posição (o arranjo pode ser maior que a lista). Quem pergunta grava a extensão
    /// que calculou; o índice a marca para refazer quando o grupo muda.</summary>
    public GroupBounds[] InteriorBounds() => _groupBounds;

    private void TouchGroup(InteriorGroup group)
    {
        if (group.Slot >= 0) _groupBounds[group.Slot] = GroupBounds.Stale;
    }

    /// <summary>#353: os vivos dentro de algum prédio (<see cref="Npc.Interior"/>), por prédio, sem ordem; #496: só os prédios com gente dentro. Liga o acompanhamento na
    /// primeira vez (uma varredura dos vivos). Quem pergunta não muda a lista.</summary>
    public List<InteriorGroup> InteriorGroups()
    {
        if (!_trackingInterior)
        {
            foreach (var group in _interiorGroups) { group.People.Clear(); group.Slot = -1; group.OffShift.Clear(); }
            _interiorGroups.Clear();
            _groupsByRegion.ClearLists();
            foreach (var group in _interiorByBuilding.Values) group.Place = PlaceState.None;
            _pendingGroups.Clear();
            _unplacedGroups.Clear();
            _placedStamp = long.MinValue;
            foreach (var npc in _alive)
            {
                npc.InteriorObserver = _onInterior ??= OnInteriorChanged;
                if (npc.Interior is { } inside) AddInterior(inside.Building.Value, npc);
            }
            // #496: quem está fora de prédio, por célula (o aviso de entrar e sair de prédio vale daqui em diante)
            foreach (var info in _byCell.Values)
            {
                info.Outside.Clear();
                info.OutsideOffShift.Clear();
                foreach (var npc in info.Bucket) AddOutside(info, npc);
            }
            _trackingInterior = true; // #921: só ligado depois de pronto
        }
        return _interiorGroups;
    }

    // #921: os vivos de cada cidade, em ordem de id. Ligado na primeira pergunta da projeção (o mundo sem ninguém olhando não paga nada); daí em diante, mantido por
    // nascimento, morte e mudança de cidade
    private Dictionary<CityId, List<Npc>>? _byCity;

    /// <summary>#921: os vivos da cidade, em ordem de id; liga o acompanhamento na primeira vez (uma varredura dos vivos). Só com o mundo parado (a trava do laço de tick): o motor
    /// lê e mantém o mesmo índice, por isso ele é montado à parte e só vale depois de pronto.</summary>
    internal IReadOnlyList<Npc> LivingIn(CityId city)
    {
        if (_byCity is null)
        {
            var ready = new Dictionary<CityId, List<Npc>>();
            foreach (var npc in _alive)
            {
                if (!ready.TryGetValue(npc.City, out var people)) ready[npc.City] = people = [];
                people.Add(npc); // _alive já vem em ordem de id
            }
            _byCity = ready;
        }
        return LivingInIfTracked(city)!;
    }

    /// <summary>#921: como <see cref="LivingIn"/>, sem ligar: nulo se o acompanhamento está desligado.</summary>
    internal IReadOnlyList<Npc>? LivingInIfTracked(CityId city) => _byCity is null ? null : _byCity.TryGetValue(city, out var people) ? people : [];

    private readonly List<Npc> _driven = [];
    private int _drivenCount;

    /// <summary>#956: os vivos que um jogador conduz, sem ordem, mantidos pelo aviso do próprio corpo desde a montagem do índice. Só com a trava do mundo.</summary>
    internal IReadOnlyList<Npc> Driven => _driven;

    /// <summary>#1246: quantos são. Pode ser lido sem a trava do mundo (o status do jogo): é um número publicado no instante em que um corpo ganha ou perde quem o conduz,
    /// morre, sai do mundo ou volta, nunca uma volta por lista que o laço pode estar mudando.</summary>
    internal int DrivenCount => Volatile.Read(ref _drivenCount);

    private void TrackController(Npc npc)
    {
        npc.ControllerObserver = _onControllerChanged ??= OnControllerChanged; // um índice anterior (reconstruído) não segue avisando este NPC
        if (npc.ControllerId is not null) OnControllerChanged(npc);
    }

    private Action<Npc>? _onControllerChanged;

    private void OnControllerChanged(Npc npc)
    {
        _driven.Remove(npc);
        if (npc is { IsAlive: true, ControllerId: not null }) _driven.Add(npc);
        Volatile.Write(ref _drivenCount, _driven.Count);
    }

    private static readonly Comparer<Npc> ById = Comparer<Npc>.Create((a, b) => a.Id.Value.CompareTo(b.Id.Value));

    private void TrackCity(Npc npc)
    {
        npc.CityObserver = _onCityChanged ??= OnCityChanged; // um índice anterior (reconstruído) não segue avisando este NPC
        if (_byCity is null) return;
        if (!_byCity.TryGetValue(npc.City, out var people)) _byCity[npc.City] = people = [];
        int at = people.Count == 0 || people[^1].Id.Value < npc.Id.Value ? ~people.Count : people.BinarySearch(npc, ById);
        if (at < 0) people.Insert(~at, npc);
    }

    private void UntrackCity(Npc npc, CityId city)
    {
        if (_byCity is null || !_byCity.TryGetValue(city, out var people)) return;
        int at = people.BinarySearch(npc, ById);
        if (at >= 0) people.RemoveAt(at);
    }

    private Action<Npc, CityId>? _onCityChanged;

    // #147 (custo): um aviso de cada tipo por índice, dividido por todas as pessoas: um objeto por pessoa era uma ida fria à memória a cada aviso
    private Action<Npc, BuildingId?>? _onInterior;
    private Action<Npc>? _onTravel;
    private Action<Npc, CellCoord>? _onMoved;
    private Action<Npc, int>? _onHealth;
    private Action<Npc, LivingWorld.Domain.Behavior.ActionType?>? _onAction;

    /// <summary>#1143: muda a cada vivo que troca de cidade; com <see cref="Version"/>, a marca da população de cada cidade.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    internal long CityMoves { get; private set; }

    private void OnCityChanged(Npc npc, CityId before)
    {
        CityMoves++;
        if (_byCity is null) return;
        UntrackCity(npc, before);
        TrackCity(npc);
    }

    /// <summary>#921: quem está dentro de um prédio só (<see cref="Npc.Interior"/>), sem ordem; vazio se ninguém. Liga o acompanhamento como <see cref="InteriorGroups"/>. Quem
    /// pergunta só lê.</summary>
    internal IReadOnlyList<Npc> PeopleIn(long building)
    {
        InteriorGroups();
        return _interiorByBuilding.TryGetValue(building, out var group) ? group.People : [];
    }

    /// <summary>#353: os vivos cuja <see cref="Npc.CurrentLocation"/> é <paramref name="cell"/>, sem as poses de viagem (o balde de <see cref="At"/> antes da troca pela pose).</summary>
    public IReadOnlyList<Npc> LocatedAt(CellCoord cell) =>
        _byCell.TryGetValue(cell, out var found) ? found.Bucket : Array.Empty<Npc>();

    private void AddInterior(long building, Npc npc)
    {
        if (!_interiorByBuilding.TryGetValue(building, out var group))
            _interiorByBuilding[building] = group = new InteriorGroup(building);
        if (!group.People.Contains(npc))
        {
            group.People.Add(npc);
            if (IsOffShift(npc.CurrentAction)) group.OffShift.Add(npc);
            Reach(group, npc);
        }
        if (group.Slot < 0) // #496: o prédio passa a ter gente dentro
        {
            group.Slot = _interiorGroups.Count;
            _interiorGroups.Add(group);
            if (_groupBounds.Length < _interiorGroups.Count) Array.Resize(ref _groupBounds, _groupBounds.Length * 2);
            Pend(group);
        }
        TouchGroup(group);
    }

    private void RemoveInterior(long building, Npc npc)
    {
        if (!_interiorByBuilding.TryGetValue(building, out var group)) return;
        var people = group.People;
        int i = people.IndexOf(npc);
        if (i < 0) return;
        TouchGroup(group);
        if (IsOffShift(npc.CurrentAction)) SwapRemove(group.OffShift, npc);
        people[i] = people[^1];
        people.RemoveAt(people.Count - 1);
        if (people.Count > 0 || group.Slot < 0) return;
        // #496: o prédio esvaziou: sai da lista dos grupos com gente (troca pelo último, com a extensão dele)
        int last = _interiorGroups.Count - 1;
        var lastGroup = _interiorGroups[last];
        _interiorGroups[group.Slot] = lastGroup;
        _groupBounds[group.Slot] = _groupBounds[last];
        lastGroup.Slot = group.Slot;
        _interiorGroups.RemoveAt(last);
        group.Slot = -1;
        Unplace(group);
    }

    private void StartTrackingInside()
    {
        _trackingInside = true;
        _inside.Clear();
        foreach (var npc in _alive)
        {
            npc.InteriorObserver = _onInterior ??= OnInteriorChanged;
            if (npc.Interior is { } inside) AddInside(inside.Building.Value, npc);
        }
    }

    private readonly Action<Npc, HouseholdId?> _onHouseholdChanged; // #1228

    private AliveNpcIndex(List<Npc> alive, Action<Npc>? conditions, Action<Npc, HouseholdId?> household)
    {
        _alive = alive;
        _onHouseholdChanged = household;
        ConditionObserver = conditions;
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
        var bucket = _byCell.TryGetValue(cell, out var found) ? found.Bucket : (IReadOnlyList<Npc>)Array.Empty<Npc>();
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
    public Npc[] Travellers()
    {
        {
            if (!_tracking)
            {
                _tracking = true;
                _travellers.Clear();
                _travellerList = null;
                foreach (var npc in _alive)
                {
                    npc.TravelObserver = _onTravel ??= OnTravelChanged;
                    if (npc.CurrentAction == LivingWorld.Domain.Behavior.ActionType.Travel) _travellers[npc.Id.Value] = npc;
                }
            }
            return _travellerList ??= [.. _travellers.Values];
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
        _travellerList = null;
        foreach (var npc in _alive) npc.TravelObserver = null;
    }

    private void OnTravelChanged(Npc npc)
    {
        _travellerList = null;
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
        return new AliveNpcIndex(alive, world.Extraordinary.Enabled
            ? npc => LivingWorld.Simulation.Extraordinary.Realtime.PowerEnergy.OnCondition(world, npc) : null,
            (npc, before) => LivingWorld.Simulation.Invention.Hands.LeftHouse(world, npc, before));
    }

    /// <summary>#1368: os poderes chegaram ao mundo depois do índice: o corpo de cada um passa a avisar do que muda nele.</summary>
    internal void WatchCondition(Action<Npc> observer)
    {
        ConditionObserver = observer;
        foreach (var npc in _alive) npc.InteriorObserver = _onInterior ??= OnInteriorChanged;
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
        npc.LocationObserver = _onMoved ??= OnMoved;
        npc.HouseholdObserver = _onHouseholdChanged;
        TrackCity(npc);
        TrackController(npc);
        if (_tracking)
        {
            npc.TravelObserver = _onTravel ??= OnTravelChanged;
            if (npc.CurrentAction == LivingWorld.Domain.Behavior.ActionType.Travel) _travellers[npc.Id.Value] = npc;
            _travellerList = null;
        }
        else npc.TravelObserver = null;
        npc.HealthObserver = _onHealth ??= OnHealthChanged;
        npc.ActionObserver = _onAction ??= OnActionChanged;
        if (_trackingInside || _trackingInterior || ConditionObserver is not null)
        {
            npc.InteriorObserver = _onInterior ??= OnInteriorChanged;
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
        npc.HouseholdObserver = null;
        npc.CityObserver = null;
        npc.ControllerObserver = null;
        if (_driven.Remove(npc)) Volatile.Write(ref _drivenCount, _driven.Count);
        UntrackCity(npc, npc.City);
        npc.TravelObserver = null;
        _travellers.Remove(npc.Id.Value);
        _travellerList = null;
        npc.HealthObserver = null;
        npc.ActionObserver = null;
        npc.InteriorObserver = null;
        if (_trackingInside && npc.Interior is { } inside) RemoveInside(inside.Building.Value, npc);
        if (_trackingInterior && npc.Interior is { } left) RemoveInterior(left.Building.Value, npc);
        if (npc.Health <= EndangeredHealth) EndangeredCount--;
    }

    private void OnInteriorChanged(Npc npc, BuildingId? before)
    {
        if (before is null != npc.Interior is null) ConditionObserver?.Invoke(npc);
        if (before is { } same && npc.Interior?.Building == same) // #496: andou dentro do mesmo prédio (célula ou andar): só a extensão do grupo muda
        {
            if (_trackingInterior && _interiorByBuilding.TryGetValue(same.Value, out var moved))
            {
                TouchGroup(moved);
                Reach(moved, npc);
            }
            return;
        }
        if (_trackingInterior)
        {
            if (before is { } was) RemoveInterior(was.Value, npc);
            if (npc.Interior is { } now) AddInterior(now.Building.Value, npc);
            // #496: entrou da rua ou saiu para ela: a lista de fora da célula muda
            if (before is null != npc.Interior is null && _byCell.TryGetValue(npc.CurrentLocation, out var info))
            {
                if (npc.Interior is null) AddOutside(info, npc);
                else
                {
                    Leave(info.Outside, npc, CrowdList.Outside);
                    if (IsOffShift(npc.CurrentAction)) Leave(info.OutsideOffShift, npc, CrowdList.OffShift);
                }
            }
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

    /// <summary>#496: fora do turno e parado (nem no trabalho nem de saída): a companhia que fica e quem espera gente (#488) estão entre estes, e a varredura deles olha só a lista
    /// de cada célula e prédio (a lavoura com o turno inteiro numa célula não se varre a cada partida).</summary>
    public static bool IsOffShift(LivingWorld.Domain.Behavior.ActionType? action) =>
        action is not (LivingWorld.Domain.Behavior.ActionType.Work or LivingWorld.Domain.Behavior.ActionType.Travel);

    private void OnActionChanged(Npc npc, LivingWorld.Domain.Behavior.ActionType? previous)
    {
        ConditionObserver?.Invoke(npc);
        bool free = IsOffShift(npc.CurrentAction);
        if (free == IsOffShift(previous)) return;
        if (_trackingInterior && npc.Interior is null && _byCell.TryGetValue(npc.CurrentLocation, out var info)) FlipOutside(info, npc, free);
        if (_trackingInterior && npc.Interior is { } inside && _interiorByBuilding.TryGetValue(inside.Building.Value, out var group) && group.Slot >= 0) Flip(group.OffShift, npc, free);
    }

    private void AddOutside(OccupiedCell info, Npc npc)
    {
        if (npc.Interior is not null) return;
        Join(info.Outside, npc, CrowdList.Outside);
        if (IsOffShift(npc.CurrentAction)) Join(info.OutsideOffShift, npc, CrowdList.OffShift);
    }

    private void RemoveOutside(OccupiedCell info, Npc npc)
    {
        if (npc.Interior is not null) return;
        Leave(info.Outside, npc, CrowdList.Outside);
        if (IsOffShift(npc.CurrentAction)) Leave(info.OutsideOffShift, npc, CrowdList.OffShift);
    }

    private void FlipOutside(OccupiedCell info, Npc npc, bool add)
    {
        if (add) Join(info.OutsideOffShift, npc, CrowdList.OffShift);
        else Leave(info.OutsideOffShift, npc, CrowdList.OffShift);
    }

    /// <summary>As três listas de uma célula (<see cref="OccupiedCell"/>) em que uma pessoa pode estar.</summary>
    private enum CrowdList { Bucket, Outside, OffShift }

    // #525 (custo): a posição de cada pessoa (pelo id) nas três listas da célula dela. Sair de uma multidão procurava a pessoa na lista inteira, e o posto de trabalho com milhares
    // na mesma célula pagava isso a cada um que chegava ou saía (o quadrado da população). A posição é só um palpite conferido: sem ele (id fora do arranjo), a busca de antes
    private const int CrowdLists = 3, MaxTrackedId = 1 << 20;
    private int[] _slots = [];

    private void Join(List<Npc> list, Npc npc, CrowdList which)
    {
        SetSlot(npc, which, list.Count);
        list.Add(npc);
    }

    /// <summary>Tira a pessoa da lista, trocando pela última (a ordem não é especificada); a posição em que ela estava, ou -1.</summary>
    private int Leave(List<Npc> list, Npc npc, CrowdList which)
    {
        int i = SlotOf(npc, which);
        if ((uint)i >= (uint)list.Count || !ReferenceEquals(list[i], npc)) i = list.IndexOf(npc);
        if (i < 0) return -1;
        int last = list.Count - 1;
        if (i != last)
        {
            list[i] = list[last];
            SetSlot(list[i], which, i);
        }
        list.RemoveAt(last);
        return i;
    }

    private int SlotOf(Npc npc, CrowdList which)
    {
        long at = npc.Id.Value * CrowdLists + (int)which;
        return (ulong)at < (ulong)_slots.Length ? _slots[at] : -1;
    }

    private void SetSlot(Npc npc, CrowdList which, int slot)
    {
        long id = npc.Id.Value;
        if (id is < 0 or >= MaxTrackedId) return;
        if (id * CrowdLists + CrowdLists > _slots.Length)
            Array.Resize(ref _slots, (int)Math.Max(id + 1, Math.Min(MaxTrackedId, _slots.Length / CrowdLists * 2L)) * CrowdLists);
        _slots[id * CrowdLists + (int)which] = slot;
    }

    // #525 (custo): a célula de cada vivo (Npc.CurrentLocation) num arranjo denso pelo id: "está perto?" sobre a lista de conhecidos não toca em cada pessoa
    private static readonly CellCoord Nowhere = new(int.MinValue, int.MinValue);
    private CellCoord[] _places = [];

    private void SetPlace(Npc npc, CellCoord cell)
    {
        long id = npc.Id.Value;
        if (id is < 0 or >= MaxTrackedId) return;
        if (id >= _places.Length)
        {
            int from = _places.Length;
            Array.Resize(ref _places, (int)Math.Max(id + 1, Math.Min(MaxTrackedId, from * 2L)));
            Array.Fill(_places, Nowhere, from, _places.Length - from);
        }
        _places[id] = cell;
    }

    /// <summary>#525: falso só se a pessoa é viva e está a mais de <paramref name="radius"/> células de <paramref name="at"/> (<see cref="Npc.CurrentLocation"/>, sem as poses); quem não está no
    /// arranjo (morto, id fora dele) dá verdadeiro, e quem pergunta confere na pessoa.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public bool MayBeWithin(NpcId id, CellCoord at, int radius)
    {
        if ((ulong)id.Value >= (ulong)_places.Length) return true;
        var cell = _places[id.Value];
        return cell == Nowhere || (Math.Abs(cell.X - at.X) <= radius && Math.Abs(cell.Y - at.Y) <= radius);
    }

    private static void Flip(List<Npc> free, Npc npc, bool add)
    {
        if (add) free.Add(npc);
        else SwapRemove(free, npc);
    }

    private static void SwapRemove<T>(List<T> list, T npc) where T : class
    {
        int i = list.IndexOf(npc);
        if (i < 0) return;
        list[i] = list[^1];
        list.RemoveAt(list.Count - 1);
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
        ConditionObserver?.Invoke(npc);
    }

    /// <summary>#153: a marca da visão do mercado (interna: o que é público neste índice entra no hash volátil): a última visão montada vale para todas, como o memo dela sempre foi (no passo fino, a pose de um viajante monta outra no meio da decisão).</summary>
    internal OccupancyMark MarketMark { get; } = new();

    /// <summary>#153: a marca do chão da decisão: só o começo do tick dela a refaz (<see cref="GroundOccupancy.Restart"/>).</summary>
    internal OccupancyMark GroundMark { get; } = new();

    /// <summary>#153: marca este momento em <paramref name="mark"/>: <see cref="OccupiedAt"/> passa a responder por ele.</summary>
    internal void Mark(OccupancyMark mark)
    {
        mark.Before.Clear();
        mark.On = true;
    }

    /// <summary>#153: havia alguém vivo em <paramref name="cell"/> no momento de <paramref name="mark"/>? Sem percorrer os vivos: o índice anota só a célula que enche ou esvazia depois dele.</summary>
    internal bool OccupiedAt(OccupancyMark mark, CellCoord cell) => mark.Before.TryGetValue(cell, out bool had) ? had : _byCell.ContainsKey(cell);

    private void Note(CellCoord cell, bool had)
    {
        if (MarketMark.On) MarketMark.Before.TryAdd(cell, had);
        if (GroundMark.On) GroundMark.Before.TryAdd(cell, had);
    }

    private void AddToBucket(Npc npc, CellCoord cell)
    {
        if (!_byCell.TryGetValue(cell, out var info))
        {
            Note(cell, had: false);
            // #496: a célula passa a ter gente: entra no bloco dela (o balde vem com a célula, reaproveitado como em #469)
            _byCell[cell] = info = _spareCrowds.Remove(cell, out var own) ? own : _spareCells.Count > 0 ? _spareCells.Pop() : new OccupiedCell();
            info.Cell = cell;
            var block = new CellCoord(cell.X >> BlockShift, cell.Y >> BlockShift);
            var cells = _occupiedByBlock.GetOrAdd(block.X, block.Y);
            info.Block = cells;
            info.BlockSlot = cells.Count;
            cells.Add(info);
        }
        Join(info.Bucket, npc, CrowdList.Bucket);
        info.Ids.Add(npc.Id.Value);
        SetPlace(npc, cell);
        if (_trackingInterior) AddOutside(info, npc);
    }

    private void RemoveFromBucket(Npc npc, CellCoord cell)
    {
        if (!_byCell.TryGetValue(cell, out var info)) return;
        var bucket = info.Bucket;
        int left = Leave(bucket, npc, CrowdList.Bucket); // a ordem do balde não é especificada (RemoveFrom)
        if (left < 0) return;
        info.Ids[left] = info.Ids[^1];
        info.Ids.RemoveAt(info.Ids.Count - 1);
        SetPlace(npc, Nowhere);
        if (_trackingInterior) RemoveOutside(info, npc);
        if (bucket.Count > 0) return;
        Note(cell, had: true);
        _byCell.Remove(cell);
        // #496: a célula esvaziou: sai do bloco (troca pela última do bloco)
        var cells = info.Block!;
        var moved = cells[^1];
        cells[info.BlockSlot] = moved;
        moved.BlockSlot = info.BlockSlot;
        cells.RemoveAt(cells.Count - 1);
        info.Block = null;
        info.Outside.Clear();
        info.OutsideOffShift.Clear();
        if (info.Ids.Capacity > CrowdCapacity && _spareCrowds.Count < MaxSpareCrowds) _spareCrowds[cell] = info;
        else if (_spareCells.Count < MaxSpareBuckets) _spareCells.Push(info);
    }

    /// <summary>#496 (custo): uma célula com gente (<see cref="LocatedAt"/>), o balde dela e, com o acompanhamento de <see cref="InteriorGroups"/> ligado, quem ali está fora de prédio
    /// (sem <see cref="Npc.Interior"/>: quem está dentro vem pelo grupo do prédio) e, destes, quem está fora do turno e parado (<see cref="IsOffShift"/>), sem ordem. Quem pergunta só lê.</summary>
    public sealed class OccupiedCell
    {
        public CellCoord Cell { get; internal set; }
        public List<Npc> Bucket { get; } = new(2);

        /// <summary>#525 (custo): os ids de <see cref="Bucket"/>, na mesma ordem: quem só precisa do id de cada um da multidão (a amostra de desconhecidos) não toca nas pessoas.</summary>
        public List<long> Ids { get; } = new(2);
        public List<Npc> Outside { get; } = [];
        public List<Npc> OutsideOffShift { get; } = [];
        internal List<OccupiedCell>? Block;
        internal int BlockSlot;
    }

    private readonly Stack<OccupiedCell> _spareCells = new();

    // #1428 (custo): a célula que junta gente todo dia (o largo) esvazia à noite e guarda o próprio balde grande: na pilha comum ele ia para uma célula qualquer, e no dia
    // seguinte outro crescia do zero
    private readonly Dictionary<CellCoord, OccupiedCell> _spareCrowds = [];
    private const int CrowdCapacity = 16;
    private const int MaxSpareCrowds = 64;

    // #496 (custo): as células com gente de _byCell, por bloco de 8×8 células: o alcance da conversa de hora em hora (7×7 células em volta) pergunta até 4 blocos, não 49 células
    private const int BlockShift = 3;
    private readonly ListGrid<OccupiedCell> _occupiedByBlock = new();
    private static readonly List<OccupiedCell> NoCells = [];

    /// <summary>#496: as células com gente (por <see cref="Npc.CurrentLocation"/>, sem as poses de viagem, como <see cref="LocatedAt"/>) do bloco de 8×8 de número
    /// (<paramref name="bx"/>, <paramref name="by"/>) (a célula dividida por 8, para baixo), sem ordem. Quem pergunta não guarda nem muda a lista.</summary>
    public List<OccupiedCell> OccupiedInBlock(int bx, int by) =>
        _occupiedByBlock.Get(bx, by) ?? NoCells;

    /// <summary>#496 (custo): listas por coordenada de bloco ou região (o arranjo cresce com as coordenadas não negativas; as negativas, raras, num dicionário): a pergunta do
    /// alcance lê o arranjo, sem hash.</summary>
    private sealed class ListGrid<T>
    {
        private const int MaxSide = 1024;
        private List<T>?[] _cells = [];
        private int _side;
        private readonly Dictionary<CellCoord, List<T>> _beyond = new();
        private readonly List<List<T>> _all = [];

        public List<T>? Get(int x, int y)
        {
            if ((uint)x < (uint)_side && (uint)y < (uint)_side) return _cells[y * _side + x];
            return _beyond.Count > 0 && _beyond.TryGetValue(new CellCoord(x, y), out var list) ? list : null;
        }

        public List<T> GetOrAdd(int x, int y)
        {
            if (Get(x, y) is { } found) return found;
            var list = new List<T>();
            _all.Add(list);
            if (x >= 0 && y >= 0 && x < MaxSide && y < MaxSide)
            {
                if (x >= _side || y >= _side) Grow(Math.Max(x, y) + 1);
                _cells[y * _side + x] = list;
            }
            else _beyond[new CellCoord(x, y)] = list;
            return list;
        }

        public void ClearLists()
        {
            foreach (var list in _all) list.Clear();
        }

        private void Grow(int need)
        {
            int side = Math.Max(16, _side);
            while (side < need) side *= 2;
            side = Math.Min(side, MaxSide);
            var cells = new List<T>?[side * side];
            for (int y = 0; y < _side; y++) Array.Copy(_cells, y * _side, cells, y * side, _side);
            (_cells, _side) = (cells, side);
        }
    }

    /// <summary>#496: o número do bloco de <see cref="OccupiedInBlock"/> de uma coordenada.</summary>
    public static int BlockOf(int coordinate) => coordinate >> BlockShift;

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
