using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Atmosphere;
using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Domain.Geography.Relief;
using LivingWorld.Domain.Shared;
using LivingWorld.Domain.Tectonics;

namespace LivingWorld.Simulation.Geography;

/// <summary>Carrega o mapa de um cenário: autoral, se o JSON traz "Cells", ou
/// procedural a partir de "Seed", se não traz. Validação na borda — todo erro vira
/// <see cref="Result{T}"/> apontando o campo, nunca exceção nem null.</summary>
public static class MapScenarioLoader
{
    public static Result<WorldMap> Load(string json)
    {
        JsonObject root;
        try
        {
            root = JsonNode.Parse(json)?.AsObject() ?? throw new JsonException("corpo vazio");
        }
        catch (JsonException ex)
        {
            return Result<WorldMap>.Fail($"json: {ex.Message}");
        }

        if (root["Width"] is not JsonValue widthNode || !widthNode.TryGetValue<int>(out var width))
            return Result<WorldMap>.Fail("Width: campo obrigatório ausente ou inválido");
        if (root["Height"] is not JsonValue heightNode || !heightNode.TryGetValue<int>(out var height))
            return Result<WorldMap>.Fail("Height: campo obrigatório ausente ou inválido");
        if (root["Seed"] is not JsonValue seedNode || !seedNode.TryGetValue<ulong>(out var seed))
            return Result<WorldMap>.Fail("Seed: campo obrigatório ausente ou inválido");
        if (root["RegionSize"] is not JsonValue regionSizeNode || !regionSizeNode.TryGetValue<int>(out var regionSize))
            return Result<WorldMap>.Fail("RegionSize: campo obrigatório ausente ou inválido");

        var catalog = new GeographyCatalog(
            ReadIntSet(root, "TerrainIds"), ReadIntSet(root, "BiomeIds"), ReadIntSet(root, "ResourceIds"));

        if (root["CostWeights"] is not JsonObject costNode)
            return Result<WorldMap>.Fail("CostWeights: campo obrigatório ausente");
        if (costNode["Base"] is not JsonValue baseNode || !baseNode.TryGetValue<double>(out var costBase))
            return Result<WorldMap>.Fail("CostWeights.Base: campo obrigatório ausente ou inválido");
        if (costNode["AltitudeWeight"] is not JsonValue altNode || !altNode.TryGetValue<double>(out var altitudeWeight))
            return Result<WorldMap>.Fail("CostWeights.AltitudeWeight: campo obrigatório ausente ou inválido");

        var terrainWeight = new Dictionary<int, double>();
        if (costNode["TerrainWeight"] is JsonObject terrainWeightNode)
            foreach (var (key, value) in terrainWeightNode)
                if (int.TryParse(key, out var id) && value is JsonValue v && v.TryGetValue<double>(out var w))
                    terrainWeight[id] = w;

        var cost = new CostWeights(costBase, altitudeWeight, terrainWeight);

        var settlements = new List<SettlementAnchor>();
        if (root["Settlements"] is JsonArray settlementsNode)
        {
            foreach (var node in settlementsNode)
            {
                if (node is not JsonObject s || s["Name"]?.GetValue<string>() is not { } name
                    || s["X"]?.GetValue<int>() is not { } x || s["Y"]?.GetValue<int>() is not { } y)
                    return Result<WorldMap>.Fail("Settlements: item precisa de Name, X e Y");

                string id = s["Id"]?.GetValue<string>() ?? "";
                int orientation = s["Orientation"]?.GetValue<int>() ?? 0;

                var streets = new List<CellCoord>();
                List<CellCoord>? dirt = null, walks = null, avenues = null; // avenues: #214
                if (s["Streets"] is JsonArray streetsNode)
                {
                    foreach (var streetNode in streetsNode)
                    {
                        int known = streets.Count;
                        string? said = (streetNode as JsonObject)?["Surface"]?.ToString();
                        bool earth = said == "Dirt", walk = said == "Stone";
                        if (said is not null && !earth && !walk) return Result<WorldMap>.Fail($"Settlements[{name}].Streets: Surface é Dirt (rua de terra) ou Stone (calçadão, só de gente a pé); sem ele vale o Pavement do lugar");
                        string? kindSaid = (streetNode as JsonObject)?["Kind"]?.ToString();
                        var kind = kindSaid is null ? null : RoadKind.Of(kindSaid);
                        if (kindSaid is not null && kind is null) return Result<WorldMap>.Fail($"Settlements[{name}].Streets: Kind só aceita Street ou Avenue");
                        if (streetNode is JsonObject { } bent && bent["Path"] is { } line)
                        {
                            if (RoadPath.CellsOf(line, bent["Width"]?.GetValue<int>() ?? kind?.Lanes ?? 1, width, height) is not { } along)
                                return Result<WorldMap>.Fail($"Settlements[{name}].Streets: Path é uma lista de 2 a {RoadPath.MaxPoints} pontos [x, y] dentro do mapa, e Width vai de 1 a {RoadPath.MaxWidth}");
                            streets.AddRange(along);
                            if (earth) (dirt ??= []).AddRange(along);
                            if (walk) (walks ??= []).AddRange(along);
                            if (kind == RoadKind.Avenue) (avenues ??= []).AddRange(along);
                            continue;
                        }
                        if (streetNode is not JsonObject street
                            || street["X"]?.GetValue<int>() is not { } sx || street["Y"]?.GetValue<int>() is not { } sy)
                            return Result<WorldMap>.Fail($"Settlements[{name}].Streets: item precisa de X e Y");
                        int across = street["Width"]?.GetValue<int>() ?? kind?.Lanes ?? 1, down = street["Depth"]?.GetValue<int>() ?? kind?.Lanes ?? 1; // #1369: a avenida inteira num item
                        if (across < 1 || down < 1 || across > width || down > height)
                            return Result<WorldMap>.Fail($"Settlements[{name}].Streets: Width e Depth de 1 ao tamanho do mapa");
                        for (int dy = 0; dy < down; dy++)
                            for (int dx = 0; dx < across; dx++) streets.Add(new CellCoord(sx + dx, sy + dy));
                        if (earth) (dirt ??= []).AddRange(streets.Skip(known));
                        if (walk) (walks ??= []).AddRange(streets.Skip(known));
                        if (kind == RoadKind.Avenue) (avenues ??= []).AddRange(streets.Skip(known));
                    }
                }

                LivingWorld.Domain.Cities.PavementSeed? pavement = null;
                if (s["Pavement"] is { } paved)
                {
                    try { pavement = paved.Deserialize<LivingWorld.Domain.Cities.PavementSeed>(ReliefJson); }
                    catch (JsonException e) { return Result<WorldMap>.Fail($"Settlements[{name}].Pavement: {e.Message}"); }
                }
                settlements.Add(new SettlementAnchor(name, new CellCoord(x, y), id, orientation, streets) { Pavement = pavement, Dirt = dirt, Walks = walks, Avenues = avenues });
            }
        }

        if (root["Cells"] is JsonArray cellsNode)
            return LoadAuthored(cellsNode, width, height, regionSize, seed, catalog, cost, settlements);
        if (root["Cells"] is JsonObject drawn && (drawn.ContainsKey("Legend") || drawn.ContainsKey("Rows"))) // #1369: com letras; sem elas, as manchas abaixo
        {
            var cells = Drawn(drawn, width, height);
            return cells.IsSuccess ? CreateAuthored(cells.Value!, width, height, regionSize, seed, catalog, cost, settlements) : Result<WorldMap>.Fail(cells.Error!);
        }

        if (root["Cells"] is JsonObject ground) // #1367: o chão pintado por manchas
        {
            var painted = PaintedGround.Paint(ground, width, height);
            if (!painted.IsSuccess) return Result<WorldMap>.Fail(painted.Error!);
            return WorldMap.Create(width, height, seed, catalog, cost, painted.Value!, RegionGrid.Partition(width, height, regionSize), settlements);
        }

        var site = TectonicSiteOf(root, seed);
        if (!site.IsSuccess) return Result<WorldMap>.Fail(site.Error!);
        if (root["Relief"] is { } reliefNode) return LoadRelief(reliefNode, width, height, regionSize, seed, catalog, cost, settlements, site.Value);
        return MapGenerator.Generate(seed, width, height, regionSize, catalog, cost, settlements, site.Value?.Relief);
    }

