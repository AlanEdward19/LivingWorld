using System.Text.Json.Serialization;
using LivingWorld.Domain.Geography;

namespace LivingWorld.Domain.Cities.Buildings;

/// <summary>#264: peça comprada (ou entregue por encomenda) numa casa: o objeto do catálogo, o lugar (andar, célula local, giro) e o que se pagou. <c>Gone</c>: vendida ou
/// descartada (o índice na mobília fica, para as luzes e os usos não trocarem de dono).</summary>
public sealed record EditedPiece(string Id, int Variation, int Floor, int X, int Y, int Facing, long Paid = 0, bool Gone = false);

/// <summary>#264: uma peça (índice na mobília, a do catálogo do tipo de prédio ou uma comprada) que mudou de lugar.</summary>
public sealed record PieceMove(int Piece, int Floor, int X, int Y, int Facing);

/// <summary>#264: o estado de uma aresta interior depois da obra: <c>wall</c> (parede levantada), <c>open</c> (parede derrubada) ou <c>door</c> (porta); a última vence.</summary>
public sealed record EdgeEdit(int Floor, int AX, int AY, int BX, int BY, string State)
{
    [JsonIgnore] public WallEdge Edge => WallEdge.Between(new CellCoord(AX, AY), new CellCoord(BX, BY));
}

/// <summary>#264: pintura (id de <c>Home.paints</c>) num piso (célula) ou numa parede (aresta).</summary>
public sealed record PaintMark(string Kind, int Floor, int X, int Y, int BX, int BY, string Paint);

/// <summary>#1365: a janela numa parede de fora que o morador abriu (<c>Open</c>) ou fechou; sem marca, vale a janela de sempre da fachada (<see cref="HomeEditor.DefaultWindow"/>).</summary>
public sealed record WindowEdit(int Floor, int AX, int AY, int BX, int BY, bool Open)
{
    [JsonIgnore] public WallEdge Edge => WallEdge.Between(new CellCoord(AX, AY), new CellCoord(BX, BY));
}

/// <summary>#1365: o cômodo que tem a célula é deste tipo (<c>Rooms.kinds</c> do cenário); a última marca do cômodo vence.</summary>
public sealed record RoomMark(int Floor, int X, int Y, string Kind);

/// <summary>#1365: as partes da obra que uma mudança pôs ou tirou, para desfazer só o que ela fez.</summary>
public sealed record WorkParts(IReadOnlyList<EdgeEdit>? Edges = null, IReadOnlyList<CellCoord>? Cells = null, IReadOnlyList<PaintMark>? Paints = null,
    IReadOnlyList<WindowEdit>? Windows = null, IReadOnlyList<RoomMark>? Kinds = null);

/// <summary>#1365: uma mudança que ainda dá para desfazer. A obra guarda o que pôs (<c>Came</c>), o que tirou (<c>Gone</c>) e, só se mudaram, o telhado e os andares de antes e de depois; o móvel guarda o
/// comando que o devolve (<c>Verb</c>). <c>Paid</c> volta para quem pagou (<c>By</c>); negativo, é o que a venda deu e a pessoa devolve.</summary>
public sealed record WorkUndo(long AtMs, long By, long Paid, string Note,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Verb = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorkParts? Came = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorkParts? Gone = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RoofChange? Roof = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] StoreyChange? Storeys = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Did = null);

/// <summary>#1365: o telhado antes e depois da obra (nulo = o original).</summary>
public sealed record RoofChange(string? From, string? To);

/// <summary>#1365: os andares levantados antes e depois da obra, e a escada de antes.</summary>
public sealed record StoreyChange(int From, int To, CellCoord? Stair);

