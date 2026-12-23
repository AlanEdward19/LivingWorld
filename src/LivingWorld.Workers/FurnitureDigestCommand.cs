using System.Security.Cryptography;
using System.Text;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;

/// <summary>#182: resumo (SHA-256) do lugar de cada peça de cada prédio do cenário: prova entre processos de que a mobília é a mesma para a mesma seed, planta e catálogo.</summary>
internal static class FurnitureDigestCommand
{
    public static string Run(string scenarioPath)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(File.ReadAllText(scenarioPath));
        if (!loaded.IsSuccess) throw new InvalidOperationException(loaded.Error);
        var world = loaded.Value.World;
        var text = new StringBuilder();
        int placed = 0;
        foreach (var building in world.Buildings)
        {
            var pieces = HomeFurniture.Of(building, world.ObjectCatalog!);
            for (int i = 0; i < pieces.Count; i++)
            {
                if (pieces[i].Spot is not { } spot) continue;
                placed++;
                text.Append(FormattableString.Invariant($"{building.Id.Value}/{i}:{pieces[i].Id}#{pieces[i].Variation}@{spot.Floor},{spot.Cell.X},{spot.Cell.Y},{spot.Facing}|{HomeFurniture.RoomOf(building, world.ObjectCatalog, spot)}\n"));
            }
        }

        return $"{placed};{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))}";
    }
}
