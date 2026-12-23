using System.Text.Json.Nodes;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#468: os cenários do repositório têm mapa e ruas em metros reais. O teste que precisa de chão apertado o declara aqui.</summary>
internal static class SmallMaps
{
    /// <summary>O cenário num mapa quadrado de <paramref name="side"/> células com a vila em (<paramref name="center"/>, <paramref name="center"/>) e os
    /// locais em volta dela.</summary>
    public static JsonObject Shrink(JsonObject root, int side, int center)
    {
        (root["Width"], root["Height"], root["RegionSize"]) = (side, side, 5);
        int oldX = root["VillageX"]!.GetValue<int>(), oldY = root["VillageY"]!.GetValue<int>();
        (root["VillageX"], root["VillageY"]) = (center, center);
        foreach (string list in new[] { "Settlements", "Cities" })
            foreach (var place in root[list]?.AsArray() ?? []) (place!["X"], place["Y"]) = (center, center);
        foreach (var shop in root["Workplaces"]?.AsArray() ?? [])
            (shop!["X"], shop["Y"]) = (center + Math.Sign(shop["X"]!.GetValue<int>() - oldX), center + Math.Sign(shop["Y"]!.GetValue<int>() - oldY));
        return root;
    }

    /// <summary>A planta e a rua de uma célula de antes da #214, que cabem em 15 a 30 m de chão.</summary>
    public static JsonObject OldStreets(JsonObject root)
    {
        root["CityLayout"] = JsonNode.Parse("""{ "Sizes": null, "StreetWidthCells": 1, "SquareRadiusCells": 1, "MaxStreetCells": 40, "LaneSpacingCells": 13, "FarmerCroftCells": 2, "ArtisanCroftCells": 1 }""");
        return root;
    }
}
