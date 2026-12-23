using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Population.Presence;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Population.Presence;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Behavior.Decision;

/// <summary>#841: a sonda pergunta o que a pessoa faria (ir à água, ao encontro, ao espólio) sem começar nada: olhar não muda o mundo olhado.</summary>
public sealed class ExplainWithoutActing841Tests
{
    private static ResourceType Water(WorldState world) => new(world.EconomyRules.WaterResourceId);
    private static List<Npc> Alive(WorldState world) => [.. world.Npcs.Where(n => n.IsAlive).OrderBy(n => n.Id.Value)];

    /// <summary>Todo o save mais os contadores do diagnóstico (compra e invenção), que ficam fora dele.</summary>
    private static string Everything(WorldState world) => WorldSnapshot.Serialize(world)
        + System.Text.Json.JsonSerializer.Serialize(new object[] { world.InventionTally, world.PurchaseTally }, new System.Text.Json.JsonSerializerOptions { IncludeFields = true });

    private static void DryHomes(WorldState world, int oneIn)
    {
        foreach (var home in world.Households.Where(h => !h.IsEmpty && h.Id.Value % oneIn == 0))
            home.Withdraw(Water(world), home.Stock.GetValueOrDefault(Water(world)));
    }

    private static (WorldState World, WorldClock Clock) Village() => ScenarioRunner.Create(17, presenceRules: PresenceRules.Default);

    /// <summary>A vila com casas sem água, uma ida de água prometida cuja hora chegou e o espólio de quem morreu longe.</summary>
    private static WorldState Busy()
    {
        var (world, _) = Village();
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        long now = world.CurrentDate.TotalHours;
        DryHomes(world, 2);
        var homes = world.Households.Where(h => !h.IsEmpty && !h.IsHomeless).OrderBy(h => h.Id.Value).ToList();
        Npc Grown(Household h) => h.Members.Select(m => world.FindNpc(m)!).Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 20).OrderBy(n => n.Id.Value).First();
        foreach (var n in Alive(world)) if (n.Household is { } h && world.FindHousehold(h) is { IsHomeless: false } home) n.MoveTo(home.Location, now);

        // quem tem água promete levar à primeira casa seca, noutro lugar
        var dry = homes.First(h => h.Id.Value % 2 == 0);
        var giver = homes.First(h => h.Id.Value % 2 == 1 && h.City == dry.City && h.Location != dry.Location && h.Members.Any(m => world.FindNpc(m)!.AgeYears(world.CurrentDate) >= 20));
        giver.Deposit(Water(world), 500);
        Assert.True(WaterErrand.Promise(world, Grown(giver), giver, dry, 5, now, urgent: true) > 0, "ninguém prometeu a ida");

