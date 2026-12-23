using LivingWorld.Domain.History;
using LivingWorld.Domain.History.Distortion;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Ecology;
using LivingWorld.Simulation.History;
using LivingWorld.Simulation.History.Books;
using LivingWorld.Simulation.History.Distortion;
using LivingWorld.Simulation.History.Queries;
using LivingWorld.Simulation.Narrative;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.History;

/// <summary>#856: a história é de gente. Bicho e planta têm numeração própria, e o que acontece com eles não entra na vida de ninguém.</summary>
public class PeopleHistoryTests
{
    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static WorldState NewWorld() => ScenarioRunner.Create(91, initialPopulation: 6, historyRules: HistoryRules.Default with { SkeletonSignificanceThreshold = 0.4 }).World;

    private static bool OfCreature(WorldEvent evt) => evt.SourceSystem is FaunaLifecycleSystem.SystemName or FloraLifecycleSystem.SystemName;

    [Fact]
    public void A_year_of_the_default_village_records_only_what_happened_to_people()
    {
        var sink = new Sink();
        var (world, clock) = ScenarioRunner.Create(1, historyRules: HistoryRules.Default with { SkeletonSignificanceThreshold = 0.4 });
        new WorldClock(clock.Systems, clock.MaxIterationsPerTick, sink).Run(world, world.Calendar.HoursPerYear);

        var creatures = sink.Events.Where(e => OfCreature(e) && e.Kind == WorldEventKind.Birth).ToList();
        Assert.NotEmpty(creatures); // teve cria no ano
        var ofPeople = sink.Events.Where(e => !OfCreature(e)).Select(e => (e.Tick, e.Kind, e.Payload)).ToHashSet();
        Assert.NotEmpty(world.Facts);
        Assert.All(world.Facts, f => Assert.Contains((f.Tick, f.Kind, f.Payload), ofPeople));
        Assert.Equal(world.Facts.Select(f => f.Id), Enum.GetValues<WorldEventKind>().SelectMany(world.HistoryIndex.ByKind).OrderBy(f => f.Value)); // e todo fato de gente é lido
    }

    [Theory]
    [InlineData(FaunaLifecycleSystem.SystemName, WorldEventKind.Birth, "1|2|3")]
    [InlineData(FaunaLifecycleSystem.SystemName, WorldEventKind.Death, "1")]
    [InlineData(FaunaLifecycleSystem.SystemName, WorldEventKind.Starvation, "1")]
    [InlineData(FloraLifecycleSystem.SystemName, WorldEventKind.Birth, "1|2")]
    [InlineData(FloraLifecycleSystem.SystemName, WorldEventKind.Death, "1")]
    public void A_litter_a_sprout_and_a_dead_animal_stay_in_the_log_and_out_of_history(string system, WorldEventKind kind, string payload)
    {
        var world = NewWorld();
        var sink = new Sink();
        var ctx = new TickContext(world, world.Rng, world.Scheduler, sink);
        ctx.LogEvent(kind, payload, system);
        Assert.Single(sink.Events);
        Assert.Empty(world.Facts);
        Assert.Equal("not_people", SignificanceCalculator.TryRecord(sink.Events[0], world, world.HistoryRules).Error);
    }

    [Fact]
    public void The_birth_of_a_person_names_the_child_the_mother_and_the_father_in_this_order()
    {
        var world = NewWorld();
        new TickContext(world, world.Rng, world.Scheduler).LogEvent(WorldEventKind.Birth, "3|1|2|0", "NatalitySystem");
        Assert.Equal([3L, 1L, 2L], Assert.Single(world.Facts).Participants.Select(p => p.Value));
    }

