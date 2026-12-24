using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Health;

/// <summary>Soltar uma doença no mundo (#166): qual (uma que o mundo já conhece, por <see cref="DiseaseId"/>, ou um
/// <see cref="Profile"/> novo), em quem (uma pessoa, uma cidade ou uma região; nada = a primeira cidade) e quantos casos. O mesmo
/// objeto vale no console, no "e se" e no bloco do cenário, que marca o dia em <see cref="Day"/>.</summary>
public sealed record DiseaseIntroduction
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? DiseaseId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public DiseaseProfile? Profile { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? NpcId { get; init; }

    /// <summary>Nome da cidade.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? City { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public DiseaseRegion? Region { get; init; }
    public int Cases { get; init; } = 1;

    /// <summary>Dia do mundo em que o cenário a solta (0 = o primeiro); o console solta na hora.</summary>
    public int Day { get; init; }

    /// <summary>Nulo = coerente; senão o campo e o motivo (o que depende do mundo é conferido ao soltar).</summary>
    public string? Validate()
    {
        if (DiseaseId is null == Profile is null) return "Profile: informe o perfil novo ou DiseaseId, um dos dois";
        if ((NpcId is null ? 0 : 1) + (City is null ? 0 : 1) + (Region is null ? 0 : 1) > 1) return "NpcId: informe só um alvo entre NpcId, City e Region";
        if (Cases is < 1 or > 1000) return "Cases: fora de [1,1000]";
        if (NpcId is not null && Cases != 1) return "Cases: uma pessoa é um caso";
        if (Day < 0) return "Day: não pode ser negativo";
        return Region is { Radius: < 0 } ? "Region.Radius: não pode ser negativo" : null;
    }
}

/// <summary>Um pedaço do mapa: quem está a até <paramref name="Radius"/> células de (X, Y).</summary>
public sealed record DiseaseRegion(int X, int Y, int Radius);
