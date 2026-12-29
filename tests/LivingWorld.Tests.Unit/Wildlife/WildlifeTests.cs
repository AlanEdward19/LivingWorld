using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Ecology;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Fauna;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Ecology;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Simulation.Wildlife;

namespace LivingWorld.Tests.Unit.Wildlife;

/// <summary>#167: idade, porte e atividade dos animais; quem o predador pega; a caça, a carne e a norma da época.</summary>
public sealed class WildlifeTests
{
    private const int DayHours = 24;
    private static readonly WildlifeRules Rules = WildlifeRules.Default;
    private static readonly SpeciesBody Rabbit = Rules.Species.Single(s => s.Species == "rabbit"), Wolf = Rules.Species.Single(s => s.Species == "wolf");
    private static readonly ResourceType Food = new(1), Meat = new(Rules.Hunting.MeatResourceId);

    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    /// <summary>Um mundo só de bichos, no meio do dia dado.</summary>
    private static WorldState Wild(WildlifeRules? rules, int hour, params Animal[] fauna)
    {
        var world = new WorldState(
            ScenarioRunner.DefaultCalendar, 5, ScenarioRunner.DefaultMap(5),
            ScenarioRunner.DefaultPopulationCatalog, ScenarioRunner.DefaultPopulationRules, ScenarioRunner.DefaultNeedsRules,
            ScenarioRunner.DefaultActionCatalog, ScenarioRunner.DefaultLifeStageRules,
            extraordinary: new ExtraordinaryScenarioData(false, []), fauna: fauna, animalSpeciesRules: ScenarioRunner.WildAnimalSpeciesRules, nextAnimalId: 1000);
        world.UseWildlife(rules);
        world.CurrentDate = world.CurrentDate.AddHours(hour);
        return world;
    }

    private static Animal Of(long id, SpeciesBody body, int ageDays, int x = 1, int y = 1, double energy = 100) =>
        new(new AnimalId(id), body.Species, new CellCoord(x, y), true, null, LazyNeed.Initial((int)energy, 0, 0))
        { BornTick = -(long)ageDays * DayHours };

    /// <summary>#1338: com a fauna viva o século inteiro, guardar cada morto cinco anos fazia mil mortos para vinte vivos no mundo salvo.</summary>
    [Fact]
    public void The_dead_leave_the_world_at_the_turn_of_the_year_unless_the_scenario_keeps_them()
    {
        Assert.Equal(["2"], Left(Rules));
        Assert.Equal(["1", "2"], Left(Rules with { DeadKeptYears = 3 }));
        Assert.Equal(["1", "2"], Left(null)); // sem a regra vale o prazo das pessoas, como antes

        static string[] Left(WildlifeRules? rules)
        {
            var world = Wild(rules, 0, Of(1, Rabbit, 200) with { IsAlive = false, DeathTick = 24 }, Of(2, Rabbit, 200));
            new WorldClock([new LivingWorld.Simulation.Population.Archive.ColdArchiveSystem()]).Run(world, world.Calendar.HoursPerYear);
            Assert.Equal(world.Fauna.Count == 1, world.ColdArchive.LookupAnimal(1) is { Species: "rabbit" });
            return [.. world.Fauna.Select(a => a.Id.Value.ToString())];
        }
    }

    // ---------- corpo

    [Fact]
    public void An_animal_is_born_small_and_is_almost_adult_when_the_growth_days_are_over()
    {
        var newborn = Of(1, Rabbit, 0);
        var grown = Of(2, Rabbit, Rabbit.GrowthDays);
        var world = Wild(Rules, 0, newborn, grown);

        Assert.Equal(Rabbit.BirthGrams, AnimalBody.Grams(world, Rabbit, newborn, 0));
        Assert.InRange(AnimalBody.Grams(world, Rabbit, grown, 0) / (double)AnimalBody.AdultGrams(Rabbit, grown), 0.94, 0.97);
    }

