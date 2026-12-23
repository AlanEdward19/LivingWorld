using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Fauna;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Health;

/// <summary>Doença como coisa viva (#166): mutação, salto de bicho, imunidade entre parentes, medo com quarentena, linhagem que fica
/// e que some, e a doença solta à mão com o "e se" em cópia.</summary>
public class DiseaseEvolutionTests
{
    private static readonly WorldCalendar Calendar = new(24, 30, 12);
    private static readonly Personality Neutral = Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!;
    private static readonly Personality Wary = Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 100).Value!;
    private static readonly CellCoord Here = new(1, 1);
    private static readonly DiseaseEvolutionRules Quiet = new() { MutationPerCase = 0, SpilloverPerAnimalYear = 0 };
    private static readonly DiseaseProfile Cough = new(1, 0.2, 0.1, 8, 720) { Route = DiseaseRoute.Respiratory, HealthPenalty = 30 };

    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static DiseaseRules Rules(DiseaseEvolutionRules? evolution, params DiseaseProfile[] profiles) =>
        new(true, profiles, int.MaxValue, 0) { Evolution = evolution, CommunityContactsPerDay = 3, BedriddenVisitFactor = 0.5, CareWorkShare = 0 };

    private static WorldState NewWorld(DiseaseRules rules, ulong seed = 1) => new(
        Calendar, seed, ScenarioRunner.DefaultMap(1), ScenarioRunner.DefaultPopulationCatalog,
        ScenarioRunner.DefaultPopulationRules, ScenarioRunner.DefaultNeedsRules, ScenarioRunner.DefaultActionCatalog,
        ScenarioRunner.DefaultLifeStageRules, familyRules: ScenarioRunner.DefaultFamilyRules, diseaseRules: rules);

    private static Npc Add(WorldState world, int ageYears = 25, Personality? personality = null)
    {
        var npc = new Npc(
            world.NextNpcIdAndAdvance(), "npc", Sex.Male, WorldDate.Epoch(Calendar).AddYears(-ageYears), new CultureId(1),
            Here, null, null, household: null, health: 100, personality: personality ?? Neutral, profession: new ProfessionType(1), currentLocation: Here);
        world.AddNpc(npc);
        return npc;
    }

    private static Household House(WorldState world, params Npc[] members)
    {
        var home = new Household(world.NextHouseholdIdAndAdvance(), Here, members[0].Id, members.Select(m => m.Id).ToList());
        world.AddHousehold(home);
        foreach (var m in members) m.JoinHousehold(home.Id);
        return home;
    }

    /// <summary>Vila de casas de cinco.</summary>
    private static void Village(WorldState world, int houses)
    {
        for (int h = 0; h < houses; h++) House(world, Enumerable.Range(0, 5).Select(i => Add(world, 10 + i * 10)).ToArray());
    }

    private static Sink Days(WorldState world, int days)
    {
        var sink = new Sink();
        new WorldClock([new OutbreakSystem()], sink: sink).Run(world, days * 24L);
        return sink;
    }

    private static TickContext Ctx(WorldState world, IWorldEventSink? sink = null) => new(world, world.Rng, world.Scheduler, sink);

    private static void Sick(WorldState world, Npc npc, int disease = 1, int days = 10, bool inBed = false)
    {
        long now = world.CurrentDate.TotalHours;
        world.AddInfection(new Infection(npc.Id, disease, now + days * 24L) { InfectedTick = now, OnsetTick = now, Symptomatic = inBed, Bedridden = inBed });
    }

    // ---------- mutação ----------

    [Fact]
    public void A_case_can_be_of_a_new_lineage_and_the_same_seed_makes_the_same_lineages_in_the_same_order()
    {
        string Ledger(ulong seed)
        {
            var world = NewWorld(Rules(new DiseaseEvolutionRules { MutationPerCase = 0.2, SpilloverPerAnimalYear = 0 }, Cough), seed);
            Village(world, 20);
            Sick(world, world.Npcs[0]);
            Days(world, 60);
            return System.Text.Json.JsonSerializer.Serialize(world.Diseases);
        }

        string first = Ledger(1);
        Assert.Equal(first, Ledger(1));
        Assert.NotEqual(first, Ledger(2));
        Assert.NotEqual("null", first);
    }

    [Fact]
    public void A_daughter_differs_from_its_mother_keeps_the_family_and_is_infected_by_the_common_rules()
    {
        var world = NewWorld(Rules(new DiseaseEvolutionRules { MutationPerCase = 1, SpilloverPerAnimalYear = 0 }, Cough with { ContagionPerContactDay = 1, Lethality = 0 }));
        House(world, Add(world), Add(world));
        Sick(world, world.Npcs[0]);
        Days(world, 1);

        var strain = Assert.Single(world.Diseases!.Living);
        Assert.Equal(DiseaseOrigin.Mutation, strain.Origin);
        Assert.Equal((2, 1, 1), (strain.Id, strain.ParentId, strain.RootId));
        Assert.NotEqual(Cough with { Id = 2 }, strain.Profile);
        Assert.Null(DiseaseProfileCheck.Validate(strain.Profile));
        Assert.True(world.IsInfected(world.Npcs[1].Id, strain.Id));
    }

    [Fact]
    public void Contagion_and_lethality_rise_together_so_deadliness_has_a_price()
    {
        var rules = new DiseaseEvolutionRules();
        var rng = new WorldRng(7);
        var pairs = Enumerable.Range(0, 400).Select(i => DiseaseForge.Mutate(Cough, Cough, 2, rules, rng))
            .Select(p => (C: Math.Log(p.ContagionPerContactDay / 0.2), L: Math.Log(p.Lethality / 0.1))).ToList();
        double mc = pairs.Average(p => p.C), ml = pairs.Average(p => p.L);
        double correlation = pairs.Sum(p => (p.C - mc) * (p.L - ml))
            / Math.Sqrt(pairs.Sum(p => (p.C - mc) * (p.C - mc)) * pairs.Sum(p => (p.L - ml) * (p.L - ml)));
        Assert.InRange(correlation, 0.4, 0.95);
    }

    /// <summary>A seleção escolhe sempre a filha que mais contagia; o modo de vida da família segura até onde isso vai.</summary>
    [Fact]
    public void Contagion_does_not_climb_without_limit_when_the_most_contagious_daughter_always_wins()
    {
        double After(double pull)
        {
            var rules = new DiseaseEvolutionRules { FamilyPull = pull };
            var rng = new WorldRng(7);
            var mother = Cough with { ContagionPerContactDay = 0.01 };
            var root = mother;
            for (int step = 0; step < 40; step++)
                mother = Enumerable.Range(0, 5).Select(_ => DiseaseForge.Mutate(mother, root, 2, rules, rng)).MaxBy(p => p.ContagionPerContactDay)!;
            return mother.ContagionPerContactDay / root.ContagionPerContactDay;
        }

        Assert.True(After(0) > 20, $"sem freio {After(0)}");
        Assert.InRange(After(new DiseaseEvolutionRules().FamilyPull), 1, 4);
    }

    [Fact]
    public void Without_evolution_no_lineage_is_born_and_nothing_is_written()
    {
        var world = NewWorld(Rules(null, Cough));
        Village(world, 20);
        Sick(world, world.Npcs[0]);
        Days(world, 60);

        Assert.Null(world.Diseases);
        string json = WorldSnapshot.Serialize(world);
        Assert.DoesNotContain("\"Diseases\":{\"NextId\"", json);
        Assert.DoesNotContain("ClosedHouse", json);
        Assert.DoesNotContain("\"Evolution\"", json);
    }

    // ---------- família, imunidade ----------

    [Fact]
    public void Immunity_to_a_relative_protects_by_closeness()
    {
        Assert.Equal(1, DiseaseForge.CrossProtection(0.3, 0.3));
        Assert.Equal(0.5, DiseaseForge.CrossProtection(0, 0.5), 9);
        Assert.Equal(0, DiseaseForge.CrossProtection(-0.6, 0.6));

        int Protected(double antigen)
        {
            var world = NewWorld(Rules(Quiet, Cough));
            var people = Enumerable.Range(0, 300).Select(_ => Add(world)).ToList();
            world.AddStrain(new DiseaseStrain(2, Cough with { Id = 2 }, DiseaseOrigin.Mutation, 1, 1, 0, default) { Antigen = antigen });
            foreach (var npc in people) world.SetImmunity(npc.Id, 1, 10_000);
            return people.Count(npc => !OutbreakSystem.IsSusceptible(world, world.FindDisease(2)!, npc.Id, 0));
        }

        Assert.Equal(300, Protected(0));
        Assert.InRange(Protected(0.5), 110, 190);
        Assert.Equal(0, Protected(1));
    }

    // ---------- extinção, endemia ----------

    /// <summary>Aceite: na mesma vila, a linhagem que mata muito circula menos que a que mata pouco (ela perde o hospedeiro).</summary>
    [Fact]
    public void A_deadly_lineage_circulates_for_less_time_than_a_mild_one_in_18_of_20_seeds()
    {
        var results = new (long Mild, long Deadly)[20];
        Parallel.For(0, results.Length, i =>
        {
            long Circulated(double lethality)
            {
                var world = NewWorld(Rules(Quiet), (ulong)i + 1);
                Village(world, 40);
                var profile = new DiseaseProfile(0, 0.02, lethality, 20, 20) { Name = "fixture" };
                Assert.True(DiseaseIntroductions.Apply(world, Ctx(world), new DiseaseIntroduction { Profile = profile, Region = new(1, 1, 0), Cases = 10 }).IsSuccess);
                Days(world, 720);
                long last = world.Diseases!.Living.Select(s => s.LastCaseTick).Concat(world.Diseases.Extinct.Select(e => e.ExtinctTick)).Max();
                return last;
            }

            results[i] = (Circulated(0.02), Circulated(0.8));
        });

        int shorter = results.Count(r => r.Deadly < r.Mild);
        Assert.True(shorter >= 18, $"{shorter}/20: " + string.Join(" ", results.Select(r => $"{r.Deadly / 24}<{r.Mild / 24}")));
    }

    [Fact]
    public void A_lineage_with_no_case_and_no_place_goes_extinct_and_the_ledger_keeps_its_story()
    {
        var world = NewWorld(Rules(Quiet));
        var npc = Add(world);
        var profile = new DiseaseProfile(0, 0, 0, 3, 100) { Name = "febre curta" };
        Assert.True(DiseaseIntroductions.Apply(world, Ctx(world), new DiseaseIntroduction { Profile = profile, NpcId = npc.Id.Value }).IsSuccess);
        var events = Days(world, 10).Events;

        Assert.Empty(world.Diseases!.Living);
        var gone = Assert.Single(world.Diseases.Extinct);
        Assert.Equal(("febre curta", 1, 0), (gone.Name, gone.Cases, gone.Deaths));
        Assert.Contains(events, e => e.Kind == WorldEventKind.DiseaseExtinct);
        Assert.Equal("febre curta", world.DiseaseName(gone.Id));
    }

    [Fact]
    public void A_lineage_that_keeps_circulating_becomes_endemic_and_the_people_name_it()
    {
        var world = NewWorld(Rules(Quiet with { EndemicAfterDays = 90 }, Cough));
        Village(world, 40);
        world.AddStrain(new DiseaseStrain(2, new DiseaseProfile(2, 0.02, 0, 20, 20) { Route = DiseaseRoute.WaterFood }, DiseaseOrigin.Mutation, 1, 1, 0, default) { Antigen = 1 });
        foreach (var npc in world.Npcs.Where(n => n.Id.Value % 10 == 0).ToList()) // um por casa em metade das casas
        {
            Sick(world, npc, 2);
            DiseaseEvolution.CountCase(world, Ctx(world), world.Infections.First(i => i.Npc == npc.Id), 0);
        }

        var events = Days(world, 120).Events;
        var strain = Assert.Single(world.Diseases!.Living);
        Assert.True(strain.Recognized && strain.Endemic);
        Assert.StartsWith("fluxo", strain.Profile.Name);
        Assert.Single(events, e => e.Kind == WorldEventKind.DiseaseBecameEndemic);
    }

    // ---------- salto de bicho ----------

    [Fact]
    public void A_disease_can_jump_from_an_animal_to_someone_near_and_never_from_one_far_away()
    {
        WorldState Run(CellCoord at)
        {
            var world = NewWorld(Rules(Quiet with { SpilloverPerAnimalYear = 360 }, Cough));
            House(world, Add(world), Add(world));
            world.AddAnimal(new Animal(new AnimalId(1), "Rat", at, true, null, default));
            Days(world, 2);
            return world;
        }

        var near = Run(new(3, 1));
        var strain = Assert.Single(near.Diseases!.Living);
        Assert.Equal((DiseaseOrigin.Animal, "Rat"), (strain.Origin, strain.Species));
        Assert.Contains(near.Infections, i => i.Disease == strain.Id);
        Assert.Equal($"disease-{strain.Id}", near.Fauna[0].VectorDisease);
        Assert.Null(Run(new(1 + Quiet.SpilloverRadiusCells + 1, 1)).Diseases);
    }

    // ---------- medo, quarentena ----------

    /// <summary>A mesma vila com uma doença nova: o povo que a viu matar fecha a casa, o que não viu morrer ninguém não fecha.</summary>
    private static (WorldState World, Household Home, Sink Events) FearedDisease(int deaths)
    {
        var world = NewWorld(Rules(Quiet, Cough));
        var home = House(world, Add(world, 40, Wary), Add(world, 38, Wary), Add(world, 12));
        House(world, Add(world), Add(world));
        world.AddStrain(new DiseaseStrain(2, Cough with { Id = 2, Lethality = 0, ContagionPerContactDay = 0, BedriddenShare = 1 }, DiseaseOrigin.Mutation, 1, 1, 0, default)
        { Antigen = 1, Cases = 10, Deaths = deaths, Recognized = true });
        Sick(world, world.Npcs[3], 2, inBed: true);
        Sick(world, world.Npcs[4], 2, inBed: true);
        Sick(world, world.Npcs[2], 2);
        return (world, home, Days(world, 1));
    }

    [Fact]
    public void A_house_afraid_of_a_disease_it_saw_kill_closes_its_door_and_stops_working_outside()
    {
        var (world, home, sink) = FearedDisease(deaths: 9);
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.HouseholdQuarantined);
        Assert.True(world.IsHouseClosed(home.Id));
        var head = world.Npcs[0];
        Assert.Equal(ActionType.Idle, SickBehavior.Constrain(world, head, ActionType.Work, world.CurrentDate.TotalHours));
        Assert.Equal(ActionType.Idle, SickBehavior.Constrain(world, head, ActionType.Socialize, world.CurrentDate.TotalHours));
        Assert.Equal(ActionType.Eat, SickBehavior.Constrain(world, head, ActionType.Eat, world.CurrentDate.TotalHours));

        var restored = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.True(restored.IsHouseClosed(home.Id));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(restored));

        Days(world, 12); // o doente sarou: a porta se abre
        Assert.False(world.IsHouseClosed(home.Id));
    }

    [Fact]
    public void Nobody_closes_the_house_for_a_disease_that_kills_no_one()
    {
        var (world, home, sink) = FearedDisease(deaths: 0);
        Assert.DoesNotContain(sink.Events, e => e.Kind == WorldEventKind.HouseholdQuarantined);
        Assert.False(world.IsHouseClosed(home.Id));
        Assert.Equal(ActionType.Work, SickBehavior.Constrain(world, world.Npcs[0], ActionType.Work, world.CurrentDate.TotalHours));
    }

    [Fact]
    public void A_closed_house_infects_its_own_and_not_the_village()
    {
        var world = NewWorld(Rules(Quiet, Cough with { ContagionPerContactDay = 1, Lethality = 0, IncubationDays = 5 }) with { CommunityContactsPerDay = 40, BedriddenVisitFactor = 1 });
        var home = House(world, Add(world), Add(world));
        var outsiders = Enumerable.Range(0, 20).Select(_ => Add(world)).ToList();
        Sick(world, world.Npcs[0], inBed: true);
        world.ReplaceInfection(world.Infections[0] with { ClosedHouse = home.Id.Value });
        Days(world, 1);

        Assert.True(world.IsInfected(world.Npcs[1].Id, 1));
        Assert.DoesNotContain(outsiders, npc => world.IsInfected(npc.Id, 1));
    }

    // ---------- mundo salvo ----------

    /// <summary>O mundo gravado antes da #166 (sem os campos novos no JSON) reabre com o mesmo hash, sem ganhar a regra, e segue igual.</summary>
    [Fact]
    public void A_world_saved_before_the_evolution_reopens_with_the_same_hash_and_goes_on_the_same()
    {
        var (today, _) = ScenarioRunner.Create(seed: 7);
        var (before, clock) = ScenarioRunner.Create(seed: 7, diseaseRules: DiseasePresets.PreIndustrial with { Evolution = null, Introductions = null });
        var stripped = JsonNode.Parse(WorldSnapshot.Serialize(today))!;
        Assert.True(Strip(stripped) > 0);
        Assert.Equal(WorldSnapshot.CanonicalHash(before), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(stripped.ToJsonString())));

        clock.Run(before, 24 * 200);
        Assert.NotEmpty(before.Infections); // há doente na hora de gravar
        string saved = WorldSnapshot.Serialize(before);
        Assert.Equal(0, Strip(JsonNode.Parse(saved)));
        var reopened = WorldSnapshot.Deserialize(saved);
        Assert.Equal(WorldSnapshot.CanonicalHash(before), WorldSnapshot.CanonicalHash(reopened));
        clock.Run(before, 24 * 20);
        new WorldClock(ScenarioRunner.DefaultSystems()).Run(reopened, 24 * 20);
        Assert.Equal(WorldSnapshot.CanonicalHash(before), WorldSnapshot.CanonicalHash(reopened));
    }

    private static int Strip(JsonNode? node)
    {
        int removed = 0;
        if (node is JsonArray list) foreach (var child in list) removed += Strip(child);
        if (node is not JsonObject o) return removed;
        foreach (string field in new[] { "Evolution", "Introductions", "ClosedHouse" }) if (o.Remove(field)) removed++;
        foreach (var (_, child) in o.ToList()) removed += Strip(child);
        return removed;
    }

    // ---------- intervenção e "e se" ----------

    [Fact]
    public void A_disease_made_by_hand_in_one_person_spreads_by_the_common_rules_and_is_reproducible()
    {
        (string Hash, Sink Sink, WorldState World) Run()
        {
            var world = NewWorld(Rules(null, Cough));
            Village(world, 10);
            var sink = new Sink();
            var done = DiseaseIntroductions.Apply(world, Ctx(world, sink),
                new DiseaseIntroduction { NpcId = 3, Profile = new DiseaseProfile(0, 0.4, 0.1, 10, 300) { Route = DiseaseRoute.Contact } });
            Assert.True(done.IsSuccess, done.Error);
            Assert.Equal([3L], done.Value!.NpcIds);
            Assert.Equal(2, done.Value.DiseaseId);
            Assert.StartsWith("pústula", done.Value.Name);
            Days(world, 8);
            return (WorldSnapshot.CanonicalHash(world), sink, world);
        }

        var (hash, sink, world) = Run();
        Assert.Equal(hash, Run().Hash);
        var introduced = Assert.Single(sink.Events, e => e.Kind == WorldEventKind.DiseaseIntroduced);
        Assert.Equal($"2|{world.DiseaseName(2)}|{world.FindNpc(new NpcId(3))!.City.Value}|3", introduced.Payload); // id|nome|cidade|pessoas
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.OutbreakStarted);
        Assert.True(world.FindStrain(2)!.Cases > 5);
    }

    [Theory]
    [InlineData("nada")]
    [InlineData("npc")]
    [InlineData("doença")]
    [InlineData("campo")]
    [InlineData("alvo")]
    [InlineData("cidade")]
    [InlineData("imune")]
    public void A_refused_introduction_writes_nothing(string why)
    {
        var world = NewWorld(Rules(null, Cough));
        Village(world, 2);
        world.SetImmunity(world.Npcs[0].Id, 1, 10_000);
        string before = WorldSnapshot.CanonicalHash(world);
        var request = why switch
        {
            "nada" => new DiseaseIntroduction { NpcId = 1 },
            "npc" => new DiseaseIntroduction { DiseaseId = 1, NpcId = 999 },
            "doença" => new DiseaseIntroduction { DiseaseId = 77, NpcId = 1 },
            "campo" => new DiseaseIntroduction { NpcId = 1, Profile = new DiseaseProfile(0, 2, 0, 5, 5) },
            "alvo" => new DiseaseIntroduction { DiseaseId = 1, NpcId = 1, City = "x" },
            "cidade" => new DiseaseIntroduction { DiseaseId = 1, City = "não existe" },
            _ => new DiseaseIntroduction { DiseaseId = 1, NpcId = world.Npcs[0].Id.Value },
        };
        var sink = new Sink();
        Assert.False(DiseaseIntroductions.Apply(world, Ctx(world, sink), request).IsSuccess);
        Assert.Empty(sink.Events);
        Assert.Equal(before, WorldSnapshot.CanonicalHash(world));
    }

    [Fact]
    public void An_introduction_reaches_a_city_or_a_region_with_the_cases_asked()
    {
        var (world, _) = ScenarioRunner.Create(3);
        var ctx = Ctx(world);
        var profile = new DiseaseProfile(0, 0.1, 0, 5, 5);
        var city = DiseaseIntroductions.Apply(world, ctx, new DiseaseIntroduction { Profile = profile, City = world.Cities[0].Name, Cases = 7 });
        Assert.Equal(7, city.Value!.NpcIds.Count);

        var spot = world.AliveNpcIndex.Alive[0].CurrentLocation;
        var region = DiseaseIntroductions.Apply(world, ctx, new DiseaseIntroduction { Profile = profile, Region = new(spot.X, spot.Y, 0), Cases = 1000 });
        Assert.Equal(world.AliveNpcIndex.Alive.Count(n => n.CurrentLocation == spot), region.Value!.NpcIds.Count);
    }

    [Fact]
    public void A_world_without_disease_runs_an_introduced_one_by_the_village_rules()
    {
        var world = NewWorld(DiseaseRules.Disabled);
        Village(world, 10);
        Assert.True(DiseaseIntroductions.Apply(world, Ctx(world), new DiseaseIntroduction { NpcId = 1, Profile = new DiseaseProfile(0, 0.5, 0, 10, 300) }).IsSuccess);
        Days(world, 15);
        Assert.True(world.FindStrain(1)!.Cases > 3);
    }

    [Fact]
    public void The_scenario_releases_its_disease_on_the_marked_day()
    {
        var introduction = new DiseaseIntroduction { NpcId = 1, Day = 3, Profile = new DiseaseProfile(0, 0, 0, 30, 5) { Name = "marcada" } };
        var world = NewWorld(Rules(null) with { Introductions = [introduction] });
        Village(world, 1);
        Days(world, 2);
        Assert.Null(world.Diseases);
        Days(world, 1);
        Assert.Equal("marcada", Assert.Single(world.Diseases!.Living).Profile.Name);
        Days(world, 3);
        Assert.Equal(1, world.Diseases!.Interventions);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_what_if_runs_on_copies_and_leaves_the_world_untouched()
    {
        var (world, _) = ScenarioRunner.Create(5);
        string before = WorldSnapshot.CanonicalHash(world);
        var request = new DiseaseIntroduction { City = world.Cities[0].Name, Cases = 5, Profile = new DiseaseProfile(0, 0.3, 0.5, 8, 300) { IncubationDays = 1 } };
        var result = DiseaseWhatIf.Run(WorldSnapshot.Serialize(world), request, 20);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal((0, 0), (result.Value!.Without.Cases, result.Value.Without.Deaths));
        Assert.True(result.Value.With.Cases > 5 && result.Value.With.Deaths > 0);
        Assert.True(result.Value.With.Alive < result.Value.Without.Alive);
        Assert.Equal(before, WorldSnapshot.CanonicalHash(world));
        Assert.Equal(result.Value.With, DiseaseWhatIf.Run(WorldSnapshot.Serialize(world), request, 20).Value!.With);
    }

    // ---------- cenário JSON ----------

    [Fact]
    public void Every_field_of_the_disease_block_goes_to_json_and_back()
    {
        var rules = DiseasePresets.PreIndustrial with
        {
            CareLevel = 0.25,
            Introductions = [new DiseaseIntroduction { DiseaseId = 1, City = "Vila", Cases = 2, Day = 40 }, new DiseaseIntroduction { Region = new(3, 4, 5), Profile = DiseasePresets.PreIndustrial.Diseases[4] }],
        };
        var block = DiseaseScenarioJson.Write(rules);
        var loaded = WorldRulesScenarioLoader.LoadDisease(new JsonObject { ["Disease"] = JsonNode.Parse(block.ToJsonString()) }.ToJsonString());

        Assert.True(loaded.IsSuccess, loaded.Error);
        Assert.Equal(block.ToJsonString(), DiseaseScenarioJson.Write(loaded.Value!).ToJsonString());
        // nenhum campo gravável do perfil ou da regra fica de fora do bloco
        foreach (var property in typeof(DiseaseProfile).GetProperties().Where(p => p.CanWrite))
            Assert.Contains(rules.Diseases, d => DiseaseScenarioJson.Write(rules with { Diseases = [d] })["Diseases"]![0]!.AsObject().ContainsKey(property.Name));
        foreach (var property in typeof(DiseaseRules).GetProperties().Where(p => p.CanWrite)) Assert.True(block.ContainsKey(property.Name), property.Name);
        foreach (var property in typeof(DiseaseEvolutionRules).GetProperties().Where(p => p.CanWrite)) Assert.True(block["Evolution"]!.AsObject().ContainsKey(property.Name), property.Name);
    }

    [Theory]
    [InlineData("""{"Enabled":true,"Diseases":[],"Evolution":{"MutationPerCase":2}}""", "Evolution.MutationPerCase")]
    [InlineData("""{"Enabled":true,"Diseases":[{"Id":1,"ContagionPerContactDay":0.1,"Lethality":0.1,"DurationDays":3,"ImmunityDays":3,"Avoidance":3}]}""", "Avoidance")]
    [InlineData("""{"Enabled":true,"Diseases":[{"Id":1,"ContagionPerContactDay":0.1,"Lethality":0.1,"DurationDays":3,"ImmunityDays":3,"Contagiao":3}]}""", "Diseases[0]")]
    [InlineData("""{"Enabled":true,"Diseases":[],"Introductions":[{"DiseaseId":9}]}""", "Introductions[0].DiseaseId")]
    [InlineData("""{"Enabled":true,"Diseases":[],"Mutacao":1}""", "Mutacao")]
    public void A_wrong_field_fails_naming_it(string block, string field)
    {
        var loaded = WorldRulesScenarioLoader.LoadDisease($"{{\"Disease\":{block}}}");
        Assert.False(loaded.IsSuccess);
        Assert.Contains(field, loaded.Error);
    }
}
