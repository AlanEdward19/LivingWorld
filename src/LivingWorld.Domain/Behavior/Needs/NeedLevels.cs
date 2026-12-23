using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Behavior.Needs;

/// <summary>#147: os níveis das necessidades de dentro de uma pessoa, na ordem do catálogo do mundo. Em milésimos de ponto (0..100.000), conta
/// inteira. Um objeto por pessoa, reescrito no lugar: o acerto não aloca.</summary>
public sealed class NeedLevels
{
    public const int Full = 100_000;

    [JsonConstructor]
    public NeedLevels(int[] level, int[] stateRate, long settledMs, long reviewedDay, int low = 0)
    {
        Level = level;
        StateRate = stateRate;
        SettledMs = settledMs;
        ReviewedDay = reviewedDay;
        Low = low;
    }

    public int[] Level { get; }

    /// <summary>Milésimos por hora que o estado da pessoa (medo, despensa, ofício...) soma, da última revisão do dia.</summary>
    public int[] StateRate { get; }

    /// <summary>Instante (ms) do último acerto.</summary>
    public long SettledMs { get; set; }

    /// <summary>Dia da última revisão dos estados.</summary>
    public long ReviewedDay { get; set; }

    /// <summary>Um bit por necessidade abaixo da linha: zero = nada pesa, e quem decide nem lê o resto.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Low { get; set; }
}
