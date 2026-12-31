using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Tests.Shared.Performance;

/// <summary>Catraca do custo de gravar um snapshot (#156), no mundo do sensor de escala (seed 42) com um mês de vida, base
/// gravada, e mais um mês. Duas réguas em <c>tests/baselines/snapshot-cost.json</c>:
/// <list type="bullet">
/// <item><b>Trabalho por seção</b> (bytes serializados, resumidos, comparados e codificados), tamanho do bloco e fração do
/// diff de 30 dias sobre o completo. Determinística: roda no gate e nomeia a seção culpada.</item>
/// <item><b>Relógio e alocação.</b> O relógio é a razão contra um trabalho fixo do .NET (<see cref="Yardstick"/>), medido em
/// rodadas alternadas, para o número não depender da máquina, pela rodada mais rápida. Roda na fase quieta (<c>Category=Timing</c>).</item>
/// </list>
/// #947: congelar o mundo é o que o relógio espera; o resto corre ao lado. As duas réguas julgam também só essa parte, senão um trabalho que
/// migra para ela para o mundo por mais tempo com a mesma soma.
/// Subir além da folga reprova; o trabalho que desce além dela pede para regravar de propósito.</summary>
public static class SnapshotCostRatchet
{
    /// <summary>Regrava as duas populações: <c>LW_RECORD_SNAPSHOT_COST=1</c>. <c>=wait</c> grava só a espera do relógio e o pico de
    /// memória (#947), sem tocar nos outros números.</summary>
    public const string RecordVariable = "LW_RECORD_SNAPSHOT_COST";

    /// <summary>Folga do trabalho de uma seção. O mundo muda um pouco a cada PR; dobrar o trabalho de uma seção (+100%, ou
    /// +50% se só uma de duas etapas dobrar) fica longe dela.</summary>
    public const double SectionTolerance = 0.25;

    /// <summary>Folga do trabalho somado, do tamanho do bloco e da fração do diff.</summary>
    public const double TotalTolerance = 0.10;

    /// <summary>Seção abaixo desta parcela do trabalho gravado não é julgada sozinha: poucos KB oscilam sem ser custo.</summary>
    public const double SmallSectionShare = 0.01;

    /// <summary>Folga da alocação: os buffers vêm do pool e a mediana de rodadas varia menos de 2%.</summary>
    public const double AllocationTolerance = 0.10;

    /// <summary>Folga do relógio. #583: a razão é a mediana das rodadas, cada uma contra o trabalho fixo medido logo antes e logo depois
    /// dela. O mesmo código fica em ±4% entre processos; a rodada mais rápida de cada lado chegava a passar da folga sozinha.</summary>
    public const double ClockTolerance = 0.25;

    private const long OneMonthTicks = 30 * 24;
    private const int Rounds = 33;

    /// <summary><paramref name="FreezeBytes"/>: a parte do trabalho feita com o relógio do mundo parado.</summary>
    public sealed record Work(Dictionary<string, long> BySection, long BlockBytes, long FreezeBytes = 0);

    /// <summary><paramref name="FreezeRatio"/>: o tempo com o relógio do mundo parado, contra o mesmo trabalho fixo.</summary>
    public sealed record Clock(double Millis, double YardstickRatio, double AllocatedBytes, double FreezeRatio = 0);

    /// <summary><paramref name="PendingPeakBytes"/>: a memória que uma gravação chega a ocupar enquanto o mundo segue (<see cref="MeasurePendingPeak"/>).</summary>
    public sealed record Write(Work Work, Clock Clock, long PendingPeakBytes = 0);

    public sealed record Sample(Write Full, Write Delta)
    {
        public double DeltaOverFull => (double)Delta.Work.BlockBytes / Full.Work.BlockBytes;
    }

    /// <summary>O mundo aquecido e a base do diff. O mapa e as regras já estão no cache, como em toda gravação menos a 1ª.</summary>
    public static (WorldState World, SnapshotBase Base) Prepare(int population)
    {
        var (world, clock) = ScaleScenarioFixture.CreateWorld(42, population);
        clock.Run(world, OneMonthTicks);
        var snapshotBase = PositionalSnapshot.Write(world, null).NewBase!;
        clock.Run(world, OneMonthTicks);
        return (world, snapshotBase);
    }