/// <summary>#265: um móvel pago e ainda não posicionado, com o lugar físico em que está (<c>Where</c>): <c>shop</c> (reservado no estoque da loja em nome da casa; com <c>ReadyAtMs</c> no
/// futuro a loja ainda o fabrica), <c>hands</c> (nas mãos de <c>Carrier</c>, com <c>Helper</c> se dois levam), <c>car</c> (no porta-malas do veículo da casa), <c>courier</c> (a caminho nas mãos do
/// entregador <c>Courier</c>, de <c>DepartMs</c> a <c>DueMs</c>) ou <c>depot</c> (o depósito da casa, pronto para posicionar). <c>Seq</c> numera por casa (só cresce). <c>Buyer</c> (#278): o morador que fez o pedido pelo plano do dia (nulo = compra do jogador); só os pedidos marcados são entregues e postos no lugar pelo morador, e o presente vale na entrega.
/// #422: <c>Fetcher</c>, o morador a caminho da loja (a pé ou de carro) para buscar o pedido do plano; <c>SinceMs</c>, desde quando o pedido do plano espera quem o busque (o prazo da espera antes da entrega). <c>HelperZero</c>: quem ajuda a levar é a pessoa de id 0
/// (em <c>Helper</c>, 0 é ninguém). <c>ShutMs</c> (#1418): quando quem foi buscar achou a rua fechada e não pôde pagar a entrega; por esse dia a casa não tenta de novo. Quem é quem se lê em <c>CarrierId</c>, <c>HelperId</c> e <c>CourierId</c>, nulos sem ninguém.</summary>
public sealed record Parcel(int Seq, string Id, int Variation, long Paid, string Where, long ReadyAtMs = 0, long Carrier = 0, long Helper = 0, long Courier = 0, long DepartMs = 0, long DueMs = 0, long Fee = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? Buyer = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? Fetcher = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] long SinceMs = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? HelperZero = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? ShutMs = null)
{
    /// <summary>Quem leva a peça nas mãos.</summary>
    [JsonIgnore] public long? CarrierId => Where == "hands" ? Carrier : null;

    /// <summary>Quem ajuda a levar.</summary>
    [JsonIgnore] public long? HelperId => Where != "hands" ? null : Helper != 0 ? Helper : HelperZero == true ? 0 : null;

    /// <summary>Quem entrega ou entregou (a entrega tem hora de chegada).</summary>
    [JsonIgnore] public long? CourierId => DueMs > 0 ? Courier : null;

    /// <summary>A peça está nas mãos desta pessoa, de quem leva ou de quem ajuda.</summary>
    public bool CarriedBy(long npc) => CarrierId == npc || HelperId == npc;
}

/// <summary>#745: uma peça que o fogo levou e a casa ainda não repôs, com o que valia.</summary>
public sealed record BurntPiece(string Id, long Value);

/// <summary>#265: o veículo da casa fora do lugar de partida (dirigido): a célula do mundo onde está parado e, em <c>AcrossY</c>, se o comprimento está no eixo Y (nulo no save antigo: paralelo à fachada da casa). Nulo = no lugar de partida, em frente à porta.
/// #1369: <c>By</c>, quem o leva erguido nas mãos: enquanto dura, o carro está onde está essa pessoa.</summary>
public sealed record CarSpot(int X, int Y, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? AcrossY = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? By = null);

/// <summary>#1433: quem dirige freia e espera <c>Ms</c> no ponto <c>At</c> da rota, para outro carro passar.</summary>
public sealed record CarWait(int At, long Ms);

