using System.Text.Json.Nodes;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cosmos;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Population.Body;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Cosmos;

namespace LivingWorld.Tests.Unit.Multiverse;

/// <summary>De quem, de que fato e de que mundo fala o que a pessoa leva: o relato que ouviu (#1282), a lembrança que uma linha herdou (#934) e a origem de quem veio do céu (#1040).</summary>
public class CrossingIdentityTests
{
    private static readonly CellCoord Alley = new(2, 3);
    private static readonly GossipRules Gossiping = GossipRules.Default;

    private static WorldState World(ulong seed = 9, CosmosRules? cosmos = null, int days = 2)
    {
        var (world, clock) = ScenarioRunner.Create(seed, initialPopulation: 10);
        world.UseMultiverse(new MultiverseRules());
        world.UseCosmos(cosmos);
        clock.Run(world, 24 * days);
        return world;
    }

    private static WorldState Fork(WorldState mother, string why = "teste")
    {
        var tree = JsonNode.Parse(WorldSnapshot.Serialize(mother))!.AsObject();
        WorldFork.Rewrite(tree, new BranchId(1), why);
        return WorldSnapshot.Deserialize(tree.ToJsonString());
    }

    /// <summary>Um dia passa sem que nada aconteça: só o relógio importa aqui.</summary>
    private static void Later(WorldState world) => new WorldClock([]).Run(world, 24);

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, new EventScheduler());

    private static Npc Send(WorldState from, NpcId who, WorldState to)
    {
        var capsule = Crossing.Leave(from, Ctx(from), from.FindNpc(who)!, to.Seed);
        Crossing.Settle(from, capsule.CrossingId);
        return Crossing.Arrive(to, Ctx(to), capsule);
    }

    private static Fact Happened(WorldState world, WorldEventKind kind, params NpcId[] who)
    {
        var fact = new Fact(world.NextFactIdAndAdvance(), world.CurrentDate.TotalHours, kind, [.. who], null, 0.9, "teste");
        world.AddFact(fact);
        return fact;
    }

    private static HeardFact Told(Fact fact, long who, long from) =>
        new(fact.Id.Value, fact.Kind, KnowledgeKind.Danger, who, Knowledge.Nobody, fact.Tick, 90, 1, from, fact.Tick, Alley);

    private static IReadOnlyList<HeardFact> Heard(Npc npc) => npc.Psyche?.Heard ?? [];

    private static (Npc Me, Npc Friend) People(WorldState world)
    {
        var alive = world.Npcs.Where(n => n.IsAlive).OrderByDescending(n => n.AgeYears(world.CurrentDate)).ToList();
        return (alive[0], alive[1]);
    }

    /// <summary>O que é de antes da separação é o mesmo fato e a mesma gente. O que é só da outra linha não fala de ninguém daqui, nem ocupa o número de um fato daqui.</summary>
    [Fact]
    public void Hearsay_of_another_line_names_nobody_here_and_blocks_no_fact_of_here()
    {
        var mother = World();
        var (me, friend) = People(mother);
        var shared = Happened(mother, WorldEventKind.Death, friend.Id);
        Gossip.Learn(mother, me, Told(shared, friend.Id.Value, friend.Id.Value), Gossiping);
        var line = Fork(mother);
        Later(mother);
        Later(line);
        var there = Happened(mother, WorldEventKind.Homicide, new NpcId(777_777));
        var here = Happened(line, WorldEventKind.Death, friend.Id);
        Assert.Equal(there.Id, here.Id); // o mesmo número, dois acontecimentos
        Gossip.Learn(mother, me, Told(there, 777_777, 777_778), Gossiping);

        var abroad = Send(mother, me.Id, line);
        Assert.Collection(Heard(abroad),
            same => Assert.Equal((shared.Id.Value, friend.Id.Value, friend.Id.Value, (CellCoord?)Alley), (same.Fact, same.Who, same.From, same.Place)),
            other =>
            {
                Assert.True(other.Fact < 0);
                Assert.Equal((Knowledge.Nobody, Knowledge.Nobody, (CellCoord?)Alley), (other.Who, other.From, other.Place)); // o beco é o mesmo beco
            });
        Gossip.Learn(line, abroad, Told(here, friend.Id.Value, Knowledge.Nobody), Gossiping);
        Assert.Equal(3, Heard(abroad).Count);

        // em casa, sabe tudo de casa outra vez, e o que ouviu lá continua a não ser daqui
        var known = Heard(mother.FindNpc(me.Id)!).ToArray();
        var back = Send(line, abroad.Id, mother);
        Assert.Equal(me.Id, back.Id);
        Assert.Equal(known.Select(k => (k.Fact, k.Who, k.Whom, k.From, k.Place, k.Kind, k.When)), Heard(back).Take(2).Select(k => (k.Fact, k.Who, k.Whom, k.From, k.Place, k.Kind, k.When)));
        Assert.True(Heard(back)[2].Fact < 0);
        Assert.Equal(friend.Id.Value, Heard(back)[2].Who);

        // e de novo lá: cada relato uma vez, com o número de lá
        var again = Send(mother, me.Id, line);
        Assert.Equal(abroad.Id, again.Id);
        Assert.Equal([shared.Id.Value, here.Id.Value], Heard(again).Where(h => h.Fact >= 0).Select(h => h.Fact));
        Assert.Equal(3, Heard(again).Count);
    }

    /// <summary>Outro mapa e outra gente: do que ele ouviu em casa sobra que houve, sem quem nem onde. Desfeita ou de volta, a travessia não lhe tira nada.</summary>
    [Fact]
    public void In_a_foreign_universe_hearsay_of_home_has_no_place_and_nobody_and_comes_back_whole()
    {
        var (home, away) = (World(), World(10));
        var (me, friend) = People(home);
        var fact = Happened(home, WorldEventKind.Homicide, friend.Id);
        Gossip.Learn(home, me, Told(fact, friend.Id.Value, me.Id.Value), Gossiping);
        var known = Heard(me).ToArray();

        var capsule = Crossing.Leave(home, Ctx(home), me, away.Seed);
        Crossing.Undo(home, Ctx(home), home.Multiverse!.Absent.Single());
        Assert.Equal(known, Heard(home.FindNpc(me.Id)!));
        Assert.Equal(me.Id, capsule.FromBody);

        var abroad = Send(home, me.Id, away);
        var told = Assert.Single(Heard(abroad));
        Assert.Equal((true, Knowledge.Nobody, abroad.Id.Value, (CellCoord?)null, KnowledgeKind.None), (told.Fact < 0, told.Who, told.From, told.Place, told.Kind));
        Assert.Equal(WorldSnapshot.CanonicalHash(away), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(away))));

        Assert.Equal(known, Heard(Send(away, abroad.Id, home)));
    }

    /// <summary>#934: ele viveu algo numa linha e saiu; dela abriu-se outra, com o corpo que lá ficou. O que viveu é uma lembrança só. A que cada linha teve depois, com o
    /// mesmo número, são duas.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)] // uma linha aberta antes de o degrau guardar o número: vale a data
    public void What_was_lived_before_a_line_split_is_one_memory_in_both(bool numbered)
    {
        var home = World();
        var me = People(home).Me;
        var line = Fork(home);
        Later(line);
        var abroad = Send(home, me.Id, line);
        long Live(WorldState world, NpcId id, string what)
        {
            world.AddNpcMemory(id, MemoryCategory.Episodic, what, 90, world.CurrentDate.TotalHours, [], Alley, 50);
            return world.CanonicalMemories[^1].Id;
        }
        Live(line, abroad.Id, "a festa");
        Later(line);
        Assert.Equal(me.Id, Send(line, abroad.Id, home).Id);
        var branch = Fork(line, "outra");
        if (!numbered) branch = Unnumbered(branch);
        Assert.Equal(1, Count(branch, abroad.Id, "a festa"));

        var there = Send(home, me.Id, branch);
        Assert.Equal(abroad.Id, there.Id);
        Assert.Equal(1, Count(branch, abroad.Id, "a festa"));

        Later(branch);
        Later(line);
        long one = Live(branch, there.Id, "o incêndio"), two = Live(line, abroad.Id, "a cheia");
        Assert.Equal(1, Count(home, Send(branch, there.Id, home).Id, "a festa"));
        Assert.Equal(1, Count(home, me.Id, "o incêndio"));
        var last = Send(home, me.Id, line);
        Assert.Equal(abroad.Id, last.Id);
        Assert.Equal((1, 1, 1), (Count(line, last.Id, "a festa"), Count(line, last.Id, "o incêndio"), Count(line, last.Id, "a cheia")));
        Assert.True(one > 0 && two > 0);

        static int Count(WorldState world, NpcId id, string what) => world.CanonicalMemories.Concat(world.VolatileMemories).Count(m => m.OwnerId == id && m.Content == what);
        static WorldState Unnumbered(WorldState world)
        {
            var tree = JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject();
            foreach (var step in tree["Multiverse"]!["Lineage"]!["Steps"]!.AsArray())
            {
                Assert.True(step!.AsObject().Remove("FirstMemory"));
                step.AsObject().Remove("FirstFact");
            }
            var old = WorldSnapshot.Deserialize(tree.ToJsonString());
            Assert.DoesNotContain("FirstMemory", WorldSnapshot.Serialize(old), StringComparison.Ordinal);
            return old;
        }
    }

    private static Npc FromTheSky(WorldState world)
    {
        var child = world.Npcs.First(n => n.IsAlive);
        (world.SkyBook().Strangers ??= []).Add(new Stranger(child.Id.Value, "longe", "sp-far", 2, 0.5) { FoundEvent = 7, Raised = true });
        return child;
    }

    /// <summary>#1040: o corpo é do planeta de onde veio, em qualquer universo; o filho herda a metade. Ir e voltar não o duplica nem o perde.</summary>
    [Fact]
    public void Who_came_from_the_sky_keeps_the_gravity_and_the_species_in_another_universe()
    {
        var rules = StrangerTests.Doomed();
        var (home, away) = (World(cosmos: rules), World(10, rules));
        var me = FromTheSky(home);
        var left = Strangers.Of(home, me)!;
        var (muscle, height) = (Strangers.MuscleFactor(home, me), Strangers.HeightFactor(home, me));
        Assert.NotEqual(1, muscle);

        var abroad = Send(home, me.Id, away);
        var there = Assert.Single(away.Sky!.Strangers!);
        Assert.Equal(left with { Npc = abroad.Id.Value, FoundEvent = 0 }, there);
        Assert.Equal((muscle, height), (Strangers.MuscleFactor(away, abroad), Strangers.HeightFactor(away, abroad)));
        var native = away.AliveNpcIndex.Alive.First(n => n.Id != abroad.Id && n.Sex != abroad.Sex);
        Assert.Equal(rules.Events.Flight.Interfertility, Strangers.Fertility(away, abroad, native));
        var baby = new NpcId(away.NextNpcId);
        Strangers.OnBirth(away, baby, native, abroad);
        Assert.Equal((2 + away.Cosmos!.World.GravityMs2 / Strangers.EarthGravity) / 2, Strangers.Of(away, baby)!.GravityG, 6);

        Assert.Equal(me.Id, Send(away, abroad.Id, home).Id);
        Assert.Equal(left, Assert.Single(home.Sky!.Strangers!));
        Assert.Equal(abroad.Id, Send(home, me.Id, away).Id);
        Assert.Equal(2, away.Sky!.Strangers!.Count); // ele e a filha
    }

    /// <summary>Um universo sem o céu simulado não tem onde escrever de que planeta ele é: o vínculo do viajante guarda, e no seguinte ele volta a ser quem era.</summary>
    [Fact]
    public void A_universe_without_the_simulated_sky_does_not_make_the_stranger_forget_their_planet()
    {
        var rules = StrangerTests.Doomed();
        var (home, plain, third) = (World(cosmos: rules), World(10), World(11, rules));
        var me = FromTheSky(home);
        var abroad = Send(home, me.Id, plain);
        Assert.Null(plain.Sky);
        plain = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(plain));
        Assert.Null(plain.Sky);
        var last = Send(plain, abroad.Id, third);
        Assert.Equal(("longe", "sp-far", 2.0, 0.5), Assert.Single(third.Sky!.Strangers!) is var s ? (s.Body, s.Species, s.GravityG, s.Starlight) : default);
        Assert.Equal(last.Id.Value, third.Sky!.Strangers![0].Npc);
    }

    /// <summary>A criança que atravessa cresce com a gravidade de origem, como a mesma criança que ficou.</summary>
    [Fact]
    public void A_child_from_the_sky_grows_abroad_like_the_same_child_who_stayed()
    {
        var rules = StrangerTests.Doomed();
        var home = World(cosmos: rules);
        var stayed = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(home));
        var plain = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(home));
        var me = FromTheSky(home);
        FromTheSky(stayed);
        var line = World(10, rules);
        var abroad = Send(home, me.Id, line);
        double Target(WorldState world, NpcId id)
        {
            var npc = world.FindNpc(id)!;
            return world.BodyRules.Growth.MuscleTarget(npc.Sex, npc.AgeYears(world.CurrentDate), 40, 0.2) * Strangers.MuscleFactor(world, npc);
        }
        Assert.Equal(Target(stayed, me.Id), Target(line, abroad.Id), 6);
        Assert.NotEqual(Target(plain, me.Id), Target(line, abroad.Id));
    }
}
