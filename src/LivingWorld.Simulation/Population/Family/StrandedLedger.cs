using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Population.Family;

/// <summary>As pequenas que estão sós fora de casa (#201), na ordem em que ficaram.</summary>
public sealed class StrandedLedger
{
    public List<StrandedChild> Children { get; set; } = [];
}

/// <summary>Uma pequena que ainda não anda e ficou sem quem a levava: desde quando, quem era, quem vai até ela ou já a tem nos braços e para que
/// casa a leva. O lugar é o dela (<c>CurrentLocation</c>).</summary>
public sealed class StrandedChild
{
    public long Child { get; set; }

    /// <summary>Quem a levava.</summary>
    public long Carrier { get; set; }
    public long SinceTick { get; set; }

    /// <summary>A morte de quem a levava (nulo = separaram-se), o registro de que ficou só e o de que foi achada (nulo = ainda não).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Cause { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Event { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? FoundEvent { get; set; }

    /// <summary>Quem decidiu ir buscá-la, e desde quando; com <see cref="Carried"/>, quem a tem nos braços.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Seeker { get; set; }
    public long SeekTick { get; set; }
    public bool Carried { get; set; }

    /// <summary>A casa para onde quem a achou a leva, e quem ali a acolhe (nulo = a família dela, ou só o teto de quem a achou).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? House { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Caregiver { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Bond { get; set; }

    /// <summary>Não a leva antes disto: pergunta de quem ela é, ou espera alguém chegar em casa.</summary>
    public long NotBeforeTick { get; set; }

    /// <summary>A espera é por não haver quem a recebesse (e não por não saber de quem ela é): quem passa a ser conduzido tenta de novo quando quiser.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool NobodyIn { get; set; }

    /// <summary>Não ficou só: está na casa de quem a acolheu, à espera de que a levem de volta para a dela. Não conta como criança que ficou sozinha.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Hosted { get; set; }
}