    /// <summary>Um mundo salvo antes da #856: a pessoa nasceu, um bicho e uma muda de mesmo número tiveram cria, e um bicho morreu depois dela.</summary>
    private static (WorldState World, Npc Person, List<FactId> OfCreatures) OldWorld()
    {
        var world = NewWorld();
        var person = world.Npcs[1];
        long id = person.Id.Value;
        var creatures = new List<FactId>();
        void Old(long tick, WorldEventKind kind, string payload, bool creature)
        {
            var fact = new Fact(world.NextFactIdAndAdvance(), tick, kind, payload.Split('|').Take(3).Select(p => new NpcId(long.Parse(p))).ToList(), person.City, 0.9, payload);
            world.AddFact(fact);
            if (creature) creatures.Add(fact.Id);
        }

        Old(1, WorldEventKind.Birth, $"{id}|{world.Npcs[2].Id.Value}|{world.Npcs[3].Id.Value}|0", creature: false);
        Old(5, WorldEventKind.Birth, $"{id}|900|901", creature: true); // ninhada
        Old(6, WorldEventKind.Birth, $"{id}|902", creature: true); // muda
        Old(7, WorldEventKind.Death, $"{id}", creature: true);
        Old(8, WorldEventKind.Starvation, $"{id}", creature: true);
        Old(9, WorldEventKind.Death, $"{world.NextNpcId + 5}", creature: true); // ninguém ainda teve esse número
        return (world, person, creatures);
    }

    [Fact]
    public void A_world_saved_before_opens_with_the_same_hash_and_nobody_reads_the_animals_in_it()
    {
        var (old, person, creatures) = OldWorld();
        var world = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(old));

        Assert.Equal(WorldSnapshot.CanonicalHash(old), WorldSnapshot.CanonicalHash(world));
        Assert.Equal(6, world.Facts.Count); // nada foi apagado
        var birth = Assert.Single(world.HistoryIndex.ByEntity(person.Id));
        Assert.DoesNotContain(birth, creatures);
        Assert.Equal([birth], NpcBiographyQuery.Timeline(world, person.Id).Value!.Select(f => f.Id));
        Assert.Equal([birth], WindowedHistoryAggregator.TopFacts(world, null, 0, 100, 10).Select(f => f.Id));
        Assert.Equal([birth.Value], HistoryTruthGateway.Skeleton(world, EngineScope.TryGrant("m", "m"), 0).Value!.Select(f => f.Id));
        var line = LineageQuery.ReconstructFrom(person.Id, world);
        Assert.Equal((1L, (long?)null), line.Value!.Generations[0] is var self ? (self.BirthTick!.Value, self.DeathTick) : default);
    }

    /// <summary>Relato antigo sobre uma ninhada: a cidade não o conta mais; e a morte da pessoa de mesmo número não cria outro.</summary>
    [Fact]
    public void No_town_tells_the_birth_of_an_animal_as_if_it_were_of_a_person()
    {
        var (world, person, creatures) = OldWorld();
        var city = world.FindCity(person.City)!;
        CanonSlotManager.Admit(city, new ReportState(world.NextReportIdAndAdvance(), creatures[0], city.Id, TransmissionMediumType.OralTradition, 0, 0.9, 5, 5), world.HistoryRules, 5);
        Assert.False(HistoryBeliefQuery.BeliefOf(world, city.Id, creatures[0]).IsSuccess);

        foreach (var npc in world.Npcs.Where(n => n.IsAlive).ToList())
            NpcDeath.Apply(world, new TickContext(world, world.Rng, world.Scheduler), npc, WorldEventKind.OldAge);
        new WorldClock([new FactToReportConversionScheduler()]).Run(world, 1);
        Assert.NotEmpty(world.Reports);
        Assert.DoesNotContain(world.Reports, r => creatures.Contains(r.OriginFactId));
    }

    /// <summary>O índice de quem segue rodando é o mesmo de quem salvou e reabriu, também quando o morto já foi para o arquivo frio.</summary>
    [Fact]
    public void The_death_of_a_person_is_read_before_and_after_saving_and_after_the_archive_takes_the_body()
    {
        var world = NewWorld();
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        var dead = world.Npcs[0];
        NpcDeath.Apply(world, ctx, dead, WorldEventKind.Starvation);
        var fact = Assert.Single(world.HistoryIndex.ByEntity(dead.Id));

        Assert.Equal([fact], WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)).HistoryIndex.ByEntity(dead.Id));
        world.RemoveRelationshipsOf(dead.Id);
        world.RemoveNpc(dead.Id);
        Assert.Equal([fact], HistoryIndex.RebuildFrom(world).ByEntity(dead.Id));
    }
}
