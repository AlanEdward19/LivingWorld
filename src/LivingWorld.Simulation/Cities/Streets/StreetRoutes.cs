using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Simulation.Cities.Layout;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cities.Streets;

/// <summary>Uma rota resolvida (AD-176): custo a pé (unidade de <c>MovementCost</c>, horas), células d'água atravessadas (o vau),
/// células sem caminho (o que o veículo de terra tem de vencer), as pontas já na soleira e, se foi pela rede de caminhos, onde
/// entrou e saiu dela.</summary>
internal sealed class StreetRoute
{
    public double Cost;
    public int Water;
    public int OffNet;
    public int A = -1, B = -1;
    public int E = -1, X = -1;
    public bool Internal;

    /// <summary>#308: os pontos da trilha que contorna o morro (pontas inclusive), quando a rota não é a reta nem vai pela rede.</summary>
    public int[]? Trail;

    /// <summary>#1221: os pontos de <see cref="Trail"/> são as células da rede, uma a uma (só as pontas são lances).</summary>
    public bool ByStreets;

    /// <summary>#184: não se chega a pé: há água funda sem ponte no meio.</summary>
    public bool Blocked;

    /// <summary>AD-180: parte (‰) das células da rota sem calçamento (onde a chuva faz lama); −1 = ainda não contada.</summary>
    public int SoftPm = -1;

    /// <summary>#179: o piso da rota para quem puxa carga; nulo = ainda não contado.</summary>
    public RouteGround? Ground;

    /// <summary>#1221: o sobe e desce da rota e as rotas mais suaves de quem leva carga (<c>StreetRoutes.Slopes.cs</c>); nulos = ainda não contados.</summary>
    public RouteSlope? Slope;
    public GentleRoute[]? Gentle;
}

/// <summary>O piso de uma rota (#179): células por tipo (aberto, trilha, terra, cascalho, pedra), o quanto o terreno aberto é mais duro que
/// o leve (‰, média) e a água mais funda do vau, em mm.</summary>
internal sealed class RouteGround
{
    public readonly int[] Cells = new int[5];
    public int Total;
    public int RoughPm = 1000;
    public int DepthMm;
}

/// <summary>AD-187: tabela de endereço aberto (sondagem linear) de rota por chave (origem &lt;&lt; 32 | destino, nunca negativa), em
/// vetores planos que dobram a 50% de ocupação. Só memória volátil: a ordem interna não sai daqui.</summary>
internal sealed class RouteTable
{
    private long[] _keys = Fill(new long[1024]);
    private StreetRoute?[] _values = new StreetRoute?[1024];
    private int _mask = 1023;

    public int Count { get; private set; }

    private static long[] Fill(long[] keys) { Array.Fill(keys, -1L); return keys; }

    private int Slot(long key) => (int)((ulong)(key * unchecked((long)0x9E3779B97F4A7C15)) >> 40) & _mask;

    public bool TryGetValue(long key, out StreetRoute route)
    {
        var keys = _keys;
        for (int i = Slot(key); ; i = (i + 1) & _mask)
        {
            long k = keys[i];
            if (k == key) { route = _values[i]!; return true; }
            if (k < 0) { route = null!; return false; }
        }
    }

    public StreetRoute this[long key]
    {
        set
        {
            if ((Count + 1) * 2 > _keys.Length) Grow();
            for (int i = Slot(key); ; i = (i + 1) & _mask)
            {
                long k = _keys[i];
                if (k == key) { _values[i] = value; return; }
                if (k >= 0) continue;
                _keys[i] = key; _values[i] = value; Count++;
                return;
            }
        }
    }

    public void Clear()
    {
        if (Count == 0) return;
        Array.Fill(_keys, -1L);
        Array.Clear(_values);
        Count = 0;
    }

    private void Grow()
    {
        var keys = _keys; var values = _values;
        _keys = Fill(new long[keys.Length * 2]);
        _values = new StreetRoute?[keys.Length * 2];
        _mask = _keys.Length - 1;
        Count = 0;
        for (int i = 0; i < keys.Length; i++) if (keys[i] >= 0) this[keys[i]] = values[i]!;
    }
}

/// <summary>Trecho pela rede de caminhos entre duas células dela: custo e as células, em ordem.</summary>
internal sealed class NetLeg
{
    public double Cost = double.PositiveInfinity;
    public int[] Path = [];

    /// <summary>#469: o trecho de volta guarda as células do de ida (<see cref="Path"/>) e as lê de trás para a frente, sem copiar.</summary>
    public bool Backward;

    public int Length => Path.Length;

    /// <summary>A <paramref name="i"/>-ésima célula no sentido em que se anda.</summary>
    public int At(int i) => Backward ? Path[Path.Length - 1 - i] : Path[i];
}

/// <summary>#197: o campo de um polo: a distância de cada nó da rede e, nos nós por onde já se andou, o anterior (<see cref="BucketField.Previous"/>
/// olha os vizinhos uma vez só; os trechos para o mesmo polo dividem o fim do caminho).</summary>
internal sealed class RouteField(int nodes)
{
    private const int Unknown = -2;
    private int[]? _previous;
    private bool _clean;

    public readonly double[] Dist = new double[nodes];

    /// <summary>O campo volta do estoque para outro polo: os anteriores guardados não valem mais.</summary>
    public void Reuse() => _clean = false;

    public int Previous(StreetRouteState state, int node)
    {
        if (!_clean) { Array.Fill(_previous ??= new int[Dist.Length], Unknown); _clean = true; }
        ref int known = ref _previous![node];
        if (known == Unknown) known = BucketField.Previous(state.AdjStart, state.AdjNode, state.AdjCost, Dist, node);
        return known;
    }
}

/// <summary>Cache volátil das rotas de um mundo (AD-176), função pura de (mapa, chão em vigor, prédios até
/// <see cref="GroundLedger.ObstacleTick"/>): refeito quando um deles muda, então o mundo reaberto acha as mesmas rotas.</summary>
internal sealed class StreetRouteState
{
    public long ObstacleTick = long.MinValue;
    public int BuildingsSeen = -1;
    public int SurfaceVersion = int.MinValue;
    public double FordPerCell = double.NaN;
    public StreetRules Rules = StreetRules.Default;
    public WorldMap? Map;
    public int W, H;
    public double Base, AltWeight, MinTerrain, MinFactor = 1;
    /// <summary>#469 (AD-344): a célula é de passo (1,5 m): a poça da reta se contorna (<see cref="Invention.Puddles"/>).</summary>
    public bool Sidestep;
    /// <summary>A água que se vadeia: <see cref="Water"/> menos as poças da célula de passo (refeita com os prédios).</summary>
    public bool[] Wade = [];
    public double[] Terrain = [];
    public float[] Alt = []; // #308: degraus de altitude, ou metros no relevo contínuo (WorldMap.ClimbHeight)
    /// <summary>#308: relevo contínuo: a subida do meio do caminho conta (<see cref="HillTrail"/>); sem ele, só o desnível das pontas.</summary>
    public bool Relief;
    public readonly Dictionary<long, int[]?> Trails = [], Gentle = [];
    public double TrailsFord = double.NaN, GentleFord = double.NaN;
    public double[] TrailG = [];
    public int[] TrailPrev = [], TrailSeen = [];
    public int TrailStamp;
    public bool[] Water = [];
    /// <summary>#184: a água funda do mapa, a que ainda não tem ponte, e o pedaço de chão de cada célula (<see cref="DeepWater"/>); vazio sem a regra.</summary>
    public bool[] DeepMap = [], Deep = [];
    public bool AnyDeep, AnyBridge;
    public readonly List<int> PathAround = []; // a volta em busca, reaproveitada
    public int DeepFrom = -1;
    public int[]? DeepParts;
    /// <summary>#184: horas de cada célula de vau que entram no custo da rota (o mundo sem a regra de invenção); com ela, 0: a viagem soma a água.</summary>
    public double FordHours;
    public double[] Factor = [];
    /// <summary>#167 (custo): o melhor piso que há no mapa agora: a estimativa da volta (<c>Skirt</c>) conta com ele, e não com a pedra que a vila não tem.</summary>
    public double LeastFactor = 1;
    public bool[] Net = [];
    /// <summary>AD-185: célula de caminho fora de prédio (onde o trecho da rede anda): uma leitura no A* em vez de duas.</summary>
    public bool[] Walk = [];
    public bool AnyNet;
    public int[] Owner = [];
    /// <summary>AD-187: os vetores de dono e tipo da virada anterior, reaproveitados na próxima.</summary>
    public int[] OwnerSpare = [];
    public byte[] KindSpare = [];
    public byte[] Kind = [];
    /// <summary>#674: o prédio (índice de <see cref="Owner"/>) dono de cada célula de quintal cercado (<see cref="Kind"/> = <c>Fenced</c>).</summary>
    public readonly Dictionary<int, int> YardOwner = [];
    /// <summary>#684: o cercado (pedaço contíguo de quintal, a partir de 1) de cada célula de quintal, e os portões: o par de células de cada lado da
    /// cerca aberta (a menor primeiro) e, por cercado, o portão que dá para a rua (a célula de dentro e a de fora).</summary>
    public readonly Dictionary<int, int> YardPart = [];
    public readonly HashSet<long> Gates = [];
    public (int In, int Out)[] YardGate = [];

    /// <summary>De que prédios e de que regras saíram os quintais e os portões guardados (<c>MarkYards</c>).</summary>
    public LivingWorld.Domain.Cities.CityLayoutRules? YardLayout;
    public ulong YardStamp;

    /// <summary>As listas de trabalho do contorno (<c>MakeBend</c>).</summary>
    public readonly List<int> BendLine = [], BendCells = [], BendAround = [];
    public int[] Region = [];
    /// <summary>#674: as retas que contornam um quintal, por par de pontas (a menor primeiro).</summary>
    public readonly Dictionary<long, BentLine> Bends = [];
    /// <summary>#674: os trechos de contorno já procurados, por par de células, e os passos deles em fila (<c>SkirtOf</c>).</summary>
    public readonly Dictionary<long, (int At, int Count, double Length)> Skirts = [];
    public readonly List<byte> SkirtSteps = [];
    /// <summary>#674: o que os contornos guardados ocupam (<c>MaxBendSize</c>) e, diagnóstico, quantos foram procurados desde o início.</summary>
    public int BendSize, BendLimit = StreetRoutes.MaxBendSize;
    public long BendsMade, SkirtsMade;
    /// <summary>A janela da busca de uma volta (<c>Skirt</c>): do tamanho dela, não do mapa.</summary>
    internal readonly SkirtSide SkirtAhead = new(), SkirtBack = new();
    public int SkirtStamp;
    /// <summary>#674: a rede tem célula que se vadeia (o vau de um trecho dela não se sabe sem buscá-lo).</summary>
    public bool NetWades;
    public int[] Door = [];
    public int[] Facing = [];
    public bool[] DoorOver = [];
    public long[] OwnerId = [];
    public int[] Entry = [];
    /// <summary>AD-187: as rotas guardadas por par (origem, destino) numa tabela de endereço aberto (chave inteira, vetores planos):
    /// a consulta de rota já guardada é a mais frequente do mundo (milhões por mês) e o dicionário custava o dobro.</summary>
    public readonly RouteTable Pairs = new();
    public readonly Dictionary<long, NetLeg> Legs = [];
    public double[] G = [];
    public int[] Prev = [];
    public int[] Seen = [];
    public int Stamp;
    /// <summary>#194: as células dos poços de pé (fora da rede de caminhos) e a versão deles já lida.</summary>
    public int[] Wells = [];
    public long WellVersion;
    /// <summary>AD-185: quantas vezes as rotas guardadas foram jogadas fora (o carimbo dos caches derivados de rota).</summary>
    public long RouteVersion;

    /// <summary>#525 (custo): o último teto de ida de cada pessoa ao posto e à cama (<see cref="StreetRoutes.CostCeiling(WorldState, CellCoord, CellCoord, long, bool)"/>):
    /// a hora repete a pergunta de sempre, e a resposta vem de um lugar só em vez do cache de pares, dos donos das células e das soleiras.</summary>
    private (long Pair, long Version, double Cost, double Inside)[] _commutes = [];

