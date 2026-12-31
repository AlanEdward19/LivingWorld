using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Performance;

namespace LivingWorld.Tests.Unit.Snapshot;

/// <summary>#156: o trabalho de gravar um snapshot a 1.000 NPCs (por seção), o tamanho do bloco e a fração do diff presos a
/// uma catraca no gate. Determinístico; relógio, alocação e os 5.000 ficam no LongRunning.</summary>
public class SnapshotCostRatchetTests
{
    private const int Small = ScaleScenarioFixture.PopulationSmall;

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_work_of_a_write_at_one_thousand_stays_on_the_ratchet() => SnapshotCostRatchet.AssertWork(Small);

    [Fact]
    [Trait("Speed", "Slow")]
    public void Encoding_one_section_twice_fails_the_ratchet_and_names_the_section()
    {
        var (world, _) = SnapshotCostRatchet.Prepare(Small);
        var recorded = SnapshotCostRatchet.Recorded(Small).Full.Work;

        foreach (string section in new[] { nameof(WorldState.Relationships), nameof(WorldState.Npcs), nameof(WorldState.Weather) })
        {
            var doubled = SnapshotCostRatchet.MeasureWork(world, null, meter => meter.EncodeAgain(section));
            var failures = SnapshotCostRatchet.WorkVerdict("completa", doubled, recorded);
            Assert.Contains(failures, f => f.Contains($"seção {section} ") && f.Contains("subiu"));
        }

        // #947: a mesma gravação com a codificação feita enquanto o relógio espera: a soma é igual, e só a régua da espera reprova.
        var moved = SnapshotCostRatchet.WorkVerdict("completa", SnapshotCostRatchet.MeasureWork(world, null, encodeWhileFrozen: true), recorded);
        Assert.Contains("relógio parado", Assert.Single(moved));
    }

    [Fact]
    public void The_verdict_fails_a_rise_asks_to_re_record_a_drop_and_lets_the_band_pass()
    {
        static List<string> Judge(double actual)
        {
            var failures = new List<string>();
            SnapshotCostRatchet.Judge(failures, "x", actual, 100, tolerance: 0.10);
            return failures;
        }

        Assert.Empty(Judge(109));
        Assert.Empty(Judge(91));
        Assert.Contains("subiu", Assert.Single(Judge(111)));
        Assert.Contains(SnapshotCostRatchet.RecordVariable, Assert.Single(Judge(89)));
    }
}
