using System.Text.Json.Serialization;
using LivingWorld.Domain.Invention;

namespace LivingWorld.Simulation.Invention;

/// <summary>Um pedido de socorro a caminho ou já ouvido (#187): da casa que precisa a uma pessoa, por qual peça (0 = a pé), quantas casas o
/// repetiram, quando saiu e quando chega (ms do mundo). <see cref="EventId"/>: o evento da chegada, causa do que quem ouviu fizer (-1 = a caminho).</summary>
public readonly record struct HelpMessage(long HouseholdId, long SenderId, long ReceiverId, int DesignId, int Relays, long SentMs, long ArriveMs,
    long SentEventId, long EventId = -1)
{
    public bool Heard => EventId >= 0;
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

    /// <summary>Recados, na ordem em que saíram.</summary>
    public List<HelpMessage> Messages { get; init; } = [];

    [JsonIgnore] internal long Version { get; private set; }
    internal void Touch() => Version++;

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
        if (i < 0) { Designs.Insert(~i, design); Touch(); }
    }

    internal bool Shares(long a, long b) => Codes.Contains(new SharedCode(Math.Min(a, b), Math.Max(a, b)));

    internal void Agree(long a, long b)
    {
        if (a == b || Shares(a, b)) return;
        Codes.Add(new SharedCode(Math.Min(a, b), Math.Max(a, b)));
        Touch();
    }
}