    /// <summary>#308: campo desconhecido no bloco é erro (o nome trocado não vira um padrão calado).</summary>
    private static readonly JsonSerializerOptions ReliefJson = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>#308 (ADR-0072): com o bloco <c>Relief</c>, o mapa procedural tem relevo contínuo e subsolo; com tectônica no cenário,
    /// herda dela a altitude, a aspereza e a rocha do lugar.</summary>
    private static Result<WorldMap> LoadRelief(
        JsonNode node, int width, int height, int regionSize, ulong seed, GeographyCatalog catalog, CostWeights cost,
        IReadOnlyList<SettlementAnchor> settlements, TectonicSite? site)
    {
        ReliefRules? rules;
        try { rules = node.Deserialize<ReliefRules>(ReliefJson); }
        catch (JsonException e) { return Result<WorldMap>.Fail($"Relief{e.Path?.TrimStart('$')}: {e.Message}"); }
        if (rules is null) return Result<WorldMap>.Fail("Relief: bloco inválido");
        if (ReliefRules.Validate(rules, catalog) is { } error) return Result<WorldMap>.Fail($"Relief.{error}");
        var place = site is null ? GeologySite.Of(rules) : GeologySite.Of(site);
        return MapGenerator.GenerateRelief(seed, width, height, regionSize, catalog, cost, settlements, rules, place);
    }

