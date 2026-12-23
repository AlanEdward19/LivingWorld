using LivingWorld.Domain.Population;
using LivingWorld.Domain.Fauna;
using LivingWorld.Domain.Flora;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Ecology;
using LivingWorld.Simulation.History.Queries;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Tests.Unit.History;

/// <summary>#898: bichos, plantas e pessoas numeram a partir de 1, cada um na sua conta. O que acontece a um bicho ou a uma planta nunca
/// entra no registro como se fosse da pessoa de mesmo número.</summary>
public class NatureFactsTests
{
    /// <summary>O limiar com que o carregador de cenários liga a história.</summary>
    private const double ScenarioThreshold = 0.4;

    [Fact]
    public void An_animal_that_starves_leaves_the_living_person_with_its_number_out_of_the_record_and_her_lineage_whole()
    {
        var world = World(ScenarioThreshold);
        var person = world.Npcs.First(n => n.IsAlive && n.MotherId is null && n.FatherId is null);
        long tick = world.CurrentDate.TotalHours;
        world.AddFact(new Fact(world.NextFactIdAndAdvance(), tick - 2, WorldEventKind.Birth, [person.Id], null, 0.9, "x"));
        AddStarving(world, person.Id.Value);

        FaunaLifecycleSystem.ApplyHunger(world, Ctx(world));
        world.AddFact(new Fact(world.NextFactIdAndAdvance(), tick + 1, WorldEventKind.Marriage, [person.Id], null, 0.8, "y"));

        Assert.False(world.Fauna.Single().IsAlive);
        Assert.Equal([WorldEventKind.Birth, WorldEventKind.Marriage], world.Facts.Where(f => f.Participants.Contains(person.Id)).Select(f => f.Kind));
        var lineage = LineageQuery.ReconstructFrom(person.Id, world);
        Assert.True(lineage.IsSuccess, lineage.Error);
        Assert.Equal((tick - 2, null), (lineage.Value!.Generations[0].BirthTick, lineage.Value.Generations[0].DeathTick));
    }

    [Theory]
    [InlineData(FaunaLifecycleSystem.SystemName, WorldEventKind.Birth, "1|2|3")]
    [InlineData(FaunaLifecycleSystem.SystemName, WorldEventKind.Death, "1")]
    [InlineData(FloraLifecycleSystem.SystemName, WorldEventKind.Birth, "1|2")]
    [InlineData(FloraLifecycleSystem.SystemName, WorldEventKind.Death, "1")]
    [InlineData(FloraLifecycleSystem.SystemName, WorldEventKind.ResourceLost, "1|1|5")]
    public void No_fact_of_nature_names_a_person_or_her_city(string source, WorldEventKind kind, string payload)
    {
        var world = World(threshold: 0);

        Ctx(world).LogEvent(kind, payload, sourceSystem: source);

        var fact = Assert.Single(world.Facts);
        Assert.Empty(fact.Participants);
        Assert.Null(fact.Location);
    }

    [Fact]
    public void A_fact_of_nature_worth_recording_names_the_animal_or_the_plant_itself_and_survives_the_save()
    {
        var world = World(threshold: 0);
        AddStarving(world, 1);
        var plant = new Plant(new PlantId(2), "wheat", ScenarioRunner.DefaultVillageLocation, 0);
        world.AddPlant(plant);

        FaunaLifecycleSystem.ApplyHunger(world, Ctx(world));
        FloraLifecycleSystem.Kill(world, Ctx(world), plant);

        FactBeing[] expected = [new(BeingKind.Animal, 1), new(BeingKind.Plant, 2)];
        string hash = WorldSnapshot.CanonicalHash(world);
        foreach (var copy in new[]
        {
            world, WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)), PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(world, out _)),
        })
        {
            Assert.Equal(expected, copy.Facts.SelectMany(f => f.Beings!));
            Assert.Equal(hash, WorldSnapshot.CanonicalHash(copy));
        }
    }

    [Fact]
    public void A_world_saved_with_the_old_facts_reopens_with_the_same_hash()
    {
        var world = World(ScenarioThreshold);
        // como a versão anterior gravava o coelho 1 morto de fome: a pessoa 1, na cidade dela
        world.AddFact(new Fact(world.NextFactIdAndAdvance(), 5, WorldEventKind.Starvation, [new NpcId(1)], null, 0.4875, "1"));

        string saved = WorldSnapshot.Serialize(world);

        Assert.DoesNotContain("Beings", saved, StringComparison.Ordinal);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(saved)));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(world, out _))));
    }

    private static WorldState World(double threshold)
    {
        var (world, _) = ScenarioRunner.Create(7, initialPopulation: 20, historyRules: HistoryRules.Default with { SkeletonSignificanceThreshold = threshold });
        foreach (var animal in world.Fauna.ToList()) world.RemoveAnimal(animal.Id);
        world.CurrentDate = world.CurrentDate.AddHours(48);
        return world;
    }

    private static void AddStarving(WorldState world, long id) =>
        world.AddAnimal(new Animal(new AnimalId(id), "rabbit", ScenarioRunner.DefaultVillageLocation, true, null,
            LazyNeed.Initial(0, world.CurrentDate.TotalHours, 0.35)));

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler);
}
