using System.Text.Json.Serialization;
using LivingWorld.Domain.Tectonics;

namespace LivingWorld.Domain.Geography.Relief;

/// <summary>#308 (ADR-0072): o relevo contínuo do mapa local como dado do cenário (bloco opcional <c>Relief</c>). Ausente = o mapa de
/// sempre, byte a byte. Medidas em metros na escala da célula (<see cref="WorldScale.CellMeters"/>). A forma é a de um cinturão dobrado:
/// serras paralelas com vales entre elas, o assentamento no fundo do vale; a erosão pela água entalha as encostas e dá o rio.</summary>
public sealed record ReliefRules
{
    /// <summary>Do fundo do vale à crista da serra, em metros (com tectônica, escalado pela aspereza do lugar).</summary>
    public double ReliefM { get; init; } = 60;

    /// <summary>Distância entre duas cristas, em metros.</summary>
    public double RangeSpacingM { get; init; } = 320;

    /// <summary>Rumo das serras em graus (0 = leste); nulo = pela semente.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? RangeAngleDeg { get; init; }

    /// <summary>Colinas soltas: a parte da altura que não é da serra (0 a 1).</summary>
    public double HillShare { get; init; } = 0.12;

    /// <summary>Parte das cristas cortada em planalto (0 = nenhuma, 1 = todas).</summary>
    public double PlateauShare { get; init; } = 0.35;

    /// <summary>Caimento do fundo do vale ao longo da serra (m por m): é por onde o rio desce.</summary>
    public double ValleyGradient { get; init; } = 0.012;

    /// <summary>Passadas de erosão pela água (cada uma refaz a drenagem) e a força de cada uma.</summary>
    public int ErosionSteps { get; init; } = 10;
    public double ErosionStrength { get; init; } = 1.0;

    /// <summary>Encosta mais íngreme que o material solto segura (m por m; 0,9 ≈ 42°).</summary>
    public double TalusSlope { get; init; } = 0.9;

    /// <summary>Raio do terraço plano em volta de cada assentamento, em metros: gente funda a vila no chão plano do vale.</summary>
    public double SettlementRadiusM { get; init; } = 45;

    /// <summary>Bacia do rio que entra no mapa pelo alto do vale, em hectares (0 = só os riachos que nascem no mapa).</summary>
    public double RiverCatchmentHa { get; init; } = 150;

    /// <summary>Bacia a partir da qual a água corre o ano todo na superfície (riacho), em hectares.</summary>
    public double StreamCatchmentHa { get; init; } = 1.2;

    /// <summary>Declive máximo em que se constrói e se abre rua (m por m; 0,2 ≈ 11°).</summary>
    public double MaxBuildSlope { get; init; } = 0.2;

    /// <summary>Altitude do fundo do vale sem tectônica no cenário, em metros (com tectônica, a do lugar).</summary>
    public double BaseElevationM { get; init; } = 200;

    /// <summary>Metros por degrau de <c>MapCell.Altitude</c>: 1 °C a 6,5 °C/km.</summary>
    public double AltitudeStepM { get; init; } = 154;

    /// <summary>Umidade do lugar (0 deserto, 1 encharcado) e temperatura média no fundo do vale: o clima que veste o chão.</summary>
    public double Humidity { get; init; } = 0.5;
    public double MeanTemperatureC { get; init; } = 12;

    /// <summary>O que cobre o chão, em ordem: a célula fica com a primeira linha que a aceita; a última deve aceitar tudo.</summary>
    public IReadOnlyList<CoverRule> Covers { get; init; } = [];

    /// <summary>O subsolo; nulo = só o relevo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SubsoilRules? Subsoil { get; init; }

    /// <summary>#1427: o mar no pé do vale; nulo = nenhum.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SeaRules? Sea { get; init; }

