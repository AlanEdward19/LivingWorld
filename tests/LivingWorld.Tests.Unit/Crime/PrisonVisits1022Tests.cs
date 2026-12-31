using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Population.Presence;
using LivingWorld.Simulation.Scenarios;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Crime.CrimeTestWorld;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Crime;

/// <summary>#1022: parente e amigo visitam quem está preso, levam comida da casa deles, e o laço cai menos do que sem visita.</summary>
public class PrisonVisits1022Tests(ITestOutputHelper output)
{
    private const int Seeds = 20, Enough = 18, JailDays = 90;

    private static CrimeRules With(VisitRules? visits) => CrimeRules.Default with { Court = new CourtRules { JailVisits = visits } };

    /// <summary>A vila inteira com alguém que mora com a família preso por três meses, longe de casa.</summary>
    private static (WorldState World, WorldClock Clock, Npc Prisoner, Custody Held, Sink Sink) Jail(ulong seed, VisitRules? visits, long settle = 48)
    {
        var (world, _) = ScenarioRunner.Create(seed, crimeRules: With(visits));
        var sink = new Sink();
        var clock = new WorldClock(ScenarioRunner.DefaultSystems(), sink: sink);
        clock.Run(world, settle);
        var prisoner = world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) is >= 20 and < 50 && n.Household is { } h && Adults(world, h) >= 2)
            .OrderBy(n => n.Id.Value).First();
        long now = world.CurrentDate.TotalHours;
        foreach (var m in world.FindHousehold(prisoner.Household!.Value)!.Members.Where(m => m != prisoner.Id)) // uma casa que já vive junto há tempo
            foreach (var key in new[] { new RelationshipKey(m, prisoner.Id), new RelationshipKey(prisoner.Id, m) })
                for (int i = 0; i < 200 && world.GetOrCreateRelationship(key, now) is { Affection: < 80 } bond; i++) bond.ApplyEvent(RelationshipEventType.Help, world.FamilyRules);
        CourtCustody.Put(world, prisoner, CustodyKind.Sentence, -1, FarFrom(world, prisoner), now + 10_000, now);
        return (world, clock, prisoner, world.Crime!.Court!.CustodyOf(prisoner.Id.Value)!, sink);
    }

    private static int Adults(WorldState world, HouseholdId home) =>
        world.FindHousehold(home)!.Members.Count(m => world.FindNpc(m) is { IsAlive: true } n && n.AgeYears(world.CurrentDate) >= 18);

    private static CellCoord FarFrom(WorldState world, Npc npc) => world.Households.Where(h => !h.IsEmpty && h.City == npc.City)
        .Select(h => h.Location).OrderByDescending(c => Math.Abs(c.X - npc.CurrentLocation.X) + Math.Abs(c.Y - npc.CurrentLocation.Y)).ThenBy(c => c.X).ThenBy(c => c.Y).First();

    private static double Bond(WorldState world, Npc prisoner, IReadOnlyList<NpcId> family) =>
        family.Sum(m => (world.FindRelationship(m, prisoner.Id)?.Affection ?? 0.0) + (world.FindRelationship(prisoner.Id, m)?.Affection ?? 0.0));

    [Fact]
    [Trait("Speed", "Slow")]
    public void With_visits_the_bond_between_the_prisoner_and_the_family_falls_less()
    {
        (double Lost, int Visits) Term(ulong seed, int perDay)
        {
            var (world, clock, prisoner, _, sink) = Jail(seed, new VisitRules { MaxPerDay = perDay });
            var family = world.FindHousehold(prisoner.Household!.Value)!.Members.Where(m => m != prisoner.Id).ToList();
            double before = Bond(world, prisoner, family);
            clock.Run(world, JailDays * world.Calendar.HoursPerDay);
            return (before - Bond(world, prisoner, family), sink.Of(WorldEventKind.PrisonVisited).Count());
        }

        int less = 0;
        for (ulong seed = 1; seed <= Seeds; seed++)
        {
            var (with, without) = (Term(seed, 2), Term(seed, 0));
            output.WriteLine($"semente {seed}: perdeu {with.Lost:F1} com {with.Visits} visitas, {without.Lost:F1} sem");
            Assert.Equal(0, without.Visits);
            if (with.Lost < without.Lost) less++;
        }
        Assert.True(less >= Enough, $"o laço caiu menos com visita em {less} de {Seeds}");
    }

    private static ResourceType Food(WorldState world) => new(world.EconomyRules.FoodResourceId);

    private static long AllFood(WorldState world) =>
        world.Workplaces.Sum(w => w.Stock.GetValueOrDefault(Food(world))) + world.Households.Sum(h => h.Stock.GetValueOrDefault(Food(world)))
        + world.Invention!.CarriedTotal(Food(world).Id) + world.Invention.GroundTotal(Food(world).Id) + (world.Crime?.Court?.Custody.Sum(c => c.FoodLeft) ?? 0);

    /// <summary>O preso com uma visita marcada: quem vai mora com ele e está em casa, com a despensa cheia.</summary>
    private static (WorldState World, Npc Prisoner, Npc Visitor, Household Home, Custody Held, Encounter Visit) Promised(VisitRules? visits = null, ulong seed = 3)
    {
        var (world, _, prisoner, held, _) = Jail(seed, visits ?? new VisitRules());
        var home = world.FindHousehold(prisoner.Household!.Value)!;
        var visitor = home.Members.Select(m => world.FindNpc(m)!).First(n => n.Id != prisoner.Id && n.AgeYears(world.CurrentDate) >= 18);
        long now = world.CurrentDate.TotalHours;
        visitor.MoveTo(home.Location, now);
        home.Deposit(Food(world), 200);
        var visit = new Encounter { Kind = EncounterKind.PrisonVisit, Actor = visitor.Id.Value, Person = prisoner.Id.Value, House = home.Id.Value, CreatedTick = now, NotBeforeTick = now, DueTick = now + 12 };
        world.EncounterBook.Add(visit);
        return (world, prisoner, visitor, home, held, visit);
    }

    [Fact]
    public void The_food_leaves_the_visitors_pantry_and_reaches_the_prisoner_without_appearing_from_nowhere()
    {
        var (world, prisoner, visitor, home, held, _) = Promised();
        long total = AllFood(world), pantry = home.Stock.GetValueOrDefault(Food(world));
        long now = world.CurrentDate.TotalHours;

        Assert.True(Encounters.WantsToGo(world, visitor, now, urgentOnly: false));
        Assert.Equal(pantry - 2, home.Stock.GetValueOrDefault(Food(world)));
        Assert.Equal((total, 0), (AllFood(world), held.FoodLeft));

        var sink = new Sink();
        visitor.MoveTo(prisoner.CurrentLocation, now);
        Encounters.Settle(world, Ctx(world, sink), visitor);
        Assert.Equal((total, 2), (AllFood(world), held.FoodLeft));
        Assert.Equal($"{visitor.Id.Value}|{prisoner.Id.Value}|2|-1", Assert.Single(sink.Of(WorldEventKind.PrisonVisited)).Payload);
        Assert.Null(Encounters.Current(world, visitor.Id.Value));

        pantry = home.Stock.GetValueOrDefault(Food(world));
        prisoner.SetHunger(5, now);
        CourtCustody.Hold(world, prisoner, now);
        Assert.Equal((1, pantry), (held.FoodLeft, home.Stock.GetValueOrDefault(Food(world)))); // come do que lhe trouxeram, não da despensa de casa outra vez

        CourtCustody.Release(world, Ctx(world), held, "cumprida");
        Assert.Equal((total - 1, pantry + 1), (AllFood(world), home.Stock.GetValueOrDefault(Food(world)))); // o que sobrou volta para a casa dele
    }

    [Fact]
    public void A_house_without_food_to_spare_sends_the_visitor_empty_handed()
    {
        var (world, _, visitor, home, _, visit) = Promised();
        home.Withdraw(Food(world), home.Stock.GetValueOrDefault(Food(world)));
        home.Deposit(Food(world), home.Members.Count * 2);
        Assert.True(Encounters.WantsToGo(world, visitor, world.CurrentDate.TotalHours, urgentOnly: false));
        Assert.Equal((0, home.Members.Count * 2), (visit.Units, home.Stock.GetValueOrDefault(Food(world))));
    }

    [Fact]
    public void Who_loves_goes_and_the_victim_the_accuser_the_child_and_the_resentful_do_not()
    {
        var (world, prisoner, visitor, _, held, visit) = Promised();
        world.EncounterBook.Remove(visit);
        var rules = world.CrimeRules!.Court!.JailVisits!;
        double Will(Npc who) => PrisonVisits.Will(world, rules, held, who, prisoner);
        double willing = Will(visitor);
        Assert.InRange(willing, 0.01, 1);

        var child = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) < 10);
        Assert.Equal(0, Will(child));

        var crime = new CrimeCase { Id = 900, Kind = CrimeKind.Theft, Accused = prisoner.Id.Value, Offender = prisoner.Id.Value, City = prisoner.City.Value };
        world.Crime!.Cases.Add(crime);
        held.CaseId = 900;
        crime.Victim = visitor.Id.Value;
        Assert.Equal(0, Will(visitor));
        (crime.Victim, crime.ReportedBy) = (-1, visitor.Id.Value);
        Assert.Equal(0, Will(visitor));
        crime.ReportedBy = -1;
        Violence.AddGrudge(world, visitor.Id.Value, prisoner.Id.Value, "agressao", 30, world.CurrentDate.TotalHours);
        Assert.True(Will(visitor) < willing, "a mágoa devia pesar");
    }

    [Fact]
    public void Nobody_waits_for_a_prisoner_already_freed()
    {
        var (world, _, visitor, _, held, _) = Promised();
        CourtCustody.Release(world, Ctx(world), held, "cumprida");
        Assert.False(Encounters.WantsToGo(world, visitor, world.CurrentDate.TotalHours, urgentOnly: false));
        Assert.Null(Encounters.Current(world, visitor.Id.Value));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Who_nobody_visits_leaves_prison_lonelier()
    {
        double Loneliness(int perDay)
        {
            var (world, clock, prisoner, _, _) = Jail(2, new VisitRules { MaxPerDay = perDay });
            clock.Run(world, 10 * world.Calendar.HoursPerDay);
            return prisoner.Psyche!.Loneliness;
        }
        double visited = Loneliness(2), alone = Loneliness(0);
        Assert.True(visited < alone, $"visitado {visited}, sozinho {alone}");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Without_the_rule_the_world_is_the_one_of_before_and_a_save_in_the_middle_of_a_visit_goes_on_the_same()
    {
        string Hash(CrimeRules rules)
        {
            var (world, clock) = ScenarioRunner.Create(5, crimeRules: rules);
            clock.Run(world, 240);
            string saved = WorldSnapshot.Serialize(world);
            Assert.DoesNotContain("\"JailVisits\"", saved);
            Assert.DoesNotContain("LastVisitTick", saved);
            return WorldSnapshot.CanonicalHash(world);
        }
        Assert.Equal(Hash(CrimeRules.Default), Hash(With(null)));

        var (alive, _, visitor, _, _, _) = Promised();
        Assert.True(Encounters.WantsToGo(alive, visitor, alive.CurrentDate.TotalHours, urgentOnly: false));
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(alive));
        Assert.Equal(WorldSnapshot.CanonicalHash(alive), WorldSnapshot.CanonicalHash(back));
        foreach (var world in new[] { alive, back }) new WorldClock(ScenarioRunner.DefaultSystems()).Run(world, 72);
        Assert.Equal(WorldSnapshot.CanonicalHash(alive), WorldSnapshot.CanonicalHash(back));
        Assert.NotNull(back.Crime!.Court!.Custody.First(c => c.Npc == alive.Crime!.Court!.Custody[0].Npc).LastVisitTick);
    }

    [Theory]
    [InlineData("""{"Court":{"JailVisits":{"WillPerDay":2}}}""", "Crime.Court.JailVisits.WillPerDay")]
    [InlineData("""{"Court":{"JailVisits":{"UntilHour":8}}}""", "Crime.Court.JailVisits.UntilHour")]
    [InlineData("""{"Court":{"Patrol":{"ShiftHours":0}}}""", "Crime.Court.Patrol.ShiftHours")]
    [InlineData("""{"Court":{"Patrol":{"NearEffect":-1}}}""", "Crime.Court.Patrol.NearEffect")]
    public void A_wrong_field_in_the_scenario_fails_naming_it(string crime, string field)
    {
        var result = WorldRulesScenarioLoader.LoadCrime($$"""{"Crime":{{crime}}}""");
        Assert.False(result.IsSuccess);
        Assert.StartsWith(field, result.Error);
        var empty = WorldRulesScenarioLoader.LoadCrime("""{"Crime":{"Court":{"JailVisits":{},"Patrol":{}}}}""").Value!.Court!;
        Assert.Equal((new VisitRules(), new PatrolRules()), (empty.JailVisits, empty.Patrol));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_player_in_prison_is_visited_and_a_free_player_who_talks_to_the_prisoner_visits()
    {
        var (arm, npc, service) = Body(1);
        var w = arm.World;
        w.UseCrime(With(new VisitRules()));
        long now = w.CurrentDate.TotalHours;
        var other = w.Npcs.First(n => n.IsAlive && n.Id != npc.Id && n.City == npc.City && n.AgeYears(w.CurrentDate) >= 20);

        CourtCustody.Put(w, npc, CustodyKind.Sentence, -1, npc.CurrentLocation, now + 500, now);
        var visit = new Encounter { Kind = EncounterKind.PrisonVisit, Actor = other.Id.Value, Person = npc.Id.Value, House = -1, NotBeforeTick = now, DueTick = now + 9, Stage = EncounterStage.Carrying };
        w.EncounterBook.Add(visit);
        other.MoveTo(npc.CurrentLocation, now);
        Encounters.Settle(w, Ctx(w), other);
        Assert.Equal(now, w.Crime!.Court!.CustodyOf(npc.Id.Value)!.LastVisitTick);
        w.Crime.Court.Custody.Clear();

        CourtCustody.Put(w, other, CustodyKind.Sentence, -1, npc.CurrentLocation, now + 500, now);
        Place(w, other, npc.CurrentLocation);
        if (other.CurrentAction == ActionType.Sleep) other.SetCurrentAction(ActionType.Idle, now);
        var said = service.Interact(w, "alan", "person", other.Id.Value, "talk");
        Assert.True(said.IsSuccess, said.Error);
        Assert.Equal(now, w.Crime.Court.CustodyOf(other.Id.Value)!.LastVisitTick);
    }

    /// <summary>O caso sai do livro no dia seguinte ao julgamento; a pena dura mais que ele.</summary>
    [Fact]
    public void The_victim_and_the_accuser_do_not_visit_even_after_the_case_leaves_the_book()
    {
        var (world, prisoner, visitor, _, held, visit) = Promised();
        world.EncounterBook.Remove(visit);
        var rules = world.CrimeRules!.Court!.JailVisits!;
        CourtCustody.Release(world, Ctx(world), held, "teste");
        foreach (bool victim in new[] { true, false })
        {
            var crime = new CrimeCase { Id = 900, Kind = CrimeKind.DomesticAssault, Accused = prisoner.Id.Value, Offender = prisoner.Id.Value, City = prisoner.City.Value, Victim = victim ? visitor.Id.Value : -1, ReportedBy = victim ? -1 : visitor.Id.Value };
            world.Crime!.Cases.Add(crime);
            CourtSession.Jail(world, Ctx(world), prisoner, crime, 2);
            world.Crime.Cases.Clear();
            var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
            foreach (var w in new[] { world, back })
                Assert.Equal(0, PrisonVisits.Will(w, rules, w.Crime!.Court!.CustodyOf(prisoner.Id.Value)!, w.FindNpc(visitor.Id)!, w.FindNpc(prisoner.Id)!));
            world.Crime.Court!.Custody.Clear();
        }
        CourtSession.Jail(world, Ctx(world), prisoner, new CrimeCase { Id = 901, Accused = prisoner.Id.Value, City = prisoner.City.Value }, 2); // sem um nem outro, a mesma pessoa vai
        Assert.True(PrisonVisits.Will(world, rules, world.Crime!.Court!.CustodyOf(prisoner.Id.Value)!, visitor, prisoner) > 0);
    }

    [Fact]
    public void The_basket_and_the_last_visit_go_from_the_wait_to_the_sentence()
    {
        var (world, prisoner, _, home, held, _) = Promised();
        (held.Kind, held.FoodLeft, held.LastVisitTick) = (CustodyKind.Awaiting, 3, 40);
        long total = AllFood(world), pantry = home.Stock.GetValueOrDefault(Food(world));
        world.Crime!.Cases.Add(new CrimeCase { Id = 900, Kind = CrimeKind.Homicide, Accused = prisoner.Id.Value, Offender = prisoner.Id.Value, Victim = -1, City = prisoner.City.Value, ReportedBy = 1, Caught = true, Witnesses = 3 });
        var rules = world.CrimeRules!;
        world.UseCrime(rules with { Court = rules.Court! with { Penalties = new PenaltyRules { Exists = ["cadeia"] } } }, world.Crime);
        held.CaseId = 900;
        string saved = WorldSnapshot.Serialize(world);
        int jailed = 0;
        for (int i = 0; i < 20; i++) // o julgamento de verdade, sorteio após sorteio: há quem saia absolvido
        {
            var w = WorldSnapshot.Deserialize(saved);
            CourtSession.Try(w, Ctx(w), w.Crime!.Cases.Find(c => c.Id == 900)!, w.Rng.OneShot($"t{i}"));
            Assert.Equal(total, AllFood(w));
            if (w.Crime.Court!.CustodyOf(prisoner.Id.Value) is not { Kind: CustodyKind.Sentence } sentence) continue;
            jailed++;
            Assert.Equal((3L, 40L, pantry), (sentence.FoodLeft, sentence.LastVisitTick!.Value, w.FindHousehold(home.Id)!.Stock.GetValueOrDefault(Food(w))));
        }
        Assert.True(jailed > 0);
    }

    /// <summary>A comida da cesta entra no espólio: não fica nas mãos de quem morreu, onde ninguém a comeria.</summary>
    [Fact]
    public void The_basket_of_who_dies_in_prison_alone_in_the_world_is_not_left_in_dead_hands()
    {
        var (world, _, prisoner, held, _) = Jail(3, new VisitRules());
        var home = world.FindHousehold(prisoner.Household!.Value)!;
        foreach (var m in home.Members.Where(m => m != prisoner.Id).ToList())
            LivingWorld.Simulation.Population.Lifecycle.NpcDeath.Apply(world, Ctx(world), world.FindNpc(m)!, WorldEventKind.Accident);
        held.FoodLeft = 5;
        LivingWorld.Simulation.Population.Lifecycle.NpcDeath.Apply(world, Ctx(world), prisoner, WorldEventKind.Disease);
        Assert.Equal((0L, 0L), (held.FoodLeft, world.Invention!.CarriedQuantity(prisoner.Id.Value, Food(world).Id)));
    }
}
