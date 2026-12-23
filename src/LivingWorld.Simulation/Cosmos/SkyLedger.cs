using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Cosmos;

/// <summary>#688: a poeira de um impacto no ar do planeta: quando subiu e quanto esfria no auge (centésimos de °C). O frio de um dia é conta
/// pura (<see cref="LivingWorld.Domain.Cosmos.ImpactPhysics.DustCooling"/>).</summary>
public sealed class DustVeil
{
    public string Id { get; set; } = "";
    public long StartMs { get; set; }
    public int PeakCenti { get; set; }
}

/// <summary>#688: o que o céu deixou no mundo. Só existe com o bloco <c>Cosmos</c>: omitido do snapshot e do hash sem ele.</summary>
public sealed class SkyLedger
{
    /// <summary>Até que instante os eventos do céu já foram agendados.</summary>
    public long ScannedToMs { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<DustVeil>? Dust { get; set; }

    /// <summary>Tempestade solar derrubou a rede: sem luz até este instante (0 = nunca faltou).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long BlackoutUntilMs { get; set; }
}
