using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;

/// <summary>Cria o mundo de um cenário com pacotes, roda e imprime <c>canônico;volátil;portadores;infecções</c>. O custo por hora simulada e a recusa saem no erro; recusa, com código 1.</summary>
internal static class PackHashCommand
{
    public static int Run(string scenarioPath, long hours, string[] packPaths)
    {
        var packs = new List<WorldPack>();
        foreach (var path in packPaths)
        {
            var pack = WorldPack.Parse(File.ReadAllText(Find(path)), label: path);
            if (!pack.IsSuccess) return Refuse(pack.Error);
            packs.Add(pack.Value!);
        }
        var asked = PeriodPacks.Split(File.ReadAllText(Find(scenarioPath)));
        if (!asked.IsSuccess) return Refuse(asked.Error);
        var absent = asked.Value.Ids.Where(id => packs.All(p => p.Id != id)).ToList();
        if (absent.Count > 0) return Refuse($"o cenário pede pacotes que não vieram no comando: {string.Join(", ", absent)}; passe também o pack.json de cada um");
        var merged = WorldPackMerger.Apply(asked.Value.Json, packs);
        if (!merged.IsSuccess) return Refuse(merged.Error);
        var loaded = ScenarioLoaderV2.LoadWorld(merged.Value!.Json);
        if (!loaded.IsSuccess) return Refuse(loaded.Error);
        var (world, clock) = loaded.Value;
        world.AssignPacks(merged.Value.Packs);
        long before = GC.GetTotalAllocatedBytes(true);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        clock.Run(world, hours);
        if (hours > 0) Console.Error.WriteLine($"{watch.Elapsed.TotalMicroseconds / hours:F1} us/hora; {(GC.GetTotalAllocatedBytes(true) - before) / hours} bytes/hora");
        Console.WriteLine($"{WorldSnapshot.CanonicalHash(world)};{WorldSnapshot.VolatileHash(world)};{world.ExtraordinaryCarriers.Count};{world.Infections.Count}");
        return 0;
    }

    /// <summary>#1136: o <c>dotnet run</c> troca a pasta atual pela do projeto. O caminho relativo que não existe nela é procurado nas pastas de cima, até a raiz do
    /// repositório: o comando dos documentos funciona como está escrito.</summary>
    private static string Find(string path)
    {
        if (Path.IsPathRooted(path) || File.Exists(path)) return path;
        for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir is not null; dir = dir.Parent)
        {
            string here = Path.Combine(dir.FullName, path);
            if (File.Exists(here)) return here;
            if (File.Exists(Path.Combine(dir.FullName, "LivingWorld.sln"))) break;
        }
        return path; // a leitura diz qual arquivo falta
    }

    private static int Refuse(string? error)
    {
        Console.Error.WriteLine(error);
        return 1;
    }
}
