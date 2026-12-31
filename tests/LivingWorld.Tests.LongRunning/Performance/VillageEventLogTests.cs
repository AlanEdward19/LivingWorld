using System.Globalization;
using System.Text;
using System.Text.Json;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;
using LivingWorld.Tests.Shared.Performance;
using Xunit.Abstractions;

namespace LivingWorld.Tests.LongRunning.Performance;

/// <summary>#97: o event log de 10 anos da vila padrão (gravação mensal, já compactado), por origem e tipo, média de 4 seeds, em
/// <c>tests/baselines/event-log-village.json</c>. Responde se a fauna ainda enche o log no começo do mundo e não deixa o log
/// crescer calado: um evento por hora ou por bicho a mais passa do teto. Leva cerca de
/// 30 s em 4 núcleos (as 4 sementes correm juntas; 1 min 45 s de processador).</summary>
[Trait("Category", "Scenario")]
public class VillageEventLogTests(VillageEventLogTests.Decade decade, ITestOutputHelper output) : IClassFixture<VillageEventLogTests.Decade>
{
    private const string RecordVariable = "LW_RECORD_VILLAGE_EVENT_LOG";
    private const int Years = 10;
    private static readonly ulong[] Seeds = [42, 7, 1, 2];

    /// <summary>Folga sobre a média gravada. Entre seeds o log varia ±15%; a média de 4 fica bem dentro.</summary>
    private const double Tolerance = 0.25;

    /// <summary>Teto do log inteiro por ano de vila: 5% dos ~1,6 MB por ano que os blocos ocupam. Acima disso vale agregar mais tipos.</summary>
    private const double BytesPerYearCeiling = 80_000;

    /// <summary>Queda que pede regravar: o ganho fica no teto em vez de virar folga.</summary>
    private const double TightenAt = 0.05;

    public sealed record Line(double Events, double Bytes);

    /// <summary>Por ano de mundo, média das seeds. <see cref="RawEvents"/> é o que os sistemas emitiram, antes da compactação.</summary>
    public sealed record Log(SortedDictionary<string, Line> ByOrigin, double[] FaunaEventsByYear, double RawEvents)
    {
        public double Events => ByOrigin.Values.Sum(l => l.Events);
        public double Bytes => ByOrigin.Values.Sum(l => l.Bytes);
        public double FaunaBytes => ByOrigin.Where(o => o.Key.StartsWith(Fauna, StringComparison.Ordinal)).Sum(o => o.Value.Bytes);
    }

    private const string Fauna = "fauna-lifecycle/";

    public sealed class Decade
    {
        public Log Mean { get; } = Run();
    }

    [Fact]
    public void Ten_years_of_the_default_village_stay_within_the_recorded_event_log()
    {
        if (Environment.GetEnvironmentVariable(RecordVariable) == "1")
            File.WriteAllText(BaselinePath(), JsonSerializer.Serialize(decade.Mean, new JsonSerializerOptions { WriteIndented = true }) + "\n");
        var recorded = JsonSerializer.Deserialize<Log>(File.ReadAllText(BaselinePath()))!;
        output.WriteLine(Describe(decade.Mean));

        string? failure = Verdict("bytes", decade.Mean.Bytes, recorded.Bytes) ?? Verdict("eventos", decade.Mean.Events, recorded.Events);
        Assert.True(failure is null, $"{failure}\n{Describe(decade.Mean)}\ncontra {Describe(recorded)}");
        Assert.True(decade.Mean.Bytes <= BytesPerYearCeiling, Describe(decade.Mean));
    }

    /// <summary><c>null</c> dentro da folga; senão, o motivo. Encolher mais de 5% também reprova, para o teto acompanhar o ganho.</summary>
    private static string? Verdict(string what, double actual, double recorded)
    {
        if (actual > recorded * (1 + Tolerance)) return $"O log cresceu em {what}: ache o que passou a registrar.";
        if (actual < recorded * (1 - TightenAt))
            return $"O log encolheu em {what}: aperte o teto ({RecordVariable}=1 bash scripts/test.sh --project longrunning --filter VillageEventLog).";
        return null;
    }

    [Theory]
    [InlineData(1.0, null)]
    [InlineData(0.96, null)]
    [InlineData(0.94, "encolheu")]
    [InlineData(1.24, null)]
    [InlineData(1.26, "cresceu")]
    public void The_ceiling_asks_to_be_lowered_when_the_log_shrinks(double ratio, string? reason)
    {
        string? verdict = Verdict("bytes", 1000 * ratio, 1000);
        if (reason is null) Assert.Null(verdict);
        else Assert.Contains(reason, verdict);
    }

