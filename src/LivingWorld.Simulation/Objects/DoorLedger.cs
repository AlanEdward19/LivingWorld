namespace LivingWorld.Simulation.Objects;

/// <summary>#325: uma porta fora do estado de partida do dado: o prédio, o andar e a aresta (as duas células locais, <c>A</c> antes de <c>B</c> como na planta), o estado (<see cref="Doors.Open"/>, <see cref="Doors.Closed"/>,
/// <see cref="Doors.Locked"/>), quem a deixou assim (<c>By</c>, id do NPC; 0 sem ninguém) e por quê (<c>Why</c>: privacy, sleep, mate, cold, night, empty, air, pass). <c>Knocks</c>: quem já bateu nela desde que fechou (bate uma vez, não a cada passada).</summary>
public sealed class DoorMark
{
    public long Building { get; set; }
    public int Floor { get; set; }
    public int Ax { get; set; }
    public int Ay { get; set; }
    public int Bx { get; set; }
    public int By { get; set; }
    public int State { get; set; }
    public long Who { get; set; }
    public string Why { get; set; } = "";
    public long SinceMs { get; set; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<long>? Knocks { get; set; }

    public bool Is(long building, int floor, int ax, int ay, int bx, int by) => Building == building && Floor == floor && Ax == ax && Ay == ay && Bx == bx && By == by;
}

/// <summary>#325: as portas do mundo fora do estado de partida do dado (esparso: a porta no estado de partida não ocupa nada), ordenadas por (prédio, andar, aresta). Nulo no mundo enquanto nenhuma porta mudou:
/// omitido do snapshot e do hash. O estado é do motor (quem fecha, abre e tranca é o corpo, de jogador ou de NPC, pelo que faz: o banho, o deitar, a saída); o cliente só desenha o que o motor diz.</summary>
public sealed class DoorLedger
{
    public List<DoorMark> Marks { get; set; } = [];

    public DoorMark? Find(long building, int floor, int ax, int ay, int bx, int by)
    {
        foreach (var mark in Marks)
            if (mark.Is(building, floor, ax, ay, bx, by)) return mark;
        return null;
    }

    public bool AnyIn(long building)
    {
        foreach (var mark in Marks)
            if (mark.Building == building) return true;
        return false;
    }

    /// <summary>Grava o estado (ou tira a marca quando ele volta ao de partida); devolve se mudou.</summary>
    public bool Set(DoorMark mark, int start)
    {
        int i = Marks.FindIndex(m => m.Is(mark.Building, mark.Floor, mark.Ax, mark.Ay, mark.Bx, mark.By));
        if (mark.State == start)
        {
            if (i < 0) return false;
            Marks.RemoveAt(i);
            return true;
        }

        if (i >= 0)
        {
            var old = Marks[i];
            bool changed = old.State != mark.State || old.Who != mark.Who || old.Why != mark.Why;
            if (old.State != mark.State) { old.Knocks = null; old.SinceMs = mark.SinceMs; }
            old.State = mark.State;
            old.Who = mark.Who;
            old.Why = mark.Why;
            return changed;
        }

        int at = Marks.BinarySearch(mark, Order.Instance);
        Marks.Insert(at < 0 ? ~at : at, mark);
        return true;
    }

    private sealed class Order : IComparer<DoorMark>
    {
        public static readonly Order Instance = new();

        public int Compare(DoorMark? a, DoorMark? b)
        {
            int c = a!.Building.CompareTo(b!.Building);
            if (c == 0) c = a.Floor.CompareTo(b.Floor);
            if (c == 0) c = a.Ax.CompareTo(b.Ax);
            if (c == 0) c = a.Ay.CompareTo(b.Ay);
            if (c == 0) c = a.Bx.CompareTo(b.Bx);
            if (c == 0) c = a.By.CompareTo(b.By);
            return c;
        }
    }
}
