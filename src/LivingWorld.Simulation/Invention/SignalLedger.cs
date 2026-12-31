using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Invention;

/// <summary>Um pedido de socorro a caminho ou já ouvido (#187): da casa que precisa a uma pessoa, por qual peça (0 = a pé), quantas casas o
/// repetiram, quando saiu e quando chega (ms do mundo). <see cref="EventId"/>: o evento da chegada, causa do que quem ouviu fizer (-1 = a caminho ou com
/// quem o guarda; -2 = não havia ninguém em casa). <see cref="KeeperId"/>: quem estava em casa e dá o recado ao ausente na volta (-1 = ninguém).</summary>
public readonly record struct HelpMessage(long HouseholdId, long SenderId, long ReceiverId, int DesignId, int Relays, long SentMs, long ArriveMs,
    long SentEventId, long EventId = HelpMessage.Pending, long KeeperId = -1)
{
    public const long Pending = -1, Unheard = -2;
    [JsonIgnore] public bool Heard => EventId >= 0;
    [JsonIgnore] public bool Lost => EventId == Unheard;
}

/// <summary>Duas casas que combinaram o que o toque quer dizer (#187), a de menor id primeiro.</summary>
public readonly record struct SharedCode(long HouseA, long HouseB);

/// <summary>O estado canônico da informação à distância (#187): quem se frustra esperando, os designs que alguém ouviu longe, os códigos
/// combinados e os recados dos últimos dias. Nasce na primeira vez que alguém precisa mandar um recado.</summary>
public sealed class SignalLedger
{
    /// <summary>Quem esperou por resposta (ordenado por pessoa). <c>NeedMl</c> aqui é a distância (m) até quem não ouviu.</summary>
    public List<InventionMind> Minds { get; init; } = [];

    /// <summary>Designs que a sonda do som mostrou se ouvirem além da voz (ordenados).</summary>
    public List<int> Designs { get; init; } = [];

    public List<SharedCode> Codes { get; init; } = [];

    /// <summary>Recados dos últimos dias, um por casa que pede e pessoa (ordenados por casa e pessoa: o que é de uma casa se acha sem varrer o resto).</summary>
    public List<HelpMessage> Messages { get; init; } = [];

    [JsonIgnore] internal long Version { get; private set; }
    internal void Touch() => Version++;

    private Dictionary<long, List<long>>? _links;
    private Dictionary<long, (int DesignId, long RangeM)>? _best;
    private long _bestOf = -1;
    private (long NpcId, long Day, long Minutes) _waited;

    /// <summary>O primeiro recado da casa, ou onde ele entraria.</summary>
    internal int FirstOf(long house) => Lower(house, long.MinValue);

    /// <summary>O recado da casa para a pessoa; negativo (complemento de onde entraria) se não há.</summary>
    internal int IndexOf(long house, long receiver)
    {
        int i = Lower(house, receiver);
        return i < Messages.Count && Messages[i].HouseholdId == house && Messages[i].ReceiverId == receiver ? i : ~i;
    }

    private int Lower(long house, long receiver)
    {
        int lo = 0, hi = Messages.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            var m = Messages[mid];
            if (m.HouseholdId < house || (m.HouseholdId == house && m.ReceiverId < receiver)) lo = mid + 1; else hi = mid;
        }
        return lo;
    }

    /// <summary>As casas que combinaram o toque com <paramref name="house"/>, na ordem em que combinaram.</summary>
    internal IReadOnlyList<long> LinksOf(long house)
    {
        if (_links is null)
        {
            _links = [];
            foreach (var c in Codes) { Link(c.HouseA, c.HouseB); Link(c.HouseB, c.HouseA); }
        }
        return _links.TryGetValue(house, out var links) ? links : [];
    }

    private void Link(long from, long to)
    {
        if (!_links!.TryGetValue(from, out var list)) _links[from] = list = [];
        list.Add(to);
    }

    /// <summary>Esquece o que se combinou com casa que acabou.</summary>
    internal void ForgetCodes(Predicate<long> gone)
    {
        if (Codes.RemoveAll(c => gone(c.HouseA) || gone(c.HouseB)) == 0) return;
        _links = null;
        Touch();
    }

    /// <summary>A peça que se ouve mais longe em cada casa, refeita quando as peças do mundo mudam (<paramref name="version"/>).</summary>
    internal (int DesignId, long RangeM) BestOf(long house, long version, Func<Dictionary<long, (int, long)>> build)
    {
        if (_best is null || _bestOf != version) (_best, _bestOf) = (build(), version);
        return _best.GetValueOrDefault(house);
    }

    /// <summary>Quanto da espera ainda não contou: a pessoa espera uma vez por dia, a maior das demoras, por mais parentes que chame.</summary>
    internal long NewWait(long npc, long day, long minutes)
    {
        long counted = _waited.NpcId == npc && _waited.Day == day ? _waited.Minutes : 0;
        if (minutes <= counted) return 0;
        _waited = (npc, day, minutes);
        return minutes - counted;
    }

    internal int MindIndex(long npc)
    {
        int lo = 0, hi = Minds.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            if (Minds[mid].NpcId == npc) return mid;
            if (Minds[mid].NpcId < npc) lo = mid + 1; else hi = mid - 1;
        }
        return ~lo;
    }

    internal void Put(InventionMind mind)
    {
        int i = MindIndex(mind.NpcId);
        if (i >= 0) Minds[i] = mind; else Minds.Insert(~i, mind);
        Touch();
    }

    internal void Mark(int design)
    {
        int i = Designs.BinarySearch(design);
        if (i < 0) { Designs.Insert(~i, design); _best = null; Touch(); }
    }

    internal bool Shares(long a, long b) => LinksOf(a).Contains(b);

    internal void Agree(long a, long b)
    {
        if (a == b || Shares(a, b)) return;
        Codes.Add(new SharedCode(Math.Min(a, b), Math.Max(a, b)));
        _links = null;
        Touch();
    }
}