    private static readonly JsonSerializerOptions PlanetJson = new() { PropertyNameCaseInsensitive = true };

    /// <summary>#310 (ADR-0064): com <c>Climate.Weather.Planet.Tectonics</c> no cenário, o mapa procedural fica num lugar do
    /// planeta (latitude do tempo, longitude da tectônica; terra mais próxima se cair no mar) e herda dele a altitude da base e a
    /// amplitude do relevo. Sem tectônica, nulo: o mapa de sempre. A tectônica é do corpo do planeta: vale com o clima desligado.</summary>
    internal static Result<TectonicSite?> TectonicSiteOf(JsonObject root, ulong seed)
    {
        if (root["Climate"]?["Weather"] is not JsonObject weatherNode || weatherNode["Planet"]?["Tectonics"] is null)
            return Result<TectonicSite?>.Ok(null);
        WeatherRules? weather;
        try { weather = weatherNode.Deserialize<WeatherRules>(PlanetJson); }
        catch (JsonException e) { return Result<TectonicSite?>.Fail($"Climate.Weather: {e.Message}"); }
        if (weather?.Planet is not { Tectonics: { } tectonics } planet) return Result<TectonicSite?>.Fail("Climate.Weather.Planet.Tectonics: bloco inválido");
        if (weather.LatitudeDeg is < -90 or > 90) return Result<TectonicSite?>.Fail("Climate.Weather.LatitudeDeg: fora de [-90,90]");
        if (PlanetAstronomy.Validate(planet) is { } planetError) return Result<TectonicSite?>.Fail($"Climate.Weather.Planet.{planetError}");
        if (PlanetTectonics.Validate(tectonics) is { } error) return Result<TectonicSite?>.Fail($"Climate.Weather.Planet.Tectonics.{error}");
        if (PlanetClimate.Validate(planet) is { } climateError) return Result<TectonicSite?>.Fail($"Climate.Weather.Planet.{climateError}");
        double latitude = weather.LatitudeDeg, longitude = tectonics.SiteLongitudeDeg;
        if (planet.Atmosphere?.Settlement is not null) // #311: a gente escolhe o lugar, e o relevo é o de lá
        {
            var settled = LivingWorld.Simulation.Climate.ScenarioPlanet.Settle(root, weather, seed);
            if (!settled.IsSuccess) return Result<TectonicSite?>.Fail(settled.Error!);
            (latitude, longitude) = (settled.Value!.LatitudeDeg, settled.Value.LongitudeDeg);
        }
        var map = PlanetTectonics.Generate(tectonics, planet.RadiusKm, seed).WithSeaLevel(planet.Ocean?.SeaLevelM ?? 0); // #312
        var site = PlanetTectonics.Site(map, tectonics, latitude, longitude);
        return site.IsSuccess
            ? Result<TectonicSite?>.Ok(site.Value)
            : Result<TectonicSite?>.Fail($"Climate.Weather.Planet.{site.Error}");
    }

    private static Result<WorldMap> LoadAuthored(
        JsonArray cellsNode, int width, int height, int regionSize, ulong seed,
        GeographyCatalog catalog, CostWeights cost, IReadOnlyList<SettlementAnchor> settlements)
    {
        var cells = new List<MapCell>();
        foreach (var node in cellsNode)
        {
            if (node is not JsonObject c
                || c["X"]?.GetValue<int>() is not { } x || c["Y"]?.GetValue<int>() is not { } y
                || c["Terrain"]?.GetValue<int>() is not { } terrain
                || c["Altitude"]?.GetValue<int>() is not { } altitude)
                return Result<WorldMap>.Fail("Cells: item precisa de X, Y, Terrain e Altitude");

            int biome = c["Biome"]?.GetValue<int>() ?? 0;
            bool water = c["Water"]?.GetValue<bool>() ?? false;
            var resources = c["Resources"] is JsonArray resNode
                ? resNode.Select(r => new ResourceType(r!.GetValue<int>())).ToArray()
                : Array.Empty<ResourceType>();

            cells.Add(MapCell.WithDerivedTemperature(
                new CellCoord(x, y), new TerrainType(terrain), new BiomeType(biome), altitude, water, resources));
        }

        return CreateAuthored(cells, width, height, regionSize, seed, catalog, cost, settlements);
    }

