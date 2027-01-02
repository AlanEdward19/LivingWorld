using System.Diagnostics;

namespace LivingWorld.Tests.LongRunning;

/// <summary>Task 8: roda o mesmo cenário em dois processos separados de verdade — .NET
/// randomiza o hash de string por processo, então uma run no mesmo processo não pegaria bug
/// de ordenação de <see cref="Dictionary{TKey,TValue}"/>. Usa o LivingWorld.Workers já
/// referenciado pelo projeto de testes como o processo-cenário (`dotnet &lt;dll&gt; hash seed ticks`).</summary>
public class DeterminismTwoProcessTests
{
    [Fact]
    public void Lodging_pricing_and_nightly_rates_are_deterministic_with_actual_rent_in_two_processes()
    {
        string a = RunCommand("lodging-hash 42 720");
        string b = RunCommand("lodging-hash 42 720");
        Assert.Equal(a, b);
        Assert.Equal(100, long.Parse(a.Split(';')[1]));
        Assert.NotEqual(a, RunCommand("lodging-hash 43 720"));
    }

    [Fact]
    public void Same_seed_produces_identical_hashes_across_two_separate_processes()
    {
        var (canonicalA, volatileA) = RunInSeparateProcess(seed: 42, ticks: 400);
        var (canonicalB, volatileB) = RunInSeparateProcess(seed: 42, ticks: 400);

        Assert.Equal(canonicalA, canonicalB);
        Assert.Equal(volatileA, volatileB);
    }

    /// <summary>#166: as doenças que nascem no mundo, na ordem e com todos os parâmetros, são as mesmas em dois processos. Oito anos: com a casa aquecida e
    /// a caça ligadas, a primeira da semente 1 nasce depois do sexto.</summary>
    [Fact]
    public void The_diseases_born_in_the_world_are_the_same_in_two_separate_processes()
    {
        string[] runs = new string[3];
        Parallel.For(0, 3, i => runs[i] = RunCommand(i < 2 ? "disease-ledger 1 69120" : "disease-ledger 2 69120"));

        Assert.Contains("\"Origin\"", runs[0]);
        Assert.Equal(runs[0], runs[1]);
        Assert.NotEqual(runs[0], runs[2]);
    }

    [Fact]
    public void Same_seed_writes_identical_positional_snapshot_bytes_across_two_separate_processes()
    {
        string a = RunCommand("snapshot-bytes 5 2160");
        string b = RunCommand("snapshot-bytes 5 2160");

        Assert.Equal(64, a.Length);
        Assert.Equal(a, b);
        Assert.NotEqual(a, RunCommand("snapshot-bytes 6 2160"));
    }

