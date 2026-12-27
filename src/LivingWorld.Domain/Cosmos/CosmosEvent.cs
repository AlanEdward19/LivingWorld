using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Cosmos;

public enum CosmosEventKind { SolarEclipse, LunarEclipse, Comet, MeteorShower, Impact, SolarStorm, Supernova, WorldEnd, Arrival, Fall }

/// <summary>#688: um acontecimento do céu. <see cref="BodyId"/> é o corpo onde se vê ou cai; <see cref="Lat"/> e <see cref="Lon"/>, o ponto dele
/// (eclipse solar: onde a sombra é mais funda; lunar: onde a lua está a pino), nulos quando vale para o corpo todo.</summary>
/// <param name="Magnitude">Eclipse: fração do diâmetro coberta. Cometa e supernova: magnitude aparente no auge (menor = mais brilhante). Chuva:
/// meteoros por hora. Impacto: Mt de TNT. Tempestade: nT. Fim de mundo: população. Chegada: anos-luz andados. Pedra que cai no mapa: 0.</param>
public sealed record CosmosEvent(
    string Id, CosmosEventKind Kind, string BodyId, long StartMs, long EndMs, double? Lat, double? Lon, double Magnitude, CosmosEventData Data);

/// <summary>O que só alguns tipos têm; o que não vale fica fora do JSON.</summary>
public sealed record CosmosEventData
{
    public long PeakMs { get; init; }

    /// <summary>Quando já dava para saber: dali em diante quem olha o céu vê chegando.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? WarningMs { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Name { get; init; }

    /// <summary>Eclipse: total, annular, partial, penumbral. Impacto: airburst, surface. Fim de mundo: a causa.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Type { get; init; }

    /// <summary>O corpo ou o sistema de onde vem: a lua do eclipse, o cometa da chuva, o mundo de onde partiram.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? SourceId { get; init; }

    /// <summary>Radiante da chuva: vetor unitário na eclíptica do sistema, do planeta para onde os meteoros parecem vir.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double[]? Radiant { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? DiameterM { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? VelocityKmS { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? CraterKm { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? CoolingC { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? AuroraLatDeg { get; init; }

    /// <summary>Do que cai (impacto, chegada, pedra): de onde vem, em graus a partir do norte no sentido do relógio, e a altura do rastro sobre o horizonte.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? EntryAzimuthDeg { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? EntryAltitudeDeg { get; init; }

    /// <summary>Do que cai no mapa: a célula final, sabida antes da queda, e depois dela o que ficou no chão.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int[]? Cell { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? LeavingId { get; init; }

    /// <summary>Posição na galáxia (anos-luz) e distância de casa, do que acontece fora do sistema.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double[]? Pos { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? DistanceLy { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Civilization? Civilization { get; init; }

    /// <summary>Chegada: quando partiram e quanto tempo passou a bordo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? DepartMs { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? ShipYears { get; init; }
}
