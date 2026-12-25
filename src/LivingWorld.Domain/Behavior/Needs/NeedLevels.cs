using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Behavior.Needs;

/// <summary>#147: os níveis das necessidades de dentro de uma pessoa, na ordem do catálogo do mundo. Em milésimos de ponto (0..100.000), conta
/// inteira. Um objeto por pessoa, reescrito no lugar: o acerto não aloca.</summary>
public sealed class NeedLevels
{
    public const int Full = 100_000;

    [JsonConstructor]
    public NeedLevels(int[] values, long settledMs, long reviewedDay, long moodMs, int low = 0)
    {
        if (values.Length > Cells) throw new ArgumentOutOfRangeException(nameof(values), values.Length, $"no máximo {NeedCatalog.MaxInner} necessidades de dentro");
        _length = values.Length;
        values.CopyTo(All());
        SettledMs = settledMs;
        ReviewedDay = reviewedDay;
        MoodMs = moodMs;
        Low = low;
    }

    private const int Cells = 2 * NeedCatalog.MaxInner;

    /// <summary>Os níveis e, depois deles, o que o estado da pessoa (medo, despensa, ofício...) soma por hora desde a última revisão. Dentro do próprio
    /// objeto: o acerto lê um lugar só da memória.</summary>
    [InlineArray(Cells)]
    private struct Row
    {
        private int _first;
    }

    private Row _all;
    private readonly int _length;

    private Span<int> All() => MemoryMarshal.CreateSpan(ref Unsafe.As<Row, int>(ref _all), _length);

    /// <summary>Uma cópia de tudo, como é gravado; quem mexe usa <see cref="Levels"/> e <see cref="StateRates"/>.</summary>
    public int[] Values => All().ToArray();

    [JsonIgnore]
    public int Count => _length / 2;

    public Span<int> Levels() => All()[..(_length / 2)];

    public Span<int> StateRates() => All()[(_length / 2)..];

    /// <summary>Instante (ms) do último acerto.</summary>
    public long SettledMs { get; set; }

    /// <summary>Marca de quem ainda não foi revisto (ou viveu algo e precisa ser de novo).</summary>
    public const long Unreviewed = long.MinValue;

    /// <summary>Dia da última revisão dos estados.</summary>
    public long ReviewedDay { get; set; }

    /// <summary>Até que instante (ms) a falta já pesou no humor: só os dias depois dele ainda contam, por mais vezes que ela seja revista.</summary>
    public long MoodMs { get; set; }

    /// <summary>Os dias inteiros de falta que ainda não pesaram, quando já somam <paramref name="every"/> (antes disso, zero), dando-os por pesados.</summary>
    public long TakeMoodDays(long nowMs, long dayMs, int every)
    {
        long days = (nowMs - MoodMs) / dayMs;
        if (days < every) return 0;
        MoodMs += days * dayMs;
        return days;
    }

    /// <summary>Um bit por necessidade abaixo da linha: zero = nada pesa, e quem decide nem lê o resto.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Low { get; set; }
}
