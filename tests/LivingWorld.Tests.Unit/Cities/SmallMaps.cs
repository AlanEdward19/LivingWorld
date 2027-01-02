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

    /// <summary>O bairro do sandbox de antes da #468 (24×24 células, ruas de 1,5 m, planta antiga). É o mundo dos controles "sem o dado" achados na semana de uma semente dele: em metros reais
    /// a pessoa anda mais e a mesma semente tem outra semana. O comportamento com o dado se mede no bairro de hoje. É também o de antes do carro no dia a dia (#296) e da fé (#305): os dois
    /// ocupam parte da semana, e a cena achada nela cai noutra hora.</summary>
    public static JsonObject OldNeighborhood(JsonObject root) => SandboxFixtures.WithoutFaith(SandboxFixtures.WithoutDailyCar(OldMap(root)));

    /// <summary>Só o chão do bairro de antes da #468, com o que o sandbox tem hoje.</summary>
    public static JsonObject OldMap(JsonObject root)
    {
        (root["Width"], root["Height"], root["RegionSize"], root["VillageX"], root["VillageY"]) = (24, 24, 24, 12, 12);
        root["Settlements"]!.AsArray().Single()!["X"] = 12;
        root["Settlements"]!.AsArray().Single()!["Y"] = 12;
        (root["Cities"]!.AsArray().Single()!["X"], root["Cities"]!.AsArray().Single()!["Y"]) = (12, 12);
        root.Remove("SeekCompanyMaxCells");
        root.Remove("Rentals"); // #1366: no bairro antigo não havia moradia para alugar, e as posições são do mapa de hoje
        // a visita de antes: de vizinho a até 30 m, com a vontade que cabia nessa distância
        bool own = root["Social"] is not null;
        var social = root["Social"] ?? JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "social.json")))!["Social"]!.DeepClone();
        if ((social["rules"]?["visits"] ?? social["visits"]) is JsonObject visits)
        {
            if (visits["custom"]?["nearM"] is not null) visits["custom"]!["nearM"] = 30;
            (visits["maxDistanceM"], visits["want"]!["base"]) = (40, 12);
        }

        if (!own) root["Social"] = social;
        (int X, int Y)[] shops = [(14, 14), (18, 14), (9, 14), (14, 10), (23, 12), (12, 12), (16, 12), (8, 12)];
        var places = root["Workplaces"]!.AsArray();
        SandboxFixtures.WithoutNewShops(root); // nem loja de roupa nem bar, pelo mesmo motivo
        for (int i = 0; i < places.Count; i++) (places[i]!["X"], places[i]!["Y"]) = shops[i];
        var cells = new JsonArray();
        for (int y = 0; y < 24; y++)
            for (int x = 0; x < 24; x++)
                cells.Add(new JsonObject { ["X"] = x, ["Y"] = y, ["Terrain"] = 1, ["Biome"] = 1, ["Altitude"] = 0 });
        root["Cells"] = cells;
        var layout = root["CityLayout"]!.AsObject();
        layout.Remove("PathLotsKeepFrontYard");
        (layout["ChainedBoundsReachCells"], layout["Sizes"], layout["StreetWidthCells"], layout["MaxStreetCells"], layout["LaneSpacingCells"]) = (12, null, 1, 40, 13);
        return root;
    }
}
