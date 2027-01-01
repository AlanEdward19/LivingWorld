using System.Text.Json.Serialization;
using LivingWorld.Domain.Cosmos;

namespace LivingWorld.Simulation.Cosmos;

/// <summary>#688: a poeira de um impacto no ar do planeta: quando subiu e quanto esfria no auge (centésimos de °C). O frio de um dia é conta
/// pura (<see cref="LivingWorld.Domain.Cosmos.ImpactPhysics.DustCooling"/>).</summary>
public sealed class DustVeil
{
    public string Id { get; set; } = "";
    public long StartMs { get; set; }
    public int PeakCenti { get; set; }
}

/// <summary>#739: o ozônio que uma supernova perto levou: quando a luz chegou e a fração perdida no começo (décimos de milésimo).</summary>
public sealed class OzoneLoss
{
    public string Id { get; set; } = "";
    public long StartMs { get; set; }
    public int Peak { get; set; }
}

/// <summary>#688: uma data marcada no céu, ainda por vir: o instante e o que <see cref="CosmosSystem"/> aplica nele.</summary>
public sealed record SkyDate(long AtMs, string Payload);

/// <summary>#697: em que pé está uma queda: a caminho, no chão à espera de quem ache, nos braços de quem achou, acabada.</summary>
public enum SkyFallStage { Coming, Waiting, Carried, Done }

/// <summary>#697: algo que cai no mapa, uma pedra ou alguém, com o lugar já certo antes de chegar. Fica no livro depois: é onde está o que caiu.</summary>
/// <param name="Id">O da viagem, ou o da pedra.</param>
/// <param name="Artifact">O objeto do dado que cai; nulo = vem alguém.</param>
public sealed record SkyFall(string Id, CosmosEventKind Kind, long AtMs, int X, int Y, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Artifact = null)
{
    public SkyFallStage Stage { get; init; }

    /// <summary>O registro da queda: causa do achado.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? Event { get; init; }

    /// <summary>O que ficou no chão (casco ou pedra): o id em <c>Invention.Leavings</c>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? Leaving { get; init; }

    /// <summary>Quem veio dentro.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? Npc { get; init; }

    /// <summary>Quem decidiu ir até lá, ou leva nos braços quem achou; e desde quando.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? Seeker { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long SeekMs { get; init; }

    /// <summary>A casa para onde quem achou leva a criança, quem vai criá-la e o laço.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? House { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? Caregiver { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Bond { get; init; }
}

/// <summary>#697: um mundo distante que já entrou no registro como acabado, e o registro: causa de todos os que fugiram dele.</summary>
public sealed record EndedWorld(string Id, long Event);

/// <summary>#688: o que o céu deixou no mundo. Só existe com o bloco <c>Cosmos</c>: omitido do snapshot e do hash sem ele.</summary>
public sealed class SkyLedger
{
    /// <summary>Até que instante os eventos do céu já foram agendados.</summary>
    public long ScannedToMs { get; set; }

    /// <summary>O que vem por aí, em ordem. Fica aqui e só vai para o agendador do mundo no dia: agendar gasta um id da sequência que outros
    /// sorteios usam, e um eclipse do ano que vem não pode mudar a vida de hoje.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<SkyDate>? Agenda { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<DustVeil>? Dust { get; set; }

    /// <summary>#739: a radiação que ainda passa.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<OzoneLoss>? Ozone { get; set; }

    /// <summary>#697: quem veio de outro mundo, e os filhos.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<Stranger>? Strangers { get; set; }

    /// <summary>#697: o que caiu no mapa, e o que está para cair com lugar já certo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<SkyFall>? Falls { get; set; }

    /// <summary>#697: os fins de mundo já registrados, uma vez cada.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<EndedWorld>? Ended { get; set; }

    /// <summary>#1179: as ordens dadas às viagens, na ordem em que foram dadas: com o dado e a semente, refazem o que houve com cada uma.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<VoyageOrder>? Orders { get; set; }

    /// <summary>Tempestade solar derrubou a rede: sem luz até este instante (0 = nunca faltou).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long BlackoutUntilMs { get; set; }
}
