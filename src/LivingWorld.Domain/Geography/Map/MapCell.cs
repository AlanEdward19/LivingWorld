namespace LivingWorld.Domain.Geography.Map;

/// <summary>Célula do grid: terreno, bioma, altitude, água e recursos disponíveis.
/// Value object imutável — sem referência a UI. <see cref="Temperature"/> é base gerada de
/// bioma/altitude, recomputável — o snapshot JSON omite o campo e reidrata via
/// <see cref="WithDerivedTemperature"/> (não é identidade canônica independente; overlays
/// causais vivem em <c>EnvironmentTemperatureAdjustment</c>).</summary>
public sealed record MapCell(
    CellCoord Coord,
    TerrainType Terrain,
    BiomeType Biome,
    int Altitude,
    bool HasWater,
    IReadOnlyList<ResourceType> Resources,
    float Temperature = 0)
{
    /// <summary>Constrói com temperatura base derivada de bioma/altitude.</summary>
    public static MapCell WithDerivedTemperature(
        CellCoord coord,
        TerrainType terrain,
        BiomeType biome,
        int altitude,
        bool hasWater,
        IReadOnlyList<ResourceType> resources) =>
        new(coord, terrain, biome, altitude, hasWater, resources, DeriveBase(biome, altitude));

    /// <summary>Base determinístico a partir de bioma/altitude — sem RNG extra.</summary>
    public static float DeriveBase(BiomeType biome, int altitude) =>
        10f + biome.Id * 2f - altitude;
}

/// <summary>Região: agrupa células e é a unidade de consulta.</summary>
public sealed record Region(RegionId Id, IReadOnlyList<CellCoord> Cells);

/// <summary>Âncora de assentamento: referência a uma célula do grid — crescer, migrar
/// e fundar ficam fora desta classe. <see cref="Id"/>/<see cref="Orientation"/>/<see cref="Streets"/>
/// são autoria opcional do World Creator: sem eles, o assentamento ainda funciona
/// como âncora simples (id vazio, sem rotação, sem rua declarada).</summary>
public sealed record SettlementAnchor(
    string Name, CellCoord Cell, string Id = "", int Orientation = 0, IReadOnlyList<CellCoord>? Streets = null)
{
    public IReadOnlyList<CellCoord> Streets { get; init; } = Streets ?? [];

    /// <summary>#1369: o chão das ruas só deste assentamento (a cidade grande asfaltada ao lado da vila de cascalho); nulo = o do mundo.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Cities.PavementSeed? Pavement { get; init; }

    /// <summary>#1369: as ruas deste assentamento que são de terra (<c>"Surface": "Dirt"</c>): a estradinha até a fazenda, sem calçamento nem calçada. Nulo = nenhuma.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<CellCoord>? Dirt { get; init; }

    /// <summary>#214: as ruas deste assentamento que são avenida (<c>"Kind": "Avenue"</c>): a calçada delas tem <see cref="RoadKind.Walk"/> células. Nulo = nenhuma.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<CellCoord>? Avenues { get; init; }

    /// <summary>#1505: os calçadões (<c>"Surface": "Stone"</c>): a praça, o cais e a galeria a céu aberto, de pedra e sem pista de carro. Nulo = nenhum.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<CellCoord>? Walks { get; init; }

    /// <summary>#1369: a quantas células do ponto de fundação chega a rua desenhada; 0 sem rua desenhada.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int StreetReach { get; } = (Streets ?? []).Select(c => Math.Max(Math.Abs(c.X - Cell.X), Math.Abs(c.Y - Cell.Y))).DefaultIfEmpty(0).Max();
}
