using System.Diagnostics;
using System.Text.RegularExpressions;
using LivingWorld.Tests.Shared.Performance;
using static LivingWorld.Tests.Shared.Performance.SystemCostRatchet;

namespace LivingWorld.Tests.Unit.Performance;

/// <summary>#158: a catraca de custo por sistema. No gate, a regra e a alocação (não dependem do relógio); o tempo e o par de mutação ficam na fase
/// quieta (<c>SystemCostTests</c>, LongRunning).</summary>
public class SystemCostRatchetTests
{
    private static Dictionary<string, Cost> Costs(double decision = 7, double crime = 0.2, double bytes = 1000) => new()
    {
        ["decision"] = new(decision, bytes),
        ["crime"] = new(crime, 200),
        [Outside] = new(0.1, 0),
        [Total] = new(decision + crime + 0.1, bytes + 200),
    };

    private static string[] Names(IEnumerable<string> failures) => failures.Select(f => f[..f.IndexOf(':')]).ToArray();

    /// <summary>Mede num processo só dela, com o JIT sem camadas. Dentro da suíte a fila do JIT nunca esvazia, e o código do mundo fica na camada 0, que
    /// aloca no heap o que a otimizada põe na pilha: na CI a <c>building-occupancy</c> deu 46 KB por tick contra 1,8 KB sozinha.</summary>
    [Trait("Speed", "Slow")]
    [Fact]
    public void Each_system_stays_on_its_recorded_allocation_at_one_thousand()
    {
        if (!OptimizedFromTheStart)
        {
            var (exitCode, log) = RunAlone($"{typeof(SystemCostRatchetTests).FullName}.{nameof(Each_system_stays_on_its_recorded_allocation_at_one_thousand)}");
            Assert.True(exitCode == 0 && Regex.IsMatch(log, @"Passed:\s+1\b"), log);
            return;
        }

        var sample = Measure(ScaleScenarioFixture.PopulationSmall, rounds: 1);
        var failures = BytesFailures(sample.Systems, Recorded(ScaleScenarioFixture.PopulationSmall));
        Assert.True(failures.Count == 0, Message(failures));
    }

    private static (int ExitCode, string Log) RunAlone(string test)
    {
        var start = new ProcessStartInfo("dotnet", ["vstest", typeof(SystemCostRatchetTests).Assembly.Location, $"--TestCaseFilter:FullyQualifiedName={test}"])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.Environment[TieredCompilationVariable] = "0";
        start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        return Run(start, AloneLimit);
    }

    /// <summary>A medida sozinha leva menos de meio minuto; o processo que trava reprova com o que já disse, em vez de prender a suíte.</summary>
    private static readonly TimeSpan AloneLimit = TimeSpan.FromMinutes(5);

    /// <summary>Cada saída tem a sua thread: no meio da suíte o pool está cheio, e a leitura por eventos perdia o que o processo encerrado já tinha dito.</summary>
    private static (int ExitCode, string Log) Run(ProcessStartInfo start, TimeSpan limit)
    {
        var log = new System.Text.StringBuilder();
        using var process = Process.Start(start) ?? throw new InvalidOperationException("não abri o processo da medida");
        Thread[] readers = [Reader(process.StandardOutput), Reader(process.StandardError)];
        bool finished = process.WaitForExit(limit);
        if (!finished) process.Kill(entireProcessTree: true);
        foreach (var reader in readers) reader.Join(TimeSpan.FromSeconds(10)); // o fim do processo fecha as saídas: sobra só esvaziá-las
        process.WaitForExit(TimeSpan.FromSeconds(10));
        lock (log) return finished ? (process.ExitCode, log.ToString()) : (-1, $"passou de {limit.TotalSeconds:F0} s e foi encerrado\n{log}");

        Thread Reader(StreamReader output)
        {
            var thread = new Thread(() =>
            {
                try { while (output.ReadLine() is { } line) lock (log) log.AppendLine(line); }
                catch (Exception e) when (e is ObjectDisposedException or IOException) { } // a saída fechou com a leitura no meio
            })
            { IsBackground = true };
            thread.Start();
            return thread;
        }
    }