    /// <summary>O lugar guardado da pessoa, ou nulo para id fora da faixa guardada.</summary>
    internal ref (long Pair, long Version, double Cost, double Inside) Commute(long npc, bool toWork)
    {
        long at = npc * 2 + (toWork ? 1 : 0);
        if ((ulong)at >= 1 << 21) return ref System.Runtime.CompilerServices.Unsafe.NullRef<(long, long, double, double)>();
        if (at >= _commutes.Length) Array.Resize(ref _commutes, (int)Math.Max(at + 1, Math.Min(1 << 21, _commutes.Length * 2L)));
        return ref _commutes[at];
    }
    /// <summary>AD-187, diagnóstico: rotas calculadas (não achadas no cache) desde que o estado nasceu.</summary>
    public long Computed;
    /// <summary>AD-185: a fila do A* e do Dijkstra da rede, reaproveitada (esvaziada a cada uso): a busca não aloca.</summary>
    public readonly PriorityQueue<int, (double, int)> Queue = new();
    /// <summary>AD-185: a rede como lista de vizinhos (CSR): de cada célula andável, os vizinhos andáveis e o custo da passagem, já
    /// calculados quando a rede ou os obstáculos mudam; e o menor custo por unidade de distância da rede (a heurística do A*).</summary>
    public int[] AdjStart = [];
    /// <summary>AD-187: no índice compacto da rede (<see cref="NetId"/>): o começo dos vizinhos de cada um, o vizinho e o custo.</summary>
    public int[] AdjNode = [];
    public double[] AdjCost = [];
    public double NetRate;
    /// <summary>#197: a passagem mais barata e a mais cara da rede (os degraus de <see cref="BucketField"/>).</summary>
    public double CheapestPass, DearestPass;
    internal readonly BucketField Buckets = new();
    internal readonly List<int> LegSteps = [];
    /// <summary>AD-187: componente conexo de cada célula andável (−1 fora da rede): trecho entre componentes diferentes não tem
    /// caminho, e a busca nem começa (antes abria o componente inteiro da entrada para descobrir que não chegava).</summary>
    public int[] Comp = [];
    /// <summary>AD-187: os marcos da busca (as pontas da rede e, no maior componente, os mais afastados uns dos outros pela própria
    /// rede) e a distância de cada célula da rede a cada marco, célula a célula (índice compacto × marcos): a leitura do limite
    /// inferior fica junta na memória. Feito na primeira busca depois que a rede muda; função pura da rede.</summary>
    public double[]? LmTable;
    /// <summary>#469: a versão da rede (<see cref="GraphVersion"/>) em que a tabela dos marcos foi feita: trocar os polos ou esvaziar os
    /// trechos não a refaz (a rede é a mesma); só a rede nova.</summary>
    public long LmGraph = -1, GraphVersion;
    public int[] LmCells = [];
    public int[] LmActive = new int[8];
    public double[] LmToX = new double[8];
    /// <summary>AD-185: o heap do A* em vetores (chave = custo estimado, desempate pela célula), reaproveitado.</summary>
    public double[] HeapKey = new double[64];
    /// <summary>AD-187: o heap do A* (degrau do custo estimado, custo andado, célula).</summary>
    public long[] AHeapBucket = new long[64];
    public double[] AHeapG = new double[64];
    public int[] AHeapCell = new int[64];
    public int[] HeapCell = new int[64];
    /// <summary>AD-185: os polos da rede (a célula de caminho onde desemboca a porta de cada oficina e mercado), para onde e de onde
    /// vai quase toda viagem; de cada polo, um campo de distância por toda a rede (Dijkstra), feito na primeira vez que se pede e
    /// guardado até a rede mudar. Com ele o trecho casa↔trabalho é só seguir o campo, sem busca.</summary>
    public HashSet<int> Hubs = [];
    internal readonly Dictionary<int, RouteField> Fields = [];
    /// <summary>Índice compacto de cada célula andável (−1 fora da rede) e quantas há: o campo guarda só as células da rede. Os vetores
    /// de campos jogados fora voltam para reuso.</summary>
    public int[] NetId = [];
    public int NetCount;
    /// <summary>AD-187: a célula de cada índice compacto e as coordenadas dela; os vetores do A* no índice compacto.</summary>
    public int[] NetCell = [], NetX = [], NetY = [];
    /// <summary>AD-185/187: o limite inferior de cada um na busca em curso (carimbo <see cref="AHStamp"/>) é contado uma vez só.</summary>
    public int[] ASeen = [], APrev = [], AHStamp = [];
    public double[] AG = [], AH = [];
    public int AStamp;
    internal readonly Stack<RouteField> FieldPool = new();
    public long HubsStamp = long.MinValue;
    /// <summary>AD-185: marcos do A* (as oito pontas da rede): o campo de distância de cada um dá, pela desigualdade
    /// triangular, um limite inferior muito mais justo que a reta (ALT), e a busca abre poucas células.</summary>
    public int[] Landmarks = [];
    /// <summary>AD-185: a geometria do acesso de cada prédio (o que a projeção pede a cada quadro), guardada até as rotas mudarem.</summary>
    public readonly Dictionary<long, (IReadOnlyList<CellCoord> Cells, long? Via, CellCoord? Outlet)> Access = [];
    public long AccessVersion = long.MinValue;

    /// <summary>Muda quando as rotas ou os obstáculos mudam: a versão dos acessos às portas.</summary>
    public long AccessStamp => RouteVersion * 31 + ObstacleTick;
    public Dictionary<long, int>? OwnerIndex;
}

/// <summary>Rota real do NPC (AD-176): da soleira de onde está até a soleira de onde vai, ou em linha reta pelo terreno (pagando
/// cada prédio no caminho: contornar o solto, subir por escada, laje ou telhado no colado), ou indo até o caminho mais perto,
/// seguindo a rede de trilhas e ruas e saindo dela perto do destino — a mais rápida. A superfície (trilha, terra batida,
/// cascalho, pedra) muda o passo. O tempo de viagem sai daqui; o pisoteio, das células da rota.</summary>
public static partial class StreetRoutes
{
    private const int MaxCachedPairs = 400_000;

    private static readonly (int Dx, int Dy, double Len)[] Steps =
    [
        (1, 0, 1), (-1, 0, 1), (0, 1, 1), (0, -1, 1),
        (1, 1, Math.Sqrt(2)), (1, -1, Math.Sqrt(2)), (-1, 1, Math.Sqrt(2)), (-1, -1, Math.Sqrt(2)),
    ];

    /// <summary>Horas a pé da rota (sem o vau extra da invenção), arredondadas para cima; 0 no mesmo lugar.</summary>
    internal static long Ticks(WorldState world, CellCoord origin, CellCoord destination)
    {
        if (origin == destination) return 0;
        if (!world.StreetsOn)
            return LivingWorld.Domain.Behavior.TravelResolution.TicksBetween(world.Map, origin, destination);
        return Math.Max(1, (long)Math.Ceiling(Get(world, origin, destination).Cost));
    }

    /// <summary>Carimbo do que as rotas leem (obstáculos, superfície, vau): cache derivado de rota é válido enquanto ele não muda.</summary>
    /// AD-185: com a rua ligada, a versão das rotas guardadas (só muda quando alguma rota pode ter mudado), não o mês dos obstáculos.
    internal static (long Obstacles, int Surfaces, bool Ford) Stamp(WorldState world) =>
        world.StreetsOn ? (StateOf(world).RouteVersion, world.Ground!.SurfaceVersion, world.InventionOn) : (long.MinValue, int.MinValue, world.InventionOn);

    /// <summary>Custo da rota a pé (unidade de <c>MovementCost</c>) e as células d'água dela.</summary>
    internal static (double Cost, int Water) CostOf(WorldState world, CellCoord origin, CellCoord destination)
    {
        if (origin == destination) return (0, 0);
        var route = Get(world, origin, destination);
        return (route.Cost, route.Water);
    }

    /// <summary>Células d'água da rota real (o vau); sem a rua de verdade, as da reta, como antes.</summary>
    public static int WaterCells(WorldState world, CellCoord origin, CellCoord destination) =>
        world.StreetsOn && origin != destination
            ? Get(world, origin, destination).Water
            : LivingWorld.Simulation.Invention.WaterCrossing.CellsBetween(world.Map, origin, destination);

    /// <summary>O veículo de terra da casa cabe na rota: no máximo <see cref="StreetRules.HaulerOffRoadCells"/> células sem caminho.</summary>
    internal static bool CartFits(WorldState world, CellCoord origin, CellCoord destination)
    {
        if (!world.StreetsOn || origin == destination) return true;
        return Get(world, origin, destination).OffNet <= world.StreetRules.HaulerOffRoadCells;
    }

    internal static StreetRoute Get(WorldState world, CellCoord origin, CellCoord destination)
    {
        var state = StateOf(world);
        int o = Index(state, origin), d = Index(state, destination);
        if (o < 0 || d < 0)
        {
            // ponta fora do mapa (não deveria haver): a reta pelo custo base, sem terreno nem água
            double dx = destination.X - origin.X, dy = destination.Y - origin.Y;
            return new StreetRoute { Cost = world.Map.Cost.Base * Math.Sqrt(dx * dx + dy * dy) };
        }
        if (world.RouteCacheOff) { ClearLegs(state); return Compute(state, o, d); }
        long key = PairKey(state, o, d);
        if (state.Pairs.TryGetValue(key, out var known)) return known;
        var route = Compute(state, o, d);
        if (state.Pairs.Count >= MaxCachedPairs) state.Pairs.Clear();
        state.Pairs[key] = route;
        return route;
    }

    /// <summary>#469 (AD-344): a chave da rota guardada. Fora do mesmo prédio, a rota de <see cref="Compute"/> só depende das soleiras
    /// (<see cref="Snap"/>) e de pagar ou não a subida para sair e entrar (a porta tapada ou sem porta): toda célula de dentro da casa
    /// chega à mesma rota pela porta, e a rota é uma só para todas (a mesma resposta, sem buscar de novo). Dentro do mesmo prédio, o par
    /// exato (marcado no bit 62). Nunca negativa.</summary>
    private static long PairKey(StreetRouteState state, int o, int d)
    {
        int ownerO = PropertyOf(state, o), ownerD = PropertyOf(state, d);
        if (ownerO != 0 && ownerO == ownerD) return (1L << 62) | ((long)o << 31) | (uint)d;
        int a = Snap(state, o, out double extraA), b = Snap(state, d, out double extraB);
        // #674: do quintal até o portão a distância é da célula: a rota é da própria célula
        if (state.Kind[o] == Fenced) a = o;
        if (state.Kind[d] == Fenced) b = d;
        return ((long)(2 * a + (extraA != 0 ? 1 : 0)) << 31) | (uint)(2 * b + (extraB != 0 ? 1 : 0));
    }

    /// <summary>AD-187: um limite inferior do custo de <see cref="Get"/> (sem a água extra da invenção), sem buscar o trecho pela rede:
    /// a rota guardada, se há; senão o menor entre a reta e o piso do caminho pela rede (as duas retas até ela e o passo mais barato da
    /// rede na distância octil entre a entrada e a saída), mais o que custa sair e entrar dos prédios. Nulo quando não vale a conta
    /// (dentro do mesmo prédio, ponta fora do mapa). Quem só pergunta "passa de tanto?" decide sem a busca quando o piso já passa.</summary>
    internal static double? CostFloor(WorldState world, CellCoord origin, CellCoord destination)
    {
        var state = StateOf(world);
        int o = Index(state, origin), d = Index(state, destination);
        if (o < 0 || d < 0 || o == d) return null;
        if (!world.RouteCacheOff && state.Pairs.TryGetValue(PairKey(state, o, d), out var known)) return known.Cost;
        int ownerO = PropertyOf(state, o), ownerD = PropertyOf(state, d);
        if (ownerO != 0 && ownerO == ownerD) return null;
        int a = Snap(state, o, out double extraA), b = Snap(state, d, out double extraB);
        if (HillTrail.Worth(state, a, b)) return null; // #308: a trilha que contorna o morro pode custar menos que a reta
        if (DeepWater.Cuts(state, a, b)) return null; // #184: a volta pela margem não se estima
        double floor = Line(state, a, b).Cost;
        if (state.AnyNet && a != b && state.Entry[a] >= 0 && state.Entry[b] >= 0)
        {
            int e = state.Entry[a], x = state.Entry[b];
            int ddx = Math.Abs(e % state.W - x % state.W), ddy = Math.Abs(e / state.W - x / state.W);
            double net = Line(state, a, e).Cost + Line(state, x, b).Cost
                + state.NetRate * (Math.Max(ddx, ddy) + 0.41421356237309515 * Math.Min(ddx, ddy)) + FloorClimb(state, e, x);
            floor = Math.Min(floor, net);
            if (state.Rules.NetEntryBestPair)
            {
                // AD-192: o piso vale para toda combinação que a rota pode escolher
                Span<int> es = stackalloc int[3], xs = stackalloc int[3];
                int ne = EntryCandidates(state, a, b, e, x, es), nx = EntryCandidates(state, b, a, x, e, xs);
                for (int i = 0; i < ne; i++)
                    for (int j = 0; j < nx; j++)
                    {
                        int ce = es[i], cx = xs[j];
                        int ex = Math.Abs(ce % state.W - cx % state.W), ey = Math.Abs(ce / state.W - cx / state.W);
                        floor = Math.Min(floor, Line(state, a, ce).Cost + Line(state, cx, b).Cost
                            + state.NetRate * (Math.Max(ex, ey) + 0.41421356237309515 * Math.Min(ex, ey)) + FloorClimb(state, ce, cx));
                    }
            }
        }
        return (floor + extraA + extraB) * (1 - 1e-9); // folga para a ordem das somas
    }

    /// <summary>AD-287 (#245): um teto de <c>Get(...).Cost + Water × vau por célula</c> sem buscar o trecho pela rede: a rota guardada,
    /// se há; senão a reta entre as soleiras (a primeira candidata de <see cref="Compute"/>, que só troca por uma de custo com vau menor)
    /// mais o que custa sair e entrar dos prédios, com folga para a ordem das somas. Nulo quando não vale a conta (dentro do mesmo
    /// prédio, ponta fora do mapa). Como a travessia da invenção nunca passa do vau a pé, o teto cobre também o custo com a água.</summary>
    internal static double? CostCeiling(WorldState world, CellCoord origin, CellCoord destination)
    {
        var state = StateOf(world);
        int o = Index(state, origin), d = Index(state, destination);
        if (o < 0 || d < 0 || o == d) return null;
        if (!world.RouteCacheOff && state.Pairs.TryGetValue(PairKey(state, o, d), out var known))
            return (known.Cost + known.Water * state.FordPerCell + 1e-9) * (1 + 1e-9);
        int ownerO = PropertyOf(state, o), ownerD = PropertyOf(state, d);
        if (ownerO != 0 && ownerO == ownerD) return null;
        int a = Snap(state, o, out double extraA), b = Snap(state, d, out double extraB);
        if (DeepWater.Cuts(state, a, b)) return null; // #184
        // #674: a reta que cruza quintal dá a volta, e a volta não se procura aqui: a guardada, ou o teto da ida pela rede (a outra candidata)
        if ((LineCeiling(state, a, b, Line(state, a, b)) ?? NetCeiling(state, a, b)) is not { } ceiling) return null;
        return (ceiling + extraA + extraB + 1e-9) * (1 + 1e-9);
    }

