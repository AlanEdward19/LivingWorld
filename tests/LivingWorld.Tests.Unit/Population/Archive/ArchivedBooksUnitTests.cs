using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Archive;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Population.Archive;

/// <summary>#156: ao ir para o arquivo frio, a pessoa leva as linhas que só valiam para quem está no mundo (ficha criminal,
/// lembrança de lugar vazio, o que o emigrado sabia fazer). As dos outros ficam.</summary>
public class ArchivedBooksUnitTests
{
    [Fact]
    public void Archiving_someone_drops_their_rows_from_every_book_and_nobody_elses()
    {
        var (world, _) = ScenarioRunner.Create(1);
        var referenced = world.Npcs.SelectMany(n => new[] { n.MotherId, n.FatherId, n.Spouse, n.Mentor }).OfType<NpcId>().ToHashSet();
        var gone = world.Npcs.First(n => !referenced.Contains(n.Id));
        var living = world.Npcs.First(n => n.Id != gone.Id);
        if (gone.Household is { } home) world.FindHousehold(home)!.RemoveMember(gone.Id);
        foreach (var workplace in world.Workplaces) Assert.DoesNotContain(gone.Id, workplace.Employees);
        world.AliveNpcIndex.OnDied(gone);
        gone.Die(world.CurrentDate);
        foreach (long id in new[] { gone.Id.Value, living.Id.Value }.Order())
        {
            world.Crime!.EnsureRecord(id).Convictions = 1;
            (world.CareersLedger().OutingsSeen ??= []).Add(new OutingSeen { Npc = id, X = 1, Y = 1, GaveUpMs = 1 });
            world.Invention!.Learn(new KnownDesign(id, 7, 1000, DesignOrigin.Taught, 0));
        }

        new WorldClock([new ColdArchiveSystem()]).Run(world, (world.PerfRules.ColdArchiveAfterYears + 1L) * world.Calendar.HoursPerYear);

        Assert.NotNull(world.ColdArchive.Lookup(gone.Id.Value));
        Assert.Equal([living.Id.Value], world.Crime!.Records.Select(r => r.Npc));
        Assert.Equal([living.Id.Value], world.Careers!.OutingsSeen!.Select(o => o.Npc));
        Assert.Equal([living.Id.Value], world.Invention!.Known.Select(k => k.NpcId));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world))));
    }
}
