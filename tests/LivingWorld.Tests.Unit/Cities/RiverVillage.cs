using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Unit.Economy.Mining;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#184: a vila de serra do menu num chão plano de 96×96 com um rio de 9 m de norte a sul: funda no meio, rasa só no vau do sul. A vila fica a oeste; a lavoura e o
/// mercado, na outra margem.</summary>
internal static class RiverVillage
{
    internal const int Side = 96, RiverX = 50, RiverWidth = 6, FordY = 84, CentreX = 36, CentreY = 44, FarmX = 64;

    /// <summary>A água do mapa: a faixa do rio; nas três linhas do vau, só duas células dela.</summary>
    internal static bool Water(int x, int y, bool ford = true) =>
        x >= RiverX && x < RiverX + (ford && y is >= FordY and < FordY + 3 ? 2 : RiverWidth);

    internal static JsonObject Rules(int deepFrom = 1) => new() { ["DeepFromShoreCells"] = deepFrom };

    internal static (WorldState World, WorldClock Clock) Load(ulong seed, bool deep = true, bool ford = true, bool farmAcross = true, Action<JsonObject>? edit = null) => MountainVillage.Load(root =>
    {
        root.Remove("Relief");
        root["Recipes"]!["3"]!.AsObject().Remove("Mine");
        (root["Width"], root["Height"], root["Seed"], root["VillageX"], root["VillageY"]) = (Side, Side, seed, CentreX, CentreY);
        foreach (var s in root["Settlements"]!.AsArray()) (s!["X"], s["Y"]) = (CentreX, CentreY);
        var cells = new JsonArray();
        for (int y = 0; y < Side; y++)
            for (int x = 0; x < Side; x++)
                cells.Add(new JsonObject { ["X"] = x, ["Y"] = y, ["Terrain"] = 1, ["Biome"] = 1, ["Altitude"] = 0, ["Water"] = Water(x, y, ford) });
        root["Cells"] = cells;
        foreach (var w in root["Workplaces"]!.AsArray())
            (w!["X"], w["Y"]) = (farmAcross && (int)w["LocationTypeId"]! == 1 ? FarmX : CentreX, CentreY);
        root["Workplaces"]!.AsArray().First(w => (int)w!["LocationTypeId"]! == 1)!["MaxVacancies"] = 16; // sobra braço na vila: a obra pública acha turma
        var streets = new JsonObject { ["LineByCell"] = true };
        if (deep) streets["Crossing"] = Rules();
        root["CityLayout"]!["Streets"] = streets;
        edit?.Invoke(root);
    });

    internal static bool IsWater(CellCoord c) => Water(c.X, c.Y);
}
