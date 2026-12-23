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
    public const string TieredCompilationVariable = "DOTNET_TieredCompilation";
    public const int Ticks = 720;
    private const int SliceEveryTicks = 6;

    /// <summary>Folgas, da variância medida (docs/domain/system-costs.md).</summary>
    public const double TimeSlack = 0.25, TimeFloor = 0.01, BytesSlack = 0.03, BytesFloor = 0.015;

    /// <summary>Tempo do sistema ÷ tempo da referência na mesma rodada; bytes por tick. Nulo no arquivo = ainda não gravado (conta como zero: reprova).</summary>
    public sealed record Cost(double? Time, double? BytesPerTick);

    /// <summary><c>Collection</c>: a coleta de lixo do mês, em vezes a referência. Está no total e não tem teto próprio: a 1.000 NPCs é zero ou uma pausa,
    /// conforme a máquina. Quem a segura é o teto de alocação, que é exato.</summary>
    public sealed record Sample(IReadOnlyDictionary<string, Cost> Systems, double MicrosPerNpcTick, double ReferenceMilliseconds, double Collection);

    /// <summary>Uma rodada: o tempo de cada sistema em cada hora, já dividido pela referência da rodada, e os bytes por tick.</summary>
    public sealed record Round(IReadOnlyDictionary<string, (double[] TimeByTick, double BytesPerTick)> Systems, double MicrosPerNpcTick, double ReferenceMilliseconds, double Collection);

    public static Sample Measure(int population, int rounds, Func<ISimulationSystem, ISimulationSystem>? replace = null) =>
        Summarize(Rounds(population, rounds, replace));

    /// <summary>A mediana das rodadas, <b>hora a hora</b>, somada no mês. O mundo é determinístico: a hora N faz o mesmo trabalho em toda rodada, então
    /// uma pausa da máquina estraga uma hora de uma rodada e a mediana a descarta; na mediana da rodada inteira ela ficaria na conta.</summary>
    public static Sample Summarize(IReadOnlyList<Round> rounds) => new(
        rounds[0].Systems.Keys.ToDictionary(name => name, name => new Cost(
            Enumerable.Range(0, Ticks).Sum(t => Median(rounds.Select(r => r.Systems[name].TimeByTick[t]))) + (name == Total ? Median(rounds.Select(r => r.Collection)) : 0),
            Median(rounds.Select(r => r.Systems[name].BytesPerTick)))),
        Median(rounds.Select(r => r.MicrosPerNpcTick)), Median(rounds.Select(r => r.ReferenceMilliseconds)), Median(rounds.Select(r => r.Collection)));

    /// <summary>O segundo mês do fixture, uma vez por rodada: o primeiro aquece o JIT em camadas e os caches do mundo. A referência se alterna com o
    /// mundo dentro da rodada, a cada 6 ticks: a deriva da máquina pega as duas.</summary>
    public static IReadOnlyList<Round> Rounds(int population, int rounds, Func<ISimulationSystem, ISimulationSystem>? replace = null)
    {
        var reference = new ReferenceWork();
        var samples = new List<Round>();
        for (int round = 0; round < rounds; round++)
        {
            var (world, clock) = ScaleScenarioFixture.CreateWorld(42, population);
            if (replace is not null) clock = new WorldClock(clock.Systems.Select(replace).ToList(), clock.MaxIterationsPerTick);
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            for (int t = 0; t < Ticks; t++) { Alternate(t); clock.Tick(world); } // aquece os dois: sem isto a referência da 1ª rodada saía 2,5 vezes mais lenta
            reference.Reset();
            var report = SystemProfiler.Measure(world, clock, warmupTicks: 0, Ticks, beforeTick: Alternate);
            double unit = reference.Milliseconds;
            var costs = report.Systems.ToDictionary(s => s.Name, s => (Array.ConvertAll(s.MillisecondsByTick, ms => ms / unit), (double)s.AllocatedBytes / Ticks));
            double[] outside = [.. report.MillisecondsByTick.Select((ms, t) => (ms - report.Systems.Sum(s => s.MillisecondsByTick[t])) / unit)];
            costs[Outside] = (outside, (double)report.OutsideSystemsBytes / Ticks);
            costs[Total] = (Array.ConvertAll(report.MillisecondsByTick, ms => ms / unit), (double)report.TotalAllocatedBytes / Ticks);
            samples.Add(new Round(costs, report.MicrosPerAliveNpcTick, unit, report.CollectionMilliseconds / unit));
        }

        return samples;

        void Alternate(int tick) { if (tick % SliceEveryTicks == 0) reference.Slice(); }
    }

    private static double Median(IEnumerable<double> values)
    {
        double[] sorted = [.. values];
        Array.Sort(sorted);
        return sorted.Length % 2 == 1 ? sorted[sorted.Length / 2] : (sorted[sorted.Length / 2 - 1] + sorted[sorted.Length / 2]) / 2;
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
                .Select(x => string.Create(CultureInfo.InvariantCulture, $"{x.Name}: alocação desceu de {x.Now:G5} para {x.Before:G5} B/tick; aperte o teto ({TieredCompilationVariable}=0 {RecordVariable}=bytes)")))
            .ToList();

    private static string Numbers((string Name, double Now, double Before, double Ceiling) x, string what, string unit) =>
        string.Create(CultureInfo.InvariantCulture, $": {what} {x.Now:G5} {unit}, gravado {x.Before:G5}, teto {x.Ceiling:G5}");

    private static List<(string Name, double Now, double Before, double Ceiling)> Over(IReadOnlyDictionary<string, Cost> actual,
        IReadOnlyDictionary<string, Cost> recorded, Func<Cost, double?> value, double slack, double floor) =>
        actual
            .Select(a => (Name: a.Key, Now: value(a.Value) ?? 0, Before: value(recorded.GetValueOrDefault(a.Key) ?? new Cost(null, null)) ?? 0))
            .Select(x => (x.Name, x.Now, x.Before, Ceiling: x.Before * (1 + slack) + (x.Name == Total ? 0 : floor * (value(recorded[Total]) ?? 0))))
            .Where(x => x.Now > x.Ceiling)
            .OrderByDescending(x => x.Now - x.Ceiling)
            .ToList();

    public static string Message(IReadOnlyList<string> failures) =>
        "Custo por sistema fora do teto:\n" + string.Join("\n", failures) + "\nOnde foi: bash scripts/profile.sh. Regra e como gravar: docs/domain/system-costs.md.";

    /// <summary>Sem camadas a alocação é a mesma em qualquer máquina e com qualquer vizinho: é como ela é gravada e conferida.</summary>
    public static bool OptimizedFromTheStart => Environment.GetEnvironmentVariable(TieredCompilationVariable) == "0";

    /// <summary>O modo do JIT vai junto do número: em camadas, a chamada tardia de um caminho novo vira custo (AD-186).</summary>
    public static string JitMode => OptimizedFromTheStart
        ? "sem camadas"
        : $"em camadas, TC_CallCountingDelayMs={Environment.GetEnvironmentVariable("DOTNET_TC_CallCountingDelayMs") ?? "padrão"}";

    public static string BaselinePath() => Path.Combine(Path.GetDirectoryName(WakeEffectRatchet.BaselinePath())!, "system-costs.json");

    public static IReadOnlyDictionary<string, Cost> Recorded(int population) =>
        Load().TryGetValue(Key(population), out var costs) ? costs
            : throw new InvalidOperationException($"sem custo por sistema de {population} NPCs em system-costs.json ({RecordVariable}=1)");

    /// <summary>Grava o tempo ou os bytes medidos (cada um tem o seu modo de JIT), mas nunca sobe um teto. Os bytes ficam no menor; o tempo só desce quando
    /// a queda passa da folga, porque entre modelos de processador ele varia ~28% e a máquina mais rápida apertaria o teto das outras. Sistema novo
    /// entra com o que mediu; o que saiu do motor sai do arquivo. Subir é edição à mão, com o motivo no PR.</summary>
    public static void Record(int population, Sample sample, bool bytesOnly = false)
    {
        var all = Load();
        all[Key(population)] = Tighten(sample.Systems, all.GetValueOrDefault(Key(population)), bytesOnly);
        File.WriteAllText(BaselinePath(), JsonSerializer.Serialize(all, Json).ReplaceLineEndings("\n") + "\n");
    }

    public static SortedDictionary<string, Cost> Tighten(IReadOnlyDictionary<string, Cost> actual, IReadOnlyDictionary<string, Cost>? recorded, bool bytesOnly = false)
    {
        var kept = new SortedDictionary<string, Cost>(StringComparer.Ordinal);
        var gained = recorded is null ? [] : TimeGains(actual, recorded).ToHashSet();
        foreach (var (name, now) in actual)
        {
            var old = recorded?.GetValueOrDefault(name);
            double time = Math.Round(now.Time ?? 0, 5), bytes = Math.Round(now.BytesPerTick ?? 0, 1);
            kept[name] = bytesOnly ? new Cost(old?.Time, Math.Min(old?.BytesPerTick ?? bytes, bytes)) : new Cost(old?.Time is { } before && !gained.Contains(name) ? before : time, old?.BytesPerTick);
        }

        return kept;
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static SortedDictionary<string, SortedDictionary<string, Cost>> Load() =>
        File.Exists(BaselinePath()) ? JsonSerializer.Deserialize<SortedDictionary<string, SortedDictionary<string, Cost>>>(File.ReadAllText(BaselinePath()))! : [];

    private static string Key(int population) => population.ToString(CultureInfo.InvariantCulture);
}
