using System.Text.Json.Serialization;
using LivingWorld.Domain.Extraordinary;

namespace LivingWorld.Simulation.Extraordinary.Afterlife;

/// <summary>Livro do além (#217, ADR-0079): os mortos que ainda podem voltar (com o que cada herdeiro levou), as assombrações e as
/// vidas passadas que uma criança ainda pode reconhecer. Só existe no mundo em que um poder declara um desses efeitos; nulo e fora do
/// save e do hash em todos os outros.</summary>
public sealed class AfterlifeLedger
{
    public List<FallenEntry> Fallen { get; set; } = [];
    public List<HauntingEntry> Hauntings { get; set; } = [];
    public List<PastLifeEntry> PastLives { get; set; } = [];

    [JsonIgnore] public bool IsEmpty => Fallen.Count == 0 && Hauntings.Count == 0 && PastLives.Count == 0;

    public FallenEntry? FallenOf(long npc) => Fallen.Find(f => f.Npc == npc);
    public HauntingEntry? HauntingOf(long ghost) => Hauntings.Find(h => h.Ghost == ghost);
    public PastLifeEntry? PastLifeOf(long child) => PastLives.Find(p => p.Child == child);
}

/// <summary>Um morto que ainda pode voltar, e o que saiu dele na partilha.</summary>
public sealed class FallenEntry
{
    public long Npc { get; set; }
    public long Tick { get; set; }
    public List<EstateShare> Shares { get; set; } = [];
    public List<EstateShop> Shops { get; set; } = [];

    /// <summary>Quem tentou trazê-lo e não conseguiu só torna a querer a partir desta hora (0 = ninguém tentou).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long RetryTick { get; set; }
}

public sealed record EstateShare(long Heir, long Amount);
public sealed record EstateShop(long Workplace, long Heir);

/// <summary>Um fantasma preso a um lugar: o prédio (ou, sem ele, a célula), de quanto em quanto tempo aparece e com que força.</summary>
public sealed class HauntingEntry
{
    public long Ghost { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? Building { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public int EveryHours { get; set; }
    public int Strength { get; set; }

    /// <summary>A hora da última aparição: enquanto ela dura, quem está ali o percebe (#783). 0 = ainda não apareceu.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long AppearedAtTick { get; set; }

    /// <summary>A hora em que parte sozinho; nulo = só se alguém o fizer partir.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? DepartsAtTick { get; set; }

    /// <summary>Quem tentou fazê-lo partir e não conseguiu só torna a querer a partir desta hora (0 = ninguém tentou).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long RetryTick { get; set; }

    /// <summary>O evento da próxima aparição. O de outra assombração do mesmo morto (voltou e morreu de novo) não vale para esta.</summary>
    public long NextEvent { get; set; }

    /// <summary>Quem já o percebeu, por id.</summary>
    public List<long> Witnesses { get; set; } = [];

    /// <summary>O pavor de cada casa que mora ali, por id da casa.</summary>
    public List<HouseholdDread> Dread { get; set; } = [];
}

public sealed class HouseholdDread
{
    public long Household { get; set; }
    public double Value { get; set; }
}

/// <summary>O que uma criança traz da vida passada e ainda não reconheceu.</summary>
public sealed class PastLifeEntry
{
    public long Child { get; set; }
    public long Donor { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public bool PlaceKnown { get; set; }
    public PastLifeKept Kept { get; set; } = PastLifeKept.Nothing;
}
