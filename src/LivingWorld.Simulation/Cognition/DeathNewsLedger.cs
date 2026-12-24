using System.Text.Json.Serialization;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;

namespace LivingWorld.Simulation.Cognition;

/// <summary>As mortes de que alguém próximo ainda não sabe (#144). Estado canônico, omitido quando ninguém espera notícia.</summary>
public sealed class DeathNewsLedger
{
    public List<UnheardDeath> Entries { get; set; } = [];

    public UnheardDeath? Of(long dead)
    {
        foreach (var entry in Entries) if (entry.Dead == dead) return entry;
        return null;
    }
}

/// <summary>Uma morte: onde foi, se o corpo já foi achado, quem ainda espera em casa ou na vila e quem já sabe (e conta).</summary>
public sealed class UnheardDeath
{
    public long Dead { get; set; }
    public long Tick { get; set; }
    public CellCoord Place { get; set; }

    /// <summary>A casa da pessoa ao morrer (-1 = nenhuma): é a ela que a notícia vai primeiro.</summary>
    public long Home { get; set; } = -1;

    /// <summary>#1158: o fato da morte, quando foi o próprio poder que a matou: a causa chega com a notícia. Nulo = outra morte.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Fact { get; set; }

    public bool Found { get; set; }
    public List<DeathMourner> Waiting { get; set; } = [];
    public List<long> Knowers { get; set; } = [];
}

/// <summary>Quem vai sofrer quando souber: o luto que lhe cabe e o que mais a morte lhe traz (o parente assassinado, por quem).</summary>
public sealed class DeathMourner
{
    public long Id { get; set; }
    public LifeEventKind Kind { get; set; }
    public double Scale { get; set; }

    /// <summary>Morava com a pessoa: é a casa, a primeira a saber.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SameHome { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Killer { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Grudge { get; set; }
}
