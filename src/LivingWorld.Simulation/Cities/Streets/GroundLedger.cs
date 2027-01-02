using LivingWorld.Domain.Geography;

namespace LivingWorld.Simulation.Cities.Streets;

/// <summary>Superfície do chão (AD-176), da mais pobre à mais cara. Trilha e terra batida nascem do pisoteio; cascalho e pedra,
/// só de obra.</summary>
public enum GroundSurface : byte { None = 0, Trail = 1, Dirt = 2, Gravel = 3, Stone = 4 }

/// <summary>Uma célula do chão com algo a guardar (linha do snapshot): pisoteio acumulado, passagens do último mês, superfície em
/// vigor, calçamento (cascalho/pedra) e a condição dele em milésimos.</summary>
public sealed class GroundCellRow
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Wear { get; set; }
    public int Passes { get; set; }
    public GroundSurface Surface { get; set; }
    public GroundSurface Paving { get; set; }
    public int Condition { get; set; }
}

/// <summary>Viagens feitas de uma célula a outra desde o último mês (o pisoteio sai delas no passo mensal).</summary>
public sealed class GroundTripRow
{
    public long Key { get; set; }
    public int Count { get; set; }
}

/// <summary>Obra de calçamento (AD-176): células, o que vira (cascalho ou pedra), horas de trabalho que faltam (material e
/// transporte inclusos), quem paga (o tesouro da cidade ou as casas da frente) e quanto já foi pago.</summary>
public sealed class PavingWork
{
    public long Id { get; set; }
    public Guid City { get; set; }
    public GroundSurface Surface { get; set; }
    public bool Repair { get; set; }
    public List<int> Cells { get; set; } = [];
    public long HoursTotal { get; set; }
    public long HoursLeft { get; set; }
    public long StartTick { get; set; }
    /// <summary>Casas da frente que pagam a parte delas (vazio = o tesouro da cidade paga).</summary>
    public List<long> Payers { get; set; } = [];
    public long Paid { get; set; }
    /// <summary>Evento que abriu a obra (causa do evento de obra pronta).</summary>
    public long StartEventId { get; set; }

    /// <summary>AD-179: diaristas da turma (ids de NPC, na ordem em que entraram); a obra só anda pelas horas deles no trecho.</summary>
    public List<long> Crew { get; set; } = [];

    /// <summary>AD-179: horas-homem trabalhadas no trecho até agora.</summary>
    public long HoursWorked { get; set; }

    /// <summary>AD-179: tick da última hora de turma (ou da abertura); sem hora por <c>SiteStaleMonths</c>, a obra é desfeita.</summary>
    public long LastProgressTick { get; set; }

    /// <summary>AD-184: oferta de jornal em milésimos do jornal do dia (nulo = o jornal) e o tick em que ela subiu pela última vez.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? OfferPm { get; set; }

    /// <summary>#244: até onde o jornal desta obra pode subir (milésimos do jornal do dia): o que o tempo poupado paga; nulo, não sobe.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? WorthPm { get; set; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? LastRaiseTick { get; set; }

    /// <summary>AD-184: trecho de teste da técnica de calçar (<c>cultura|eixos</c>); pronto, a cidade descobre como calçar.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Prototype { get; set; }

    /// <summary>#184: a obra é uma ponte (as células são as cabeceiras e a água entre elas); nulo, calçamento.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? Bridge { get; set; }

    /// <summary>O que a obra é, nos eventos dela.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    internal string Label => Bridge == true ? "ponte" : "calcamento";

    /// <summary>AD-184: parada (sem hora de turma há <c>StallDays</c>) até a turma voltar.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? Stalled { get; set; }
}

/// <summary>Estado do chão das cidades (AD-176), canônico: pisoteio por célula, superfície em vigor, calçamento e obras. Grade
/// densa por dentro (caminho quente), linhas esparsas no snapshot. A superfície só muda na revisão (de
/// <see cref="LivingWorld.Domain.Cities.StreetRules.ReviewMonths"/> em <see cref="LivingWorld.Domain.Cities.StreetRules.ReviewMonths"/>
/// meses) e os prédios só viram obstáculo da rota na virada do mês (<see cref="ObstacleTick"/>): entre uma e outra, a rede de
/// caminhos é fixa e a rota de cada par fica em cache.</summary>
public sealed class GroundLedger
{
    private int[] _wear = [];
    private int[] _passes = [];
    private byte[] _surface = [];
    private byte[] _paving = [];
    private short[] _condition = [];
    private readonly TripTable _trips = new();
    private List<GroundCellRow>? _pendingRows;

    public GroundLedger() { }

    public GroundLedger(int width, int height, long tick)
    {
        Width = width;
        Height = height;
        ObstacleTick = tick;
        Allocate();
    }

    public int Width { get; set; }
    public int Height { get; set; }

