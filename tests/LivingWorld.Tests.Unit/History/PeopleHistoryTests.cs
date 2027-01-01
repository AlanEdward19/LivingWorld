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
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Narrative;
using LivingWorld.Simulation.Population.Archive;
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
    public void A_fact_that_says_which_animal_it_is_about_is_read_and_is_never_of_a_person(string system, WorldEventKind kind, string payload)
    {
        var (world, _) = ScenarioRunner.Create(91, initialPopulation: 6, historyRules: HistoryRules.Default with { SkeletonSignificanceThreshold = 0.1 });
        new TickContext(world, world.Rng, world.Scheduler).LogEvent(kind, payload, system); // #898: gravado com o bicho ou a planta
        var fact = Assert.Single(world.Facts);
        foreach (var read in new[] { world, WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)) })
        {
            Assert.Equal([fact.Id], read.HistoryIndex.ByKind(kind));
            Assert.Empty(read.HistoryIndex.ByEntity(new NpcId(1)));
            Assert.False(read.HistoryIndex.HasDoubt);
        }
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
            var fact = SignificanceCalculator.TryRecord(new WorldEvent(tick, kind, payload), world, world.HistoryRules).Value!; // o registro antigo não dizia de quem era
            if (creature) creatures.Add(fact.Id);
        }

        Old(1, WorldEventKind.Birth, $"{id}|{world.Npcs[2].Id.Value}|{world.Npcs[3].Id.Value}|0", creature: false);
        Old(5, WorldEventKind.Birth, $"{id}|900|901", creature: true); // ninhada
        Old(6, WorldEventKind.Birth, $"{id}|902", creature: true); // muda
        Old(7, WorldEventKind.Death, $"{id}", creature: true);
        Old(8, WorldEventKind.Starvation, $"{id}", creature: true);
        Old(9, WorldEventKind.Death, $"{world.NextNpcId + 5}", creature: true); // ninguém ainda teve esse número
        Assert.False(SignificanceCalculator.WrittenWhileAlive(world.Facts[^1])); // só o número o entrega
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

    /// <summary>#1096: voltar no tempo num mundo salvo antes da #856 custa o que custaria sem os bichos na história.</summary>
    [Fact]
    public void Going_back_in_time_weighs_only_the_facts_of_people()
    {
        var old = OldWorld().World;
        old.UseMultiverse(new() { Travel = new() { FactWeight = 10, MaxDifficulty = 40 } });
        var tree = System.Text.Json.Nodes.JsonNode.Parse(WorldSnapshot.Serialize(old))!.AsObject();
        var facts = tree["Facts"]!.AsArray();
        while (facts.Count > 1) facts.RemoveAt(1); // só o nascimento da pessoa
        var (world, clean) = (WorldSnapshot.Deserialize(WorldSnapshot.Serialize(old)), WorldSnapshot.Deserialize(tree.ToJsonString()));
        Assert.Equal((6, 1), (world.Facts.Count, clean.Facts.Count));
        Assert.Equal(LivingWorld.Simulation.Multiverse.CrossingRoll.Difficulty(clean, 0), LivingWorld.Simulation.Multiverse.CrossingRoll.Difficulty(world, 0));
        Assert.True(LivingWorld.Simulation.Multiverse.CrossingRoll.Difficulty(clean, 0) > 6);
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

    private static HashSet<long> Refused(params (long Tick, WorldEventKind Kind, string Payload, bool Alive)[] saved)
    {
        var facts = saved.Select((s, i) =>
        {
            int people = s.Payload.Split('|').Count(p => long.TryParse(p, out _));
            double weight = (s.Kind switch { WorldEventKind.Death => 0.9, WorldEventKind.OldAge => 0.85, WorldEventKind.Birth => 0.7, _ => 0.75 }) * (0.5 + 0.15 * people) * (s.Alive ? 1 : 0.85);
            return new Fact(new FactId(i), s.Tick, s.Kind, [], null, weight, s.Payload);
        }).Select(f => f with { Participants = [.. f.Payload.Split('|').Where(p => long.TryParse(p, out _)).Select(p => new NpcId(long.Parse(p)))] }).ToList();
        return PeopleHistory.OfCreatures(facts, nextNpcId: 50, new WorldCalendar(24, 30, 12), _ => default).Select(f => f.Value).ToHashSet();
    }

    /// <summary>Sem a pessoa no mundo nem no arquivo frio, os próprios fatos dizem de quem era cada morte: ela só morre uma vez, e nunca antes de chegar.</summary>
    [Fact]
    public void Once_the_dead_are_gone_the_other_facts_say_whose_each_death_was()
    {
        const WorldEventKind Death = WorldEventKind.Death, Hunger = WorldEventKind.Starvation, Birth = WorldEventKind.Birth;
        Assert.Equal([1], Refused((100, WorldEventKind.OldAge, "5", false), (340, Hunger, "5", false))); // o bicho morreu depois dela
        Assert.Equal([1], Refused((100, Death, "5|combate", false), (340, Hunger, "5", false)));
        Assert.Equal([0], Refused((60, Hunger, "5", false), (100, WorldEventKind.OldAge, "5", false))); // a morte que só gente tem fala mais alto
        Assert.Equal([1, 2], Refused((100, Hunger, "5", false), (340, Hunger, "5", false), (400, Death, "5", false)));
        Assert.Equal([0], Refused((60, Hunger, "5", true), (100, Hunger, "5", false))); // ela vivia quando o primeiro foi escrito
        Assert.Equal([0], Refused((20, Hunger, "5", false), (50, Birth, "5|1|2|0", true), (100, Hunger, "5", false))); // antes de ela nascer
        Assert.Equal([0], Refused((20, Hunger, "7", false), (50, Birth, "5|1|2|0", true), (100, Hunger, "7", false))); // antes de quem nasceu primeiro
        Assert.Equal([1], Refused((20, Hunger, "4", false), (30, Hunger, "50", false), (50, Birth, "5|1|2|0", true))); // 50 ainda não foi de ninguém
        // #217: morreu, voltou cinco dias depois e morreu de novo; o bicho morreu entre as duas mortes
        Assert.Equal([1], Refused((100, Hunger, "5", false), (180, Hunger, "5", false), (221, WorldEventKind.DeadReturned, "5|1|5|0", true), (900, WorldEventKind.OldAge, "5", false)));
        Assert.Equal([1], Refused((100, Hunger, "5", false), (180, Hunger, "5", false), (221, WorldEventKind.DeadReturned, "5|1|5|0", true), (900, Hunger, "5", false)));
        Assert.Equal([0, 1], Refused((60, Hunger, "5", false), (100, Hunger, "5", true), (340, Hunger, "5", false))); // ela ainda vivia no segundo: o primeiro não era dela
        Assert.Equal([], Refused((100, WorldEventKind.OldAge, "5", false), (221, WorldEventKind.DeadReturned, "5|1|5|0", true), (900, Hunger, "5", false)));
        Assert.Equal([0, 1], Refused((1, Birth, "5|1|2", false), (2, Birth, "5|1", false), (3, Birth, "5|1|2|0", false)));
    }

    /// <summary>A pessoa morreu, foi para o arquivo frio, e o bicho de mesmo número morreu de fome dez dias depois.</summary>
    [Fact]
    public void An_old_world_does_not_give_the_archived_dead_the_death_of_an_animal()
    {
        var world = NewWorld();
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        var dead = world.Npcs[0];
        NpcDeath.Apply(world, ctx, dead, WorldEventKind.OldAge);
        var own = Assert.Single(world.HistoryIndex.ByEntity(dead.Id));
        SignificanceCalculator.TryRecord(new WorldEvent(world.CurrentDate.TotalHours + 240, WorldEventKind.Starvation, $"{dead.Id.Value}"), world, world.HistoryRules);
        Assert.Equal(2, world.Facts.Count);

        world.RemoveRelationshipsOf(dead.Id);
        world.RemoveNpc(dead.Id);
        Assert.Equal([own], WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)).HistoryIndex.ByEntity(dead.Id));
    }

    /// <summary>Quem foi embora do mundo não deixa fato de morte. Só o arquivo frio, lido depois do snapshot, sabe que o morto de fome não era ele.</summary>
    [Fact]
    public void The_cold_archive_settles_what_the_facts_alone_cannot()
    {
        var world = NewWorld();
        var gone = world.Npcs[0];
        gone.Die(world.CurrentDate);
        var summary = ColdTierArchive.NpcSummary.From(gone);
        world.RemoveRelationshipsOf(gone.Id);
        world.RemoveNpc(gone.Id);
        SignificanceCalculator.TryRecord(new WorldEvent(world.CurrentDate.TotalHours + 240, WorldEventKind.Starvation, $"{gone.Id.Value}"), world, world.HistoryRules);

        var opened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        opened.RestoreColdArchive(new Dictionary<long, ColdTierArchive.NpcSummary> { [gone.Id.Value] = summary });
        Assert.Single(opened.Facts);
        Assert.Empty(opened.HistoryIndex.ByEntity(gone.Id));
    }

    /// <summary>O arquivo frio é gravado depois do banco. Se ele ficou para trás, quem morreu por último falta nele, e a morte dela não se perde.</summary>
    [Fact]
    public void An_archive_that_fell_behind_does_not_erase_the_last_death()
    {
        var world = NewWorld();
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        var (first, last) = (world.Npcs[0], world.Npcs[1]);
        foreach (var npc in new[] { first, last }) NpcDeath.Apply(world, ctx, npc, WorldEventKind.Starvation);
        var behind = new Dictionary<long, ColdTierArchive.NpcSummary> { [first.Id.Value] = ColdTierArchive.NpcSummary.From(first) };
        foreach (var npc in new[] { first, last })
        {
            world.RemoveRelationshipsOf(npc.Id);
            world.RemoveNpc(npc.Id);
        }

        var opened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        opened.RestoreColdArchive(behind);
        Assert.Single(opened.HistoryIndex.ByEntity(last.Id));
        Assert.Single(opened.HistoryIndex.ByEntity(first.Id));
    }

    /// <summary>#217: quem voltou à vida continua com a morte de antes na história, também depois de salvar e reabrir.</summary>
    [Fact]
    public void Who_came_back_keeps_the_death_they_had()
    {
        var world = NewWorld();
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        var npc = world.Npcs[0];
        NpcDeath.Apply(world, ctx, npc, WorldEventKind.Starvation);
        npc.Revive(world.CurrentDate, 50);
        world.AliveNpcIndex.OnBorn(npc);
        ctx.LogEvent(WorldEventKind.DeadReturned, $"{npc.Id.Value}|{world.Npcs[1].Id.Value}|0|0", "AfterlifeSystem");
        var told = world.HistoryIndex.ByEntity(npc.Id).ToList();
        Assert.Equal(2, told.Count);
        Assert.Equal(told, WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)).HistoryIndex.ByEntity(npc.Id));
    }

    /// <summary>Duas linhas do tempo não se separam por causa de uma ninhada antiga.</summary>
    [Fact]
    public void Two_lines_do_not_part_over_an_animal()
    {
        var (old, person, _) = OldWorld();
        var people = NewWorld();
        SignificanceCalculator.TryRecord(new WorldEvent(1, WorldEventKind.Birth, old.Facts[0].Payload), people, people.HistoryRules);
        old.CurrentDate = people.CurrentDate = people.CurrentDate.AddHours(24);
        Assert.Null(new LineDigest(old).FactsNotIn(new LineDigest(people), 0).FirstOrDefault());
        SignificanceCalculator.TryRecord(new WorldEvent(12, WorldEventKind.Marriage, $"{person.Id.Value}|3"), old, old.HistoryRules);
        Assert.Equal(WorldEventKind.Marriage, new LineDigest(old).FactsNotIn(new LineDigest(people), 0).FirstOrDefault()!.Kind);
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

    /// <summary>O mundo salvo antes que segue vivendo lê os fatos novos de bicho, que dizem de quem são, e continua sem ler os antigos.</summary>
    [Fact]
    public void An_old_world_that_lives_on_reads_the_new_facts_of_nature_and_never_the_old_ones()
    {
        var world = ScenarioRunner.Create(91, initialPopulation: 6, historyRules: HistoryRules.Default with { SkeletonSignificanceThreshold = 0.1 }).World;
        var old = SignificanceCalculator.TryRecord(new WorldEvent(1, WorldEventKind.Birth, "1|2|3"), world, world.HistoryRules).Value!;
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        ctx.LogEvent(WorldEventKind.Birth, "1|2|3", FaunaLifecycleSystem.SystemName);
        ctx.LogEvent(WorldEventKind.Starvation, "1", FaunaLifecycleSystem.SystemName);
        foreach (var open in new[] { world, WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)) })
        {
            var ofNature = open.Facts.Where(f => f.Beings is not null).ToList();
            Assert.Equal(2, ofNature.Count);
            Assert.All(ofNature, f => Assert.True(open.HistoryIndex.Reads(f.Id)));
            Assert.False(open.HistoryIndex.Reads(old.Id));
            Assert.Empty(open.HistoryIndex.ByEntity(new NpcId(1)));
        }
    }
}
