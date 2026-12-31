using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Economy.Labor.Daily;

public enum DayJobKind { Harvest = 0, Service = 1 }

/// <summary>Um trato por dia (#172): quem trabalha, para quem (a fazenda na ceifa, a casa no serviço), até quando, e o que já rendeu.</summary>
public sealed class DayJob
{
    public long Npc { get; init; }
    public DayJobKind Kind { get; init; }
    /// <summary>A oficina (ceifa) ou a casa (serviço) que paga.</summary>
    public long Payer { get; init; }
    public long UntilTick { get; set; }
    public long Hours { get; set; }
    public long Paid { get; set; }
}

/// <summary>Um adulto sem trabalho: desde quando, e a última vez que isso pesou no ânimo.</summary>
public sealed class IdleSpell
{
    public long Npc { get; init; }
    public long Since { get; init; }
    public long LastFelt { get; set; }
}

/// <summary>O livro do trabalho por dia (#172). Vazio = fora do snapshot e do hash.</summary>
public sealed class DayLabourLedger
{
    public List<DayJob> Jobs { get; init; } = [];
    public List<IdleSpell> Idle { get; init; } = [];

    [JsonIgnore] public bool IsEmpty => Jobs.Count == 0 && Idle.Count == 0;
    [JsonIgnore] internal Dictionary<long, DayJob>? ByNpc { get; set; }

    internal DayJob? JobOf(long npc)
    {
        if (Jobs.Count == 0) return null;
        if (ByNpc is null)
        {
            ByNpc = [];
            foreach (var job in Jobs) ByNpc.TryAdd(job.Npc, job);
        }
        return ByNpc.GetValueOrDefault(npc);
    }

    internal void Add(DayJob job) { Jobs.Add(job); ByNpc = null; }
    internal void Remove(DayJob job) { Jobs.Remove(job); ByNpc = null; }
}