    /// <summary>Prédios concluídos até este tick são obstáculo da rota (revisto a cada mês).</summary>
    public long ObstacleTick { get; set; }

    /// <summary>Muda a cada revisão que mudou alguma superfície (a rede de caminhos).</summary>
    public int SurfaceVersion { get; set; }

    /// <summary>Meses contados desde a criação (a revisão da superfície cai a cada <c>ReviewMonths</c>).</summary>
    public int Months { get; set; }

    public long NextWorkId { get; set; }

    /// <summary>Obras de calçamento concluídas (novas e consertos).</summary>
    public int WorksDone { get; set; }

    /// <summary>AD-179: obras desfeitas por ficarem sem turma.</summary>
    public int WorksAbandoned { get; set; }

    public List<PavingWork> Works { get; set; } = [];

    /// <summary>AD-184: obras de prédio encomendadas (casa de família, oficina de quem empreende), por id; mesmo contador de
    /// <see cref="NextWorkId"/> (toda obra tem um id só).</summary>
    public List<LivingWorld.Simulation.Cities.Works.BuildWork> Builds { get; set; } = [];

    /// <summary>AD-184: quem largou o ofício pela obra e de onde (pares npc, oficina): quando sai da turma, volta para lá se há vaga.</summary>
    public List<long[]> OnLeave { get; set; } = [];

    /// <summary>AD-184: casas (ids) de casais que foram morar de favor com a família de onde saíram, até terem casa própria.</summary>
    public List<long> Lodgers { get; set; } = [];

    /// <summary>#205: o gasto da ferramenta em uso de cada dono, em milionésimos (pares dono, gasto; casa = id, local de trabalho = −id−1).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<long[]>? ToolWear { get; set; }

    /// <summary>#206: a ajuda em obra ainda sem volta, de casa para casa (na ordem em que nasceu).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<LivingWorld.Simulation.Cities.Works.WorkFavor>? Favors { get; set; }

    /// <summary>#244: a lama do último ano em cada cidade, em milésimos de tempo a mais fora do calçamento (média móvel mensal).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SortedDictionary<string, int>? MudPm { get; set; }

    /// <summary>#205: quem vai cortar na mata e quantos minutos mais cedo sai: índice volátil das viagens, refeito com <see cref="SiteIndex"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    internal Dictionary<long, int>? EarlyIndex { get; set; }

    /// <summary>AD-184: obras de prédio prontas e abandonadas desde o começo (relatório).</summary>
    public int BuildsDone { get; set; }
    public int BuildsAbandoned { get; set; }

    /// <summary>#754: prédios interditados pelo dano, por id, até o reparo acabar; nulo sem nenhum.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<long>? Closed { get; set; }

    /// <summary>#194: poços e chafarizes prontos, por id (o da obra que os ergueu); nulo enquanto nenhum foi feito.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<LivingWorld.Simulation.Cities.Wells.Well>? Wells { get; set; }

    /// <summary>#194: obras de água largadas, por quem as encomendou: o que ficou cavado e até quando não se chama gente de novo; nulo sem nenhuma.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<LivingWorld.Simulation.Cities.Wells.WellTry>? WellTries { get; set; }

    /// <summary>#194: muda quando um poço nasce, some, seca, volta a dar água ou muda de quem pode tirar (volátil: só invalida caches).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    internal long WellVersion { get; set; }

    /// <summary>#204: visitas de lazer a outra cidade (em curso, passadas e a renda que deixaram); nulo enquanto ninguém viajou.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LivingWorld.Simulation.Cities.Visits.VisitLedger? Visits { get; set; }

    /// <summary>AD-184: quem trabalha em que obra (diarista ou ajudante) — índice volátil, refeito do canônico quando alguém entra
    /// ou sai de uma turma (<see cref="LivingWorld.Simulation.Cities.Streets.SiteWork.Touch"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    internal Dictionary<long, object>? SiteIndex { get; set; }

    /// <summary>AD-184: quem divide o pote com quem (de favor ↔ quem acolhe, nos dois sentidos) — índice volátil do dia, refeito do
    /// canônico (<see cref="Lodgers"/> e a casa de cada um); quem usa confere se ainda moram juntos.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    internal Dictionary<long, long>? PotIndex { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    internal long PotIndexDay { get; set; } = -1;

    public List<GroundCellRow> Cells
    {
        get
        {
            EnsureArrays();
            var rows = new List<GroundCellRow>();
            for (int i = 0; i < _wear.Length; i++)
                if (_wear[i] != 0 || _passes[i] != 0 || _surface[i] != 0 || _paving[i] != 0)
                    rows.Add(new GroundCellRow
                    {
                        X = i % Width,
                        Y = i / Width,
                        Wear = _wear[i],
                        Passes = _passes[i],
                        Surface = (GroundSurface)_surface[i],
                        Paving = (GroundSurface)_paving[i],
                        Condition = _condition[i],
                    });
            return rows;
        }
        set => _pendingRows = value;
    }