    /// <summary><paramref name="encodeWhileFrozen"/> é o par de mutação da #947: a codificação migra para o trecho que o relógio espera, com a mesma soma.</summary>
    public static Work MeasureWork(WorldState world, SnapshotBase? deltaBase, Action<SnapshotWorkMeterHandle>? extra = null, bool encodeWhileFrozen = false)
    {
        var meter = new SnapshotWorkMeter();
        using var frozen = PositionalSnapshot.Freeze(world, deltaBase, meter);
        long waited = meter.Total;
        var block = frozen.Encode(parallel: false).Block;
        if (encodeWhileFrozen) waited = meter.Total;
        extra?.Invoke(new SnapshotWorkMeterHandle(world, meter));
        return new Work(new Dictionary<string, long>(meter.BySection), block.Length, waited);
    }

    /// <summary>#947: o máximo de memória que uma gravação ocupa do congelamento ao bloco pronto, além do mundo: os buffers do pool que ela segura ao mesmo
    /// tempo, contados um a um, mais tudo o que aloca fora dele, como se nada fosse solto antes do fim. É um teto do pico, e não depende do coletor.</summary>
    public static long MeasurePendingPeak(WorldState world, SnapshotBase? deltaBase)
    {
        Encode(world, deltaBase); // o cache das propriedades frias e o código já quentes, como no jogo
        using var pool = new PoolWatch();
        long before = GC.GetAllocatedBytesForCurrentThread();
        Encode(world, deltaBase);
        return pool.Peak + GC.GetAllocatedBytesForCurrentThread() - before - pool.Created;
    }

    /// <summary>Os buffers do <c>ArrayPool</c> alugados e devolvidos nesta thread, pelos avisos do próprio .NET.</summary>
    private sealed class PoolWatch : System.Diagnostics.Tracing.EventListener
    {
        private const int Rented = 1, Allocated = 2, Returned = 3;
        private readonly int _thread = Environment.CurrentManagedThreadId;
        private readonly Dictionary<int, int> _held = [];
        private long _now;

        public long Peak { get; private set; }

        /// <summary>O que o pool precisou criar: já conta em <see cref="Peak"/>.</summary>
        public long Created { get; private set; }

        protected override void OnEventSourceCreated(System.Diagnostics.Tracing.EventSource source)
        {
            if (source.Name == "System.Buffers.ArrayPoolEventSource") EnableEvents(source, System.Diagnostics.Tracing.EventLevel.Verbose);
        }

        protected override void OnEventWritten(System.Diagnostics.Tracing.EventWrittenEventArgs data)
        {
            if (_held is null || Environment.CurrentManagedThreadId != _thread || data.Payload is not { Count: >= 2 } payload) return;
            int id = (int)payload[0]!, size = (int)payload[1]!;
            if (data.EventId == Rented) { _held[id] = size; _now += size; Peak = Math.Max(Peak, _now); }
            else if (data.EventId == Allocated) Created += size;
            else if (data.EventId == Returned && _held.Remove(id, out int held)) _now -= held;
        }
    }

    /// <summary>Para o par de mutação: refaz a gravação inteira com o mesmo medidor e fica só com uma seção, como um caminho
    /// de código que passasse a serializar e codificar aquela seção duas vezes.</summary>
    public sealed class SnapshotWorkMeterHandle
    {
        private readonly WorldState _world;
        private readonly SnapshotWorkMeter _meter;

        internal SnapshotWorkMeterHandle(WorldState world, SnapshotWorkMeter meter) => (_world, _meter) = (world, meter);

        public void EncodeAgain(string section)
        {
            var again = new SnapshotWorkMeter();
            using var frozen = PositionalSnapshot.Freeze(_world, null, again);
            frozen.Encode(parallel: false);
            _meter.Add(section, again.BySection[section]);
        }
    }

    public static (Clock Full, Clock Delta) MeasureClock(WorldState world, SnapshotBase snapshotBase, bool encodeWhileFrozen = false)
    {
        var yardstick = new Yardstick();
        for (int i = 0; i < 2; i++) { Encode(world, null); Encode(world, snapshotBase); yardstick.Run(); } // aquece código e pools

        var full = new List<(double, double, double)>();
        var delta = new List<(double, double, double)>();
        var fixedWork = new List<double>();
        for (int round = 0; round < Rounds; round++)
        {
            fixedWork.Add(TimeOf(yardstick.Run).Millis);
            full.Add(TimeOfWrite(world, null, encodeWhileFrozen));
            delta.Add(TimeOfWrite(world, snapshotBase, encodeWhileFrozen));
        }

        fixedWork.Add(TimeOf(yardstick.Run).Millis); // a última rodada também tem trabalho fixo dos dois lados
        Clock Of(List<(double Millis, double Allocated, double Waited)> rounds)
        {
            // a máquina muda de velocidade no meio da medida: cada gravação se compara com a vizinhança dela
            double Ratio(Func<(double Millis, double Allocated, double Waited), double> time) =>
                Math.Round(Median(rounds.Select((r, i) => 2 * time(r) / (fixedWork[i] + fixedWork[i + 1]))), 4);
            return new Clock(Math.Round(rounds.Min(r => r.Millis), 2), Ratio(r => r.Millis), Math.Round(Median(rounds.Select(r => r.Allocated))), Ratio(r => r.Waited));
        }

        return (Of(full), Of(delta));
    }

