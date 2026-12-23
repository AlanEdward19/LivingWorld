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

/// <summary>#688: uma data marcada no céu, ainda por vir: o instante e o que <see cref="CosmosSystem"/> aplica nele.</summary>
public sealed record SkyDate(long AtMs, string Payload);

/// <summary>#688: o que o céu deixou no mundo. Só existe com o bloco <c>Cosmos</c>: omitido do snapshot e do hash sem ele.</summary>
public sealed class SkyLedger
{
    /// <summary>Até que instante os eventos do céu já foram agendados.</summary>
    public long ScannedToMs { get; set; }

    /// <summary>O que vem por aí, em ordem. Fica aqui e só vai para o agendador do mundo no dia: agendar gasta um id da sequência que outros
    /// sorteios usam, e um eclipse do ano que vem não pode mudar a vida de hoje.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<SkyDate>? Agenda { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<DustVeil>? Dust { get; set; }

    /// <summary>#697: quem veio de outro mundo, e os filhos.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<Stranger>? Strangers { get; set; }

    /// <summary>Tempestade solar derrubou a rede: sem luz até este instante (0 = nunca faltou).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long BlackoutUntilMs { get; set; }
}
