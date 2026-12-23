using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.History;

/// <summary>O que é o ser de um fato que não é de gente (#898).</summary>
public enum BeingKind { Animal, Plant }

/// <summary>Um bicho ou uma planta num fato. Numeram à parte das pessoas: por isso nunca entram em <see cref="Fact.Participants"/>.</summary>
public sealed record FactBeing(BeingKind Kind, long Id);

/// <summary>Esqueleto imutável Tier A de um fato histórico — quem, o quê,
/// onde, quando, significância. Nunca mutado após a escrita; entra no hash via
/// <c>WorldState.Facts</c>.</summary>
public sealed record Fact(
    FactId Id,
    long Tick,
    WorldEventKind Kind,
    List<NpcId> Participants,
    CityId? Location,
    double Significance,
    string Payload,
    // #898: os bichos e as plantas do fato; nulo quando ele é de gente (omitido do snapshot e do hash)
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<FactBeing>? Beings = null);