    /// <summary>O transitório das centenas de milhares de eventos de bicho sumiu: o primeiro ano não passa do dobro dos outros.</summary>
    [Fact]
    public void Fauna_does_not_flood_the_log_when_the_world_begins()
    {
        double first = decade.Mean.FaunaEventsByYear[0], later = decade.Mean.FaunaEventsByYear.Skip(1).Average();
        Assert.True(later > 0, "a fauna não registrou nada: o filtro por origem está errado");
        Assert.True(first <= 2 * later, string.Create(CultureInfo.InvariantCulture, $"fauna: {first:F0} eventos no 1º ano, {later:F0} por ano depois"));
    }

    /// <summary>Par de mutação: o mesmo log sem a compactação mensal passa do teto.</summary>
    [Fact]
    public void Without_the_monthly_compaction_the_log_would_fail() =>
        Assert.True(decade.Mean.RawEvents > decade.Mean.Events * (1 + Tolerance), $"cru {decade.Mean.RawEvents:F0}, compactado {decade.Mean.Events:F0}");

    private static string Describe(Log log) => string.Create(CultureInfo.InvariantCulture,
        $"{log.Events:F0} eventos e {log.Bytes:F0} bytes por ano ({log.RawEvents:F0} antes de compactar); fauna {100 * log.FaunaBytes / log.Bytes:F0}% dos bytes; maiores: ")
        + string.Join(", ", log.ByOrigin.OrderByDescending(o => o.Value.Bytes).Take(5).Select(o => string.Create(CultureInfo.InvariantCulture, $"{o.Key} {o.Value.Bytes:F0}")));

    private static Log Run()
    {
        var runs = ParallelSeeds.Map(Seeds, RunOne);

        var byOrigin = new SortedDictionary<string, Line>(StringComparer.Ordinal);
        foreach (string origin in runs.SelectMany(r => r.ByOrigin.Keys).Distinct())
            byOrigin[origin] = new Line(
                Math.Round(runs.Sum(r => r.ByOrigin.GetValueOrDefault(origin)?.Events ?? 0) / Seeds.Length, 2),
                Math.Round(runs.Sum(r => r.ByOrigin.GetValueOrDefault(origin)?.Bytes ?? 0) / Seeds.Length, 1));
        return new Log(
            byOrigin,
            [.. Enumerable.Range(0, Years).Select(y => Math.Round(runs.Average(r => r.FaunaEventsByYear[y]), 1))],
            Math.Round(runs.Average(r => r.RawEvents)));
    }

    private static Log RunOne(ulong seed)
    {
        var (world, _) = ScenarioRunner.Create(seed);
        var sink = new BufferingWorldEventSink();
        var clock = new WorldClock(ScenarioRunner.DefaultSystems(), sink: sink);
        var lines = new SortedDictionary<string, Line>(StringComparer.Ordinal);
        double[] fauna = new double[Years];
        long raw = 0;
        for (int year = 0; year < Years; year++)
            for (long hour = 0; hour < world.Calendar.HoursPerYear; hour += world.Calendar.HoursPerMonth)
            {
                clock.Run(world, world.Calendar.HoursPerMonth);
                var emitted = sink.DrainAll();
                raw += emitted.Count;
                foreach (var evt in EventLogCompactor.Compact(emitted, world.Calendar))
                {
                    string origin = $"{evt.SourceSystem}/{evt.Kind}";
                    var line = lines.GetValueOrDefault(origin) ?? new Line(0, 0);
                    int bytes = Encoding.UTF8.GetByteCount(evt.Payload) + Encoding.UTF8.GetByteCount(evt.SourceSystem) + Encoding.UTF8.GetByteCount(evt.Kind.ToString());
                    lines[origin] = new Line(line.Events + 1.0 / Years, line.Bytes + (double)bytes / Years);
                    if (origin.StartsWith(Fauna, StringComparison.Ordinal)) fauna[year]++;
                }
            }

        return new Log(lines, fauna, (double)raw / Years);
    }

    private static string BaselinePath() =>
        Path.Combine(Path.GetDirectoryName(WakeEffectRatchet.BaselinePath())!, "event-log-village.json");
}