    /// <summary>Limites físicos; fora deles o cenário falha apontando o campo (relativo a <c>Relief.</c>).</summary>
    public static string? Validate(ReliefRules r, GeographyCatalog catalog)
    {
        foreach (var (name, v, lo, hi) in new[]
                 {
                     ("ReliefM", r.ReliefM, 0.0, 3000.0), ("RangeSpacingM", r.RangeSpacingM, 20, 100_000), ("HillShare", r.HillShare, 0, 1),
                     ("PlateauShare", r.PlateauShare, 0, 1), ("ValleyGradient", r.ValleyGradient, 0, 0.5), ("ErosionStrength", r.ErosionStrength, 0, 20),
                     ("TalusSlope", r.TalusSlope, 0.1, 5), ("SettlementRadiusM", r.SettlementRadiusM, 0, 5000),
                     ("RiverCatchmentHa", r.RiverCatchmentHa, 0, 1_000_000), ("StreamCatchmentHa", r.StreamCatchmentHa, 0.01, 100_000),
                     ("MaxBuildSlope", r.MaxBuildSlope, 0.02, 2), ("BaseElevationM", r.BaseElevationM, 0, 6000), ("AltitudeStepM", r.AltitudeStepM, 1, 10_000),
                     ("Humidity", r.Humidity, 0, 1), ("MeanTemperatureC", r.MeanTemperatureC, -60, 60),
                 })
            if (!(v >= lo && v <= hi)) return $"{name}: fora de [{lo}, {hi}]";
        if (r.RangeAngleDeg is { } angle && !double.IsFinite(angle)) return "RangeAngleDeg: número inválido";
        if (r.ErosionSteps is < 0 or > 60) return "ErosionSteps: fora de [0, 60]";
        if (r.Covers is not { Count: > 0 }) return "Covers: precisa de ao menos uma cobertura (a última aceita qualquer célula)";
        for (int i = 0; i < r.Covers.Count; i++)
        {
            var c = r.Covers[i];
            if (!catalog.IsValidTerrain(new TerrainType(c.Terrain))) return $"Covers[{i}].Terrain: id {c.Terrain} fora de TerrainIds";
            if (!catalog.IsValidBiome(new BiomeType(c.Biome))) return $"Covers[{i}].Biome: id {c.Biome} fora de BiomeIds";
            if (c.Trees is { } trees && !(trees >= 0 && trees <= 1)) return $"Covers[{i}].Trees: de 0 a 1";
            if (c.MaxSeaDistanceM is { } reach && (r.Sea is null || !(reach >= 0))) return $"Covers[{i}].MaxSeaDistanceM: precisa do bloco Sea e de um número >= 0";
            foreach (int resource in c.ResourceIds ?? [])
                if (!catalog.IsValidResource(new ResourceType(resource))) return $"Covers[{i}].ResourceIds: id {resource} fora de ResourceIds";
        }
        if (!r.Covers[^1].AcceptsAll) return $"Covers[{r.Covers.Count - 1}]: a última cobertura não pode ter limite (é a que sobra)";
        if (r.Sea is { } sea && SeaRules.Validate(sea) is { } wrong) return $"Sea.{wrong}";
        return r.Subsoil is { } subsoil && SubsoilRules.Validate(subsoil, catalog) is { } error ? $"Subsoil.{error}" : null;
    }
}