    private static string RunCommand(string arguments)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "dotnet",
            Arguments = $"\"{WorkersDllPath}\" {arguments}",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("falha ao iniciar processo do cenário");
        string output = process.StandardOutput.ReadToEnd();
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"processo do cenário saiu com {process.ExitCode}: {error}");
        return output.Trim();
    }

    [Fact]
    public void Same_seed_writes_the_same_compacted_event_log_across_two_separate_processes()
    {
        string a = RunCommand("eventlog-digest 5 4320");
        string b = RunCommand("eventlog-digest 5 4320");

        Assert.Equal(64, a.Length);
        Assert.Equal(a, b);
    }

    /// <summary>Quantas culturas nascem em três anos muda de vila para vila (12 vilas, seis anos: 38 na main 2f6314c2b e 38 com a #1338; #205: três anos, 27 na main
    /// 57b0244e8 e 27 aqui). Três vilas, porque uma delas pode parar na primeira cisão, e sem duas culturas novas não há ordem para conferir.</summary>
    [Fact]
    public void Same_seed_forms_the_same_cultures_in_the_same_order_across_two_separate_processes()
    {
        var villages = new[] { 5, 6, 7 }.AsParallel().AsOrdered().WithDegreeOfParallelism(3)
            .Select(seed => (A: RunCommand($"culture-hash {seed} 25920"), B: RunCommand($"culture-hash {seed} 25920"))).ToList();

        Assert.All(villages, v => Assert.Equal(v.A, v.B));
        Assert.True(villages.Any(v => v.A.Split(';')[1].Split(',').Length >= 3), $"menos de duas culturas novas, o teste não mediu a ordem: {string.Join(" ", villages)}");
    }

    [Fact]
    public void Same_seed_writes_the_same_epidemic_across_two_separate_processes()
    {
        string a = RunCommand("disease-hash 5 8640");
        string b = RunCommand("disease-hash 5 8640");

        Assert.Equal(a, b);
        Assert.True(int.Parse(a.Split(';')[2]) > 0, "a vila não teve nenhuma morte: o teste não mediu nada");
    }

    [Fact]
    public void Same_seed_draws_the_same_climate_years_across_two_separate_processes()
    {
        string a = RunCommand("climate-hash 5 43200");
        string b = RunCommand("climate-hash 5 43200");

        Assert.Equal(a, b);
        Assert.True(int.Parse(a.Split(';')[1]) > 0, "nenhum ano de safra sorteado: o teste não mediu nada");
    }

    /// <summary>#544: as duas saídas da #63 (AD-366) no mesmo mundo. A vida tomada retoma a vida pela regra da posse (não some); o
    /// personagem próprio sai do mundo (o desaparecimento de agora). Os dois processos reproduzem o mesmo hash.</summary>
    [Fact]
    public void Same_seed_replays_an_incarnation_and_a_disappearance_across_two_separate_processes()
    {
        string a = RunCommand("player-hash 5 2000");
        string b = RunCommand("player-hash 5 2000");

        Assert.Equal(a, b);
        var f = a.Split(';');
        Assert.NotEqual("", f[1]); // o personagem próprio desapareceu ao sair...
        Assert.NotEqual("", f[2]); // ...e está fora do mundo (não envelhece até voltar)
        Assert.Equal("", f[3]); // a vida tomada não desaparece: a pessoa retoma a própria vida
        Assert.Equal("False", f[4]);
        Assert.Equal("False", f[6]); // com vontade assume já; sem ela, fica atordoada só até a vontade voltar
    }

    [Fact]
    public void Civ_report_writes_a_byte_identical_json_for_the_same_seeds_across_two_separate_processes()
    {
        string scenario = Path.Combine(FindRepoRoot(), "scenarios", "default.json");
        string dir = Directory.CreateTempSubdirectory("civ-report").FullName;
        try
        {
            string a = Path.Combine(dir, "a.json"), b = Path.Combine(dir, "b.json"), c = Path.Combine(dir, "c.json");
            RunCommand($"civ-report \"{scenario}\" 5 3 2 \"{a}\"");
            RunCommand($"civ-report \"{scenario}\" 5 3 2 \"{b}\"");
            RunCommand($"civ-report \"{scenario}\" 6 3 2 \"{c}\"");

            Assert.Equal(File.ReadAllBytes(a), File.ReadAllBytes(b));
            Assert.NotEqual(File.ReadAllBytes(a), File.ReadAllBytes(c));

            // Argumentos distintos (seed inicial 5, 3 seeds, 2 anos): trocar a ordem dos argumentos no modo muda o que o arquivo traz.
            var seeds = System.Text.Json.JsonDocument.Parse(File.ReadAllText(a)).RootElement.GetProperty("seeds");
            Assert.Equal([5, 6, 7], seeds.EnumerateArray().Select(x => x.GetProperty("seed").GetInt32()));
            Assert.All(seeds.EnumerateArray(), x => Assert.Equal(2, x.GetProperty("years").GetArrayLength()));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Same_seed_writes_the_same_thefts_across_two_separate_processes()
    {
        string a = RunCommand("theft-hash 5 17280");
        string b = RunCommand("theft-hash 5 17280");

        Assert.Equal(a, b);
        Assert.True(int.Parse(a.Split(';')[1]) > 0, "nenhum furto: o teste não mediu nada"); // AD-150: conta todo furto (o descoberto pede testemunha e é raro)
    }

    [Fact]
    public void Same_seed_invents_the_same_designs_across_two_separate_processes()
    {
        string a = RunCommand("emergence-hash 1 34560"); // #291: no mapa de região (AD-197o2); #175: conta designs, e a seed 1 tem água no caminho
        string b = RunCommand("emergence-hash 1 34560");

        Assert.Equal(a, b);
        Assert.True(int.Parse(a.Split(';')[1]) > 0, "ninguém inventou nada: o teste não mediu nada");
    }

    [Fact]
    public void Same_seed_flies_the_same_designs_across_two_separate_processes()
    {
        int flying = 0;
        for (int seed = 1; seed <= 3; seed++) // três vilas: que uma só voe em dois anos é sorte
        {
            string a = RunCommand($"air-hash {seed} 17280"); // #178: ideias, provas, falhas e os ids do que voa
            string b = RunCommand($"air-hash {seed} 17280");

            Assert.Equal(a, b);
            flying += int.Parse(a.Split(';')[1]);
        }
        Assert.True(flying > 0, "nada voou: o teste não mediu nada");
    }

    [Fact]
    public void Same_seed_inherits_the_same_looks_across_two_separate_processes()
    {
        string a = RunCommand("appearance-hash 5 17280");
        string b = RunCommand("appearance-hash 5 17280");

        Assert.Equal(a, b);
        Assert.True(int.Parse(a.Split(';')[1]) > 0, "nenhum nascido com aparência: o teste não mediu a herança");
    }

    [Fact]
    public void Same_seed_and_live_creation_give_the_same_world_across_two_separate_processes()
    {
        string a = RunCommand("live-creation-hash 5 8760");
        string b = RunCommand("live-creation-hash 5 8760");

        Assert.Equal(a, b);
        Assert.EndsWith(";2;1", a); // a família (2 pessoas) e o local de trabalho chegaram: o teste mediu a criação
    }

    [Fact]
    public void Different_seeds_produce_different_canonical_hashes_across_processes()
    {
        var (canonicalA, _) = RunInSeparateProcess(seed: 42, ticks: 400);
        var (canonicalB, _) = RunInSeparateProcess(seed: 43, ticks: 400);

        Assert.NotEqual(canonicalA, canonicalB);
    }

    private static (string Canonical, string Volatile) RunInSeparateProcess(ulong seed, long ticks)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "dotnet",
            Arguments = $"\"{WorkersDllPath}\" hash {seed} {ticks}",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("falha ao iniciar processo do cenário");
        string output = process.StandardOutput.ReadToEnd();
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();

        Assert.True(process.ExitCode == 0, $"processo do cenário saiu com {process.ExitCode}: {error}");

        var parts = output.Trim().Split(';');
        Assert.Equal(2, parts.Length);
        return (parts[0], parts[1]);
    }

    private static readonly string WorkersDllPath = FindWorkersDll();

    private static string FindWorkersDll()
    {
        var repoRoot = FindRepoRoot();
        var configuration = AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorChar}")
            ? "Release"
            : "Debug";
        var path = Path.Combine(repoRoot, "src", "LivingWorld.Workers", "bin", configuration, "net10.0", "LivingWorld.Workers.dll");
        if (!File.Exists(path))
            throw new FileNotFoundException($"LivingWorld.Workers.dll não encontrado em {path} — rode bash scripts/build.sh primeiro.", path);
        return path;
    }

    private static string FindRepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "LivingWorld.sln")))
            dir = Directory.GetParent(dir)?.FullName;
        return dir ?? throw new InvalidOperationException("LivingWorld.sln não encontrado a partir de " + AppContext.BaseDirectory);
    }
}
