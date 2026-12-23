using System.Globalization;
using System.Text.Json;
using LivingWorld.Simulation.Cities;

namespace LivingWorld.Tests.Shared.Performance;

/// <summary>#154: o que pôr as pessoas dentro dos prédios custa por hora, e quanto a planta guardada pesa por prédio, em
/// <c>tests/baselines/building-occupancy.json</c>. A alocação e o peso são quase exatos e têm catraca; o tempo fica registrado, para
/// ler ao lado, e não reprova (o relógio desta máquina varia ±15%).</summary>
public static class BuildingOccupancyCost
{
    public const string RecordVariable = "LW_RECORD_BUILDING_OCCUPANCY";

    /// <summary>Folga dos bytes. Gerar a planta a cada entrada, o defeito que o cache cura, multiplica a alocação.</summary>
    public const double Tolerance = 0.25;

    private const int WarmupTicks = 240, MeasuredTicks = 240;

    /// <summary>Por hora de mundo.</summary>
    public sealed record Cost(double MillisPerTick, double BytesPerTick);

    public sealed record Baseline(SortedDictionary<int, Cost> ByPopulation, double CacheBytesPerBuildingAtTenThousand);

    public static Cost Measure(int population) => Measure(population, WarmupTicks, MeasuredTicks);

    public static Cost Measure(int population, int warmupTicks, int measuredTicks)
    {
        var (world, clock) = ScaleScenarioFixture.CreateWorld(42, population);
        var system = SystemProfiler.Measure(world, clock, warmupTicks, measuredTicks).Systems
            .Single(s => s.Name == BuildingOccupancySystem.SystemName);
        return new Cost(Math.Round(system.Milliseconds / measuredTicks, 3), Math.Round((double)system.AllocatedBytes / measuredTicks));
    }

    /// <summary><c>null</c> dentro da folga; senão, o motivo. Descer além da folga também reprova, para o ganho ser gravado.</summary>
    public static string? Verdict(string what, double actual, double recorded)
    {
        string numbers = string.Create(CultureInfo.InvariantCulture, $"{what}: {actual:F0} bytes contra {recorded:F0} gravados, folga {Tolerance:P0}");
        if (actual > recorded * (1 + Tolerance)) return $"{numbers}. Subiu: ache o que passou a alocar (scripts/profile.sh).";
        if (actual < recorded * (1 - Tolerance)) return $"{numbers}. Desceu: regrave de propósito com {RecordVariable}=1.";
        return null;
    }

    public static Baseline Recorded() => JsonSerializer.Deserialize<Baseline>(File.ReadAllText(BaselinePath()))!;

    public static void Record(Baseline baseline) =>
        File.WriteAllText(BaselinePath(), JsonSerializer.Serialize(baseline, new JsonSerializerOptions { WriteIndented = true }) + "\n");

    private static string BaselinePath() =>
        Path.Combine(Path.GetDirectoryName(WakeEffectRatchet.BaselinePath())!, "building-occupancy.json");
}
