using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#848: a briga repetida renova a lembrança em vez de empilhar outra, e há teto por pessoa.</summary>
public class FightMemoriesTests
{
    private static (WorldState World, Npc Victim, List<Npc> Others) Village()
    {
        var (world, _) = ScenarioRunner.Create(3);
        var people = world.AliveNpcIndex.Alive.Take(31).ToList();
        return (world, people[0], people.Skip(1).ToList());
    }

    private static List<NpcMemory> Fights(WorldState world, Npc owner) => world.CanonicalMemories.Where(m => m.OwnerId == owner.Id).ToList();

    [Fact]
    public void Two_hundred_fights_with_the_same_person_are_one_memory_of_the_last()
    {
        var (world, victim, others) = Village();
        for (int i = 0; i < 200; i++)
            FightMemories.Remember(world, victim, $"briga {i}", i, [others[0].Id], victim.CurrentLocation, others[0]);

        var only = Assert.Single(Fights(world, victim));
        Assert.Equal("briga 199", only.Content);
        Assert.Equal(199, only.OriginTick);
        Assert.Equal(KnowledgeKind.Danger, only.Kind);
    }

    [Fact]
    public void Fights_with_many_people_stop_at_the_ceiling_and_the_oldest_go()
    {
        var (world, victim, others) = Village();
        for (int i = 0; i < 200; i++)
            FightMemories.Remember(world, victim, $"briga {i}", i, [others[i % others.Count].Id], victim.CurrentLocation, others[i % others.Count]);

        var kept = Fights(world, victim);
        Assert.Equal(FightMemories.PerPerson, kept.Count);
        Assert.Equal(200 - FightMemories.PerPerson, kept.Min(m => m.OriginTick));
    }

    [Fact]
    public void An_old_pile_opens_with_the_same_hash_and_joins_at_the_next_fight()
    {
        var (world, victim, others) = Village();
        for (int i = 0; i < 40; i++)
            world.AddNpcMemory(victim.Id, MemoryCategory.Episodic, "briga antiga", FightMemories.Importance, i, [others[0].Id], victim.CurrentLocation,
                LlmRules.Default.CanonicalMemoryImportanceThreshold, KnowledgeKind.Danger, others[0].Id);
        world.AddNpcMemory(victim.Id, MemoryCategory.Episodic, "outra coisa", 80, 5, [], victim.CurrentLocation,
            LlmRules.Default.CanonicalMemoryImportanceThreshold, KnowledgeKind.Danger);

        var opened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(opened));

        var again = opened.FindNpc(victim.Id)!;
        FightMemories.Remember(opened, again, "briga nova", 100, [others[0].Id], again.CurrentLocation, opened.FindNpc(others[0].Id)!);
        Assert.Equal(["briga nova", "outra coisa"], Fights(opened, again).Select(m => m.Content).Order());
    }
}