        // e alguém de uma casa com outro crescido morre longe, com comida nas mãos
        var family = homes.First(h => h != giver && h != dry && h.Members.Count(m => world.FindNpc(m)!.AgeYears(world.CurrentDate) >= 20) >= 2);
        var dead = Grown(family);
        world.Invention!.Carry(dead.Id.Value, world.EconomyRules.FoodResourceId, 5);
        world.Invention.Hold(dead.Id.Value, 0);
        dead.MoveTo(world.Map.Cells.Where(c => !c.HasWater).Select(c => c.Coord).OrderBy(c => c.Y).ThenBy(c => c.X)
            .First(c => LivingWorld.Simulation.Emergence.Mobility.TravelTicks(world, dead, c, family.Location, 1.0) is >= 1 and < 4), now);
        NpcDeath.Apply(world, ctx, dead, LivingWorld.Domain.History.WorldEventKind.Accident);
        return world;
    }

    [Fact]
    public void Explaining_every_decision_writes_nothing_and_answers_the_same_as_acting()
    {
        var world = Busy();
        long now = world.CurrentDate.TotalHours;
        foreach (int hunger in new[] { 90, 10 }) // sem urgência e com urgência
        {
            foreach (var npc in Alive(world)) { npc.SetHunger(hunger, now); npc.SetThirst(hunger, now); }
            string before = Everything(world);
            foreach (var npc in Alive(world)) BehaviorDecisionSystem.ExplainDecision(world, npc);
            Assert.Equal(before, Everything(world));
        }

        int water = 0, visits = 0, leavings = 0;
        foreach (var npc in Alive(world))
        {
            bool go = Encounters.WouldGo(world, npc, now, urgentOnly: false), fetch = WaterFetch.WouldFetch(world, npc), collect = Leavings.WouldFetch(world, npc);
            Assert.Equal(collect, Leavings.WantsToFetch(world, npc, now));
            Assert.Equal(go, Encounters.WantsToGo(world, npc, now, urgentOnly: false));
            if (!go) Assert.Equal(fetch, WaterFetch.WantsToFetch(world, npc, now)); // quem saiu com a água de outro já não responde o mesmo
            visits += go ? 1 : 0;
            water += fetch ? 1 : 0;
            leavings += collect ? 1 : 0;
        }
        Assert.True(water > 0 && visits > 0 && leavings > 0, $"água {water}, encontros {visits}, espólios {leavings}: a cena não perguntou tudo");
    }

    /// <summary>#697: quem decidiu ir ver o que caiu do céu vai antes de qualquer encontro, e a pergunta sabe disso.</summary>
    [Fact]
    public void The_answer_knows_who_is_on_the_way_to_what_fell_from_the_sky()
    {
        var (world, _) = Village();
        long now = world.CurrentDate.TotalHours;
        world.UseCosmos(new LivingWorld.Domain.Cosmos.CosmosRules());
        var seeker = Alive(world).First(n => n.AgeYears(world.CurrentDate) >= 20);
        seeker.SetHunger(90, now); seeker.SetThirst(90, now); seeker.SetSleep(90, now); seeker.SetSocial(90, now);
        var at = world.Map.Cells.Where(c => !c.HasWater && c.Coord != seeker.CurrentLocation).Select(c => c.Coord).OrderBy(c => c.Y).ThenBy(c => c.X).First();
        Assert.False(Encounters.WouldGo(world, seeker, now, urgentOnly: false));

        world.SkyBook().Falls = [new("pedra", LivingWorld.Domain.Cosmos.CosmosEventKind.Impact, world.CurrentDate.TotalMilliseconds, at.X, at.Y, "pedra")
            { Stage = LivingWorld.Simulation.Cosmos.SkyFallStage.Waiting, Seeker = seeker.Id.Value }];
        string before = Everything(world);
        Assert.Contains("nonUrgent=Travel", BehaviorDecisionSystem.ExplainDecision(world, seeker));
        Assert.True(Encounters.WouldGo(world, seeker, now, urgentOnly: true)); // passa à frente do turno e do sono
        Assert.Equal(before, Everything(world));
        Assert.True(Encounters.WantsToGo(world, seeker, now, urgentOnly: true));

        seeker.MoveTo(at, now); // já está lá: não há ida
        Assert.False(Encounters.WouldGo(world, seeker, now, urgentOnly: false));
        Assert.False(Encounters.WantsToGo(world, seeker, now, urgentOnly: false));
    }

    [Trait("Speed", "Slow")]
    [Fact]
    public void A_village_watched_every_hour_lives_the_same_days_as_one_nobody_watches()
    {
        string Live(bool watched)
        {
            var (world, clock) = Village();
            for (int hour = 0; hour < 96; hour++)
            {
                if (hour % 24 == 6) DryHomes(world, 3);
                if (watched) foreach (var npc in Alive(world)) BehaviorDecisionSystem.ExplainDecision(world, npc);
                clock.Run(world, 1);
            }
            Assert.True(world.InventionTally.WaterTrips > 0, "ninguém foi à água: o teste não mediu nada");
            return Everything(world);
        }
        Assert.Equal(Live(false), Live(true));
    }
}
