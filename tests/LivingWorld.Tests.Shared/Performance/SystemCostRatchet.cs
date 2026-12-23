using System.Globalization;
using System.Text.Json;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Shared.Performance;

/// <summary>Catraca de custo por sistema (#158): tempo e bytes de cada <see cref="ISimulationSystem"/> no segundo mês do fixture de escala (seed 42), contra
/// <c>tests/baselines/system-costs.json</c>. O tempo é medido em unidades da <see cref="ReferenceWork"/>, que corre entre os ticks: vale noutra
/// máquina e na máquina ocupada. O teto só desce: gravar guarda o menor entre o medido e o que já estava, e piorar além da folga reprova com o
/// nome do sistema.</summary>
public static class SystemCostRatchet
{
    public const string Total = "(total)", Outside = "(fora dos sistemas)";
    public const string RecordVariable = "LW_RECORD_SYSTEM_COSTS";
    public const int Ticks = 720;
    private const int SliceEveryTicks = 6;

    /// <summary>Folgas, da variância medida (docs/domain/system-costs.md).</summary>
    public const double TimeSlack = 0.25, TimeFloor = 0.01, BytesSlack = 0.03, BytesFloor = 0.015;

    /// <summary>Tempo do sistema ÷ tempo da referência na mesma rodada; bytes por tick.</summary>
    public sealed record Cost(double Time, double BytesPerTick);

    public sealed record Sample(IReadOnlyDictionary<string, Cost> Systems, double MicrosPerNpcTick, double ReferenceMilliseconds);

    /// <summary>O segundo mês do fixture: o primeiro aquece o JIT em camadas e os caches do mundo. Mediana de <paramref name="rounds"/>, sistema a
    /// sistema. A referência se alterna com o mundo dentro da rodada, a cada 6 ticks: a deriva da máquina pega as duas.</summary>
    public static Sample Measure(int population, int rounds, Func<ISimulationSystem, ISimulationSystem>? replace = null)
    {
        var samples = Rounds(population, rounds, replace);
        return new Sample(
            samples[0].Systems.Keys.ToDictionary(name => name, name => new Cost(
                Median(samples.Select(s => s.Systems[name].Time)), Median(samples.Select(s => s.Systems[name].BytesPerTick)))),
            Median(samples.Select(s => s.MicrosPerNpcTick)), Median(samples.Select(s => s.ReferenceMilliseconds)));
    }

    public static IReadOnlyList<Sample> Rounds(int population, int rounds, Func<ISimulationSystem, ISimulationSystem>? replace = null)
    {
        var reference = new ReferenceWork();
        var samples = new List<Sample>();
        for (int round = 0; round < rounds; round++)
        {
            var (world, clock) = ScaleScenarioFixture.CreateWorld(42, population);
            if (replace is not null) clock = new WorldClock(clock.Systems.Select(replace).ToList(), clock.MaxIterationsPerTick);
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            reference.Reset();
            var report = SystemProfiler.Measure(world, clock, warmupTicks: Ticks, Ticks, t => { if (t % SliceEveryTicks == 0) reference.Slice(); });
            double unit = reference.Milliseconds;
            var costs = report.Systems.ToDictionary(s => s.Name, s => new Cost(s.Milliseconds / unit, (double)s.AllocatedBytes / Ticks));
            costs[Outside] = new Cost(report.OutsideSystemsMilliseconds / unit, (double)report.OutsideSystemsBytes / Ticks);
            costs[Total] = new Cost(report.TotalMilliseconds / unit, (double)report.TotalAllocatedBytes / Ticks);
            samples.Add(new Sample(costs, report.MicrosPerAliveNpcTick, unit));
        }

        return samples;
    }

    /// <summary>Quem piorou além da folga, nomeado, do maior excesso para o menor; vazio = dentro do teto. Sistema sem baseline e com custo de
    /// verdade também reprova: ele entra no arquivo de propósito.</summary>
    public static IReadOnlyList<string> TimeFailures(IReadOnlyDictionary<string, Cost> actual, IReadOnlyDictionary<string, Cost> recorded) =>
        Over(actual, recorded, c => c.Time, TimeSlack, TimeFloor).Select(x => x.Name + Numbers(x, "tempo", "× a referência")).ToList();

    /// <summary>O tempo que desceu além da folga: o teto pode descer. Não reprova (é relógio); o teste imprime.</summary>
    public static IReadOnlyList<string> TimeGains(IReadOnlyDictionary<string, Cost> actual, IReadOnlyDictionary<string, Cost> recorded) =>
        Over(recorded, actual, c => c.Time, TimeSlack, TimeFloor).Select(x => x.Name).Where(actual.ContainsKey).ToList();

