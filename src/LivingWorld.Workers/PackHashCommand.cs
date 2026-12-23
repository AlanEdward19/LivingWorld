using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;

/// <summary>Cria o mundo de um cenário com pacotes, roda e imprime <c>canônico;volátil;portadores;infecções</c>. A recusa sai no erro, com código 1.</summary>
internal static class PackHashCommand
{
    public static int Run(string scenarioPath, long hours, string[] packPaths)
    {
        var packs = new List<WorldPack>();
        foreach (var path in packPaths)
        {
            var pack = WorldPack.Parse(File.ReadAllText(path), label: path);
            if (!pack.IsSuccess) return Refuse(pack.Error);
            packs.Add(pack.Value!);
        }
        var merged = WorldPackMerger.Apply(File.ReadAllText(scenarioPath), packs);
        if (!merged.IsSuccess) return Refuse(merged.Error);
        var loaded = ScenarioLoaderV2.LoadWorld(merged.Value!.Json);
        if (!loaded.IsSuccess) return Refuse(loaded.Error);
        var (world, clock) = loaded.Value;
        world.AssignPacks(merged.Value.Packs);
        clock.Run(world, hours);
        Console.WriteLine($"{WorldSnapshot.CanonicalHash(world)};{WorldSnapshot.VolatileHash(world)};{world.ExtraordinaryCarriers.Count};{world.Infections.Count}");
        return 0;
    }

    private static int Refuse(string? error)
    {
        Console.Error.WriteLine(error);
        return 1;
    }
}
