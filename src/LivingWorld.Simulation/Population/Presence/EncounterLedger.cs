using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Population.Presence;

public enum EncounterKind : byte
{
    /// <summary>#202: levar água a uma casa (ou a quem está de cama fora dela).</summary>
    WaterAid = 1,

    /// <summary>#1022: visitar quem está preso.</summary>
    PrisonVisit = 2,
}

/// <summary>Em que pé está a ida: marcada, a caminho de pegar o que vai levar, ou levando.</summary>
public enum EncounterStage : byte
{
    Waiting = 0,
    Fetching = 1,
    Carrying = 2,
}

/// <summary>Um encontro que falta acontecer (#68): quem vai (<see cref="Actor"/>), a quem (<see cref="House"/>, ou a pessoa
/// <see cref="Person"/> onde ela estiver; -1 = a casa), o que leva e até quando vale. Nada muda de mãos enquanto está aqui.</summary>
public sealed class Encounter
{
    public long Id { get; set; }
    public EncounterKind Kind { get; set; }
    public long Actor { get; set; }
    public long House { get; set; }
    public long Person { get; set; } = -1;
    public long Units { get; set; }
    public bool Urgent { get; set; }
    public EncounterStage Stage { get; set; }
    public long CreatedTick { get; set; }

    /// <summary>Até quando vale: a que espera, os dias da regra; a já começada, as horas do caminho mais a paciência.</summary>
    public long DueTick { get; set; }

    /// <summary>Quem já foi chamado para isto e não veio, do primeiro ao último; nulo = ninguém.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<long>? Passed { get; set; }

    /// <summary>Não tenta de novo antes disto (chegou e não havia ninguém).</summary>
    public long NotBeforeTick { get; set; }

    /// <summary>Onde pega o que vai levar (a fonte), na ida até lá.</summary>
    public int SourceX { get; set; }
    public int SourceY { get; set; }
}

/// <summary>Os encontros pendentes do mundo (#68), em ordem de id, com índice por quem vai e por quem espera (não canônico, refeito ao
/// carregar): nenhuma decisão varre a lista. Nulo no mundo sem a regra ou onde nunca se marcou nada.</summary>
public sealed class EncounterLedger
{
    public List<Encounter> Items { get; init; } = [];
    public long NextId { get; set; } = 1;

    [JsonIgnore] public bool IsEmpty => Items.Count == 0 && NextId == 1;

    private Dictionary<long, List<Encounter>>? _byActor, _byHouse;

    private static readonly List<Encounter> None = [];

    /// <summary>O que falta a esta pessoa fazer, do mais antigo ao mais novo.</summary>
    internal IReadOnlyList<Encounter> Of(long actor) => (_byActor ??= Index(e => e.Actor)).GetValueOrDefault(actor, None);

    /// <summary>O que esta casa espera.</summary>
    internal IReadOnlyList<Encounter> For(long house) => (_byHouse ??= Index(e => e.House)).GetValueOrDefault(house, None);

    internal Encounter Add(Encounter item)
    {
        item.Id = NextId++;
        Items.Add(item);
        Put(_byActor, item.Actor, item);
        Put(_byHouse, item.House, item);
        return item;
    }

    internal void Remove(Encounter item)
    {
        Items.Remove(item);
        Take(_byActor, item.Actor, item);
        Take(_byHouse, item.House, item);
    }

    private Dictionary<long, List<Encounter>> Index(Func<Encounter, long> key)
    {
        var index = new Dictionary<long, List<Encounter>>();
        foreach (var item in Items) Put(index, key(item), item);
        return index;
    }

    private static void Put(Dictionary<long, List<Encounter>>? index, long key, Encounter item)
    {
        if (index is null) return;
        if (!index.TryGetValue(key, out var list)) index[key] = list = [];
        list.Add(item);
    }

    private static void Take(Dictionary<long, List<Encounter>>? index, long key, Encounter item)
    {
        if (index is null || !index.TryGetValue(key, out var list)) return;
        list.Remove(item);
        if (list.Count == 0) index.Remove(key);
    }
}
