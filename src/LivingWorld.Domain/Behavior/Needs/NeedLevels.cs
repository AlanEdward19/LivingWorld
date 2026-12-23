using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Behavior.Needs;

/// <summary>#147: os níveis das necessidades de dentro de uma pessoa, na ordem do catálogo do mundo. Em milésimos de ponto (0..100.000), conta
/// inteira. Um objeto por pessoa, reescrito no lugar: o acerto não aloca.</summary>
public sealed class NeedLevels
{
    public const int Full = 100_000;

    [JsonConstructor]
    public NeedLevels(int[] values, long settledMs, long reviewedDay, int low = 0)
    {
        Values = values;
        SettledMs = settledMs;
        ReviewedDay = reviewedDay;
        Low = low;
    }

    /// <summary>Os níveis e, depois deles, o que o estado da pessoa (medo, despensa, ofício...) soma por hora desde a última revisão: juntos, o acerto lê um lugar só da memória.</summary>
    public int[] Values { get; }

    [JsonIgnore]
    public int Count => Values.Length / 2;

    public Span<int> Levels() => Values.AsSpan(0, Values.Length / 2);

    public Span<int> StateRates() => Values.AsSpan(Values.Length / 2);

    /// <summary>Instante (ms) do último acerto.</summary>
    public long SettledMs { get; set; }

    /// <summary>Marca de quem ainda não foi revisto (ou viveu algo e precisa ser de novo).</summary>
    public const long Unreviewed = long.MinValue;

    /// <summary>Dia da última revisão dos estados.</summary>
    public long ReviewedDay { get; set; }

    /// <summary>Um bit por necessidade abaixo da linha: zero = nada pesa, e quem decide nem lê o resto.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Low { get; set; }
}