    /// <summary>#525 (custo): o teto de <see cref="CostCeiling(WorldState, CellCoord, CellCoord)"/> para a ida da pessoa ao posto ou à cama, guardado
    /// até as rotas mudarem. Continua um teto quando a rota do par é achada depois (só fica mais folgado).
    /// #772 (custo): com <paramref name="inside"/>, já somado o chão de dentro do lote (<see cref="InsideCost"/>), guardado junto.</summary>
    internal static double? CostCeiling(WorldState world, CellCoord origin, CellCoord destination, long npc, bool toWork, bool inside)
    {
        var state = StateOf(world);
        int o = Index(state, origin), d = Index(state, destination);
        if (o < 0 || d < 0 || o == d) return null;
        ref var kept = ref state.Commute(npc, toWork);
        if (System.Runtime.CompilerServices.Unsafe.IsNullRef(ref kept)) return CostCeiling(world, origin, destination) + (inside ? InsideCost(world, origin, destination) : 0);
        long pair = ((long)o << 32) | (uint)d;
        if (kept.Version == state.RouteVersion && kept.Pair == pair) return inside ? kept.Cost + kept.Inside : kept.Cost;
        if (CostCeiling(world, origin, destination) is not { } cost) return null;
        kept = (pair, state.RouteVersion, cost, InsideCost(world, origin, destination));
        return inside ? cost + kept.Inside : cost;
    }

    /// <summary>AD-192 (08d 177), diagnóstico: o custo que a rota de <paramref name="origin"/> a <paramref name="destination"/> minimiza
    /// (o tempo mais a água que se atravessa a vau), sem o cache de pares, com ou sem a melhor combinação de entrada e saída da rede.</summary>
    internal static double CostWithEntries(WorldState world, CellCoord origin, CellCoord destination, bool bestPair)
    {
        var state = StateOf(world);
        var saved = state.Rules;
        state.Rules = saved with { NetEntryBestPair = bestPair };
        try
        {
            var route = Compute(state, Index(state, origin), Index(state, destination));
            return route.Cost + route.Water * state.FordPerCell;
        }
        finally { state.Rules = saved; }
    }

    private static int Index(StreetRouteState state, CellCoord c) =>
        c.X >= 0 && c.Y >= 0 && c.X < state.W && c.Y < state.H ? c.Y * state.W + c.X : -1;

    /// <summary>#194: as células dos poços, em índice do mapa. Fora de <see cref="StateOf"/>: uma captura lá dentro alocaria em toda consulta de rota.</summary>
    private static int[] WellCells(GroundLedger ground, int width) => ground.Wells is { Count: > 0 } wells ? [.. wells.Select(w => w.Y * width + w.X)] : [];

    /// <summary>O estado de rotas em vigor: refeito quando o chão (revisão), os obstáculos (virada do mês) ou o vau mudam.</summary>
    internal static StreetRouteState StateOf(WorldState world)
    {
        var ground = world.Ground!;
        var rules = world.StreetRules;
        double fordPerCell = world.InventionOn ? world.Map.Cost.Base * world.InventionRules!.FordExtraCellsPm / 1000.0 : 0;
        var state = world.RouteState;
        if (state is not null && ReferenceEquals(state.Map, world.Map) && state.ObstacleTick == ground.ObstacleTick
            && state.SurfaceVersion == ground.SurfaceVersion && state.FordPerCell == fordPerCell && ReferenceEquals(state.Rules, rules)
            && state.WellVersion == ground.WellVersion)
        {
            if (state.BuildingsSeen == world.Buildings.Count) return state;
            // prédio novo depois do carimbo não muda nada (só vira obstáculo na virada do mês); um com data até o carimbo, sim
            bool qualifies = false;
            for (int i = Math.Max(0, state.BuildingsSeen); i < world.Buildings.Count; i++)
                if (world.Buildings[i].Position is not null && world.Buildings[i].CompletedAtTick <= ground.ObstacleTick) { qualifies = true; break; }
            state.BuildingsSeen = world.Buildings.Count;
            if (!qualifies) return state;
            state.ObstacleTick = long.MinValue; // refaz os obstáculos abaixo
        }

        bool fresh = state is null || !ReferenceEquals(state.Map, world.Map);
        if (fresh) state = NewState(world.Map);
        bool surfaces = state!.SurfaceVersion != ground.SurfaceVersion || !ReferenceEquals(state.Rules, rules);
        if (state.WellVersion != ground.WellVersion || fresh)
        {
            // #194: ninguém anda por cima de um poço; a rede só é refeita quando um nasce ou some (secar ou mudar de regra não muda o chão)
            int[] wells = WellCells(ground, state.W);
            surfaces |= !wells.AsSpan().SequenceEqual(state.Wells);
            (state.Wells, state.WellVersion) = (wells, ground.WellVersion);
        }
        state.Rules = rules;
        bool obstaclesChanged = false;
        if (state.ObstacleTick != ground.ObstacleTick || state.BuildingsSeen != world.Buildings.Count)
        {
            // AD-185: a virada do mês refaz os obstáculos; se saíram iguais (nenhum prédio novo virou obstáculo), as rotas guardadas
            // continuam valendo e não são recalculadas (antes todo mês esvaziava o cache e cada rota era refeita)
            // AD-187: o vetor de antes fica para a comparação e volta como o de trás na próxima vez (sem cópia por mês)
            var owner = fresh ? null : state.Owner;
            var kind = fresh ? null : state.Kind;
            if (!fresh)
            {
                state.Owner = state.OwnerSpare.Length == owner!.Length ? state.OwnerSpare : new int[owner.Length];
                state.Kind = state.KindSpare.Length == kind!.Length ? state.KindSpare : new byte[kind.Length];
            }
            var door = state.Door;
            var doorOver = state.DoorOver;
            BuildObstacles(world, state, ground.ObstacleTick);
            if (kind is not null && !SameYards(kind, state.Kind)) surfaces = true; // #674: a rede não anda pelo quintal novo
            if (!fresh) { state.OwnerSpare = owner!; state.KindSpare = kind!; }
            obstaclesChanged = owner is null || !owner.AsSpan().SequenceEqual(state.Owner) || !kind.AsSpan().SequenceEqual(state.Kind)
                || !door.AsSpan().SequenceEqual(state.Door) || !doorOver.AsSpan().SequenceEqual(state.DoorOver);
        }
        state.BuildingsSeen = world.Buildings.Count;
        if (surfaces) BuildSurfaces(state, ground);
        state.ObstacleTick = ground.ObstacleTick;
        state.SurfaceVersion = ground.SurfaceVersion;
        bool ford = state.FordPerCell != fordPerCell;
        state.FordPerCell = fordPerCell;
        state.FordHours = rules.Crossing is { } crossing && !world.InventionOn ? state.Base * crossing.FordExtraCellsPm / 1000.0 : 0;
        if (surfaces || obstaclesChanged || fresh)
        {
            state.NetWades = false;
            for (int i = 0; i < state.Walk.Length; i++)
            {
                state.Walk[i] = state.Net[i] && state.Owner[i] == 0;
                state.NetWades |= state.Walk[i] && state.Wade[i];
            }
            DeepWater.Refresh(state);
            BuildAdjacency(state);
        }
        else if (rules.Crossing is not null) DeepWater.Refresh(state); // #184: a virada do mês remarcou o vau
        if (fresh || surfaces || obstaclesChanged || ford) { state.Pairs.Clear(); state.RouteVersion++; }
        if (ford) ClearBends(state); // #674: o contorno pesa o vau
        if (obstaclesChanged && !surfaces) ClearLegs(state); // o trecho da rede não entra em célula de prédio
        if (surfaces || obstaclesChanged || fresh || state.HubsStamp != world.Workplaces.Count) BuildHubs(world, state);
        world.RouteState = state;
        return state;
    }

    private static StreetRouteState NewState(WorldMap map)
    {
        int w = map.Width, h = map.Height, n = w * h;
        var state = new StreetRouteState
        {
            Map = map,
            W = w,
            H = h,
            Base = map.Cost.Base,
            Sidestep = LivingWorld.Simulation.Invention.Puddles.SidestepScale(map.Cost.Base),
            AltWeight = map.ClimbWeight,
            Relief = map.Geology is not null,
            Terrain = new double[n],
            Alt = new float[n],
            Water = new bool[n],
            Wade = new bool[n],
            Factor = new double[n],
            Net = new bool[n],
            Walk = new bool[n],
            Owner = new int[n],
            Kind = new byte[n],
            Entry = new int[n],
            G = new double[n],
            Prev = new int[n],
            Seen = new int[n],
        };
        double min = double.MaxValue;
        foreach (var cell in map.Cells)
        {
            int i = Index(state, cell.Coord);
            if (i < 0) continue;
            state.Terrain[i] = map.Cost.WeightOf(cell.Terrain);
            state.Alt[i] = map.ClimbHeight(cell);
            state.Water[i] = cell.HasWater;
            min = Math.Min(min, state.Terrain[i]);
        }
        state.MinTerrain = min == double.MaxValue ? 1 : min;
        MarkPuddles(state);
        Array.Fill(state.Factor, 1.0);
        Array.Fill(state.Entry, -1);
        return state;
    }

    /// <summary>Prédios com posição gravada concluídos até <paramref name="tick"/>: cada célula da planta é obstáculo (contornar o
    /// solto, passar por cima do colado), e a soleira é por onde se entra e sai.</summary>
    private static void BuildObstacles(WorldState world, StreetRouteState state, long tick)
    {
        Array.Clear(state.Owner);
        Array.Clear(state.Kind);
        var placed = new List<(Building Building, CellCoord Origin)>();
        foreach (var building in world.Buildings)
            if (building.Position is { } p && building.CompletedAtTick <= tick) placed.Add((building, p));
        placed.Sort((a, b) => a.Building.Id.Value.CompareTo(b.Building.Id.Value));
        state.Door = new int[placed.Count + 1];
        state.Facing = new int[placed.Count + 1];
        state.DoorOver = new bool[placed.Count + 1];
        state.OwnerId = new long[placed.Count + 1];
        var doorsLocal = new (CellCoord Door, CellCoord Facing)[placed.Count + 1];
        for (int k = 0; k < placed.Count; k++)
        {
            var (building, origin) = placed[k];
            var footprint = BuildingFootprintGenerator.Generate(building);
            state.OwnerId[k + 1] = building.Id.Value;
            foreach (var cell in footprint)
            {
                int i = Index(state, new CellCoord(origin.X + cell.Cell.X, origin.Y + cell.Cell.Y));
                if (i >= 0 && state.Owner[i] == 0) { state.Owner[i] = k + 1; state.Kind[i] = 1; }
            }
            var cut = LotCut.Of(footprint);
            doorsLocal[k + 1] = (cut.Door, cut.Facing);
        }
        // casa colada (parede-meia): quem encosta noutro prédio é atravessado por cima (escada, laje, telhado), não contornado
        var glued = new bool[placed.Count + 1];
        for (int i = 0; i < state.Owner.Length; i++)
        {
            int owner = state.Owner[i];
            if (owner == 0) continue;
            int x = i % state.W, y = i / state.W;
            if (x + 1 < state.W) Glue(glued, owner, state.Owner[i + 1]);
            if (y + 1 < state.H) Glue(glued, owner, state.Owner[i + state.W]);
        }
        for (int i = 0; i < state.Owner.Length; i++)
            if (state.Owner[i] != 0 && glued[state.Owner[i]]) state.Kind[i] = 2;
        bool yards = MarkYards(world, state, tick);
        MarkPuddles(state); // a poça encostada num prédio novo deixa de ter o passo de lado
        for (int k = 1; k <= placed.Count; k++)
        {
            var origin = placed[k - 1].Origin;
            var (door, facing) = doorsLocal[k];
            int step = Index(state, new CellCoord(origin.X + door.X + facing.X, origin.Y + door.Y + facing.Y));
            state.Door[k] = step;
            state.Facing[k] = facing.X != 0 ? 0 : 1; // 0: a porta abre para leste/oeste; 1: para norte/sul
            state.DoorOver[k] = step >= 0 && state.Owner[step] != 0 && state.Owner[step] != k;
        }
        if (yards) OpenGates(state);
    }

    private static void Glue(bool[] glued, int owner, int other)
    {
        if (other == 0 || other == owner) return;
        glued[owner] = true;
        glued[other] = true;
    }

    /// <summary>Fator de passo por célula pela superfície em vigor, a rede de caminhos e, para cada célula, a célula de caminho mais
    /// perto (Dijkstra de várias fontes, a partir da rede).</summary>
    private static void BuildSurfaces(StreetRouteState state, GroundLedger ground)
    {
        var rules = state.Rules;
        ClearLegs(state);
        var surfaces = ground.Surfaces;
        double least = 1;
        for (int i = 0; i < state.Factor.Length; i++)
        {
            var surface = (GroundSurface)surfaces[i];
            least = Math.Min(least, state.Factor[i] = FactorOf(rules, surface));
            state.Net[i] = surface != GroundSurface.None && state.Kind[i] != Fenced; // #674: o quintal cercado não é caminho
        }
        state.LeastFactor = least;
        foreach (int well in state.Wells) (state.Net[well], state.Factor[well]) = (false, 1);
        state.AnyNet = Array.IndexOf(state.Net, true) >= 0;
        if (!state.AnyNet) { Array.Fill(state.Entry, -1); return; }
        if (!BucketEntries(state)) HeapEntries(state);
    }

    internal static bool BucketEntries(StreetRouteState state) =>
        state.Buckets.FromSources(state.Net, state.W, state.H, state.Base, state.Terrain, state.Factor, Steps, state.G, state.Entry, state.YardOwner.Count > 0 ? state.Kind : null, Fenced);

