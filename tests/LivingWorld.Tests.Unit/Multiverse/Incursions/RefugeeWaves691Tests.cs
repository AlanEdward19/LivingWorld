using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Multiverse.Incursions;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Multiverse.Incursions;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Multiverse.Incursions;

/// <summary>#691: quem foge de um universo que acaba chega em levas. A família é uma só, ninguém fica para trás pela ordem, e o mundo que recebe tem o fato na história dele.</summary>
public class RefugeeWaves691Tests
{
    private sealed class Log : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static (WorldState World, TickContext Ctx, Log Log) Village(ulong seed)
    {
        var (world, _) = MenuWorlds.Load("vila-pequena", seed);
        if (world.Multiverse is null) world.UseMultiverse(new MultiverseRules());
        var log = new Log();
        return (world, new TickContext(world, world.Rng, world.Scheduler, log), log);
    }

    private static WorldIncursion Rift(WorldState world)
    {
        var rift = new WorldIncursion("incursion-1", "ordem", "Uma ordem", 4242, "O outro mundo", world.CurrentDate.TotalMilliseconds, IncursionReaction.SpotFor(world, "incursion-1"),
            IncursionRules.Default.Stages, CauseHere: false, EventId: 77);
        world.TouchMultiverse().Reflect(rift);
        return rift;
    }

    [Theory]
    [InlineData(10, new[] { 4, 4, 4, 2, 9, 1 }, new[] { 0, 0, 1, 1, 2, 2 })]
    [InlineData(5, new[] { 7, 1, 5, 4 }, new[] { 0, 1, 2, 3 })] // maior que a leva: passa inteira, sozinha
    [InlineData(1, new[] { 1, 1, 2 }, new[] { 0, 1, 2 })]
    [InlineData(40, new int[0], new int[0])]
    public void Waves_close_before_a_family_that_does_not_fit_and_never_split_one(int people, int[] families, int[] waves) =>
        Assert.Equal(waves, new IncursionFlight { WavePeople = people }.Waves(families));

    [Theory]
    [InlineData(0, 1, "WavePeople")]
    [InlineData(40, 0, "WaveHours")]
    [InlineData(40, 721, "WaveHours")]
    public void Impossible_waves_are_refused_with_the_field(int people, int hours, string field) =>
        Assert.Contains($"Flight.{field}", (IncursionRules.Default with { Flight = new() { WavePeople = people, WaveHours = hours } }).Validate(), StringComparison.Ordinal);

    /// <summary>O preso no cativeiro de outro, o acamado e a criança pequena vão na leva da casa deles, estejam onde estiverem.</summary>
    [Fact]
    public void Captive_bedridden_and_child_go_in_the_wave_of_their_own_household()
    {
        var (from, ctx, _) = Village(42);
        var rift = Rift(from);
        var homes = Crossing.Families(from, ctx).Where(f => f.Count > 2).Take(3).ToList();
        var (captive, sick) = (homes[0][^1], homes[1][^1]);
        var far = new CellCoord(rift.Spot.X + 500, rift.Spot.Y + 500);
        from.Crime!.AddCaptivity(new Captivity { Victim = captive.Id.Value, Offender = homes[2][^1].Id.Value, Motive = "resgate", HoldX = far.X, HoldY = far.Y });
        captive.MoveTo(far, ctx.CurrentTick);
        from.AddInfection(new Infection(sick.Id, 0, from.CurrentDate.TotalHours + 240) { Symptomatic = true, Bedridden = true });
        Assert.True(SickBehavior.IsBedridden(from, sick.Id));

        var families = Exodus.InOrder(WorldEnding.Escapees(from, ctx, rift, rift.Id, escape: 1), rift);

        Assert.Equal(from.AliveNpcIndex.Alive.Select(n => n.Id.Value).Order(), families.SelectMany(f => f).Select(n => n.Id.Value).Order()); // todos, uma vez só
        foreach (var family in families.Where(f => f[0].Household is not null)) Assert.Single(family.Select(n => n.Household).Distinct());
        Assert.Contains(families, f => f.Contains(captive) && f.Count == homes[0].Count);
        Assert.Contains(families, f => f.Contains(sick) && f.Count == homes[1].Count);
        var waves = new IncursionFlight { WavePeople = 6 }.Waves([.. families.Select(f => f.Count)]);
        Assert.Equal(waves.Order(), waves); // a ordem de chegada é a de perto para longe da fenda
        long Near(IReadOnlyList<Npc> family) => family.Min(n => Square(n.CurrentLocation.X - rift.Spot.X) + Square(n.CurrentLocation.Y - rift.Spot.Y));
        Assert.Equal(families.Select(Near).Order(), families.Select(Near));
        static long Square(long v) => v * v;
    }

