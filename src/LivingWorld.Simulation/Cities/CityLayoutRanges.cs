using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Cities;

/// <summary>#106: as faixas do bloco <c>CityLayout</c>. Quase toda medida dele vira laço ou lista de células na criação da cidade: um largo de raio 1 000 000 pede
/// trilhões de células. As faixas são folgadas (o maior valor dos cenários do jogo é 40, no comprimento da rua) e valem para qualquer cenário.</summary>
internal static class CityLayoutRanges
{
    private static readonly Dictionary<string, (double Min, double Max)> Named = new()
    {
        ["SquareRadiusCells"] = (0, 32),
        ["MaxStreetCells"] = (0, 512),
        ["StreetWidthCells"] = (1, 9),
        ["FrontYardCells"] = (0, 16),
        ["SideSetbackCells"] = (0, 16),
        ["SidewalkCells"] = (0, 16),
        ["FarmerCroftCells"] = (0, 16),
        ["ArtisanCroftCells"] = (0, 16),
        ["HistoryRounds"] = (0, 12),
        // #186: só se comparam com uma distância; nunca viram laço
        ["ReachCells"] = (0, 10_000),
        ["LodgeCells"] = (0, 10_000),
        // o custo de andar em cada chão: zero ou menos deixaria a busca de rota sem fim
        ["TrailPm"] = (1, 10_000),
        ["DirtPm"] = (1, 10_000),
        ["GravelPm"] = (1, 10_000),
        ["StonePm"] = (1, 10_000),
        ["DetourPm"] = (1, 10_000),
        ["OverPm"] = (1, 10_000),
    };

    /// <summary>As regras lidas, ou a recusa com o campo e a faixa.</summary>
    public static Result<CityLayoutRules?> Read(JsonObject node)
    {
        if (Check(node, "CityLayout") is { } error) return Result<CityLayoutRules?>.Fail(error);
        CityLayoutRules? layout;
        try
        {
            layout = CityScenarioLoader.OverDefaultStreets(node).Deserialize<CityLayoutRules>();
        }
        catch (JsonException e)
        {
            return Result<CityLayoutRules?>.Fail($"CityLayout: valor inválido em {e.Path}");
        }

        if (layout?.Streets?.Shelter?.Problem() is { } wrong) return Result<CityLayoutRules?>.Fail($"CityLayout.{wrong}"); // #831
        if (layout?.Streets?.Crossing?.Problem() is { } problem) return Result<CityLayoutRules?>.Fail($"CityLayout.Streets.Crossing.{problem}");
        if (layout?.Streets?.Unsafe?.Problem() is { } bad) return Result<CityLayoutRules?>.Fail($"CityLayout.Streets.Unsafe.{bad}"); // #754
        if (layout?.Streets?.ClearAreasProblem() is { } area) return Result<CityLayoutRules?>.Fail($"CityLayout.Streets.{area}"); // #1504
        return layout?.Sizes is { } sizes && sizes.HouseMaxLengthMeters < sizes.HouseBaseLengthMeters
            ? Result<CityLayoutRules?>.Fail("CityLayout.Sizes.HouseMaxLengthMeters: não pode ser menor que HouseBaseLengthMeters")
            : Result<CityLayoutRules?>.Ok(layout);
    }

    private static string? Check(JsonNode? node, string path)
    {
        if (node is JsonObject o)
        {
            foreach (var (key, value) in o)
            {
                if (value?.GetValueKind() != JsonValueKind.Number)
                {
                    if (Check(value, $"{path}.{key}") is { } inner) return inner;
                    continue;
                }

                var (min, max) = Range(key);
                double number = value.GetValue<JsonElement>().GetDouble();
                if (!(number >= min && number <= max)) return $"{path}.{key}: número em [{min:0},{max:0}]";
            }
        }
        else if (node is JsonArray list)
        {
            for (int i = 0; i < list.Count; i++)
                if (Check(list[i], $"{path}[{i}]") is { } inner) return inner;
        }

        return null;
    }

    private static (double Min, double Max) Range(string key) =>
        Named.TryGetValue(key, out var named) ? named
        : key.EndsWith("Cells", StringComparison.Ordinal) || key.EndsWith("Radius", StringComparison.Ordinal) ? (0, 64)
        : key.EndsWith("Meters", StringComparison.Ordinal) ? (0, 200)
        : (-1e9, 1e9); // o resto só entra em conta: basta caber num inteiro
}