    [Fact]
    public void A_measure_that_hangs_is_stopped_and_says_so()
    {
        string[] command = OperatingSystem.IsWindows() ? ["cmd", "/c", "echo comecei & ping -n 60 127.0.0.1"] : ["sh", "-c", "echo comecei; sleep 60"];
        var start = new ProcessStartInfo(command[0], command[1..]) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        var clock = Stopwatch.StartNew();

        var (exitCode, log) = Run(start, TimeSpan.FromSeconds(10)); // com a máquina cheia, 2 s não bastavam para o cmd abrir e escrever

        Assert.True(exitCode != 0 && log.Contains("encerrado") && log.Contains("comecei"), log);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), $"levou {clock.Elapsed}");
    }

    [Fact]
    public void The_same_cost_and_the_noise_inside_the_slack_pass()
    {
        Assert.Empty(TimeFailures(Costs(), Costs()));
        Assert.Empty(TimeFailures(Costs(7 * 1.2, 0.2 * 1.6), Costs())); // o pequeno oscila mais: o piso (1% do tick) o cobre
        Assert.Empty(BytesFailures(Costs(bytes: 1030), Costs()));
    }

    [Fact]
    public void The_system_that_got_slower_is_named_and_the_others_are_not()
    {
        Assert.Equal(["crime"], Names(TimeFailures(Costs(crime: 0.6), Costs())));
        Assert.Equal(["decision", Total], Names(TimeFailures(Costs(decision: 10), Costs())));
        Assert.Contains(Total, Names(BytesFailures(Costs(bytes: 1100), Costs())));
    }

    [Fact]
    public void One_system_getting_faster_fails_nobody_and_says_the_ceiling_can_come_down()
    {
        Assert.Empty(TimeFailures(Costs(decision: 3), Costs()));
        Assert.Contains("decision", TimeGains(Costs(decision: 3), Costs()));
    }

    [Fact]
    public void Allocating_less_beyond_the_slack_asks_to_lower_the_ceiling()
    {
        var failures = BytesFailures(Costs(bytes: 700), Costs());
        Assert.Contains("decision", Names(failures));
        Assert.All(failures, f => Assert.Contains(RecordVariable + "=bytes", f));
    }

    [Fact]
    public void A_new_system_with_real_cost_fails_until_it_enters_the_baseline()
    {
        var actual = Costs();
        actual["novo"] = new(0.5, 0);
        Assert.Equal(["novo"], Names(TimeFailures(actual, Costs())));
    }

    [Fact]
    public void Recording_only_lowers_a_ceiling_adds_the_new_and_drops_the_gone()
    {
        var actual = Costs(decision: 9, crime: 0.05);
        actual["novo"] = new(0.5, 10);
        var recorded = Costs();
        recorded["foi embora"] = new(1, 1);

        var kept = Tighten(actual, recorded);

        Assert.Equal((7.0, 0.05, 0.5, false), (kept["decision"].Time, kept["crime"].Time, kept["novo"].Time, kept.ContainsKey("foi embora")));
        Assert.Equal(7.0, Tighten(Costs(decision: 6.2), recorded)["decision"].Time); // dentro da folga é a máquina, não o motor
    }

    [Fact]
    public void Each_recording_touches_only_its_own_number_and_a_number_not_recorded_yet_fails()
    {
        var bytesOnly = Tighten(Costs(), recorded: null, bytesOnly: true);
        Assert.Contains("decision", Names(TimeFailures(Costs(), bytesOnly)));

        var both = Tighten(Costs(decision: 6, bytes: 1), bytesOnly);

        Assert.Equal((6.0, 1000.0), (both["decision"].Time, both["decision"].BytesPerTick));
    }
}
