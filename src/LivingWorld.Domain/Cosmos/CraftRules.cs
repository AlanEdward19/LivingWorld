using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Cosmos;

/// <summary>#1179: a nave de quem foge e o que pode dar errado no caminho, como dado (<c>Cosmos.Events.Exodus.Craft</c>). Ausente = a viagem
/// perfeita de antes. Onde o campo tem mínimo e máximo, o pior é o da nave feita às pressas por quem mal sabe e o melhor, o da nave bem feita
/// (<see cref="QualityOf"/>). Fontes em <c>docs/domain/cosmos-voyages.md</c>.</summary>
public sealed record CraftRules
{
    /// <summary>Velocidade de escape do motor (fração da luz): quanto menor, mais combustível a mesma viagem pede (equação relativística do foguete).</summary>
    public double ExhaustVelocityC { get; init; } = 1;

    /// <summary>O tanque na partida, em vezes o que a viagem pede; e o suporte de vida, em vezes os anos a bordo previstos.</summary>
    public Span FuelMargin { get; init; } = new(1.1, 2);
    public Span SupportMargin { get; init; } = new(1.1, 2);

    /// <summary>Dias entre o aviso e a partida em que se faz a melhor nave possível.</summary>
    public double BuildDays { get; init; } = 1000;

    /// <summary>Radiação cósmica sem blindagem (Sv por ano a bordo), a fração que o casco barra e a saúde (0 a 1) que cada Sv tira.</summary>
    public double RadiationSvPerYear { get; init; } = 0.66;
    public Span Shielding { get; init; } = new(0.8, 0.98);
    public double HealthPerSv { get; init; } = 0.1;

    /// <summary>Tamanho do trecho (anos-luz) em que cada perigo é sorteado.</summary>
    public double StretchLy { get; init; } = 10;

    /// <summary>Quem fica à deriva: a chance por ano de alguém o achar e reabastecer, e por quantos anos ainda há quem procure.</summary>
    public double FoundPerYear { get; init; } = 0.02;
    public double DriftYears { get; init; } = 20;

    public IReadOnlyList<CraftHazard> Hazards { get; init; } = [];

    /// <summary>#1181: o que se vê daqui de quem vem chegando. Nulo = nada: só quem administra sabe.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GlowRules? Glow { get; init; }

    /// <summary>A nave (0 a 1) é tão boa quanto o nível de quem a fez, entre os que viajam, e o tempo que teve antes de partir.</summary>
    public double QualityOf(LifeRules life, int stage, double days)
    {
        int first = life.InterstellarStage, last = Math.Max(first, life.Stages.Count - 1);
        return (stage - first + 1.0) / (last - first + 1) * Math.Min(1, days / BuildDays);
    }
}

/// <summary>#1179: um perigo do caminho. A frequência soma o que vem por distância (poeira, rocha) e por tempo a bordo (defeito); com
/// <see cref="NearStarLy"/> não há sorteio: acontece em cada estrela da galáxia que passe a menos disso da rota, mais forte quanto mais perto.</summary>
public sealed record CraftHazard
{
    public string Id { get; init; } = "";
    public string? Name { get; init; }
    public double PerLy { get; init; }
    public double PerYear { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? NearStarLy { get; init; }

    /// <summary>Quanto da frequência a melhor nave evita (0 a 1).</summary>
    public double ByQuality { get; init; }

    /// <summary>O estrago é o da velocidade máxima da viagem e cai com a energia do choque (γ − 1).</summary>
    public bool BySpeed { get; init; }

    /// <summary>O que tira: casco e saúde em fração do inteiro; combustível e suporte de vida em fração do que resta.</summary>
    public Span Hull { get; init; }
    public Span Fuel { get; init; }
    public Span Support { get; init; }
    public Span Health { get; init; }

    /// <summary>Quanto atrasa, e quanto a descida se afasta de onde mirava.</summary>
    public Span DelayDays { get; init; }
    public Span OffKm { get; init; }
}

/// <summary>#1179: o que quem administra o mundo pode mandar numa viagem em curso.</summary>
public enum VoyageOrderKind { Refuel, Repair, Fault, Divert, Ensure, Prevent }

/// <summary>#1179: uma ordem dada, guardada no livro do céu: a viagem é função do tempo mais estas ordens, e o que veio antes de
/// <paramref name="AtMs"/> não muda.</summary>
/// <param name="EndMs">Quando acaba o mundo de que fugiu: com o id, o endereço da viagem.</param>
/// <param name="Amount">Reabastecer: em vezes o que a viagem inteira pedia; nulo = o que falta, com folga.</param>
/// <param name="Hazard">Avaria: o perigo do dado que acontece agora.</param>
/// <param name="X">Desviar: a célula onde desce; nula = longe do mapa.</param>
public sealed record VoyageOrder(string Voyage, long EndMs, long AtMs, VoyageOrderKind Kind)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? Amount { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Hazard { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? X { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? Y { get; init; }
}
