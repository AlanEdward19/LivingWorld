using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Population.Archive;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.LongRunning.Population;

/// <summary>#156: a ficha criminal, as lembranças de passeio e o saber do emigrado saem do mundo com quem vai para o arquivo frio. O par de controle
/// devolve essas linhas a cada arquivamento (como era antes): 20 anos depois, a única diferença entre os dois mundos são elas.</summary>
public class ArchivedBooksTests
{
    private const int Years = 20;

    [Fact]
    [Trait("Category", "Scenario")]
    public void Dropping_the_books_of_the_archived_changes_nothing_else_in_the_world()
    {
        WorldState compacted = null!, kept = null!;
        var keeper = new KeepsTheBooks();
        Parallel.Invoke(
            () => compacted = Run(ScenarioRunner.DefaultSystems()),
            () => kept = Run(ScenarioRunner.DefaultSystems().Select(s => s is ColdArchiveSystem ? keeper : s).ToArray()));

        Assert.True(keeper.Outings.Count > 0, "o controle precisa ter guardado alguma linha de arquivado");
        Assert.DoesNotContain(compacted.Careers?.OutingsSeen ?? [], seen => compacted.ColdArchive.Lookup(seen.Npc) is not null);
        Assert.DoesNotContain(compacted.Crime?.Records ?? [], record => compacted.ColdArchive.Lookup(record.Npc) is not null);
        Assert.DoesNotContain(compacted.Invention?.Known ?? [], known => compacted.ColdArchive.Lookup(known.NpcId) is not null);
        Assert.NotEqual(WorldSnapshot.CanonicalHash(compacted), WorldSnapshot.CanonicalHash(kept));

        foreach (long id in kept.ColdArchive.AllNpcSummaries.Keys.Order()) kept.ForgetBooksOf(new NpcId(id));
        Assert.Equal(WorldSnapshot.CanonicalHash(compacted), WorldSnapshot.CanonicalHash(kept));
    }

    private static WorldState Run(IReadOnlyList<ISimulationSystem> systems)
    {
        var (world, _) = ScenarioRunner.Create(2);
        new WorldClock(systems).Run(world, Years * world.Calendar.HoursPerYear);
        return world;
    }

    private sealed class KeepsTheBooks : ISimulationSystem
    {
        private readonly ColdArchiveSystem _archive = new();

        public List<OutingSeen> Outings { get; } = [];

        public string Name => _archive.Name;

        public TickFrequency Frequency => _archive.Frequency;

        public void Tick(WorldState world, TickContext ctx)
        {
            var outings = world.Careers?.OutingsSeen?.ToList() ?? [];
            var records = world.Crime?.Records.ToList() ?? [];
            var known = world.Invention?.Known.ToList() ?? [];
            _archive.Tick(world, ctx);

            var lost = outings.Except(world.Careers?.OutingsSeen ?? []).ToList();
            if (lost.Count > 0)
            {
                Outings.AddRange(lost);
                world.CareersLedger().OutingsSeen = outings;
                world.CareersChanged();
            }

            if (world.Invention is { } invention && invention.Known.Count != known.Count)
            {
                invention.Known.Clear();
                invention.Known.AddRange(known);
                invention.Touch();
            }

            if (world.Crime is { } crime && crime.Records.Count != records.Count)
            {
                crime.Records.Clear();
                crime.Records.AddRange(records);
            }
        }
    }
}