    [Fact]
    public void The_young_do_not_breed_and_the_adults_do()
    {
        int Born(int ageDays)
        {
            var world = Wild(Rules with { Species = [Rabbit with { ArrivalsPerYear = 0 }] }, 4 * 30 * DayHours, Of(1, Rabbit, ageDays - 4 * 30), Of(2, Rabbit, ageDays - 4 * 30, 1, 2));
            new WorldClock([new FaunaLifecycleSystem()]).Run(world, 40 * DayHours);
            return world.Fauna.Count - 2;
        }

        Assert.Equal(0, Born(Rabbit.BreedAgeDays - 45));
        Assert.True(Born(Rabbit.BreedAgeDays + 1) > 0);
    }

    [Fact]
    public void A_newborn_carries_its_birth_and_its_own_adult_size_into_the_snapshot()
    {
        var world = Wild(Rules with { Species = [Rabbit with { ArrivalsPerYear = 0 }] }, 4 * 30 * DayHours, Of(1, Rabbit, 200), Of(2, Rabbit, 200, 1, 2));
        new WorldClock([new FaunaLifecycleSystem()]).Run(world, 60 * DayHours);
        var kids = world.Fauna.Where(a => a.Id.Value > 2).ToList();

        Assert.NotEmpty(kids);
        Assert.All(kids, k => Assert.True(k.BornTick > 0));
        Assert.True(kids.Select(k => AnimalBody.AdultGrams(Rabbit, k)).Distinct().Count() > 1, "cada um com o seu porte");
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(world.Fauna, back.Fauna);
        Assert.All(kids, k => Assert.InRange(AnimalBody.AdultGrams(Rabbit, k), Rabbit.AdultGrams * (1 - Rabbit.SizeSpread) - 1, Rabbit.AdultGrams * (1 + Rabbit.SizeSpread) + 1));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(back));
    }

    [Fact]
    public void An_animal_past_its_lifespan_dies_of_age()
    {
        var world = Wild(Rules with { Species = [Wolf with { ArrivalsPerYear = 0 }] }, 0, Of(1, Wolf, Wolf.LifespanDays), Of(2, Wolf, 1000, 8, 8));
        new WorldClock([new FaunaLifecycleSystem()]).Run(world, DayHours);

        Assert.False(world.FindAnimal(new AnimalId(1))!.IsAlive);
        Assert.True(world.FindAnimal(new AnimalId(2))!.IsAlive);
    }

    [Fact]
    public void The_predator_catches_more_young_than_adults_and_an_adult_feeds_it_more()
    {
        (int Caught, double Energy) Hunt(int preyAge)
        {
            int caught = 0;
            double energy = 0;
            for (int i = 0; i < 3000; i++)
            {
                var world = Wild(Rules with { Species = [Rabbit with { ArrivalsPerYear = 0, Shelter = 4 }, Wolf with { ArrivalsPerYear = 0 }] }, i * DayHours,
                    Of(1, Wolf, 1000 - i, energy: 40), Of(2, Rabbit, preyAge - i, 1, 2));
                new WorldClock([new FaunaLifecycleSystem()]).Run(world, DayHours);
                if (world.FindAnimal(new AnimalId(2))!.IsAlive) continue;
                caught++;
                energy += world.FindAnimal(new AnimalId(1))!.Energy.ValueAt(world.CurrentDate.TotalHours) - 40;
            }
            return (caught, energy / Math.Max(1, caught));
        }

        var young = Hunt(10);
        var adult = Hunt(400);
        Assert.True(young.Caught > adult.Caught * 1.5, $"filhotes {young.Caught}, adultos {adult.Caught}");
        Assert.True(adult.Energy > young.Energy * 2, $"adulto sustenta {adult.Energy:F1}, filhote {young.Energy:F1}");
    }

    [Fact]
    public void Rare_prey_hides_better_than_plentiful_prey()
    {
        double PerPrey(int prey)
        {
            int caught = 0;
            for (int i = 0; i < 1500; i++)
            {
                var fauna = Enumerable.Range(2, prey).Select(n => Of(n, Rabbit, 400 - i, 1 + n % 5, 2)).Prepend(Of(1, Wolf, 1000 - i, energy: 40)).ToArray();
                var world = Wild(Rules with { Species = [Rabbit with { ArrivalsPerYear = 0 }, Wolf with { ArrivalsPerYear = 0 }] }, i * DayHours, fauna);
                FaunaLifecycleSystem.TryPredate(world, new TickContext(world, world.Rng, world.Scheduler, new Sink()));
                caught += world.Fauna.Count(a => !a.IsAlive);
            }
            return caught / (double)prey;
        }

        Assert.True(PerPrey(30) > PerPrey(3) * 1.5);
    }

    [Fact]
    public void A_hungry_pack_follows_the_same_trail_across_the_map()
    {
        var world = Wild(Rules with { Species = [Rabbit, Wolf with { RoamCells = 2 }] }, 0, Of(1, Wolf, 1000, 0, 0, 40), Of(2, Wolf, 1000, 1, 0, 40), Of(3, Rabbit, 400, 9, 9));
        FaunaLifecycleSystem.TryPredate(world, new TickContext(world, world.Rng, world.Scheduler, new Sink()));

        Assert.Equal((new CellCoord(2, 2), new CellCoord(3, 2)), (world.FindAnimal(new AnimalId(1))!.Position, world.FindAnimal(new AnimalId(2))!.Position));
    }

    // ---------- atividade

    [Theory]
    [InlineData(12, 40, 9, AnimalActivity.Sleep)]
    [InlineData(20, 40, 9, AnimalActivity.Graze)]
    [InlineData(20, 100, 9, AnimalActivity.Rest)]
    [InlineData(12, 40, 2, AnimalActivity.Flee)]
    public void The_rabbit_sleeps_by_day_grazes_when_hungry_and_flees_a_near_wolf(int hour, double energy, int wolfX, AnimalActivity expected)
    {
        var rabbit = Of(1, Rabbit, 400, energy: energy);
        var world = Wild(Rules, hour, rabbit, Of(2, Wolf, 1000, wolfX, 1));

        Assert.Equal(expected, AnimalBody.ActivityOf(world, rabbit, world.CurrentDate.TotalHours));
    }

    [Theory]
    [InlineData(22, 40, AnimalActivity.Hunt)]
    [InlineData(22, 100, AnimalActivity.Rest)]
    [InlineData(12, 40, AnimalActivity.Sleep)]
    public void The_wolf_hunts_at_night_when_hungry(int hour, double energy, AnimalActivity expected)
    {
        var wolf = Of(1, Wolf, 1000, energy: energy);
        Assert.Equal(expected, AnimalBody.ActivityOf(Wild(Rules, hour, wolf), wolf, hour));
    }

    // ---------- opcional por mundo

    [Fact]
    public void Turned_off_leaves_no_trace_in_the_snapshot_and_no_activity()
    {
        var (world, clock) = ScenarioRunner.Create(3, wildlifeRules: WildlifeRules.Disabled);
        clock.Run(world, 5 * DayHours);
        string json = WorldSnapshot.Serialize(world);

        Assert.DoesNotContain("Wildlife", json);
        Assert.DoesNotContain("BornTick", json);
        Assert.DoesNotContain("AdultGrams", json);
        Assert.Null(AnimalBody.ActivityOf(world, world.Fauna[0], world.CurrentDate.TotalHours));
    }

    [Fact]
    public void Animals_come_back_from_outside_when_the_species_is_gone()
    {
        var alone = Wild(Rules with { Species = [Wolf with { ArrivalsPerYear = 0 }] }, 0);
        var open = Wild(Rules with { Species = [Wolf with { ArrivalsPerYear = 12 }] }, 0);
        foreach (var world in new[] { alone, open }) new WorldClock([new FaunaLifecycleSystem()]).Run(world, 180 * DayHours);

        Assert.Empty(alone.Fauna);
        Assert.NotEmpty(open.Fauna);
        Assert.All(open.Fauna, a => Assert.True(a.Position.X == 0 || a.Position.Y == 0 || a.Position.X == open.Map.Width - 1 || a.Position.Y == open.Map.Height - 1 || !a.IsAlive || a.BornTick < 0));
    }

    // ---------- a caça e a carne

    private static readonly WildlifeRules Sure = Rules with
    {
        Hunting = Rules.Hunting with { CatchPerHour = 1, ReferenceAnimals = 1, Right = HuntRight.Free, AccidentPerHunt = 0 },
        Species = [Rabbit with { DangerPerHunt = 0 }, Wolf with { DangerPerHunt = 0 }],
    };

    private static WorldState Village(WildlifeRules rules, long foodPerHome, CrimeRules? crime = null)
    {
        var world = ScenarioRunner.Create(4, initialPopulation: 30, wildlifeRules: rules, crimeRules: crime).World;
        foreach (var home in world.Households)
        {
            if (home.Stock.GetValueOrDefault(Food) is > 0 and var had) home.Withdraw(Food, had);
            if (foodPerHome > 0) home.Deposit(Food, foodPerHome * home.Members.Count);
        }
        for (int i = 0; i < 60; i++)
            EcologyScenarioSeeder.AddGrown(world, new Animal(world.NextAnimalIdAndAdvance(), "rabbit", new CellCoord(i % 10, i / 10), true, null, LazyNeed.Initial(100, 0, 0)));
        return world;
    }

    private static void HuntDays(WorldState world, int days, IWorldEventSink? sink = null) =>
        new WorldClock([new LivingWorld.Simulation.Climate.WeatherSystem(), new HuntingSystem()], sink: sink).Run(world, days * DayHours);

    [Fact]
    public void A_hungry_house_hunts_and_the_meat_becomes_food_in_the_pot_while_the_animals_go_down()
    {
        var world = Village(Sure, foodPerHome: 0);
        var sink = new Sink();
        int before = world.Fauna.Count(a => a.IsAlive);
        HuntDays(world, 4, sink);
        var ledger = world.Wildlife!;

        Assert.True(ledger.Kills > 0);
        Assert.Equal(ledger.Kills, before - world.Fauna.Count(a => a.IsAlive));
        Assert.Equal(ledger.Kills, sink.Events.Count(e => e.Kind == WorldEventKind.AnimalHunted));
        Assert.True(ledger.EatenUnits > 0);
        Assert.Equal(ledger.EatenUnits, world.Households.Sum(h => h.Stock.GetValueOrDefault(Food)));
        Assert.Equal(ledger.MeatUnits, ledger.EatenUnits + ledger.SpoiledUnits + world.Households.Sum(h => h.Stock.GetValueOrDefault(Meat)));
        Assert.Equal(world.Households.Sum(h => h.Stock.GetValueOrDefault(Meat)), ledger.Meat.Sum(l => l.Units));
    }

    /// <summary>Deixa <paramref name="rabbits"/> coelhos na mata e caça dez dias com fome.</summary>
    private static (long Hunts, int Left) HuntThin(int rabbits, int shelter, double catchPerHour)
    {
        var world = Village(Sure with
        {
            Hunting = Sure.Hunting with { CatchPerHour = catchPerHour, ReferenceAnimals = 40 },
            Species = [Rabbit with { DangerPerHunt = 0, Shelter = shelter }, Wolf with { DangerPerHunt = 0 }],
        }, foodPerHome: 0);
        foreach (var extra in world.Fauna.Where(a => a.IsAlive && a.Species == "rabbit").Skip(rabbits).ToList()) world.RemoveAnimal(extra.Id);
        HuntDays(world, 10);
        return (world.Wildlife!.Hunts, world.Fauna.Count(a => a.IsAlive && a.Species == "rabbit"));
    }

    [Fact]
    public void The_last_rabbits_are_in_their_burrows_and_the_hunt_does_not_empty_the_woods()
    {
        Assert.True(HuntThin(12, shelter: 0, catchPerHour: 0.5).Left < HuntThin(12, shelter: 80, catchPerHour: 0.5).Left);
        Assert.True(HuntThin(12, shelter: 80, catchPerHour: 0.5).Left > 0);
    }

    [Fact]
    public void Thin_woods_send_fewer_people_out_to_hunt() =>
        Assert.True(2 * HuntThin(8, shelter: 80, catchPerHour: 0).Hunts < HuntThin(60, shelter: 80, catchPerHour: 0).Hunts);

    [Fact]
    public void A_house_with_a_full_pantry_stays_home()
    {
        var world = Village(Sure, foodPerHome: 60);
        HuntDays(world, 5);
        Assert.Equal(0, world.Wildlife!.Hunts);
    }

    [Fact]
    public void Hunting_costs_the_day_and_hunger()
    {
        var world = Village(Sure, foodPerHome: 0);
        var before = world.Npcs.ToDictionary(n => n.Id.Value, n => n.HungerAt(DayHours));
        HuntDays(world, 1);
        long day = world.CurrentDate.TotalHours / DayHours;

        Assert.NotEmpty(world.Wildlife!.Out);
        Assert.All(world.Wildlife.Out, id =>
        {
            Assert.True(world.Wildlife.OutToday(id, day));
            Assert.False(world.Wildlife.OutToday(id, day + 1));
            Assert.True(world.FindNpc(new NpcId(id))!.HungerAt(world.CurrentDate.TotalHours) < before[id]);
        });
    }

    [Fact]
    public void The_hunt_can_wound_the_hunter()
    {
        var world = Village(Sure with { Hunting = Sure.Hunting with { AccidentPerHunt = 1, AccidentFatalShare = 0 } }, foodPerHome: 0);
        var sink = new Sink();
        HuntDays(world, 1, sink);
        var hurt = sink.Events.Where(e => e.Kind == WorldEventKind.HuntingAccident).Select(e => long.Parse(e.Payload.Split('|')[0])).ToList();

        Assert.Equal(world.Wildlife!.Hunts, hurt.Count);
        Assert.All(hurt, id => Assert.True(world.FindNpc(new NpcId(id))!.Health < 100));
    }

    /// <summary>#1338: o mato também mata, com a causa no registro; e é raro: poucas mortes em cem mil dias de caça.</summary>
    [Fact]
    public void A_hunting_accident_may_kill_and_the_cause_is_recorded()
    {
        var world = Village(Sure with { Hunting = Sure.Hunting with { AccidentPerHunt = 1, AccidentFatalShare = 1 } }, foodPerHome: 0);
        var sink = new Sink();
        HuntDays(world, 1, sink);
        var dead = sink.Events.Where(e => e.Kind == WorldEventKind.Accident).ToList();

        Assert.NotEmpty(dead);
        Assert.Equal(world.Wildlife!.Hunts, dead.Count);
        Assert.All(dead, e => Assert.EndsWith("|" + HuntingSystem.DeathCause, e.Payload));
        Assert.All(dead, e => Assert.False(world.FindNpc(new NpcId(long.Parse(e.Payload.Split('|')[0])))!.IsAlive));
        Assert.DoesNotContain(sink.Events, e => e.Kind == WorldEventKind.HuntingAccident);
        Assert.InRange(Rules.Hunting.AccidentPerHunt * Rules.Hunting.AccidentFatalShare, 1e-6, 1e-4);
    }

    /// <summary>#1338: o corpo já no fim não resiste ao ferimento que outro aguentaria.</summary>
    [Fact]
    public void A_weak_hunter_dies_of_the_wound_a_strong_one_survives()
    {
        var world = Village(Sure with { Hunting = Sure.Hunting with { AccidentPerHunt = 1, AccidentFatalShare = 0, AccidentHarm = 60 } }, foodPerHome: 0);
        foreach (var npc in world.Npcs) npc.SetHealth(npc.Id.Value % 2 == 0 ? 55 : 100);
        var sink = new Sink();
        HuntDays(world, 1, sink);
        var hurt = sink.Events.Where(e => e.Kind == WorldEventKind.HuntingAccident).Select(e => long.Parse(e.Payload.Split('|')[0])).ToList();
        var dead = sink.Events.Where(e => e.Kind == WorldEventKind.Accident).Select(e => long.Parse(e.Payload.Split('|')[0])).ToList();

        Assert.Equal(world.Wildlife!.Hunts, hurt.Count + dead.Count);
        Assert.NotEmpty(dead);
        Assert.All(dead, id => Assert.Equal(0, id % 2));
        Assert.All(hurt, id => Assert.Equal(40, world.FindNpc(new NpcId(id))!.Health));
    }

    /// <summary>#1338: o dia é um só: quem cata lenha hoje não caça hoje.</summary>
    [Fact]
    public void Who_gathers_wood_today_does_not_hunt_today()
    {
        var world = Village(Sure, foodPerHome: 0);
        var fuel = new ResourceType(world.HearthRules!.FuelResourceId);
        foreach (var home in world.Households)
            if (home.Stock.GetValueOrDefault(fuel) is > 0 and var had) home.Withdraw(fuel, had);
        foreach (var house in world.Hearth!.Houses) house.EmberMilli = 0;
        foreach (var npc in world.Npcs) npc.TryDebitWallet(npc.Wallet);
        var clock = new WorldClock(ScenarioRunner.DefaultSystems().Where(s => s is HuntingSystem || s.Name is "climate-year" or "weather" or LivingWorld.Simulation.Hearth.HearthSystem.SystemName).ToList());
        int gathered = 0, hunted = 0;
        for (int d = 0; d < 20; d++)
        {
            clock.Run(world, DayHours);
            long day = world.Wildlife!.OutDay;
            hunted += world.Wildlife.Out.Count;
            foreach (var house in world.Hearth!.Houses.Where(h => h.GatherDay == day))
            {
                gathered++;
                Assert.DoesNotContain(house.Gatherer, world.Wildlife.Out);
            }
        }

        Assert.True(gathered > 0 && hunted > 0, $"{gathered} dias de lenha, {hunted} de caça");
    }

    [Theory]
    [InlineData(-10, 20)]
    [InlineData(10, 4)]
    [InlineData(26, 1)]
    public void Meat_lasts_longer_in_the_cold(double celsius, double days) =>
        Assert.Equal(days, HuntingSystem.LifeDays(Rules.Hunting, celsius), 2);

    [Fact]
    public void Meat_nobody_eats_in_time_spoils()
    {
        var world = Village(Sure with { Hunting = Sure.Hunting with { IdleBelowDays = 0, MeatLifeDaysAt10C = 0.5, MeatMaxDays = 1 } }, foodPerHome: 0);
        var home = world.Households.First(h => h.Members.Count > 0);
        HuntingSystem.Store(world, world.WildlifeRules!.Hunting, world.Wildlife!, home, 50);
        HuntDays(world, 2);

        Assert.Equal(0, home.Stock.GetValueOrDefault(Meat));
        Assert.Equal((home.Members.Count, 50L - home.Members.Count), (world.Wildlife!.EatenUnits, world.Wildlife.SpoiledUnits));
    }

    // ---------- a norma da época

    private static WildlifeRules Lords => Sure with { Hunting = Sure.Hunting with { Right = HuntRight.Lord, WardenPerHunt = 1, FearOfCourt = 1 } };

    private static Npc MakeGuard(WorldState world)
    {
        var guard = world.Npcs.Where(n => n.IsAlive && world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) == LivingWorld.Domain.Population.Body.LifeStage.Adult)
            .OrderBy(n => n.Id.Value).First();
        guard.ChangeTrade(new ProfessionType(world.TheftRules.GuardProfessionId), 0);
        return guard;
    }

    [Fact]
    public void Where_the_game_is_the_lords_the_warden_takes_the_poacher_to_court_and_the_fine_keeps_the_coin()
    {
        var world = Village(Lords, foodPerHome: 0);
        var guard = MakeGuard(world);
        HuntDays(world, 1);
        var cases = world.Crime!.Cases.Where(c => c.Kind == CrimeKind.Poaching).ToList();
        Assert.NotEmpty(cases);
        Assert.All(cases, c => Assert.Equal((guard.Id.Value, true, c.Offender), (c.ReportedBy, c.Caught, c.Accused)));

        long Money() => world.Npcs.Sum(n => n.Wallet.Amount) + world.Cities.Sum(c => c.Treasury.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount);
        long before = Money();
        var sink = new Sink();
        new WorldClock([new CrimeSystem()], sink: sink).Run(world, 25 * DayHours); // passa um dia de corte
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.Verdict && e.Payload.Contains("caca_proibida"));
        Assert.Equal(before, Money());
    }

    [Fact]
    public void Free_hunting_opens_no_case_and_without_a_guard_nobody_is_caught()
    {
        var free = Village(Sure with { Hunting = Sure.Hunting with { WardenPerHunt = 1 } }, foodPerHome: 0);
        MakeGuard(free);
        var unguarded = Village(Lords, foodPerHome: 0);
        foreach (var world in new[] { free, unguarded }) HuntDays(world, 1);

        Assert.DoesNotContain(free.Crime!.Cases, c => c.Kind == CrimeKind.Poaching);
        Assert.DoesNotContain(unguarded.Crime!.Cases, c => c.Kind == CrimeKind.Poaching);
        Assert.True(unguarded.Wildlife!.Hunts > 0);
    }

    [Fact]
    public void Fear_of_the_court_keeps_hunters_home()
    {
        long Hunts(double fear)
        {
            var world = Village(Lords, foodPerHome: 0);
            var row = world.Crime!.EnsureDeterrence(world.Cities[0].Id.Value);
            row.Level = fear;
            HuntDays(world, 1);
            return world.Wildlife!.Hunts;
        }

        Assert.True(Hunts(0) > 0);
        Assert.Equal(0, Hunts(1));
    }

    // ---------- snapshot e determinismo

    [Fact]
    public void The_hunting_village_survives_a_reload_and_goes_on_the_same()
    {
        var (world, clock) = ScenarioRunner.Create(6, initialPopulation: 40, wildlifeRules: Sure);
        foreach (var home in world.Households) if (home.Stock.GetValueOrDefault(Food) is > 0 and var had) home.Withdraw(Food, had);
        EcologyScenarioSeeder.SeedDefault(world);
        clock.Run(world, 3 * DayHours);
        Assert.True(world.Wildlife!.Hunts > 0);
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(back));

        clock.Run(world, 2 * DayHours);
        new WorldClock(ScenarioRunner.DefaultSystems()).Run(back, 2 * DayHours);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(back));
    }

    /// <summary>#96: quem vive da caça faz dela um ofício, como a pesca: quem sabe acha mais, vai antes do outro da casa e segue sendo do ofício de origem.</summary>
    [Fact]
    public void Who_lives_off_the_woods_becomes_a_hunter_and_brings_more()
    {
        (long Kills, WorldState World) Run(ulong seed, double skill)
        {
            var (world, _) = ScenarioRunner.Create(seed, initialPopulation: 40, wildlifeRules: Rules with { Hunting = Rules.Hunting with { Right = HuntRight.Free, IdleBelowDays = 1_000, HungryBelowDays = 999, CatchPerHour = 0.02, AccidentPerHunt = 0 } });
            world.UseTrades(null, new LivingWorld.Domain.Population.Trades.EmergentTradeRules { MinActivityHours = 8, MinMonths = 1, MinPractitioners = 1, RecognitionChancePm = 1000 });
            EcologyScenarioSeeder.SeedDefault(world);
            HuntDays(world, 28);
            var hunter = world.TradeBook!.Practices.Where(p => p.Key == "activity:GameHunting").MaxBy(p => p.Hours)!;
            Assert.True(hunter.Hours >= Rules.Hunting.HoursPerHunt, $"{hunter.Hours} h, {world.Wildlife!.Hunts} caçadas");
            world.CurrentDate = world.CurrentDate.AddHours(world.Calendar.HoursPerMonth);
            new LivingWorld.Simulation.Population.Trades.TradeEmergenceSystem(ScenarioRunner.DefaultSkillsRules).Tick(world, new TickContext(world, world.Rng, world.Scheduler));
            var trade = Assert.Single(world.TradeBook.Trades, t => t.Activity == "GameHunting");
            foreach (var npc in world.Npcs) npc.GainSkill(new(trade.SkillId), skill - npc.Skills.Get(new(trade.SkillId)), 100);
            long before = world.Wildlife!.Kills;
            HuntDays(world, 28);
            return (world.Wildlife.Kills - before, world);
        }

        var seeds = Enumerable.Range(1, 12).Select(i => (ulong)i).ToList();
        var village = Run(1, 100).World;
        long able = seeds.Sum(s => Run(s, 100).Kills), unable = seeds.Sum(s => Run(s, 0).Kills);
        Assert.True(able > unable, $"{able} x {unable}");
        var born = village.TradeBook!.Trades.Single(t => t.Activity == "GameHunting");
        Assert.Contains(village.Npcs, n => n.Profession.Id == born.ProfessionId);
    }

    /// <summary>Quem caça é quem está livre: o preso e o corpo do jogador não vão, e quem tem trato por dia (#172) só larga o serviço com a despensa no fim.</summary>
    [Fact]
    public void The_hunter_is_who_is_free_not_the_jailed_nor_who_works_by_the_day()
    {
        var world = ScenarioRunner.Create(1).World;
        foreach (var npc in world.Npcs) npc.Fire();
        Npc? Goes(LivingWorld.Domain.Population.Family.Household house, bool hungry) => HuntingSystem.Hunter(world, Rules.Hunting, house, hungry);
        var home = world.Households.First(h => Goes(h, false) is { } a && h.Members.Any(id => id != a.Id
            && world.Npcs.First(n => n.Id == id) is { Health: >= 50 } b && world.LifeStageRules.LifeStageOf(b.AgeYears(world.CurrentDate)) == LivingWorld.Domain.Population.Body.LifeStage.Adult));
        var first = Goes(home, false)!;

        var job = new LivingWorld.Simulation.Economy.Labor.Daily.DayJob { Npc = first.Id.Value, Payer = home.Id.Value, UntilTick = 900 };
        world.DayLabourBook.Add(job);
        var second = Goes(home, false)!;
        Assert.NotEqual(first.Id, second.Id);

        second.SetControlledAction(LivingWorld.Domain.Behavior.ActionType.Idle);
        Assert.NotEqual(second.Id, Goes(home, false)?.Id);
        second.SetControlledAction(null);

        long now = world.CurrentDate.TotalHours;
        foreach (var id in home.Members.Where(id => id != first.Id))
            CourtCustody.Put(world, world.Npcs.First(n => n.Id == id), CustodyKind.Sentence, 1, home.Location, now + 900, now);
        Assert.Null(Goes(home, false));
        Assert.Equal(first.Id, Goes(home, true)!.Id);
    }
}