/// <summary>#308: uma cobertura do chão (terreno e bioma do catálogo do cenário) e onde ela vale: faixa de declive, de altura sobre o
/// fundo do vale, de umidade, de temperatura média e de profundidade do lençol freático. Limite ausente não restringe.</summary>
public sealed record CoverRule
{
    public int Terrain { get; init; }
    public int Biome { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MinSlope { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MaxSlope { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MinHeightM { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MaxHeightM { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MinMoisture { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MaxMoisture { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MinTemperatureC { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MaxTemperatureC { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MaxWaterTableM { get; init; }

    /// <summary>#1427: só até esta distância do mar (a areia da praia, a restinga); o fundo do mar conta como 0.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MaxSeaDistanceM { get; init; }

    /// <summary>O que se colhe na superfície desta cobertura (lenha na mata, argila no brejo); o minério e a pedra vêm do subsolo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<int>? ResourceIds { get; init; }

    /// <summary>Quanto do arvoredo de sempre esta cobertura sustenta, de 0 (rocha nua, campo de altitude) a 1 (mata). Ausente = 1.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Trees { get; init; }

    [JsonIgnore]
    public bool AcceptsAll => MinSlope is null && MaxSlope is null && MinHeightM is null && MaxHeightM is null && MinMoisture is null
        && MaxMoisture is null && MinTemperatureC is null && MaxTemperatureC is null && MaxWaterTableM is null && MaxSeaDistanceM is null;

    public bool Accepts(double slope, double heightM, double moisture, double temperatureC, double waterTableM, double seaM = double.PositiveInfinity) =>
        !(slope < MinSlope) && !(slope > MaxSlope) && !(heightM < MinHeightM) && !(heightM > MaxHeightM)
        && !(moisture < MinMoisture) && !(moisture > MaxMoisture) && !(temperatureC < MinTemperatureC) && !(temperatureC > MaxTemperatureC)
        && !(waterTableM > MaxWaterTableM) && !(seaM > MaxSeaDistanceM);
}

/// <summary>#308: a rocha que aparece na coluna de uma célula.</summary>
public enum RockKind : byte
{
    None = 0,
    Limestone = 1,
    Sandstone = 2,
    Shale = 3,
    Granite = 4,
    Basalt = 5,
    Gneiss = 6,
    Slate = 7,
}

/// <summary>#308: o processo que junta o minério: <c>Fault</c> (água quente sobe pela falha no pé da serra e enche a fenda), <c>Intrusion</c>
/// (contato do granito com a rocha em volta) ou <c>Seam</c> (camada depositada: segue a dobra das rochas sedimentares, como o carvão).</summary>
public enum OreSetting : byte
{
    Fault = 0,
    Intrusion = 1,
    Seam = 2,
}

/// <summary>#308: um minério do cenário: o recurso, o processo, em que rochas aparece (vazio = qualquer uma), quanto do lugar favorável tem
/// veio, até que profundidade e quantas unidades cada célula do veio guarda (finito: a mina se esgota).</summary>
public sealed record OreRule
{
    public int ResourceId { get; init; }
    public OreSetting Setting { get; init; } = OreSetting.Fault;
    public IReadOnlyList<RockKind> Hosts { get; init; } = [];
    public double Abundance { get; init; } = 0.3;
    public double MaxDepthM { get; init; } = 25;
    public long UnitsPerCell { get; init; } = 120;
}

/// <summary>#308: o subsolo como dado (bloco <c>Relief.Subsoil</c>).</summary>
public sealed record SubsoilRules
{
    /// <summary>A família da rocha do lugar sem tectônica no cenário (com tectônica, a do planeta).</summary>
    public RockType Rock { get; init; } = RockType.Sedimentary;

    /// <summary>Solo mais fundo do vale, em metros; na encosta e na crista ele afina.</summary>
    public double SoilMaxDepthM { get; init; } = 2.5;

    /// <summary>Espessura de cada camada de rocha, em metros.</summary>
    public double LayerThicknessM { get; init; } = 14;

    /// <summary>Largura da zona de falha no pé da serra, em metros.</summary>
    public double FaultWidthM { get; init; } = 14;

    /// <summary>Parte do calcário no nível das grutas que é oca (0 = sem caverna).</summary>
    public double CaveShare { get; init; } = 0.3;

    /// <summary>A fertilidade em que a lavoura rende o que a receita diz (o vale bom); abaixo dela rende menos, acima mais.</summary>
    public double ReferenceFertility { get; init; } = 0.6;

    /// <summary>Quanto a gruta abriga quem não tem casa: 0 = como o chão, 1 = como uma moradia; e até onde se anda por esse abrigo (m).</summary>
    public double CaveShelter { get; init; } = 0.5;
    public double CaveShelterReachM { get; init; } = 200;

    /// <summary>O recurso da pedra de cantaria; nulo = a pedra não vira recurso.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? StoneResourceId { get; init; }

    public IReadOnlyList<OreRule> Ores { get; init; } = [];

    /// <summary>Trabalho para tirar um metro cúbico, relativo ao calcário (1); <c>None</c> é o solo. O que o cenário não diz vale o de
    /// <see cref="PhysicalHardness"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<RockKind, double>? Hardness { get; init; }

    public double HardnessOf(RockKind rock) => Hardness is { } own && own.TryGetValue(rock, out double v) ? v : PhysicalHardness(rock);

    /// <summary>Ordem de grandeza da escavação a picareta: terra solta sai três vezes mais depressa que calcário; granito e basalto, duas
    /// vezes mais devagar.</summary>
    private static double PhysicalHardness(RockKind rock) => rock switch
    {
        RockKind.None => 0.35,
        RockKind.Shale => 0.7,
        RockKind.Slate => 0.9,
        RockKind.Gneiss => 1.7,
        RockKind.Granite or RockKind.Basalt => 2.0,
        _ => 1.0,
    };

    public static string? Validate(SubsoilRules r, GeographyCatalog catalog)
    {
        if (!Enum.IsDefined(r.Rock)) return "Rock: valor desconhecido";
        foreach (var (name, v, lo, hi) in new[]
                 {
                     ("SoilMaxDepthM", r.SoilMaxDepthM, 0.0, 50.0), ("LayerThicknessM", r.LayerThicknessM, 0.5, 5000),
                     ("FaultWidthM", r.FaultWidthM, 1, 5000), ("CaveShare", r.CaveShare, 0, 1),
                     ("ReferenceFertility", r.ReferenceFertility, 0.05, 1), ("CaveShelter", r.CaveShelter, 0, 1), ("CaveShelterReachM", r.CaveShelterReachM, 0, 10_000),
                 })
            if (!(v >= lo && v <= hi)) return $"{name}: fora de [{lo}, {hi}]";
        if (r.StoneResourceId is { } stone && !catalog.IsValidResource(new ResourceType(stone))) return $"StoneResourceId: id {stone} fora de ResourceIds";
        foreach (var (rock, v) in r.Hardness ?? new Dictionary<RockKind, double>())
            if (!Enum.IsDefined(rock) || !(v is >= 0.01 and <= 100)) return $"Hardness[{rock}]: fora de [0.01, 100]";
        if (r.Ores.Count > 32) return "Ores: até 32 minérios";
        for (int i = 0; i < r.Ores.Count; i++)
        {
            var o = r.Ores[i];
            if (!catalog.IsValidResource(new ResourceType(o.ResourceId))) return $"Ores[{i}].ResourceId: id {o.ResourceId} fora de ResourceIds";
            if (!Enum.IsDefined(o.Setting)) return $"Ores[{i}].Setting: valor desconhecido";
            foreach (var host in o.Hosts)
                if (host == RockKind.None || !Enum.IsDefined(host)) return $"Ores[{i}].Hosts: rocha desconhecida";
            if (!(o.Abundance is >= 0 and <= 1)) return $"Ores[{i}].Abundance: fora de [0, 1]";
            if (!(o.MaxDepthM is > 0 and <= 5000)) return $"Ores[{i}].MaxDepthM: fora de (0, 5000]";
            if (o.UnitsPerCell is < 1 or > 1_000_000) return $"Ores[{i}].UnitsPerCell: fora de [1, 1000000]";
        }
        return null;
    }
}