    /// <summary>A alocação não depende do relógio: subir reprova nomeando, e descer além da folga também, pedindo para apertar o teto de
    /// propósito (a regra de <see cref="WakeEffectRatchet"/>), para o ganho não se perder.</summary>
    public static IReadOnlyList<string> BytesFailures(IReadOnlyDictionary<string, Cost> actual, IReadOnlyDictionary<string, Cost> recorded) =>
        Over(actual, recorded, c => c.BytesPerTick, BytesSlack, BytesFloor).Select(x => x.Name + Numbers(x, "alocação", "B/tick"))
            .Concat(Over(recorded, actual, c => c.BytesPerTick, BytesSlack, BytesFloor)
                .Select(x => string.Create(CultureInfo.InvariantCulture, $"{x.Name}: alocação desceu de {x.Now:G5} para {x.Before:G5} B/tick; aperte o teto com {RecordVariable}=bytes")))
            .ToList();

    private static string Numbers((string Name, double Now, double Before, double Ceiling) x, string what, string unit) =>
        string.Create(CultureInfo.InvariantCulture, $": {what} {x.Now:G5} {unit}, gravado {x.Before:G5}, teto {x.Ceiling:G5}");

    private static List<(string Name, double Now, double Before, double Ceiling)> Over(IReadOnlyDictionary<string, Cost> actual,
        IReadOnlyDictionary<string, Cost> recorded, Func<Cost, double> value, double slack, double floor) =>
        actual
            .Select(a => (Name: a.Key, Now: value(a.Value), Before: recorded.TryGetValue(a.Key, out var r) ? value(r) : 0))
            .Select(x => (x.Name, x.Now, x.Before, Ceiling: x.Before * (1 + slack) + (x.Name == Total ? 0 : floor * value(recorded[Total]))))
            .Where(x => x.Now > x.Ceiling)
            .OrderByDescending(x => x.Now - x.Ceiling)
            .ToList();

    public static string Message(IReadOnlyList<string> failures) =>
        "Custo por sistema fora do teto:\n" + string.Join("\n", failures) + "\nOnde foi: bash scripts/profile.sh. Regra e como gravar: docs/domain/system-costs.md.";

    /// <summary>O modo do JIT vai junto do número: em camadas, a chamada tardia de um caminho novo vira custo (AD-186).</summary>
    public static string JitMode => Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") == "0"
        ? "sem camadas"
        : $"em camadas, TC_CallCountingDelayMs={Environment.GetEnvironmentVariable("DOTNET_TC_CallCountingDelayMs") ?? "padrão"}";

    public static string BaselinePath() => Path.Combine(Path.GetDirectoryName(WakeEffectRatchet.BaselinePath())!, "system-costs.json");

    public static IReadOnlyDictionary<string, Cost> Recorded(int population) =>
        Load().TryGetValue(Key(population), out var costs) ? costs
            : throw new InvalidOperationException($"sem custo por sistema de {population} NPCs em system-costs.json ({RecordVariable}=1)");

    /// <summary>Grava o medido, mas nunca sobe um teto: fica o menor. Sistema novo entra com o que mediu; o que saiu do motor sai do arquivo.
    /// Subir é edição à mão, com o motivo no PR.</summary>
    public static void Record(int population, Sample sample, bool bytesOnly = false)
    {
        var all = Load();
        all[Key(population)] = Tighten(sample.Systems, all.GetValueOrDefault(Key(population)), bytesOnly);
        File.WriteAllText(BaselinePath(), JsonSerializer.Serialize(all, Json).ReplaceLineEndings("\n") + "\n");
    }

    public static SortedDictionary<string, Cost> Tighten(IReadOnlyDictionary<string, Cost> actual, IReadOnlyDictionary<string, Cost>? recorded, bool bytesOnly = false)
    {
        var kept = new SortedDictionary<string, Cost>(StringComparer.Ordinal);
        foreach (var (name, now) in actual)
        {
            var old = recorded?.GetValueOrDefault(name);
            double time = Math.Round(now.Time, 5), bytes = Math.Round(now.BytesPerTick, 1);
            kept[name] = new Cost(old is null ? time : bytesOnly ? old.Time : Math.Min(old.Time, time), Math.Min(old?.BytesPerTick ?? bytes, bytes));
        }

        return kept;
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static SortedDictionary<string, SortedDictionary<string, Cost>> Load() =>
        File.Exists(BaselinePath()) ? JsonSerializer.Deserialize<SortedDictionary<string, SortedDictionary<string, Cost>>>(File.ReadAllText(BaselinePath()))! : [];

    private static string Key(int population) => population.ToString(CultureInfo.InvariantCulture);

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToList();
        return sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2;
    }
}