    /// <summary>As entradas da rede pelo heap (as de antes da #197): para o mapa em que uma passagem custa milhares de vezes a outra.</summary>
    internal static void HeapEntries(StreetRouteState state)
    {
        Array.Fill(state.Entry, -1);
        var dist = state.G;
        Array.Fill(dist, double.PositiveInfinity);
        // AD-187: o heap em vetores (mesma ordem total da fila genérica: custo, depois a célula), sem tupla nem enumerador por passo
        int size = 0;
        var entry = state.Entry; var terrain = state.Terrain; var factor = state.Factor;
        int w = state.W, h = state.H;
        double baseCost = state.Base;
        for (int i = 0; i < state.Net.Length; i++)
            if (state.Net[i]) { dist[i] = 0; entry[i] = i; Push(state, ref size, 0, i); }
        var steps = Steps;
        while (size > 0)
        {
            double f = state.HeapKey[0];
            int at = Pop(state, ref size);
            if (f > dist[at]) continue;
            int x = at % w, y = at / w;
            double tAt = terrain[at], fAt = factor[at];
            for (int k = 0; k < steps.Length; k++)
            {
                var (dx, dy, len) = steps[k];
                int nx = x + dx, ny = y + dy;
                if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                int n = ny * w + nx;
                if (state.Kind[n] == Fenced) continue; // #674: a entrada mais perto é a que se alcança sem pular cerca
                double c = f + baseCost * len * (tAt + terrain[n]) * 0.5 * (fAt + factor[n]) * 0.5;
                if (c >= dist[n]) continue;
                dist[n] = c;
                entry[n] = entry[at];
                Push(state, ref size, c, n);
            }
        }
    }

    internal static double FactorOf(StreetRules rules, GroundSurface surface) => surface switch
    {
        GroundSurface.Trail => rules.TrailPm / 1000.0,
        GroundSurface.Dirt => rules.DirtPm / 1000.0,
        GroundSurface.Gravel => rules.GravelPm / 1000.0,
        GroundSurface.Stone => rules.StonePm / 1000.0,
        _ => 1.0,
    };

    /// <summary>A soleira do prédio em que a célula está (por ela se entra e sai); fora de prédio, a própria célula.</summary>
    private static int Snap(StreetRouteState state, int cell, out double extra)
    {
        extra = 0;
        int kind = state.Kind[cell];
        if (kind == 0) return cell;
        if (kind == Fenced) return ByGate(state, cell, null, ref extra); // #684: do quintal se sai pelo portão
        int owner = state.Owner[cell];
        int door = state.Door[owner];
        if (door < 0) { extra = state.Base * state.Rules.OverPm / 1000.0; return cell; }
        if (state.DoorOver[owner]) extra = state.Base * state.Rules.OverPm / 1000.0; // porta tapada: escada, laje ou telhado do vizinho
        return door;
    }

    private static StreetRoute Compute(StreetRouteState state, int o, int d)
    {
        state.Computed++;
        int ownerO = PropertyOf(state, o), ownerD = PropertyOf(state, d);
        if (ownerO != 0 && ownerO == ownerD)
            return new StreetRoute { Cost = Movement(state, o, d), Internal = true, A = o, B = d };
        int a = Snap(state, o, out double extraA), b = Snap(state, d, out double extraB);
        if (DeepWater.Cuts(state, a, b)) return AroundDeep(state, a, b, extraA + extraB);
        var direct = Line(state, a, b);
        var best = (direct.Cost, direct.Water, direct.OffNet, E: -1, X: -1);
        // #674: a reta que cruza um quintal dá a volta, e a volta só se procura se a rede de caminhos não ganha da própria reta sem o vau (ela nunca custa menos)
        double straight = direct.Cost + LeastWater(direct) * state.FordPerCell;
        bool bend = direct.Yard;
        int[]? trail = null;
        void RoundYards()
        {
            if (!bend) return;
            bend = false;
            var bent = Bend(state, a, b, out _);
            double cost = direct.Cost + bent.Extra;
            if (cost + bent.Water * state.FordPerCell <= best.Cost + best.Water * state.FordPerCell) (best, trail) = ((cost, bent.Water, bent.OffNet, -1, -1), null);
        }
        // #674 (custo): a ida pela rede que já perde sem contar as voltas dos quintais perde com elas: não se procuram
        bool Loses((double Cost, int Water, int OffNet, bool Yard) into, NetLeg leg, (double Cost, int Water, int OffNet, bool Yard) from) =>
            (into.Yard || from.Yard) && into.Cost + leg.Cost + from.Cost + (LeastWater(into) + LeastWater(from) + WaterOn(state, leg.Path)) * state.FordPerCell
                >= best.Cost + best.Water * state.FordPerCell;
        if (bend) best.Cost = double.PositiveInfinity;
        if (HillTrail.Worth(state, a, b) && HillTrail.Find(state, a, b) is { } around && !DeepWater.Cuts(state, around))
        {
            var walked = TrailCost(state, around);
            if (walked.Cost + walked.Water * state.FordPerCell < best.Cost + best.Water * state.FordPerCell)
            {
                best = (walked.Cost, walked.Water, walked.OffNet, -1, -1);
                trail = around;
            }
        }
        if (state.AnyNet && a != b && state.Entry[a] >= 0 && state.Entry[b] >= 0)
        {
            int e = state.Entry[a], x = state.Entry[b];
            var first = Line(state, a, e);
            var last = Line(state, x, b);
            // AD-185: o trecho pela rede nem é buscado quando nem o limite inferior dele vence a reta (a escolha seria a mesma)
            int ddx = Math.Abs(e % state.W - x % state.W), ddy = Math.Abs(e / state.W - x / state.W);
            double floor = first.Cost + last.Cost + LegFloor(state, e, x, state.NetRate * (Math.Max(ddx, ddy) + 0.41421356237309515 * Math.Min(ddx, ddy))) + FloorClimb(state, e, x)
                + (LeastWater(first) + LeastWater(last)) * state.FordPerCell;
            if (floor >= straight) RoundYards();
            var leg = floor >= best.Cost + best.Water * state.FordPerCell || DeepWater.Cuts(state, a, e) || DeepWater.Cuts(state, x, b) ? null
                : e == x ? new NetLeg { Cost = 0, Path = [e] } : Leg(state, e, x);
            if (leg is not null && !double.IsPositiveInfinity(leg.Cost) && !Loses(first, leg, last))
            {
                double cost = first.Cost + leg.Cost + last.Cost + Detours(state, a, e, first.Yard, x, b, last.Yard);
                int water = WaterOf(state, a, e, first) + WaterOf(state, x, b, last) + WaterOn(state, leg.Path);
                if (cost + water * state.FordPerCell < best.Cost + best.Water * state.FordPerCell)
                    best = (cost, water, OffNetOf(state, a, e, first) + OffNetOf(state, x, b, last), e, x);
            }
            if (state.Rules.NetEntryBestPair)
            {
                // AD-192 (08d 177): a melhor combinação de entrada e saída, não só as células de caminho mais perto de cada ponta
                Span<int> es = stackalloc int[3], xs = stackalloc int[3];
                int ne = EntryCandidates(state, a, b, e, x, es), nx = EntryCandidates(state, b, a, x, e, xs);
                for (int i = 0; i < ne; i++)
                    for (int j = 0; j < nx; j++)
                    {
                        if (i == 0 && j == 0) continue;
                        int ce = es[i], cx = xs[j];
                        // pedaços de rede sem ligação: não há trecho (nem se busca, nem se guarda)
                        if (ce != cx && (state.Comp[ce] < 0 || state.Comp[ce] != state.Comp[cx])) continue;
                        var f1 = Line(state, a, ce);
                        var f2 = Line(state, cx, b);
                        int ex = Math.Abs(ce % state.W - cx % state.W), ey = Math.Abs(ce / state.W - cx / state.W);
                        double bound = f1.Cost + f2.Cost + LegFloor(state, ce, cx, state.NetRate * (Math.Max(ex, ey) + 0.41421356237309515 * Math.Min(ex, ey))) + FloorClimb(state, ce, cx)
                            + (LeastWater(f1) + LeastWater(f2)) * state.FordPerCell;
                        if (bound >= straight) RoundYards();
                        if (bound >= best.Cost + best.Water * state.FordPerCell || DeepWater.Cuts(state, a, ce) || DeepWater.Cuts(state, cx, b)) continue;
                        var alt = ce == cx ? new NetLeg { Cost = 0, Path = [ce] } : Leg(state, ce, cx);
                        if (double.IsPositiveInfinity(alt.Cost) || Loses(f1, alt, f2)) continue;
                        double cost = f1.Cost + alt.Cost + f2.Cost + Detours(state, a, ce, f1.Yard, cx, b, f2.Yard);
                        int water = WaterOf(state, a, ce, f1) + WaterOf(state, cx, b, f2) + WaterOn(state, alt.Path);
                        if (cost + water * state.FordPerCell < best.Cost + best.Water * state.FordPerCell)
                            best = (cost, water, OffNetOf(state, a, ce, f1) + OffNetOf(state, cx, b, f2), ce, cx);
                    }
            }
        }
        if (bend && straight < best.Cost + best.Water * state.FordPerCell) RoundYards();
        return new StreetRoute
        {
            Cost = best.Cost + extraA + extraB,
            Water = best.Water,
            OffNet = best.OffNet,
            A = a,
            B = b,
            E = best.E,
            X = best.X,
            Trail = best.E < 0 ? trail : null,
        };
    }

    /// <summary>#184: a rota quando a reta corta água funda: a volta mais barata, célula a célula; sem volta, o lugar não se alcança.</summary>
    private static StreetRoute AroundDeep(StreetRouteState state, int a, int b, double extra)
    {
        if (DeepWater.Around(state, a, b) is not { } points)
            return new StreetRoute { Cost = DeepWater.Unreachable, A = a, B = b, Blocked = true };
        var walked = TrailCost(state, points);
        return new StreetRoute { Cost = walked.Cost + extra, Water = walked.Water, OffNet = walked.OffNet, A = a, B = b, Trail = points };
    }

    /// <summary>#184: a linha de quem passa por cima da água funda (quem voa por poder): de soleira a soleira, com as horas que ela custaria a pé enxuto.</summary>
    internal static (IReadOnlyList<CellCoord> Cells, double Hours) Above(WorldState world, CellCoord origin, CellCoord destination)
    {
        var state = StateOf(world);
        int o = Index(state, origin), d = Index(state, destination);
        int a = Snap(state, o, out double extraA), b = Snap(state, d, out double extraB);
        var cells = new List<int> { o };
        foreach (var (from, to) in ((int, int)[])[(o, a), (a, b), (b, d)])
            if (from != to) LineCells(state, from, to, cells, skipFirst: true, all: true);
        return (CellsAt(cells, state.W), Line(state, a, b).Cost + extraA + extraB);
    }

    /// <summary>#184: chega-se a pé (sem a regra da água funda, sempre).</summary>
    internal static bool Reachable(WorldState world, CellCoord origin, CellCoord destination)
    {
        if (!world.StreetsOn || world.StreetRules.Crossing is null || origin == destination) return true;
        var state = StateOf(world);
        int o = Index(state, origin), d = Index(state, destination);
        return o < 0 || d < 0 || DeepWater.Connected(state, Snap(state, o, out _), Snap(state, d, out _));
    }

    /// <summary>#308: a trilha andada lance a lance, com o chão e os prédios de hoje.</summary>
    private static (double Cost, int Water, int OffNet) TrailCost(StreetRouteState state, int[] trail)
    {
        double cost = 0;
        int water = 0, off = 0;
        for (int i = 1; i < trail.Length; i++)
        {
            var part = Line(state, trail[i - 1], trail[i]);
            cost += part.Cost + (part.Yard ? BendExtra(state, trail[i - 1], trail[i]) : 0); // #674
            water += WaterOf(state, trail[i - 1], trail[i], part);
            off += OffNetOf(state, trail[i - 1], trail[i], part);
            if (i > 1 && state.Wade[trail[i - 1]]) { water++; cost += state.FordHours; } // a célula da emenda não é meio de lance nenhum
            if (i > 1 && !state.Net[trail[i - 1]]) off--; // e contou nos dois
        }
        return (cost, water, off);
    }

    /// <summary>#469 (AD-345): um piso do custo do trecho pela rede entre <paramref name="e"/> e <paramref name="x"/>: o maior entre
    /// <paramref name="octile"/> (a reta no passo mais barato da rede) e, com a tabela dos marcos já montada, o dos marcos
    /// (|d(marco, x) − d(marco, e)|, a desigualdade triangular; a mesma folga da busca). O trecho que a busca acharia nunca custa menos:
    /// quem só o buscaria para perder da rota que já tem não busca (a mesma escolha, sem abrir a rede).</summary>
    internal static double LegFloor(StreetRouteState state, int e, int x, double octile)
    {
        if (state.LmTable is not { } table || state.LmGraph != state.GraphVersion) return octile;
        int ne = state.NetId[e], nx = state.NetId[x], all = state.LmCells.Length;
        if (ne < 0 || nx < 0) return octile;
        double best = octile;
        ne *= all; nx *= all; // a tabela é por célula: os marcos de uma célula ficam juntos (duas linhas lidas em sequência)
        for (int k = 0; k < all; k++)
        {
            double de = table[ne + k], dx = table[nx + k];
            if (double.IsPositiveInfinity(de) || double.IsPositiveInfinity(dx)) continue;
            double b = Math.Abs(dx - de) * (1 - 1e-12);
            if (b > best) best = b;
        }
        return best;
    }

    /// <summary>AD-192 (08d 177): as entradas da rede que valem tentar a partir de <paramref name="from"/> rumo a <paramref name="to"/>:
    /// a célula de caminho mais perto (<paramref name="nearest"/>, sempre a primeira), a primeira célula andável que a reta encontra e,
    /// se a mais perto é de outro pedaço de rede que o da outra ponta (<paramref name="other"/>), a mais perto do pedaço dela (até
    /// <see cref="EntrySearchRadius"/> células). Sem sorteio; ordem fixa.</summary>
    private static int EntryCandidates(StreetRouteState state, int from, int to, int nearest, int other, Span<int> into)
    {
        int n = 0;
        into[n++] = nearest;
        int target = other >= 0 && other < state.Comp.Length ? state.Comp[other] : -1;
        // a reta só conta quando a mais perto é de outro pedaço de rede (a de sempre já está ligada à outra ponta: o ganho da reta é
        // pequeno e cada trecho a mais buscado é memória guardada)
        bool apart = target < 0 || nearest >= state.Comp.Length || state.Comp[nearest] != target;
        int hit = apart ? LineHit(state, from, to) : -1;
        if (hit >= 0 && hit != nearest) into[n++] = hit;
        if (target >= 0 && (nearest >= state.Comp.Length || state.Comp[nearest] != target))
        {
            int same = NearestInComp(state, from, target, EntrySearchRadius);
            if (same >= 0 && same != nearest && same != hit) into[n++] = same;
        }
        return n;
    }