    // Numa thread só: a mesma conta em qualquer número de núcleos (na produção os hashes correm ao lado do bloco).
    private static void Encode(WorldState world, SnapshotBase? deltaBase)
    {
        using var frozen = PositionalSnapshot.Freeze(world, deltaBase);
        frozen.Encode(parallel: false);
    }

    /// <summary>Uma gravação inteira e, dentro dela, o tempo até o mundo poder seguir.</summary>
    private static (double Millis, double Allocated, double Waited) TimeOfWrite(WorldState world, SnapshotBase? deltaBase, bool encodeWhileFrozen)
    {
        double waited = 0;
        var (millis, allocated) = TimeOf(() =>
        {
            long start = Stopwatch.GetTimestamp();
            using var frozen = PositionalSnapshot.Freeze(world, deltaBase);
            if (encodeWhileFrozen) frozen.Encode(parallel: false);
            waited = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (!encodeWhileFrozen) frozen.Encode(parallel: false);
        });
        return (millis, allocated, waited);
    }

    private static (double Millis, double Allocated) TimeOf(Action action)
    {
        GC.Collect();
        long before = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        action();
        watch.Stop();
        return (watch.Elapsed.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        return sorted[sorted.Length / 2];
    }

    /// <summary>Trabalho fixo com a mesma receita da gravação (JSON lido, SHA-256, Brotli), sobre dados fixos e só com o que
    /// vem do .NET: mede a máquina, nunca o nosso código.</summary>
    private sealed class Yardstick
    {
        private readonly byte[] _json;
        private readonly byte[] _compressed;

        public Yardstick()
        {
            var rows = Enumerable.Range(0, 20_000).Select(i => new { Id = i, Nome = $"linha {i % 97}", Valor = i * 0.37, Dia = i % 30 });
            _json = JsonSerializer.SerializeToUtf8Bytes(rows);
            _compressed = new byte[BrotliEncoder.GetMaxCompressedLength(_json.Length)];
        }

        public void Run()
        {
            for (int i = 0; i < 2; i++)
            {
                using var document = JsonDocument.Parse(_json);
                foreach (var row in document.RootElement.EnumerateArray())
                    foreach (var field in row.EnumerateObject()) _ = field.Value.ValueKind;
                SHA256.HashData(_json);
                BrotliEncoder.TryCompress(_json, _compressed, out _, quality: 4, window: 22);
            }
        }
    }

    /// <summary>Motivos de reprovação do trabalho determinístico; vazio = dentro da folga.</summary>
    public static IReadOnlyList<string> WorkVerdict(string write, Work actual, Work recorded)
    {
        var failures = new List<string>();
        long recordedTotal = recorded.BySection.Values.Sum(), actualTotal = actual.BySection.Values.Sum();
        foreach (var section in actual.BySection.Keys.Union(recorded.BySection.Keys).Order(StringComparer.Ordinal))
        {
            long now = actual.BySection.GetValueOrDefault(section), before = recorded.BySection.GetValueOrDefault(section);
            if (Math.Max(now, before) < SmallSectionShare * recordedTotal) continue;
            Judge(failures, $"{write}: trabalho da seção {section} (bytes)", now, before, SectionTolerance);
        }

        Judge(failures, $"{write}: trabalho somado (bytes)", actualTotal, recordedTotal, TotalTolerance);
        Judge(failures, $"{write}: bloco (bytes)", actual.BlockBytes, recorded.BlockBytes, TotalTolerance);
        Judge(failures, $"{write}: trabalho com o relógio parado (bytes)", actual.FreezeBytes, recorded.FreezeBytes, TotalTolerance);
        return failures;
    }

    /// <summary>Relógio e alocação: só a subida reprova (a descida do relógio pode ser a máquina).</summary>
    public static IReadOnlyList<string> ClockVerdict(string write, Clock actual, Clock recorded)
    {
        var failures = new List<string>();
        Judge(failures, $"{write}: tempo sobre o trabalho fixo", actual.YardstickRatio, recorded.YardstickRatio, ClockTolerance, dropFails: false);
        Judge(failures, $"{write}: relógio parado sobre o trabalho fixo", actual.FreezeRatio, recorded.FreezeRatio, ClockTolerance, dropFails: false);
        Judge(failures, $"{write}: alocação (bytes)", actual.AllocatedBytes, recorded.AllocatedBytes, AllocationTolerance, dropFails: false);
        return failures;
    }

    public static void Judge(List<string> failures, string what, double actual, double recorded, double tolerance, bool dropFails = true)
    {
        string numbers = string.Create(CultureInfo.InvariantCulture, $"{actual:0.####} contra {recorded:0.####} gravado, folga {tolerance:P0}");
        if (actual > recorded * (1 + tolerance)) failures.Add($"{what} subiu: {numbers}");
        else if (dropFails && actual < recorded * (1 - tolerance))
            failures.Add($"{what} desceu: {numbers}. Regrave de propósito ({RecordVariable}=1 bash scripts/test.sh " +
                         "--project longrunning --heavy --filter Record_snapshot_cost) para o ganho não se perder");
    }

    public static void AssertWork(int population)
    {
        var (world, snapshotBase) = Prepare(population);
        var recorded = Recorded(population);
        var full = MeasureWork(world, null);
        var delta = MeasureWork(world, snapshotBase);
        var failures = new List<string>();
        failures.AddRange(WorkVerdict("completa", full, recorded.Full.Work));
        failures.AddRange(WorkVerdict("com diff", delta, recorded.Delta.Work));
        Judge(failures, "fração do diff de 30 dias sobre o completo", (double)delta.BlockBytes / full.BlockBytes, recorded.DeltaOverFull, TotalTolerance);
        Judge(failures, "completa: pico de memória (bytes)", MeasurePendingPeak(world, null), recorded.Full.PendingPeakBytes, AllocationTolerance, dropFails: false);
        Judge(failures, "com diff: pico de memória (bytes)", MeasurePendingPeak(world, snapshotBase), recorded.Delta.PendingPeakBytes, AllocationTolerance, dropFails: false);
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    public static void AssertClock(int population)
    {
        var (world, snapshotBase) = Prepare(population);
        var recorded = Recorded(population);
        var (full, delta) = MeasureClock(world, snapshotBase);
        var failures = ClockVerdict("completa", full, recorded.Full.Clock).Concat(ClockVerdict("com diff", delta, recorded.Delta.Clock)).ToList();
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    public static Sample Recorded(int population) =>
        JsonSerializer.Deserialize<Dictionary<string, Sample>>(File.ReadAllText(BaselinePath()))!
            .GetValueOrDefault(population.ToString(CultureInfo.InvariantCulture))
        ?? throw new InvalidOperationException($"{population} ausente em snapshot-cost.json");

    public static void Record(bool waitOnly, params int[] populations)
    {
        var samples = new SortedDictionary<int, Sample>();
        foreach (int population in populations)
        {
            var (world, snapshotBase) = Prepare(population);
            Work full = MeasureWork(world, null), delta = MeasureWork(world, snapshotBase);
            var (fullClock, deltaClock) = MeasureClock(world, snapshotBase);
            samples[population] = new Sample(new Write(full, fullClock, MeasurePendingPeak(world, null)), new Write(delta, deltaClock, MeasurePendingPeak(world, snapshotBase)));
            if (!waitOnly) continue;
            var (old, now) = (Recorded(population), samples[population]);
            static Write Keep(Write before, Write now) => new(before.Work with { FreezeBytes = now.Work.FreezeBytes }, before.Clock with { FreezeRatio = now.Clock.FreezeRatio }, now.PendingPeakBytes);
            samples[population] = new Sample(Keep(old.Full, now.Full), Keep(old.Delta, now.Delta));
        }

        File.WriteAllText(BaselinePath(), JsonSerializer.Serialize(samples, new JsonSerializerOptions { WriteIndented = true }) + "\n");
    }

    private static string BaselinePath() =>
        Path.Combine(Path.GetDirectoryName(WakeEffectRatchet.BaselinePath())!, "snapshot-cost.json");
}