    public List<GroundTripRow> Trips
    {
        get => [.. _trips.Sorted().Select(t => new GroundTripRow { Key = t.Key, Count = t.Count })];
        set
        {
            _trips.Clear();
            foreach (var row in value) _trips.Add(row.Key, row.Count);
        }
    }

    private void Allocate()
    {
        int n = Math.Max(0, Width * Height);
        _wear = new int[n];
        _passes = new int[n];
        _surface = new byte[n];
        _paving = new byte[n];
        _condition = new short[n];
    }

    private void EnsureArrays()
    {
        if (_wear.Length == Width * Height && _pendingRows is null) return;
        if (_wear.Length != Width * Height) Allocate();
        if (_pendingRows is { } rows)
        {
            _pendingRows = null;
            foreach (var row in rows)
            {
                if (!InMap(row.X, row.Y)) continue;
                int i = row.Y * Width + row.X;
                _wear[i] = row.Wear;
                _passes[i] = row.Passes;
                _surface[i] = (byte)row.Surface;
                _paving[i] = (byte)row.Paving;
                _condition[i] = (short)row.Condition;
            }
        }
    }

    internal bool InMap(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

    internal int IndexOf(CellCoord c) => InMap(c.X, c.Y) ? c.Y * Width + c.X : -1;

    internal CellCoord CellOf(int index) => new(index % Width, index / Width);

    internal int Count { get { EnsureArrays(); return _wear.Length; } }

    internal GroundSurface SurfaceAt(int index) { EnsureArrays(); return (GroundSurface)_surface[index]; }

    internal GroundSurface SurfaceAt(CellCoord c) => IndexOf(c) is var i and >= 0 ? SurfaceAt(i) : GroundSurface.None;

    internal int WearAt(int index) { EnsureArrays(); return _wear[index]; }

    internal int PassesAt(int index) { EnsureArrays(); return _passes[index]; }

    internal GroundSurface PavingAt(int index) { EnsureArrays(); return (GroundSurface)_paving[index]; }

    internal int ConditionAt(int index) { EnsureArrays(); return _condition[index]; }

    internal ReadOnlySpan<byte> Surfaces { get { EnsureArrays(); return _surface; } }

    /// <summary>Uma viagem que chegou (de origem a destino, em células do mapa).</summary>
    internal void RecordTrip(CellCoord from, CellCoord to)
    {
        int a = IndexOf(from), b = IndexOf(to);
        if (a < 0 || b < 0 || a == b) return;
        long key = ((long)a << 32) | (uint)b;
        _trips.Add(key, 1);
    }

    /// <summary>AD-179: <paramref name="count"/> viagens do mesmo par (o mês típico da história da vila).</summary>
    internal void RecordTrips(CellCoord from, CellCoord to, int count)
    {
        int a = IndexOf(from), b = IndexOf(to);
        if (a < 0 || b < 0 || a == b || count <= 0) return;
        long key = ((long)a << 32) | (uint)b;
        _trips.Add(key, count);
    }

    internal int PendingTripPairs => _trips.Count;

    /// <summary>As viagens do mês, em ordem de chave, e esvazia a conta.</summary>
    internal List<(int From, int To, int Count)> DrainTrips()
    {
        var list = new List<(int, int, int)>(_trips.Count);
        foreach (var (key, count) in _trips.Sorted())
            list.Add(((int)(key >> 32), (int)(key & 0xFFFFFFFF), count));
        _trips.Clear();
        return list;
    }

    /// <summary>Começa o mês: zera as passagens do mês anterior.</summary>
    internal void ClearPasses() { EnsureArrays(); Array.Clear(_passes); }

    internal void AddPasses(int index, int count)
    {
        EnsureArrays();
        _passes[index] += count;
        _wear[index] += count;
    }

    internal void SetWear(int index, int wear) { EnsureArrays(); _wear[index] = wear; }

    internal void SetSurface(int index, GroundSurface surface) { EnsureArrays(); _surface[index] = (byte)surface; }

    /// <summary>#771: muda a cada célula que ganha ou perde calçamento (a árvore não nasce na rua calçada). Derivado, fora do snapshot e do hash.</summary>
    internal long PavedStamp { get; private set; }

    internal void SetPaving(int index, GroundSurface paving, int condition)
    {
        EnsureArrays();
        if (((GroundSurface)_paving[index] == GroundSurface.None) != (paving == GroundSurface.None)) PavedStamp++;
        _paving[index] = (byte)paving;
        _condition[index] = (short)Math.Clamp(condition, 0, 1000);
    }

    /// <summary>Célula sob obra em andamento (não entra em outra obra).</summary>
    internal bool UnderWork(int index)
    {
        foreach (var work in Works)
            if (work.Cells.Contains(index)) return true;
        return false;
    }
}