    private const int EntrySearchRadius = 6;

    /// <summary>A primeira célula andável da rede na reta de <paramref name="from"/> a <paramref name="to"/> (sem a própria ponta); −1 sem.</summary>
    private static int LineHit(StreetRouteState state, int from, int to)
    {
        int ax = from % state.W, ay = from / state.W, bx = to % state.W, by = to / state.W;
        int dx = Math.Abs(bx - ax), dy = Math.Abs(by - ay);
        int sx = bx > ax ? 1 : -1, sy = by > ay ? 1 : -1;
        int x = ax, y = ay, steps = dx + dy, error = dx - dy;
        dx *= 2; dy *= 2;
        for (int i = 1; i <= steps; i++)
        {
            if (error > 0) { x += sx; error -= dy; }
            else { y += sy; error += dx; }
            int c = y * state.W + x;
            if (state.Walk[c]) return c;
        }
        return -1;
    }

    /// <summary>A célula andável do componente <paramref name="comp"/> mais perto de <paramref name="cell"/> (anéis de Chebyshev, em
    /// ordem de linha e coluna); −1 se nenhuma até <paramref name="radius"/>.</summary>
    private static int NearestInComp(StreetRouteState state, int cell, int comp, int radius)
    {
        int cx = cell % state.W, cy = cell / state.W;
        for (int r = 1; r <= radius; r++)
            for (int y = cy - r; y <= cy + r; y++)
            {
                if (y < 0 || y >= state.H) continue;
                for (int x = cx - r; x <= cx + r; x++)
                {
                    if (x < 0 || x >= state.W || (Math.Abs(y - cy) != r && Math.Abs(x - cx) != r)) continue;
                    int c = y * state.W + x;
                    if (state.Walk[c] && state.Comp[c] == comp) return c;
                }
            }
        return -1;
    }

    private static int WaterOn(StreetRouteState state, int[] path)
    {
        int n = 0;
        for (int i = 1; i < path.Length - 1; i++) if (state.Wade[path[i]]) n++;
        return n;
    }

    /// <summary>Custo do mapa entre duas células (o de <c>MovementCost.Between</c>, em grade densa).</summary>
    private static double Movement(StreetRouteState state, int a, int b)
    {
        if (a == b) return 0;
        double dx = b % state.W - a % state.W, dy = b / state.W - a / state.W;
        double distance = Math.Sqrt(dx * dx + dy * dy);
        double terrainFactor = (state.Terrain[a] + state.Terrain[b]) / 2.0;
        double climb = Math.Max(0, state.Alt[b] - state.Alt[a]) * state.AltWeight;
        return state.Base * distance * terrainFactor + climb;
    }

    /// <summary>Reta pelo terreno de <paramref name="a"/> a <paramref name="b"/> (supercobertura): o custo do mapa vezes o passo médio
    /// das células (a superfície), mais o contorno ou a subida de cada prédio atravessado; a água do meio e as células sem caminho.</summary>
    internal static (double Cost, int Water, int OffNet, bool Yard) Line(StreetRouteState state, int a, int b)
    {
        if (a == b) return (0, 0, state.Net[a] ? 0 : 1, false);
        int ax = a % state.W, ay = a / state.W, bx = b % state.W, by = b / state.W;
        int dx = Math.Abs(bx - ax), dy = Math.Abs(by - ay);
        int sx = bx > ax ? 1 : -1, sy = by > ay ? 1 : -1;
        int x = ax, y = ay, water = 0, off = (state.Net[a] ? 0 : 1) + (state.Net[b] ? 0 : 1);
        double factor = state.Factor[a] + state.Factor[b];
        int count = 2, overPm = 0, runKind = 0;
        bool yard = false;
        int steps = dx + dy, error = dx - dy;
        dx *= 2; dy *= 2;
        for (int i = 1; i < steps; i++)
        {
            if (error > 0) { x += sx; error -= dy; }
            else { y += sy; error += dx; }
            int c = y * state.W + x;
            factor += state.Factor[c];
            count++;
            if (state.Wade[c]) water++; // #469 (AD-344): a poça não conta (contorna-se a passo)
            // prédio no caminho: cada trecho seguido de prédio custa uma volta (o solto) ou uma subida por cima (o colado)
            int kind = state.Kind[c];
            if (kind == Fenced) { yard = true; kind = 0; } // #674: quem chama soma a volta (Bend)
            if (kind != 0 && kind != runKind) overPm += kind == 1 ? state.Rules.DetourPm : state.Rules.OverPm;
            runKind = kind;
            if (kind == 0 && !state.Net[c] && !state.Water[c]) off++;
        }
        double cost = (state.Rules.LineByCell ? ByCell(state, a, b) : Movement(state, a, b) * (factor / count)) + state.Base * overPm / 1000.0 + (yard ? 0 : water * state.FordHours); // a volta do quintal soma o vau dela
        if (state.Relief) cost += HillTrail.Along(state, a, b).ExtraM * state.AltWeight; // #308: o sobe e desce do meio
        return (cost, water, off, yard);
    }

    /// <summary>#184: a reta na régua da rede: distância × a média do terreno × superfície das células que ela toca, mais a subida entre as pontas.</summary>
    private static double ByCell(StreetRouteState state, int a, int b)
    {
        int ax = a % state.W, ay = a / state.W, bx = b % state.W, by = b / state.W;
        int dx = Math.Abs(bx - ax), dy = Math.Abs(by - ay), sx = bx > ax ? 1 : -1, sy = by > ay ? 1 : -1;
        int x = ax, y = ay, steps = dx + dy, error = dx - dy;
        double distance = Math.Sqrt((double)dx * dx + (double)dy * dy);
        dx *= 2; dy *= 2;
        double sum = (state.Terrain[a] * state.Factor[a] + state.Terrain[b] * state.Factor[b]) / 2.0; // meia célula em cada ponta
        for (int i = 1; i < steps; i++)
        {
            if (error > 0) { x += sx; error -= dy; }
            else { y += sy; error += dx; }
            int c = y * state.W + x;
            sum += state.Terrain[c] * state.Factor[c];
        }
        return state.Base * distance * (sum / steps) + Math.Max(0, state.Alt[b] - state.Alt[a]) * state.AltWeight;
    }

    /// <summary>#469 (AD-344): a água que se vadeia é a do mapa menos as poças (só na célula de passo).</summary>
    private static void MarkPuddles(StreetRouteState state)
    {
        if (!state.Sidestep) { Array.Copy(state.Water, state.Wade, state.Water.Length); return; }
        LivingWorld.Simulation.Invention.Puddles.Wade(new RouteGrid(state), state.Water, state.W, state.Wade);
    }

    /// <summary>A grade da rota para achar as poças: água do mapa; livre é célula do mapa sem prédio.</summary>
    private readonly struct RouteGrid(StreetRouteState state) : LivingWorld.Simulation.Invention.IPuddleGrid
    {
        public bool Water(int x, int y) => (uint)x < (uint)state.W && (uint)y < (uint)state.H && state.Water[y * state.W + x];
        public bool Free(int x, int y) => (uint)x < (uint)state.W && (uint)y < (uint)state.H && state.Kind[y * state.W + x] == 0;
    }

    private static void ClearLegs(StreetRouteState state)
    {
        state.Legs.Clear();
        ClearBends(state);
        foreach (var root in state.Fields.Keys.OrderBy(k => k)) state.FieldPool.Push(state.Fields[root]);
        state.Fields.Clear();
    }