    private static Result<WorldMap> CreateAuthored(
        List<MapCell> cells, int width, int height, int regionSize, ulong seed, GeographyCatalog catalog, CostWeights cost, IReadOnlyList<SettlementAnchor> settlements) =>
        WorldMap.Create(width, height, seed, catalog, cost, cells, RegionGrid.Partition(width, height, regionSize), settlements);

    /// <summary>#1369: o mapa desenhado com letras: <c>Cells: {Legend: {".": {Terrain, Biome, Altitude, Water, Resources}}, Rows: ["..~", …]}</c>, uma letra por célula e uma linha por linha
    /// do mapa. É o mesmo mapa da lista de células, cinquenta vezes menor e legível a olho.</summary>
    private static Result<List<MapCell>> Drawn(JsonObject drawn, int width, int height)
    {
        static Result<List<MapCell>> Fail(string error) => Result<List<MapCell>>.Fail($"Cells.{error}");
        if (drawn.FirstOrDefault(p => p.Key is not ("Legend" or "Rows")) is { Key: { } odd }) return Fail($"{odd}: campo desconhecido");
        if (drawn["Legend"] is not JsonObject legend || legend.Count == 0) return Fail("Legend: precisa de ao menos uma letra");
        if (drawn["Rows"] is not JsonArray rows || rows.Count != height) return Fail($"Rows: precisa de {height} linhas, uma por linha do mapa");
        var kinds = new Dictionary<char, (TerrainType Terrain, BiomeType Biome, int Altitude, bool Water, ResourceType[] Resources)>();
        foreach (var (key, node) in legend)
        {
            if (key.Length != 1 || char.IsAsciiDigit(key[0])) return Fail($"Legend.{key}: a chave é uma letra só, e não um algarismo");
            if (node is not JsonObject o || !Whole(o["Terrain"], null, out int terrain) || !Whole(o["Biome"], 0, out int biome) || !Whole(o["Altitude"], 0, out int altitude))
                return Fail($"Legend.{key}: precisa de Terrain; Biome e Altitude são números inteiros");
            bool water = false;
            if (o["Water"] is { } wet && !(wet is JsonValue v && v.TryGetValue(out water))) return Fail($"Legend.{key}.Water: use true ou false");
            var resources = new List<ResourceType>();
            foreach (var item in o["Resources"] as JsonArray ?? [])
            {
                if (!Whole(item, null, out int resource)) return Fail($"Legend.{key}.Resources: lista de ids");
                resources.Add(new ResourceType(resource));
            }
            kinds[key[0]] = (new TerrainType(terrain), new BiomeType(biome), altitude, water, [.. resources]);
        }

        var cells = new List<MapCell>(width * height);
        for (int y = 0; y < height; y++)
        {
            if (rows[y] is not JsonValue line || !line.TryGetValue(out string? row)) return Fail($"Rows[{y}]: precisa de um texto");
            int x = 0, times = 0; // "40.3#" é a letra repetida: quarenta pontos e três cerquilhas
            foreach (char letter in row!)
            {
                if (char.IsAsciiDigit(letter))
                {
                    times = Math.Min(times * 10 + (letter - '0'), width + 1);
                    continue;
                }
                if (!kinds.TryGetValue(letter, out var kind)) return Fail($"Rows[{y}]: a letra '{letter}' (coluna {x}) não está em Legend");
                for (int end = x + Math.Max(times, 1); x < end && x <= width; x++)
                    if (x < width) cells.Add(MapCell.WithDerivedTemperature(new CellCoord(x, y), kind.Terrain, kind.Biome, kind.Altitude, kind.Water, kind.Resources));
                times = 0;
            }
            if (x != width || times != 0) return Fail($"Rows[{y}]: precisa de {width} letras");
        }

        return Result<List<MapCell>>.Ok(cells);

        static bool Whole(JsonNode? node, int? fallback, out int value)
        {
            value = fallback ?? 0;
            return node is null ? fallback is not null : node is JsonValue v && v.TryGetValue(out value);
        }
    }

    private static HashSet<int> ReadIntSet(JsonObject root, string field) =>
        root[field] is JsonArray arr
            ? arr.Select(n => n!.GetValue<int>()).ToHashSet()
            : new HashSet<int>();
}