/// <summary>#296: o carro da casa na rua numa ida do dia a dia. <c>Route</c>: da vaga de casa até onde ele para ou, com <c>Off</c>, até onde deixa o mapa; anda uma célula a cada <c>CellMs</c>, de <c>OutMs</c> em
/// diante na ida e chegando à vaga em <c>HomeMs</c> na volta (a posição é conta do relógio). <c>RestX</c>, <c>RestY</c>: onde o corpo de quem dirige fica enquanto está fora, como em toda ida fora do mapa.
/// <c>Foot</c>: o que quem dirige anda a pé antes de <c>OutMs</c> e, ao contrário, depois de <c>HomeMs</c> (da porta de casa, ou do posto no chamado, até o carro na vaga), uma célula a cada <c>FootCellMs</c>; nulo: sem caminho a pé até ele.
/// <c>Lost</c>: quem dirigia não volta com o carro (preso, sequestrado, morto ou fora do mundo no meio da ida): o corpo já não é da ida, e o carro está parado no fim de <c>Route</c>, cortada onde a pessoa foi pega
/// (com <c>Off</c>, fora do mapa), até alguém da casa ir buscá-lo, de <c>HomeMs</c> em diante. <c>Fetch</c>: é essa busca: <c>Driver</c> anda pela rota até o carro, desde <c>OutMs</c>, e volta nele até <c>HomeMs</c>.</summary>
public sealed record CarTrip(long Driver, long OutMs, long HomeMs, long CellMs, int RestX, int RestY, IReadOnlyList<CellCoord> Route, bool Off,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<CellCoord>? Foot = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long FootCellMs = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Lost = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Fetch = false)
{
    /// <summary>#1432: os pontos exatos de <c>Route</c>, um para cada célula dela, em meias células (o meio da célula 3 é 7): o carro passa também na divisa de duas. Nulo no save antigo: o meio de cada célula.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<CellCoord>? Line { get; init; }

    /// <summary>#1433: onde ele espera na ida e na volta, em ordem de ponto; nulo: não espera.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<CarWait>? Waits { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<CarWait>? WaitsBack { get; init; }

    /// <summary>Quanto depois de <c>OutMs</c> ele chega ao ponto <paramref name="i"/> ou, em <paramref name="back"/>, quanto antes de <c>HomeMs</c> ele o deixa.</summary>
    public long ArriveMs(int i, bool back) => i * CellMs + Waited(back ? WaitsBack : Waits, i - 1);

    /// <summary>... e o deixa, ou nele chega em <paramref name="back"/>.</summary>
    public long LeaveMs(int i, bool back) => i * CellMs + Waited(back ? WaitsBack : Waits, i);

    /// <summary>Quanto dura a ida ou a volta, com as esperas.</summary>
    public long LegMs(bool back) => ArriveMs(Route.Count - 1, back);

    /// <summary>Quantos pontos ele já andou, com fração, <paramref name="ms"/> depois de sair ou, em <paramref name="back"/>, antes de chegar em casa.</summary>
    public double Along(long ms, bool back)
    {
        long passed = Math.Max(0, ms);
        foreach (var wait in (back ? WaitsBack : Waits) ?? [])
        {
            if (passed <= wait.At * CellMs) break;
            passed = Math.Max(wait.At * CellMs, passed - wait.Ms);
        }

        return Math.Min(Route.Count - 1, passed / (double)CellMs);
    }

    private static long Waited(IReadOnlyList<CarWait>? waits, int last)
    {
        long ms = 0;
        for (int i = 0; waits is not null && i < waits.Count && waits[i].At <= last; i++) ms += waits[i].Ms;
        return ms;
    }

    /// <summary>O ponto <paramref name="i"/> da rota, em células.</summary>
    public (double X, double Y) PointAt(int i) => Line is { } line ? (line[i].X / 2.0, line[i].Y / 2.0) : (Route[i].X + 0.5, Route[i].Y + 0.5);

    /// <summary>Para onde o carro aponta no fim da rota (um passo por eixo); zero se ela é de uma célula só.</summary>
    [JsonIgnore] public (int X, int Y) EndHeading => Route.Count < 2 ? (0, 0) : (PointAt(Route.Count - 2), PointAt(Route.Count - 1)) is var (a, b) ? (Math.Sign(b.X - a.X), Math.Sign(b.Y - a.Y)) : (0, 0);
}

