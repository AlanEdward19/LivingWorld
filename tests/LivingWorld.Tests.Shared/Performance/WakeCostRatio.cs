using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace LivingWorld.Tests.Shared.Performance;

/// <summary>#153: quanto o custo por despertar cresce com a população: a razão entre os µs por despertar de 5.000 e de 1.000 pessoas, em
/// <c>tests/baselines/wake-cost-ratio.json</c>. A razão vem dos dois mundos medidos na mesma máquina, em vezes alternadas de poucos dias, então a velocidade
/// da máquina se cancela. Os bytes por despertar são quase exatos e ficam ao lado: eles não crescem com a população.</summary>
public static class WakeCostRatio
{
    public const string RecordVariable = "LW_RECORD_WAKE_COST_RATIO";

    /// <summary>Folga do tempo: o que sobra de ruído depois de cancelar a máquina. Um trabalho por tick proporcional aos vivos aparece nos bytes ou passa disto.</summary>
    public const double TimeTolerance = 0.25;

    public const double BytesTolerance = 0.15;

    private const int WarmupTicks = 240, TicksPerDay = 24, Turns = 4, DaysPerTurn = 4;

    /// <summary>Quantas vezes o despertar a 5.000 pessoas custa o de 1.000, e os µs e bytes por despertar que deram a razão.</summary>
    public sealed record Sample(double MicrosRatio, double BytesRatio, double MicrosAtSmall, double MicrosAtLarge);

    public static Sample Measure()
    {
        var small = Prepare(ScaleScenarioFixture.PopulationSmall);
        var large = Prepare(ScaleScenarioFixture.PopulationLarge);
        for (int turn = 0; turn < Turns; turn++)
        {
            small.RunTurn();
            large.RunTurn();
        }

        double smallMicros = small.FastestMicros(), largeMicros = large.FastestMicros();
        return new Sample(
            Math.Round(largeMicros / smallMicros, 3), Math.Round(large.MedianBytes() / small.MedianBytes(), 3),
            Math.Round(smallMicros, 2), Math.Round(largeMicros, 2));
    }

    /// <summary><c>null</c> dentro da folga; senão, o motivo. Só subir reprova: descer é ganho.</summary>
    public static string? Verdict(Sample actual, Sample recorded)
    {
        string numbers = string.Create(CultureInfo.InvariantCulture,
            $"tempo {actual.MicrosRatio:F2}x contra {recorded.MicrosRatio:F2}x, bytes {actual.BytesRatio:F2}x contra {recorded.BytesRatio:F2}x (5.000 sobre 1.000 pessoas)");
        if (actual.BytesRatio > recorded.BytesRatio * (1 + BytesTolerance)) return $"O despertar passou a alocar mais com a população: {numbers}.";
        if (actual.MicrosRatio > recorded.MicrosRatio * (1 + TimeTolerance)) return $"O custo por despertar passou a crescer mais com a população: {numbers}. Ache o que percorre todos os vivos (scripts/profile.sh).";
        return null;
    }

    public static Sample Recorded() => JsonSerializer.Deserialize<Sample>(File.ReadAllText(BaselinePath()))!;

    public static void Record(Sample sample) =>
        File.WriteAllText(BaselinePath(), JsonSerializer.Serialize(sample, new JsonSerializerOptions { WriteIndented = true }) + "\n");

    private static Run Prepare(int population)
    {
        var (world, clock) = ScaleScenarioFixture.CreateWorld(42, population);
        clock.Run(world, WarmupTicks);
        return new Run(world, clock);
    }

    private static string BaselinePath() => Path.Combine(Path.GetDirectoryName(WakeEffectRatchet.BaselinePath())!, "wake-cost-ratio.json");

    private sealed class Run(LivingWorld.Simulation.Core.WorldState world, LivingWorld.Simulation.Core.WorldClock clock)
    {
        private readonly List<double> _micros = [], _bytes = [];

        // o primeiro dia da vez não conta: o que o motor guarda por fio, do último mundo visto, enche de novo
        public void RunTurn()
        {
            clock.Run(world, TicksPerDay);
            for (int day = 1; day < DaysPerTurn; day++) RunDay();
        }

        private void RunDay()
        {
            world.WakeCounters.Reset();
            long bytes = GC.GetAllocatedBytesForCurrentThread(), started = Stopwatch.GetTimestamp();
            clock.Run(world, TicksPerDay);
            double micros = Stopwatch.GetElapsedTime(started).TotalMicroseconds;
            long wakes = Math.Max(1, world.WakeCounters.Wakes);
            _bytes.Add((GC.GetAllocatedBytesForCurrentThread() - bytes) / (double)wakes);
            _micros.Add(micros / wakes);
        }

        // a mediana dos dias: a tabela que dobra de tamanho num deles não conta como custo de cada despertar
        public double MedianBytes() => _bytes.Order().ElementAt(_bytes.Count / 2);

        // o dia mais rápido: outro processo na máquina só atrasa, e a mediana ia de 1,61 a 1,93 na mesma árvore
        public double FastestMicros() => _micros.Min();
    }
}