    [Fact]
    public void Each_wave_is_a_fact_with_its_cause_nobody_comes_twice_and_ties_across_waves_hold()
    {
        var (from, ctx, _) = Village(42);
        var (to, there, log) = Village(7);
        var rift = Rift(to);
        var families = Exodus.InOrder(Crossing.Families(from, ctx), Rift(from)).ToList();
        var (nearest, farthest) = (families[0][0], families[^1][0]); // dois amigos de casas que partem em levas diferentes: a vila nova só tem laços de família
        from.GetOrCreateRelationship(new RelationshipKey(nearest.Id, farthest.Id), ctx.CurrentTick);
        from.GetOrCreateRelationship(new RelationshipKey(farthest.Id, nearest.Id), ctx.CurrentTick);
        var flying = families.Select(f => (IReadOnlyList<TravelerCapsule>)[.. f.Select(n => Crossing.Leave(from, ctx, n, to.Seed))]).ToList();
        var flight = flying.SelectMany(f => f).ToList();
        Assert.Empty(from.AliveNpcIndex.Alive);
        var waves = new IncursionFlight { WavePeople = 10 }.Waves([.. flying.Select(f => f.Count)]);
        Assert.True(waves[^1] > 2, $"{waves[^1]} levas");
        int before = to.AliveNpcIndex.Alive.Count, landed = 0;
        for (int wave = 0; wave <= waves[^1]; wave++)
        {
            var now = flying.Where((_, i) => waves[i] == wave).ToList();
            Exodus.Land(to, there, rift.Id, wave, "O outro mundo", now, flight);
            Exodus.Land(to, there, rift.Id, wave, "O outro mundo", now, flight); // a hora repetida por uma queda não faz nada
            landed += now.Sum(f => f.Count);
            Assert.Equal(before + landed, to.AliveNpcIndex.Alive.Count);
            foreach (var family in now)
                Assert.Single(family.Select(c => Crossing.Here(to, c)!.Value).Select(id => to.FindNpc(id)!.Household).Distinct());
        }

        var facts = log.Events.Where(e => e.Kind == WorldEventKind.RefugeesArrived).ToList();
        Assert.Equal(waves[^1] + 1, facts.Count);
        Assert.All(facts, f => Assert.Equal(77, f.CauseEventId));
        Assert.Equal(flight.Count, facts.Sum(f => int.Parse(f.Payload.Split('|')[3])));

        var bodies = flight.ToDictionary(c => c.FromBody, c => Crossing.Here(to, c)!.Value);
        int apart = 0;
        for (int i = 0; i < flying.Count; i++)
            foreach (var capsule in flying[i])
                foreach (var bond in capsule.Bonds.Where(b => bodies.ContainsKey(b.To)))
                {
                    Assert.True(to.FindRelationship(bodies[capsule.FromBody], bodies[bond.To]) is not null, $"{capsule.FromBody} e {bond.To}");
                    if (waves[flying.FindIndex(f => f.Any(c => c.FromBody == bond.To))] != waves[i]) apart++;
                }
        Assert.True(apart > 0, "nenhum laço atravessava levas");
    }

    /// <summary>A conta das ruas feita com uma volta só pelos vivos é a mesma da pergunta célula a célula, com gente parada e gente andando.</summary>
    [Fact]
    public void Street_crowd_counted_once_answers_the_same_as_asking_cell_by_cell()
    {
        var (world, _) = MenuWorlds.Load("vila-pequena", 11);
        var clock = new WorldClock(LivingWorld.Simulation.Scenarios.ScenarioRunner.DefaultSystems());
        int busy = 0;
        for (int hour = 0; hour < 12; hour++)
        {
            clock.Tick(world);
            var crowd = new ArrivalSpot.StreetCrowd(world);
            var stranger = world.AliveNpcIndex.Alive[0];
            foreach (var npc in world.AliveNpcIndex.Alive.Where(n => n.Id != stranger.Id).Take(60))
            {
                var pose = PlayerGround.PoseOf(world, npc);
                foreach (var cell in new[] { pose, new CellCoord(pose.X + 1, pose.Y), new CellCoord(pose.X, pose.Y - 1) })
                {
                    if (PlayerGround.PoseOf(world, stranger) == cell) continue; // CrowdAt não conta quem pergunta
                    bool asked = PlayerGround.CrowdAt(world, stranger, cell, 0, null, out _) > 0;
                    Assert.Equal(asked, crowd.Taken(stranger.City, cell));
                    if (asked) busy++;
                }
            }
        }
        Assert.True(busy > 0);
    }
}