    /// <summary>AD-185: os polos — a célula de caminho mais perto da soleira de cada oficina aberta (o que <see cref="Compute"/> usa
    /// como entrada da rede para ela). Mudou o conjunto, os campos e trechos guardados saem.</summary>
    private static void BuildHubs(WorldState world, StreetRouteState state)
    {
        var hubs = new HashSet<int>();
        if (state.AnyNet)
            foreach (var place in world.Workplaces)
            {
                if (place.Closed) continue;
                // #469: também as entradas das células em volta: com a rua de três células, quem trabalha ali dá o passo do
                // ofício e sai de uma vizinha, cuja entrada na rede é outra (na lavoura de 600, um terço das buscas saía dessas)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int i = Index(state, new CellCoord(place.Location.X + dx, place.Location.Y + dy));
                        if (i < 0) continue;
                        int door = Snap(state, i, out _);
                        if (door >= 0 && state.Entry[door] >= 0) hubs.Add(state.Entry[door]);
                    }
            }
        state.HubsStamp = world.Workplaces.Count;
        // os marcos da heurística: as oito pontas da rede (cantos e lados). Antes os polos também eram marcos, e na cidade grande
        // (centenas de oficinas) cada passo da busca somava centenas de campos: a heurística custava mais que a busca
        var marks = new SortedSet<int>();
        int sMin = -1, sMax = -1, dMin = -1, dMax = -1, xMin = -1, xMax = -1, yMin = -1, yMax = -1;
        for (int i = 0; i < state.Walk.Length; i++)
        {
            if (!state.Walk[i]) continue;
            int x = i % state.W, y = i / state.W, sum = x + y, diff = x - y;
            if (sMin < 0 || sum < sMin % state.W + sMin / state.W) sMin = i;
            if (sMax < 0 || sum > sMax % state.W + sMax / state.W) sMax = i;
            if (dMin < 0 || diff < dMin % state.W - dMin / state.W) dMin = i;
            if (dMax < 0 || diff > dMax % state.W - dMax / state.W) dMax = i;
            if (xMin < 0 || x < xMin % state.W) xMin = i;
            if (xMax < 0 || x > xMax % state.W) xMax = i;
            if (yMin < 0) yMin = i; // a primeira célula andável é a de menor y
            yMax = i;
        }
        foreach (int c in new[] { sMin, sMax, dMin, dMax, xMin, xMax, yMin, yMax }) if (c >= 0) marks.Add(c);
        var landmarks = marks.ToArray();
        bool same = hubs.SetEquals(state.Hubs) && landmarks.AsSpan().SequenceEqual(state.Landmarks);
        state.Landmarks = landmarks;
        if (same) return;
        state.Hubs = hubs;
        ClearLegs(state);
        state.Pairs.Clear();
        state.RouteVersion++;
    }

    internal const int MaxKeptFields = 256;

    /// <summary>Campo de distância de um polo por toda a rede, no índice compacto dela (AD-187). #197: em degraus
    /// (<see cref="BucketField"/>), só com a distância: o anterior de cada um se acha ao andar (<see cref="RouteField.Previous"/>).</summary>
    private static RouteField FieldOf(StreetRouteState state, int root)
    {
        if (state.Fields.TryGetValue(root, out var field)) return field;
        // #469: teto de campos guardados. O campo é função pura da rede e do polo (pedido de novo, sai igual); os vetores soltos
        // seguem valendo para quem ainda os lê (não voltam ao estoque)
        if (state.Fields.Count >= MaxKeptFields) state.Fields.Clear();
        int n = state.NetCount;
        if (state.FieldPool.Count > 0 && state.FieldPool.Peek().Dist.Length >= n) { field = state.FieldPool.Pop(); field.Reuse(); }
        else { state.FieldPool.Clear(); field = new RouteField(n); }
        if (!state.Buckets.FromRoot(state.AdjStart, state.AdjNode, state.AdjCost, n, state.NetId[root], state.CheapestPass, state.DearestPass, field.Dist))
            HeapField(state, root, field.Dist);
        return state.Fields[root] = field;
    }

    /// <summary>O campo pelo heap (o de antes da #197): para a rede em que uma passagem custa milhares de vezes a outra, e a
    /// referência do teste de que os degraus dão a mesma distância.</summary>
    internal static void HeapField(StreetRouteState state, int root, double[] dist)
    {
        Array.Fill(dist, double.PositiveInfinity, 0, state.NetCount);
        var adjStart = state.AdjStart; var adjNode = state.AdjNode; var adjCost = state.AdjCost;
        int size = 0, r = state.NetId[root];
        dist[r] = 0;
        Push(state, ref size, 0, r);
        while (size > 0)
        {
            double f = state.HeapKey[0];
            int at = Pop(state, ref size);
            if (f > dist[at]) continue;
            for (int j = adjStart[at], end = adjStart[at + 1]; j < end; j++)
            {
                int m = adjNode[j];
                double c = f + adjCost[j];
                if (c >= dist[m]) continue;
                dist[m] = c;
                Push(state, ref size, c, m);
            }
        }
    }

    /// <summary>AD-185: monta a rede como lista de vizinhos (mesma ordem de passos e mesma conta de custo da busca) e a menor taxa de
    /// custo por distância (terreno × passo de cada passagem ÷ o comprimento dela), o limite inferior da heurística. AD-187: no índice
    /// compacto da rede (células andáveis em ordem), para a busca ler vetores pequenos e juntos.</summary>
    private static void BuildAdjacency(StreetRouteState state)
    {
        state.GraphVersion++;
        int n = state.Walk.Length;
        if (state.NetId.Length != n) state.NetId = new int[n];
        int net = 0;
        for (int i = 0; i < n; i++) state.NetId[i] = state.Walk[i] ? net++ : -1;
        state.NetCount = net;
        if (state.NetCell.Length != net) { state.NetCell = new int[net]; state.NetX = new int[net]; state.NetY = new int[net]; }
        if (state.AdjStart.Length != net + 1) state.AdjStart = new int[net + 1];
        int count = 0;
        for (int i = 0; i < n; i++)
        {
            if (!state.Walk[i]) continue;
            int id = state.NetId[i];
            state.NetCell[id] = i;
            state.AdjStart[id] = count;
            int x = i % state.W, y = i / state.W;
            state.NetX[id] = x; state.NetY[id] = y;
            foreach (var (dx, dy, _) in Steps)
            {
                int nx = x + dx, ny = y + dy;
                if (nx >= 0 && ny >= 0 && nx < state.W && ny < state.H && state.Walk[ny * state.W + nx] && !Pinched(state, i, dx, dy)) count++;
            }
        }
        state.AdjStart[net] = count;
        if (state.AdjNode.Length < count) { state.AdjNode = new int[count]; state.AdjCost = new double[count]; }
        double rate = double.PositiveInfinity, cheapest = double.PositiveInfinity, dearest = 0;
        int k = 0;
        for (int i = 0; i < n; i++)
        {
            if (!state.Walk[i]) continue;
            int x = i % state.W, y = i / state.W;
            foreach (var (dx, dy, len) in Steps)
            {
                int nx = x + dx, ny = y + dy;
                if (nx < 0 || ny < 0 || nx >= state.W || ny >= state.H) continue;
                int m = ny * state.W + nx;
                if (!state.Walk[m] || Pinched(state, i, dx, dy)) continue;
                double w = state.Base * len * (state.Terrain[i] + state.Terrain[m]) / 2.0 * (state.Factor[i] + state.Factor[m]) / 2.0;
                if (state.Relief) w += Math.Abs(state.Alt[m] - state.Alt[i]) * 0.5 * state.AltWeight; // #308: igual nos dois sentidos (LegClimb)
                state.AdjNode[k] = state.NetId[m];
                state.AdjCost[k] = w;
                k++;
                rate = Math.Min(rate, w / len);
                cheapest = Math.Min(cheapest, w);
                dearest = Math.Max(dearest, w);
            }
        }
        state.NetRate = double.IsPositiveInfinity(rate) ? 0 : rate * (1 - 1e-12);
        state.CheapestPass = cheapest;
        state.DearestPass = dearest;
        BuildComponents(state);
    }

    /// <summary>AD-187: rótulo de componente (busca em profundidade na lista de vizinhos; a passagem vale nos dois sentidos), por
    /// célula (−1 fora da rede).</summary>
    private static void BuildComponents(StreetRouteState state)
    {
        int n = state.Walk.Length, net = state.NetCount;
        if (state.Comp.Length != n) state.Comp = new int[n];
        Array.Fill(state.Comp, -1);
        var comp = new int[net];
        Array.Fill(comp, -1);
        var stack = new Stack<int>();
        int label = 0;
        for (int i = 0; i < net; i++)
        {
            if (comp[i] >= 0) continue;
            comp[i] = label;
            stack.Push(i);
            while (stack.Count > 0)
            {
                int at = stack.Pop();
                for (int j = state.AdjStart[at], end = state.AdjStart[at + 1]; j < end; j++)
                {
                    int m = state.AdjNode[j];
                    if (comp[m] >= 0) continue;
                    comp[m] = label;
                    stack.Push(m);
                }
            }
            label++;
        }
        for (int i = 0; i < net; i++) state.Comp[state.NetCell[i]] = comp[i];
    }

    /// <summary>A subida de um trecho pela rede além do que os passos já somam: o desnível das pontas; no relevo contínuo (#308) cada passo já
    /// leva metade do desnível dele nos dois sentidos, e a metade que falta (negativa na descida) dá exatamente os metros subidos.</summary>
    private static double LegClimb(StreetRouteState state, int e, int x) => state.Relief
        ? (state.Alt[x] - state.Alt[e]) * 0.5 * state.AltWeight
        : Math.Max(0, state.Alt[x] - state.Alt[e]) * state.AltWeight;

    /// <summary>O mesmo desconto no piso do trecho: só no relevo contínuo (sem ele o piso não conta subida, como antes).</summary>
    private static double FloorClimb(StreetRouteState state, int e, int x) => state.Relief ? LegClimb(state, e, x) : 0;

    /// <summary>Trecho pela rede (AD-185): A* sobre a lista de vizinhos, heurística octil × a menor taxa da rede (admissível: nenhum
    /// trecho custa menos por célula andada), heap em vetores; empate pela célula. Em cache até a próxima revisão da superfície.</summary>
    private static NetLeg Leg(StreetRouteState state, int e, int x)
    {
        long key = ((long)e << 32) | (uint)x;
        if (state.Legs.TryGetValue(key, out var known)) return known;
        return Leg0(state, e, x, key);
    }

    private static NetLeg Leg0(StreetRouteState state, int e, int x, long key)
    {
        var leg = new NetLeg();
        // AD-187: pontas fora da rede ou em componentes diferentes: não há trecho (o que a busca acharia, sem abrir o componente)
        if (state.Comp[e] < 0 || state.Comp[e] != state.Comp[x]) { state.Legs[key] = leg; return leg; }
        // AD-185: trecho para um polo (ou de um polo): segue o campo de distância dele; a passagem custa o mesmo nos dois sentidos
        bool onNet = state.NetId[e] >= 0 && state.NetId[x] >= 0; // a entrada pode ter ficado sob um prédio novo: aí, a busca
        bool toHub = onNet && state.Hubs.Contains(x), fromHub = onNet && !toHub && state.Hubs.Contains(e);
        if (toHub || fromHub)
        {
            var field = FieldOf(state, toHub ? x : e);
            int from = state.NetId[toHub ? e : x];
            if (!double.IsPositiveInfinity(field.Dist[from]))
            {
                var steps = state.LegSteps;
                steps.Clear();
                for (int c = from; c >= 0; c = field.Previous(state, c)) steps.Add(state.NetCell[c]);
                if (!toHub) steps.Reverse();
                leg.Cost = field.Dist[from] + LegClimb(state, e, x);
                leg.Path = [.. steps];
            }
            state.Legs[key] = leg;
            return leg;
        }
        // AD-187: a passagem custa o mesmo nos dois sentidos: o trecho de volta é o de ida ao contrário (a busca roda sempre da
        // ponta de menor célula), com o custo somado na ordem em que se anda (o mesmo que a busca daquele lado somaria por ele)
        if (e > x) { leg = Reversed(state, Leg(state, x, e), e, x); state.Legs[key] = leg; return leg; }
        int net = state.NetCount;
        if (state.ASeen.Length != net) { state.ASeen = new int[net]; state.AG = new double[net]; state.APrev = new int[net]; state.AH = new double[net]; state.AHStamp = new int[net]; state.AStamp = 0; }
        int stamp = ++state.AStamp;
        if (stamp == int.MaxValue) { Array.Clear(state.ASeen); Array.Clear(state.AHStamp); state.AStamp = stamp = 1; }
        double hUnit = state.NetRate;
        int tx = x % state.W, ty = x / state.W;
        const double Diag = 0.41421356237309515; // √2 − 1
        var nids = state.NetId;
        var table = LandmarkTable(state);
        int lmAll = state.LmCells.Length;
        int ne = nids[e], nx = nids[x];
        int lmCount = ActiveLandmarks(state, table, lmAll, ne, nx);
        var lmActive = state.LmActive; var lmToX = state.LmToX;
        var seen = state.ASeen; var gs = state.AG; var prev = state.APrev;
        var hVal = state.AH; var hStamp = state.AHStamp;
        var netX = state.NetX; var netY = state.NetY;
        var adjStart = state.AdjStart; var adjNode = state.AdjNode; var adjCost = state.AdjCost;
        int size = 0;
        seen[ne] = stamp; gs[ne] = 0; prev[ne] = -1;
        PushAStar(state, ref size, Octile(ne), 0, ne);
        while (size > 0)
        {
            int at = PopAStar(state, ref size, out double gAt);
            double g = gs[at];
            if (gAt > g) continue; // entrada velha: a célula já saiu por um custo menor
            if (at == nx)
            {
                int length = 0;
                for (int c = nx; c >= 0; c = prev[c]) length++;
                var path = new int[length];
                for (int c = nx, j = length - 1; c >= 0; c = prev[c], j--) path[j] = state.NetCell[c];
                leg.Cost = g + LegClimb(state, e, x);
                leg.Path = path;
                break;
            }
            for (int j = adjStart[at], end = adjStart[at + 1]; j < end; j++)
            {
                int m = adjNode[j];
                double c = g + adjCost[j];
                if (seen[m] == stamp && c >= gs[m]) continue;
                seen[m] = stamp; gs[m] = c; prev[m] = at;
                PushAStar(state, ref size, c + Octile(m), c, m);
            }
        }
        state.Legs[key] = leg;
        return leg;

        // limite inferior do custo de c (índice compacto) até x: a reta no passo mais barato da rede, ou o dos marcos (o maior)
        double Octile(int c)
        {
            if (hStamp[c] == stamp) return hVal[c];
            hStamp[c] = stamp;
            return hVal[c] = Bound(c);
        }

        double Bound(int c)
        {
            int ddx = Math.Abs(netX[c] - tx), ddy = Math.Abs(netY[c] - ty);
            double h = (Math.Max(ddx, ddy) + Diag * Math.Min(ddx, ddy)) * hUnit;
            int row = c * lmAll;
            for (int k = 0; k < lmCount; k++)
            {
                double b = Math.Abs(lmToX[k] - table[row + lmActive[k]]) * (1 - 1e-12);
                if (b > h) h = b;
            }
            return h;
        }
    }

    /// <summary>AD-187: o trecho de <paramref name="e"/> a <paramref name="x"/> pelo caminho do trecho de volta, andado ao contrário.</summary>
    private static NetLeg Reversed(StreetRouteState state, NetLeg back, int e, int x)
    {
        var leg = new NetLeg();
        if (double.IsPositiveInfinity(back.Cost)) return leg;
        // #469: as mesmas células do trecho de volta, lidas de trás para a frente (sem cópia); o custo somado na ordem em que se anda
        double g = 0;
        int n = back.Length;
        for (int i = 0; i + 1 < n; i++)
        {
            int a = state.NetId[back.At(n - 1 - i)], b = state.NetId[back.At(n - 2 - i)];
            for (int j = state.AdjStart[a], end = state.AdjStart[a + 1]; j < end; j++)
                if (state.AdjNode[j] == b) { g += state.AdjCost[j]; break; }
        }
        leg.Cost = g + LegClimb(state, e, x);
        leg.Path = back.Path;
        leg.Backward = !back.Backward;
        return leg;
    }

    private const int MaxLandmarks = 32, ActiveLandmarkCount = 6, MinLandmarkComponent = 64;

    /// <summary>AD-187: a tabela de distâncias aos marcos (célula da rede × marco). Marcos: as pontas da rede (<see cref="BuildHubs"/>)
    /// e, no maior componente, o mais afastado de todos os já escolhidos pela rede, até <see cref="MaxLandmarks"/> (empate: a menor
    /// célula). Os campos dos marcos saem do cache depois de copiados.</summary>
    internal static double[] LandmarkTable(StreetRouteState state)
    {
        if (state.LmTable is { } ready && state.LmGraph == state.GraphVersion) return ready;
        int n = state.NetCount;
        var marks = new List<int>(state.Landmarks);
        var nid = state.NetId;
        // o maior componente (empate: o de menor rótulo, o que começa na menor célula)
        var sizes = new Dictionary<int, int>();
        for (int i = 0; i < state.Comp.Length; i++) if (state.Comp[i] >= 0) sizes[state.Comp[i]] = sizes.GetValueOrDefault(state.Comp[i]) + 1;
        int big = -1, bigSize = 0;
        foreach (var (label, size) in sizes.OrderBy(kv => kv.Key)) if (size > bigSize) { big = label; bigSize = size; }
        var fields = new List<double[]>();
        var used = new List<int>();
        foreach (int lm in marks) fields.Add(FieldDist(state, lm, used));
        if (big >= 0 && bigSize >= MinLandmarkComponent)
        {
            var minD = new double[n];
            Array.Fill(minD, double.PositiveInfinity);
            bool any = false;
            for (int k = 0; k < marks.Count; k++)
            {
                if (state.Comp[marks[k]] != big) continue;
                any = true;
                var d = fields[k];
                for (int i = 0; i < n; i++) if (d[i] < minD[i]) minD[i] = d[i];
            }
            if (!any)
            {
                int seed = Array.IndexOf(state.Comp, big);
                var d = FieldDist(state, seed, used);
                for (int i = 0; i < n; i++) minD[i] = d[i];
            }
            var cells = state.NetCell;
            while (marks.Count < MaxLandmarks)
            {
                int pick = -1; double far = 0;
                for (int i = 0; i < n; i++)
                {
                    double v = minD[i];
                    if (double.IsPositiveInfinity(v) || v <= far) continue;
                    far = v; pick = i;
                }
                if (pick < 0) break;
                int cell = cells[pick];
                marks.Add(cell);
                var d = FieldDist(state, cell, used);
                fields.Add(d);
                for (int i = 0; i < n; i++) if (d[i] < minD[i]) minD[i] = d[i];
            }
        }
        int count = marks.Count;
        var table = state.LmTable is { } old && old.Length == n * count ? old : new double[n * count]; // toda posição é escrita abaixo
        // #469: escrita em sequência (célula a célula), lendo os campos lado a lado
        var columns = fields.ToArray();
        for (int i = 0, at = 0; i < n; i++)
            for (int k = 0; k < count; k++) table[at++] = columns[k][i];
        // AD-187: os campos dos marcos voltam ao estoque de vetores (só os dos polos ficam guardados); a tabela já tem o que importa
        foreach (int root in used)
            if (!state.Hubs.Contains(root) && state.Fields.Remove(root, out var spent)) state.FieldPool.Push(spent);
        state.LmCells = [.. marks];
        if (state.LmActive.Length < count) { state.LmActive = new int[count]; state.LmToX = new double[count]; }
        state.LmGraph = state.GraphVersion;
        return state.LmTable = table;
    }

    /// <summary>Campo de distância de uma célula por toda a rede, lido no lugar (sem cópia); <paramref name="used"/> guarda as raízes
    /// para devolver os vetores ao estoque depois que a tabela é montada.</summary>
    private static double[] FieldDist(StreetRouteState state, int root, List<int> used)
    {
        used.Add(root);
        return FieldOf(state, root).Dist;
    }

    /// <summary>AD-187: os marcos que mais apertam o limite inferior na saída (|d(marco, x) − d(marco, e)|, empate: o de menor
    /// índice), até <see cref="ActiveLandmarkCount"/>; só os do componente de x (a distância a x é finita).</summary>
    private static int ActiveLandmarks(StreetRouteState state, double[] table, int all, int ne, int nx)
    {
        int count = 0;
        nx *= all; ne *= all;
        var active = state.LmActive; var toX = state.LmToX;
        Span<double> score = stackalloc double[all];
        for (int k = 0; k < all; k++)
        {
            double dx = table[nx + k];
            if (double.IsPositiveInfinity(dx)) continue;
            double s = Math.Abs(dx - table[ne + k]);
            // inserção ordenada (maior primeiro; empate pelo índice menor, que já entra antes)
            int at = count < ActiveLandmarkCount ? count : ActiveLandmarkCount;
            while (at > 0 && score[at - 1] < s) at--;
            if (at >= ActiveLandmarkCount) continue;
            int last = Math.Min(count, ActiveLandmarkCount - 1);
            for (int j = last; j > at; j--) { score[j] = score[j - 1]; active[j] = active[j - 1]; toX[j] = toX[j - 1]; }
            score[at] = s; active[at] = k; toX[at] = dx;
            if (count < ActiveLandmarkCount) count++;
        }
        return count;
    }

    /// <summary>Custo do trecho pela rede de hoje (para o teste de equivalência de custo).</summary>
    internal static double LegCost(StreetRouteState state, int e, int x) => Leg(state, e, x).Cost;

    /// <summary>As células do trecho pela rede de hoje (para o teste do trecho de volta).</summary>
    internal static int[] LegPath(StreetRouteState state, int e, int x)
    {
        var leg = Leg(state, e, x);
        var path = new int[leg.Length];
        for (int i = 0; i < path.Length; i++) path[i] = leg.At(i);
        return path;
    }

    private static bool Before(double ka, int ca, double kb, int cb) => ka < kb || (ka == kb && ca < cb);

    /// <summary>AD-187: degrau do custo estimado no heap do A* (horas). Estimativas a menos de um degrau uma da outra empatam, e no
    /// empate sai primeiro a mais funda (maior custo andado), depois a menor célula: num chão de passo igual há muitos caminhos do
    /// mesmo custo, que só diferem no último algarismo da soma, e a busca abria todos eles. O trecho achado custa no máximo um degrau
    /// a mais que o ótimo.</summary>
    internal const double AStarStep = 1e-10;

    private static bool BeforeAStar(long ba, double ga, int ca, long bb, double gb, int cb) =>
        ba < bb || (ba == bb && (ga > gb || (ga == gb && ca < cb)));

    private static void PushAStar(StreetRouteState state, ref int size, double f, double g, int cell)
    {
        if (size == state.AHeapBucket.Length)
        {
            Array.Resize(ref state.AHeapBucket, size * 2);
            Array.Resize(ref state.AHeapG, size * 2);
            Array.Resize(ref state.AHeapCell, size * 2);
        }
        long bucket = (long)Math.Floor(f / AStarStep);
        int i = size++;
        var bs = state.AHeapBucket; var gs = state.AHeapG; var cs = state.AHeapCell;
        while (i > 0)
        {
            int parent = (i - 1) >> 1;
            if (!BeforeAStar(bucket, g, cell, bs[parent], gs[parent], cs[parent])) break;
            bs[i] = bs[parent]; gs[i] = gs[parent]; cs[i] = cs[parent];
            i = parent;
        }
        bs[i] = bucket; gs[i] = g; cs[i] = cell;
    }

    private static int PopAStar(StreetRouteState state, ref int size, out double g)
    {
        var bs = state.AHeapBucket; var gs = state.AHeapG; var cs = state.AHeapCell;
        int top = cs[0];
        g = gs[0];
        size--;
        if (size == 0) return top;
        long bucket = bs[size]; double gl = gs[size]; int cell = cs[size];
        int i = 0;
        while (true)
        {
            int l = 2 * i + 1;
            if (l >= size) break;
            int r = l + 1, child = r < size && BeforeAStar(bs[r], gs[r], cs[r], bs[l], gs[l], cs[l]) ? r : l;
            if (!BeforeAStar(bs[child], gs[child], cs[child], bucket, gl, cell)) break;
            bs[i] = bs[child]; gs[i] = gs[child]; cs[i] = cs[child];
            i = child;
        }
        bs[i] = bucket; gs[i] = gl; cs[i] = cell;
        return top;
    }

    internal static void Push(StreetRouteState state, ref int size, double key, int cell)
    {
        if (size == state.HeapKey.Length)
        {
            Array.Resize(ref state.HeapKey, size * 2);
            Array.Resize(ref state.HeapCell, size * 2);
        }
        int i = size++;
        var keys = state.HeapKey; var cells = state.HeapCell;
        while (i > 0)
        {
            int parent = (i - 1) >> 1;
            if (!Before(key, cell, keys[parent], cells[parent])) break;
            keys[i] = keys[parent]; cells[i] = cells[parent];
            i = parent;
        }
        keys[i] = key; cells[i] = cell;
    }

    internal static int Pop(StreetRouteState state, ref int size)
    {
        var keys = state.HeapKey; var cells = state.HeapCell;
        int top = cells[0];
        size--;
        if (size == 0) return top;
        double key = keys[size]; int cell = cells[size];
        int i = 0;
        while (true)
        {
            int l = 2 * i + 1;
            if (l >= size) break;
            int r = l + 1, child = r < size && Before(keys[r], cells[r], keys[l], cells[l]) ? r : l;
            if (!Before(keys[child], cells[child], key, cell)) break;
            keys[i] = keys[child]; cells[i] = cells[child];
            i = child;
        }
        keys[i] = key; cells[i] = cell;
        return top;
    }

    /// <summary>A busca de antes (AD-176, A* com a fila genérica e a heurística do passo mais rápido do mapa), sem cache: só para o
    /// teste de que o trecho de hoje não custa mais que o de antes.</summary>
    internal static double ReferenceLegCost(StreetRouteState state, int e, int x)
    {
        var leg = new NetLeg();
        int stamp = ++state.Stamp;
        if (stamp == int.MaxValue) { Array.Clear(state.Seen); state.Stamp = stamp = 1; }
        var r = state.Rules;
        double hUnit = state.Base * state.MinTerrain * Math.Min(1000, Math.Min(Math.Min(r.TrailPm, r.DirtPm), Math.Min(r.GravelPm, r.StonePm))) / 1000.0;
        int tx = x % state.W, ty = x / state.W;
        double H(int c)
        {
            int ddx = Math.Abs(c % state.W - tx), ddy = Math.Abs(c / state.W - ty);
            return hUnit * (Math.Max(ddx, ddy) + (Math.Sqrt(2) - 1) * Math.Min(ddx, ddy));
        }
        var queue = state.Queue;
        queue.Clear();
        state.Seen[e] = stamp; state.G[e] = 0; state.Prev[e] = -1;
        queue.Enqueue(e, (H(e), e));
        while (queue.TryDequeue(out int at, out var pri))
        {
            double g = state.G[at];
            if (pri.Item1 > g + H(at) + 1e-12) continue;
            if (at == x)
            {
                int length = 0;
                for (int c = x; c >= 0; c = state.Prev[c]) length++;
                var path = new int[length];
                for (int c = x, k = length - 1; c >= 0; c = state.Prev[c], k--) path[k] = c;
                leg.Cost = g + Math.Max(0, state.Alt[x] - state.Alt[e]) * state.AltWeight;
                leg.Path = path;
                break;
            }
            int ax = at % state.W, ay = at / state.W;
            foreach (var (dx, dy, len) in Steps)
            {
                int nx = ax + dx, ny = ay + dy;
                if (nx < 0 || ny < 0 || nx >= state.W || ny >= state.H) continue;
                int n = ny * state.W + nx;
                if (!state.Walk[n]) continue;
                // a subida conta só o desnível entre as pontas, como a reta (MovementCost): a altitude célula a célula é ruído do mapa
                double c = g + state.Base * len * (state.Terrain[at] + state.Terrain[n]) / 2.0 * (state.Factor[at] + state.Factor[n]) / 2.0;
                if (state.Seen[n] == stamp && c >= state.G[n]) continue;
                state.Seen[n] = stamp; state.G[n] = c; state.Prev[n] = at;
                queue.Enqueue(n, (c + H(n), n));
            }
        }
        return leg.Cost;
    }

    /// <summary>AD-176: as células por onde a pessoa anda, em ordem — a célula onde está, a soleira, a reta ou o caminho pela rede,
    /// a soleira do destino e a célula de chegada (água e prédio atravessado inclusive). Sem a rua de verdade, a reta de antes.</summary>
    /// <summary>AD-180 (ponto único do tempo na rota): parte (‰) das células da rota que não são cascalho nem pedra — o chão que
    /// vira lama com a chuva. Contada uma vez por rota em cache (a rota é refeita quando o chão muda); sem a rua de verdade, tudo é
    /// terra (1000).</summary>
    internal static int SoftPm(WorldState world, CellCoord origin, CellCoord destination)
    {
        if (!world.StreetsOn || origin == destination) return 1000;
        return SoftPmOf(world, Get(world, origin, destination), origin, destination);
    }

    /// <summary>AD-187: <see cref="SoftPm"/> da rota já em mãos (a de <see cref="Get"/> para o mesmo par).</summary>
    internal static int SoftPmOf(WorldState world, StreetRoute route, CellCoord origin, CellCoord destination)
    {
        if (route.SoftPm >= 0) return route.SoftPm;
        var state = StateOf(world);
        var ground = world.Ground!;
        var count = new SoftCount(ground);
        EachCell(state, route, origin, destination, ref count);
        return route.SoftPm = count.Total == 0 ? 1000 : count.Soft * 1000 / count.Total;
    }

    private interface ICellVisitor { void Visit(int cell); }

    private struct SoftCount(GroundLedger ground) : ICellVisitor
    {
        public int Total, Soft;
        public void Visit(int cell)
        {
            Total++;
            if (ground.SurfaceAt(cell) is not (GroundSurface.Gravel or GroundSurface.Stone)) Soft++;
        }
    }

    private struct GroundCount(WorldState world, StreetRouteState state, RouteGround found) : ICellVisitor
    {
        public double Rough;
        public void Visit(int cell)
        {
            int kind = world.Ground!.SurfaceAt(cell) switch
            {
                GroundSurface.Trail => 1,
                GroundSurface.Dirt => 2,
                GroundSurface.Gravel => 3,
                GroundSurface.Stone => 4,
                _ => 0,
            };
            found.Cells[kind]++;
            found.Total++;
            if (kind == 0) Rough += state.Terrain[cell] / Math.Max(0.01, state.MinTerrain);
            if (state.Wade.Length > cell && state.Wade[cell]) found.DepthMm = Math.Max(found.DepthMm, DepthMm(world, state, cell));
        }
    }

    /// <summary>As células da rota já em mãos, em ordem, sem alocar (a célula de passagem entre dois trechos conta duas vezes).</summary>
    private static void EachCell<T>(StreetRouteState state, StreetRoute route, CellCoord origin, CellCoord destination, ref T visitor)
        where T : struct, ICellVisitor
    {
        static void Walk(StreetRouteState state, int a, int b, ref T visitor, bool straight = false) // as células da reta (Bresenham)
        {
            if (!straight && CrossesYard(state, a, b)) // #674
            {
                var bent = Bend(state, a, b, out _);
                int at = bent.From;
                visitor.Visit(at);
                foreach (byte step in bent.Steps) visitor.Visit(at += StepOf(step, state.W));
                return;
            }
            int ax = a % state.W, ay = a / state.W, bx = b % state.W, by = b / state.W;
            int dx = Math.Abs(bx - ax), dy = -Math.Abs(by - ay), sx = bx > ax ? 1 : -1, sy = by > ay ? 1 : -1, err = dx + dy;
            while (true)
            {
                visitor.Visit(ay * state.W + ax);
                if (ax == bx && ay == by) break;
                int e2 = 2 * err;
                if (e2 >= dy) { err += dy; ax += sx; }
                if (e2 <= dx) { err += dx; ay += sy; }
            }
        }
        if (route.Internal || route.A < 0 || route.B < 0) Walk(state, Index(state, origin), Index(state, destination), ref visitor, straight: true);
        else if (route.Trail is { } trail) for (int i = 1; i < trail.Length; i++) { if (route.ByStreets && Beside(state, trail[i - 1], trail[i])) visitor.Visit(trail[i]); else Walk(state, trail[i - 1], trail[i], ref visitor); } // #308: a trilha que contorna o morro
        else if (route.E < 0) Walk(state, route.A, route.B, ref visitor);
        else
        {
            Walk(state, route.A, route.E, ref visitor);
            if (route.E != route.X) foreach (int c in Leg(state, route.E, route.X).Path) visitor.Visit(c);
            Walk(state, route.X, route.B, ref visitor);
        }
    }

    private static readonly RouteGround PlainDirt = new() { Total = 1, Cells = { [2] = 1 } };

    /// <summary>#179: o piso da rota, contado uma vez por rota em cache; sem a rua de verdade, terra batida.</summary>
    internal static RouteGround GroundOf(WorldState world, CellCoord origin, CellCoord destination)
    {
        if (!world.StreetsOn || origin == destination) return PlainDirt;
        var state = StateOf(world);
        if (Index(state, origin) < 0 || Index(state, destination) < 0) return PlainDirt;
        return GroundOf(world, state, Get(world, origin, destination), origin, destination);
    }

    private static RouteGround GroundOf(WorldState world, StreetRouteState state, StreetRoute route, CellCoord origin, CellCoord destination)
    {
        if (route.Ground is { } known) return known;
        var found = new RouteGround();
        var count = new GroundCount(world, state, found);
        EachCell(state, route, origin, destination, ref count);
        if (found.Cells[0] > 0) found.RoughPm = (int)(1000 * count.Rough / found.Cells[0]);
        if (found.Total == 0) return PlainDirt;
        return route.Ground = found;
    }

    /// <summary>Quão funda é a água numa célula (#179): a distância até a margem mais perto × a inclinação do fundo. O mapa não guarda
    /// profundidade; um córrego de uma célula é raso e o meio de um lago é fundo.</summary>
    internal static int DepthMm(WorldState world, StreetRouteState state, int cell)
    {
        int x = cell % state.W, y = cell / state.W, reach = 1;
        for (; reach <= 12; reach++)
        {
            bool shore = false;
            for (int dy = -reach; dy <= reach && !shore; dy++)
                for (int dx = -reach; dx <= reach && !shore; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != reach) continue;
                    int nx = x + dx, ny = y + dy;
                    shore = nx >= 0 && ny >= 0 && nx < state.W && ny < state.H && !state.Water[ny * state.W + nx];
                }
            if (shore) break;
        }
        return (int)(reach * WorldScale.CellMeters * (world.InventionRules?.Haul?.BedSlopePm ?? 0));
    }

    /// <summary>As células da ida, da origem ao destino. #308: com relevo, a que se anda de verdade (<see cref="HillPath"/>): em volta da mina e pela boca da gruta.</summary>
    public static IReadOnlyList<CellCoord> PathOf(WorldState world, CellCoord origin, CellCoord destination, bool stairs = false) => PathOf(world, origin, destination, stairs, null);

    /// <summary><paramref name="by"/> (#1221): a rota que não é a de sempre (a de quem leva carga pelo lado menos íngreme).</summary>
    internal static IReadOnlyList<CellCoord> PathOf(WorldState world, CellCoord origin, CellCoord destination, bool stairs, StreetRoute? by) =>
        world.Map.Geology is { } geology && origin != destination ? HillPath.Of(world, geology, origin, destination, stairs, by) : GroundPathOf(world, origin, destination, stairs, by);

    internal static IReadOnlyList<CellCoord> GroundPathOf(WorldState world, CellCoord origin, CellCoord destination, bool stairs = false, StreetRoute? by = null)
    {
        if (!world.StreetsOn || origin == destination)
            return origin == destination ? [origin] : LinePath(null, world.Map.Width, origin, destination, stairs);
        var state = StateOf(world);
        var route = by ?? Get(world, origin, destination);
        int o = Index(state, origin), d = Index(state, destination);
        if (o < 0 || d < 0) return [origin, destination];
        if (route.Internal) return state.Kind[o] == Fenced ? CellsAt(InYard(state, o, d, stairs), state.W) : LinePath(state, state.W, origin, destination, stairs);
        if (route.Blocked) return [origin]; // #184: não sai do lugar
        var all = _walked ??= []; // #772 (custo): a lista é a da rota anterior; só o caminho pronto é alocado
        all.Clear();
        all.Add(o);
        void Add(int c) { if (all[^1] != c) all.Add(c); }
        void Line(int a, int b)
        {
            if (stairs) LineCells(state, a, b, all, skipFirst: all[^1] == a, all: true); else YardWalk(state, a, b, all);
        }
        void Inside(int a, int b)
        {
            if (stairs) StraightCells(state, a, b, all, skipFirst: all[^1] == a, all: true); else WalkCells(state, state.W, a, b, all);
        }
        double walked = 0;
        if (state.Kind[o] == Fenced) ByGate(state, o, Add, ref walked, stairs); // #684: pelo portão
        else Inside(o, route.A); // de dentro do prédio até a soleira
        Add(route.A);
        if (route.Trail is { } trail)
            for (int i = 1; i < trail.Length; i++)
            {
                if (!route.ByStreets || !Beside(state, trail[i - 1], trail[i])) { Line(trail[i - 1], trail[i]); continue; }
                if (!stairs && Corner(state, all[^1], trail[i]) is >= 0 and var straight) Add(straight); // #660
                Add(trail[i]);
            }
        else if (route.E < 0) Line(route.A, route.B);
        else
        {
            Line(route.A, route.E);
            if (route.E != route.X)
            {
                var leg = Leg(state, route.E, route.X);
                for (int i = 0; i < leg.Length; i++)
                {
                    // #660: a rede liga vizinhas em diagonal sem olhar as duas do lado: quem anda contorna a quina do prédio
                    if (!stairs && Corner(state, all[^1], leg.At(i)) is >= 0 and var straight) Add(straight);
                    Add(leg.At(i));
                }
            }
            Line(route.X, route.B);
        }
        if (state.Kind[d] == Fenced)
        {
            var walk = new List<int>();
            ByGate(state, d, walk.Add, ref walked, stairs);
            for (int i = walk.Count - 1; i >= 0; i--) Add(walk[i]);
        }
        else Inside(route.B, d); // da soleira até onde chega
        Add(d);
        RoundCorners(state, all);
        return CellsAt(all, state.W);
    }

    [ThreadStatic] private static List<int>? _walked;

    /// <summary>As células dos índices de um caminho; a linha só é refeita quando ele muda de linha.</summary>
    private static CellCoord[] CellsAt(List<int> indices, int w)
    {
        var cells = new CellCoord[indices.Count];
        int y = 0, start = 0;
        for (int i = 0; i < cells.Length; i++)
        {
            int c = indices[i];
            if ((uint)(c - start) >= (uint)w) (y, start) = (c / w, c / w * w);
            cells[i] = new CellCoord(c - start, y);
        }
        return cells;
    }

    private static IReadOnlyList<CellCoord> LinePath(StreetRouteState? state, int w, CellCoord a, CellCoord b, bool stairs)
    {
        if (!stairs)
        {
            var cells = new List<int>();
            WalkCells(state, w, a.Y * w + a.X, b.Y * w + b.X, cells);
            return CellsAt(cells, w);
        }
        var result = new List<CellCoord> { a };
        int dx = Math.Abs(b.X - a.X), dy = Math.Abs(b.Y - a.Y);
        int sx = b.X > a.X ? 1 : -1, sy = b.Y > a.Y ? 1 : -1;
        int x = a.X, y = a.Y, steps = dx + dy, error = dx - dy;
        dx *= 2; dy *= 2;
        for (int i = 1; i < steps; i++)
        {
            if (error > 0) { x += sx; error -= dy; }
            else { y += sy; error += dx; }
            result.Add(new CellCoord(x, y));
        }
        result.Add(b);
        return result;
    }

    /// <summary>As células por onde a rota passa (soleiras inclusive), sem prédio nem água: onde o pisoteio fica.</summary>
    internal static void CellsOf(StreetRouteState state, StreetRoute route, List<int> into)
    {
        if (route.Internal || route.A < 0) return;
        if (route.Trail is { } trail)
        {
            for (int i = 1; i < trail.Length; i++) LineCells(state, trail[i - 1], trail[i], into, skipFirst: i > 1);
            return;
        }
        if (route.E < 0) { LineCells(state, route.A, route.B, into); return; }
        LineCells(state, route.A, route.E, into);
        var leg = route.E == route.X ? null : Leg(state, route.E, route.X);
        if (leg is not null) for (int i = 1; i < leg.Length; i++) Keep(state, leg.At(i), into);
        LineCells(state, route.X, route.B, into, skipFirst: true);
    }

    private static void Keep(StreetRouteState state, int c, List<int> into, bool all = false)
    {
        if (all || (state.Kind[c] == 0 && (!state.Water[c] || state.AnyBridge && state.Net[c]))) into.Add(c); // chão livre: nem prédio nem quintal cercado; #184: a ponte também se gasta
    }

    /// <summary>As células da reta como se anda nela: a que cruzaria um quintal dá a volta (#674).</summary>
    private static void LineCells(StreetRouteState state, int a, int b, List<int> into, bool skipFirst = false, bool all = false)
    {
        if (!CrossesYard(state, a, b)) { StraightCells(state, a, b, into, skipFirst, all); return; }
        var bent = Bend(state, a, b, out bool backward);
        int at = backward ? bent.To : bent.From;
        if (!skipFirst) Keep(state, at, into, all);
        for (int i = 0; i < bent.Steps.Length; i++)
            Keep(state, at += backward ? -StepOf(bent.Steps[^(i + 1)], state.W) : StepOf(bent.Steps[i], state.W), into, all);
    }

    private static void StraightCells(StreetRouteState state, int a, int b, List<int> into, bool skipFirst = false, bool all = false)
    {
        if (!skipFirst) Keep(state, a, into, all);
        if (a == b) return;
        int ax = a % state.W, ay = a / state.W, bx = b % state.W, by = b / state.W;
        int dx = Math.Abs(bx - ax), dy = Math.Abs(by - ay);
        int sx = bx > ax ? 1 : -1, sy = by > ay ? 1 : -1;
        int x = ax, y = ay, steps = dx + dy, error = dx - dy;
        dx *= 2; dy *= 2;
        for (int i = 1; i < steps; i++)
        {
            if (error > 0) { x += sx; error -= dy; }
            else { y += sy; error += dx; }
            Keep(state, y * state.W + x, into, all);
        }
        Keep(state, b, into, all);
    }

    /// <summary>Tipo de acesso à porta do prédio (AD-176): <c>street</c> (porta em caminho ou rua), <c>path</c> (caminho a pé até
    /// ela), <c>alley</c> (viela entre dois prédios), <c>stair</c>/<c>roof</c> (a soleira é de outro prédio: escada do sobrado
    /// vizinho, laje ou telhado), <c>none</c> (porta para fora do mapa). Nulo sem a rua de verdade ou prédio ainda não obstáculo.</summary>
    public static string? AccessOf(WorldState world, Building building, IReadOnlySet<CellCoord> streets)
    {
        if (!world.StreetsOn || building.Position is null) return null;
        var state = StateOf(world);
        int owner = Array.IndexOf(state.OwnerId, building.Id.Value, 1);
        if (owner <= 0) return null;
        int door = state.Door[owner];
        if (door < 0) return "none";
        if (state.DoorOver[owner])
        {
            long neighbour = state.OwnerId[state.Owner[door]];
            return world.FindBuilding(new LivingWorld.Domain.Shared.BuildingId(neighbour)) is { } other
                && BuildingLayoutCache.Of(other).Layout.Floors > 1 ? "stair" : "roof";
        }
        var doorstep = new CellCoord(door % state.W, door / state.W);
        if (state.Net[door] || streets.Contains(doorstep)) return "street";
        // viela: os dois lados da soleira (perpendiculares à saída da porta) são prédio
        bool alley = state.Facing[owner] == 1
            ? Blocked(state, doorstep.X - 1, doorstep.Y) && Blocked(state, doorstep.X + 1, doorstep.Y)
            : Blocked(state, doorstep.X, doorstep.Y - 1) && Blocked(state, doorstep.X, doorstep.Y + 1);
        return alley ? "alley" : "path";
    }

    /// <summary>AD-185: índices, na rota de <see cref="PathOf"/>, das células por onde a pessoa passa "por cima" (escada, laje ou
    /// telhado de prédio colado: parede-meia), fora o prédio de onde sai e o de onde chega; vazio sem a rua de verdade.</summary>
    public static IReadOnlyList<int> OverIndicesOf(WorldState world, IReadOnlyList<CellCoord> path)
    {
        if (!world.StreetsOn || path.Count < 3) return [];
        var state = StateOf(world);
        int from = Index(state, path[0]), to = Index(state, path[^1]);
        int ownerFrom = from >= 0 ? state.Owner[from] : 0, ownerTo = to >= 0 ? state.Owner[to] : 0;
        List<int>? over = null;
        for (int i = 1; i < path.Count - 1; i++)
        {
            int c = Index(state, path[i]);
            if (c < 0 || state.Kind[c] != 2) continue;
            int owner = state.Owner[c];
            if (owner == ownerFrom || owner == ownerTo) continue;
            (over ??= []).Add(i);
        }
        return over ?? (IReadOnlyList<int>)[];
    }

    /// <summary>AD-185: a geometria do acesso à porta (o que a pessoa anda da soleira até o caminho mais perto, em ordem: a soleira, a
    /// reta pelo terreno, a primeira célula de caminho), o prédio vizinho por onde se entra quando a soleira é dele (escada, laje ou
    /// telhado) e a célula de caminho onde o acesso desemboca (nula sem rede). Nulo sem a rua de verdade ou prédio ainda não obstáculo.</summary>
    public static (IReadOnlyList<CellCoord> Cells, long? Via, CellCoord? Outlet)? AccessGeometryOf(WorldState world, Building building)
    {
        if (!world.StreetsOn || building.Position is null) return null;
        var state = StateOf(world);
        if (state.AccessVersion != state.AccessStamp)
        {
            state.Access.Clear();
            state.OwnerIndex = null;
            state.AccessVersion = state.AccessStamp;
        }
        if (state.Access.TryGetValue(building.Id.Value, out var known)) return known;
        if (state.OwnerIndex is null)
        {
            state.OwnerIndex = [];
            for (int k = 1; k < state.OwnerId.Length; k++) state.OwnerIndex[state.OwnerId[k]] = k;
        }
        if (!state.OwnerIndex.TryGetValue(building.Id.Value, out int owner) || owner <= 0) return null;
        int door = state.Door[owner];
        if (door < 0) return state.Access[building.Id.Value] = ([], null, null);
        long? via = state.DoorOver[owner] ? state.OwnerId[state.Owner[door]] : null;
        int entry = state.AnyNet ? state.Entry[door] : -1;
        var cells = new List<int>();
        if (entry < 0 || entry == door) cells.Add(door);
        else LineCells(state, door, entry, cells, all: true);
        var coords = new CellCoord[cells.Count];
        for (int i = 0; i < cells.Count; i++) coords[i] = new CellCoord(cells[i] % state.W, cells[i] / state.W);
        return state.Access[building.Id.Value] = (coords, via, entry >= 0 ? new CellCoord(entry % state.W, entry / state.W) : null);
    }

    private static bool Blocked(StreetRouteState state, int x, int y) =>
        x < 0 || y < 0 || x >= state.W || y >= state.H || state.Owner[y * state.W + x] != 0;
}