/// <summary>#264: o que o morador mudou na casa (nulo no prédio = nada mudou, fora do snapshot e do hash). Móveis comprados (índice depois dos do catálogo, só cresce), movidos
/// e vendidos; paredes levantadas ou derrubadas, portas, células de piso novas e pinturas; encomendas a caminho. A planta base e os cômodos do planejador continuam funções puras
/// do prédio; isto é o que se aplica por cima (<see cref="HomeEditor"/>).</summary>
public sealed class HomeEdit
{
    public List<EditedPiece> Added { get; set; } = [];
    public List<PieceMove> Moved { get; set; } = [];
    public List<int> Removed { get; set; } = [];
    public List<EdgeEdit> Edges { get; set; } = [];
    public List<CellCoord> Cells { get; set; } = [];
    public List<PaintMark> Paints { get; set; } = [];
    public List<Parcel> Parcels { get; set; } = [];

    /// <summary>Próximo número de móvel pago (só cresce).</summary>
    public int NextParcel { get; set; }

    /// <summary>Onde o carro da casa está, se alguém o dirigiu.</summary>
    public CarSpot? Car { get; set; }

    /// <summary>#296: a ida em curso com o carro da casa (<see cref="CarTrip"/>); nula com ele parado.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public CarTrip? Trip { get; set; }

    /// <summary>#745: o que o fogo levou da casa e falta repor, na ordem em que queimou; nulo sem nada (fora do snapshot e do hash).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<BurntPiece>? Burnt { get; set; }

    /// <summary>A casa pôs no lugar uma peça <paramref name="id"/>: se era falta do fogo, deixou de ser.</summary>
    public void Restore(string id)
    {
        if (Burnt?.FindIndex(b => b.Id == id) is not (>= 0 and var at)) return;
        Burnt.RemoveAt(at);
        if (Burnt.Count == 0) Burnt = null;
    }

    /// <summary>#1365: janelas abertas ou fechadas pelo morador; nulo = as de sempre.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<WindowEdit>? Windows { get; set; }

    /// <summary>#1365: o tipo que o morador deu a cada cômodo; nulo = o do planejador.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<RoomMark>? Kinds { get; set; }

    /// <summary>#1365: o telhado escolhido (id de <c>Home.build.roofs</c>); nulo = o de sempre da casa.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Roof { get; set; }

    /// <summary>#1365: andares levantados por cima dos de origem.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Storeys { get; set; }

    /// <summary>#1365: onde fica a escada da casa que nasceu térrea e ganhou andar.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public CellCoord? Stair { get; set; }

    /// <summary>#1365: quanto já se pagou de obra (o que se desfez não conta).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long WorkPaid { get; set; }

    /// <summary>#1365: as últimas mudanças feitas por quem joga, da mais antiga à mais nova.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<WorkUndo>? Undo { get; set; }

    /// <summary>Cópia para experimentar uma mudança sem tocar na casa (sem o histórico de desfazer).</summary>
    public HomeEdit Copy() => new()
    {
        Added = [.. Added],
        Moved = [.. Moved],
        Removed = [.. Removed],
        Edges = [.. Edges],
        Cells = [.. Cells],
        Paints = [.. Paints],
        Parcels = [.. Parcels],
        NextParcel = NextParcel,
        Car = Car,
        Trip = Trip,
        Windows = Windows is null ? null : [.. Windows],
        Kinds = Kinds is null ? null : [.. Kinds],
        Roof = Roof,
        Storeys = Storeys,
        Stair = Stair,
        WorkPaid = WorkPaid,
        Burnt = Burnt is null ? null : [.. Burnt],
    };

    /// <summary>Contador de execução (fora do snapshot): invalida os caches derivados da planta e dos cômodos.</summary>
    [JsonIgnore] public int Version { get; private set; }

    public void Touch() => Version++;

    [JsonIgnore]
    public bool IsEmpty => Added.Count == 0 && Moved.Count == 0 && Removed.Count == 0 && Edges.Count == 0 && Cells.Count == 0 && Paints.Count == 0 && Parcels.Count == 0 && Car is null && Trip is null && Burnt is null
        && Windows is not { Count: > 0 } && Kinds is not { Count: > 0 } && Roof is null && Storeys == 0 && Undo is not { Count: > 0 };
}
