using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Population;

/// <summary>#1450: a conversa em curso de um corpo, gravada nos dois: com quem (<c>With</c>), desde quando e de onde (<c>X</c>, <c>Y</c>, milésimos de célula: diz
/// quem dos dois saiu do lugar). <c>ApartMs</c>: desde quando estão longe um do outro. <c>EndedMs</c>: acabou nesse instante, e <c>Words</c> diz como.</summary>
public sealed record TalkState(long With, long SinceMs, long X, long Y)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? ApartMs { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? EndedMs { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Words { get; init; }

    /// <summary>#1462: os dois não tinham se falado nesta hora antes da conversa, e nenhuma fala gentil rendeu apreço nela ainda.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Fresh { get; init; }
}
