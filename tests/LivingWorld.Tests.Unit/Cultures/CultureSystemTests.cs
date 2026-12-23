using System.Text.Json.Nodes;
using LivingWorld.Domain.Cultures;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cultures;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared;
using static LivingWorld.Tests.Unit.Cultures.CultureWorlds;

namespace LivingWorld.Tests.Unit.Cultures;

/// <summary>#115: a virada de ano da cultura em mundos pequenos: criação, deriva, experiência, contato, cisão, fundação e fusão.</summary>
public class CultureSystemTests
{
    private const int Seeds = 20;
    private const int Pass = 18;
    private const string Collectivism = "coletivismo", Religiosity = "religiosidade", Militarism = "militarismo";
    private static readonly CultureRules Rules = CultureRules.Medieval;

    // --- Sem o bloco: o mundo de antes ---

    [Fact]
    public void Without_the_block_nothing_about_culture_reaches_the_snapshot_and_a_disabled_block_is_the_same_world()
    {
        var absent = ScenarioRunner.Create(5, initialPopulation: 30);
        var disabled = ScenarioRunner.Create(5, initialPopulation: 30, cultureRules: Rules with { Enabled = false });
        absent.Clock.Run(absent.World, 720);
        disabled.Clock.Run(disabled.World, 720);

        string json = WorldSnapshot.Serialize(absent.World);
        Assert.Equal((false, false, false, true),
            (json.Contains("CultureRules"), json.Contains("\"Cultures\""), json.Contains("CultureValues"), json.Contains("\"Culture\":{}")));
        Assert.Equal(WorldSnapshot.CanonicalHash(absent.World), WorldSnapshot.CanonicalHash(disabled.World));
    }

    [Fact]
    public void Culture_survives_the_snapshot_and_goes_on_the_same()
    {
        var world = TwoCities(3, Rules, eventsPerYear: true, years: 3, out _);
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(back));

        Years(world, 2);
        Years(back, 2);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(back));
    }

    // --- Pessoa ---

    /// <summary>A criança vive a primeira infância com os pais (povo 1, o da cidade) e, se <paramref name="adopted"/>, é criada
    /// a partir daí por uma casa do povo 2. Devolve a distância dela a quem a criou e aos pais, dez anos depois.</summary>
    private static (double Rearers, double Parents) Raise(ulong seed, bool adopted)
    {
        var world = Empty(seed, Rules.With((1, Collectivism, 80), (1, Religiosity, 90), (2, Collectivism, 25), (2, Religiosity, 30), (2, Militarism, 90)));
        var random = new Random((int)seed);
        var city = AddCity(world, 5, 5);
        for (int i = 0; i < 20; i++) AddHome(world, city, AddPerson(world, city, 30, 1, RandomPersonality(random)));
        var (mother, father) = (AddPerson(world, city, 28, 1, RandomPersonality(random)), AddPerson(world, city, 30, 1, RandomPersonality(random)));
        var child = AddPerson(world, city, 1, 1, RandomPersonality(random), mother.Id, father.Id);
        var (one, other) = (AddPerson(world, city, 31, 2, RandomPersonality(random)), AddPerson(world, city, 33, 2, RandomPersonality(random)));
        AddHome(world, city, mother, father, child);
        var adoptive = AddHome(world, city, one, other);

        Years(world, 2);
        if (adopted)
        {
            world.FindHousehold(child.Household!.Value)!.RemoveMember(child.Id);
            adoptive.AddMember(child.Id);
            child.JoinHousehold(adoptive.Id);
        }
        Years(world, 10);
        return (Distance(child, [one, other]), Distance(child, [mother, father]));
    }

    [Fact]
    public void An_adopted_child_ends_with_the_values_of_who_raised_it_and_the_one_who_stayed_with_the_parents_does_not()
    {
        var pairs = ParallelSeeds.Map(1, Seeds, seed => (Adopted: Raise(seed, true), Stayed: Raise(seed, false)));
        Assert.True(pairs.Count(p => p.Adopted.Rearers < p.Adopted.Parents) >= Pass, string.Join(" ", pairs.Select(p => p.Adopted)));
        Assert.True(pairs.Count(p => p.Stayed.Parents < p.Stayed.Rearers) >= Pass, string.Join(" ", pairs.Select(p => p.Stayed)));
    }

    [Fact]
    public void Temperament_shows_through_the_same_upbringing()
    {
        var world = Empty(1, Rules);
        var city = AddCity(world, 5, 5);
        var generous = AddPerson(world, city, 30, personality: Personality.Create(50, 50, 50, 50, 90, 50, 50, 90, 50, 90).Value!);
        var selfish = AddPerson(world, city, 30, personality: Personality.Create(50, 50, 50, 50, 10, 50, 50, 10, 50, 10).Value!);
        Years(world, 5);
        int axis = AxisOf(world, Collectivism);
        Assert.True(generous.CultureValues![axis] > selfish.CultureValues![axis]);
    }

    // --- Cidade ---

    [Fact]
    public void The_city_moves_towards_who_lives_in_it_only_with_drift_and_its_culture_is_the_majoritys()
    {
        int[] After(double drift)
        {
            var world = Empty(2, (Rules with { DriftPerYear = drift }).With((1, Collectivism, 90), (2, Collectivism, 10)));
            var city = AddCity(world, 5, 5);
            for (int i = 0; i < 10; i++) AddPerson(world, city, 30, 1);
            Years(world, 1);
            for (int i = 0; i < 11; i++) AddPerson(world, city, 30, 2);
            Years(world, 5);
            Assert.Equal(2, city.Culture.Dominant);
            return city.Culture.Values!;
        }
        int axis = AxisOf(Empty(2, Rules), Collectivism);
        int still = After(0)[axis], moved = After(Rules.DriftPerYear)[axis];
        Assert.Equal(9000, still);
        Assert.True(moved < 8000, $"{moved}");
    }

    [Fact]
    public void A_tie_between_cultures_goes_to_the_lowest_id()
    {
        var world = Empty(1, Rules);
        var city = AddCity(world, 5, 5);
        AddPerson(world, city, 30, 2);
        AddPerson(world, city, 30, 1);
        Years(world, 1);
        Assert.Equal(1, city.Culture.Dominant);
    }

    [Fact]
    public void An_outbreak_makes_the_city_that_lived_it_more_religious_than_the_same_city_without_it()
    {
        int After(bool outbreak)
        {
            var world = Empty(4, Rules);
            var city = AddCity(world, 5, 5);
            for (int i = 0; i < 20; i++) AddPerson(world, city, 30);
            Years(world, 5, eachYear: (year, ctx) =>
            {
                if (outbreak && year == 1) ctx.LogEvent(WorldEventKind.OutbreakStarted, $"1|1|{city.Id.Value}", "health-outbreak");
            });
            return city.Culture.Values![AxisOf(world, Religiosity)];
        }
        Assert.True(After(true) > After(false));
    }

    [Fact]
    public void An_animals_starvation_is_not_an_experience_of_the_people()
    {
        var world = Empty(4, Rules);
        var city = AddCity(world, 5, 5);
        var npc = AddPerson(world, city, 30);
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        ctx.LogEvent(WorldEventKind.Starvation, $"{npc.Id.Value}|1", "fauna-lifecycle");
        Assert.Empty(world.Cultures!.Year);
        ctx.LogEvent(WorldEventKind.Starvation, $"{npc.Id.Value}|1", "NpcDeath");
        Assert.Equal(city.Id.Value, Assert.Single(world.Cultures.Year).City);
    }

    [Fact]
    public void A_founded_city_starts_with_the_mothers_profile_and_a_merge_is_the_mean_weighted_by_population()
    {
        var world = Empty(1, Rules.With((1, Collectivism, 80), (2, Collectivism, 20)));
        var mother = AddCity(world, 2, 2);
        for (int i = 0; i < 30; i++) AddPerson(world, mother, 30, 1);
        Years(world, 1);
        var daughter = AddCity(world, 8, 8, mother.Id);
        Assert.Equal(mother.Culture.Values, daughter.Culture.Values);
        Assert.NotSame(mother.Culture.Values, daughter.Culture.Values);

        int axis = AxisOf(world, Collectivism);
        for (int i = 0; i < 10; i++) AddPerson(world, daughter, 30, 2);
        var (a, b) = ((int[])mother.Culture.Values!.Clone(), (int[])daughter.Culture.Values!.Clone());
        a[axis] = 8000;
        b[axis] = 4000;
        mother.SetCulture(mother.Culture with { Values = a });
        daughter.SetCulture(daughter.Culture with { Values = b });
        world.MergeCityInto(daughter, mother);
        Assert.Equal((8000 * 30 + 4000 * 10) / 40, mother.Culture.Values![axis]);
    }

    // --- Cisão ---

    /// <summary>Cenário de cisão: anos duros (empurrão grande), para a divergência caber no horizonte de 10 anos do gate.</summary>
    private static readonly CultureRules Harsh = Rules with
    {
        SplitYears = 3,
        SplitMinResidents = 20,
        MaxExperiencePerYear = 12,
        Experiences = [new CultureExperience("OutbreakStarted", "city:2", new Dictionary<string, double> { [Religiosity] = 12, ["abertura"] = -12, ["tradicao"] = 8 }),
        ],
    };

    /// <summary>Duas cidades de 40 pessoas, a dois campos uma da outra. Com <paramref name="eventsPerYear"/>, cada uma vive surtos
    /// próprios, sorteados pela seed: é a história que as separa.</summary>
    private static WorldState TwoCities(ulong seed, CultureRules rules, bool eventsPerYear, int years, out Sink sink)
    {
        var world = Empty(seed, rules);
        var random = new Random((int)seed);
        var cities = new[] { AddCity(world, 3, 3), AddCity(world, 5, 3) };
        foreach (var city in cities)
            for (int i = 0; i < 40; i++) AddPerson(world, city, 20 + random.Next(30), 1, RandomPersonality(random));
        sink = new Sink();
        Years(world, years, sink, (_, ctx) =>
        {
            foreach (var city in cities)
                if (random.NextDouble() < 0.4 && eventsPerYear)
                    ctx.LogEvent(WorldEventKind.OutbreakStarted, $"1|1|{city.Id.Value}", "health-outbreak");
        });
        return world;
    }

    [Fact]
    public void Two_isolated_cities_become_two_peoples_in_more_seeds_than_the_same_cities_in_contact()
    {
        int Peoples(double contactHours) => ParallelSeeds.Map(1, Seeds, seed =>
            TwoCities(seed, Harsh with { ContactRangeHours = contactHours }, true, 10, out _).Cultures!.Cultures.Any(c => c.Parent is not null)).Count(x => x);
        int isolated = Peoples(0), connected = Peoples(Rules.ContactRangeHours);
        Assert.True(isolated > connected, $"isoladas {isolated}, ligadas {connected}");
        Assert.True(isolated >= Seeds / 2, $"isoladas {isolated}: quase nada se separou, o teste não mediu a cisão");
    }

    [Fact]
    public void A_new_people_has_a_parent_an_event_a_valid_id_the_old_language_and_what_the_old_people_already_knew()
    {
        var (world, sink) = FirstSplit();
        var born = world.Cultures!.Cultures.First(c => c.Parent is not null);
        var fields = sink.Events.First(e => e.Kind == WorldEventKind.CultureEmerged).Payload.Split('|');
        Assert.Equal((born.Id.ToString(), born.City!.Value.ToString(), born.Parent!.Value.ToString()), (fields[0], fields[1], fields[2]));
        Assert.True(double.Parse(fields[3], System.Globalization.CultureInfo.InvariantCulture) > Harsh.SplitDistance);
        Assert.Contains(born.Id, world.PopulationCatalog.CultureIds);
        // a cisão aponta o que mais marcou a cidade, e o evento apontado existe e veio antes
        var split = sink.Events.First(e => e.Kind == WorldEventKind.CultureEmerged);
        Assert.Contains(sink.Events, e => e.EventId == split.CauseEventId && e.Tick <= split.Tick && world.CultureModel!.ShockOf(e.Kind) is not null);

        var people = world.Npcs.Where(n => n.Culture.Id == born.Id).ToList();
        Assert.Equal(int.Parse(fields[4]), people.Count);
        Assert.All(people, n => Assert.Equal(born.Parent, n.NativeLanguage?.Id));
        Assert.Equal(born.Id, world.FindCity(new CityId(born.City.Value))!.Culture.Dominant);

        var (mine, before) = (new CultureId(born.Id), new CultureId(born.Parent.Value));
        Assert.Equal(before, CultureMechanic.LanguageOf(world, mine));
        LivingWorld.Domain.Emergence.Technology Tech(CultureId of, long tick) =>
            new(of, "x", default!, tick, default, null, []);
        Assert.Equal((true, false, true, false), (
            CultureMechanic.Knows(world, Tech(before, born.FoundedAtTick!.Value - 1), mine),
            CultureMechanic.Knows(world, Tech(before, born.FoundedAtTick!.Value + 1), mine),
            CultureMechanic.Knows(world, Tech(mine, born.FoundedAtTick!.Value + 1), mine),
            CultureMechanic.Knows(world, Tech(mine, born.FoundedAtTick!.Value + 1), before)));
    }

    /// <summary>O catálogo que o cenário entrega é um só no processo: nem dois mundos seguidos nem dois ao mesmo tempo o mudam.</summary>
    [Trait("Speed", "Slow")]
    [Fact]
    public void One_world_does_not_change_the_catalog_of_another()
    {
        string Fresh() => string.Join(",", ScenarioRunner.Create(3, initialPopulation: 5).World.PopulationCatalog.CultureIds.Order());
        string before = Fresh();
        var worlds = Enumerable.Range(1, 2).Select(s => ScenarioRunner.Create((ulong)s, initialPopulation: 5).World).ToList();
        worlds[0].PopulationCatalog.CultureIds.Add(901);
        worlds[0].PopulationCatalog.ProfessionIds.Add(902);
        Assert.DoesNotContain(901, worlds[1].PopulationCatalog.CultureIds);
        Assert.DoesNotContain(902, worlds[1].PopulationCatalog.ProfessionIds);
        Assert.Equal(before, Fresh());

        string Run(ulong seed)
        {
            var (world, _) = ScenarioRunner.Create(seed, initialPopulation: 12, cultureRules: Harsh with { SplitDistance = 0, SplitYears = 1, SplitMinResidents = 1 });
            new WorldClock(ScenarioRunner.DefaultSystems(), 1000).Run(world, 2L * world.Calendar.HoursPerYear);
            Assert.True(world.Cultures!.Cultures.Count(c => c.Parent is not null) > 0, "ninguém se separou: o teste não mediu nada");
            return WorldSnapshot.CanonicalHash(world);
        }
        string first = Run(11);
        Assert.Equal(before, Fresh());
        var parallel = new string[2];
        Parallel.For(0, 2, i => parallel[i] = Run(11));
        Assert.Equal([first, first], parallel);
        Assert.Equal(before, Fresh());
    }

    /// <summary>#785, com os limiares do preset: um lugar que vive de outro jeito só vira povo depois de uma geração, e só se tiver gente
    /// para a média não ser acaso. O povo-mãe, muito maior, segura a referência.</summary>
    [Theory]
    [InlineData(49, 40, false)]
    [InlineData(50, 24, false)]
    [InlineData(50, 28, true)]
    public void With_the_preset_a_place_becomes_a_people_after_a_generation_and_only_with_enough_residents(int residents, int years, bool splits)
    {
        var world = Empty(1, Rules with { ContactRangeHours = 0, DriftPerYear = 0, ReferencePerYear = 0 });
        var (mother, away) = (AddCity(world, 3, 3), AddCity(world, 9, 9));
        for (int i = 0; i < 100; i++) AddPerson(world, mother, 30);
        var others = Enumerable.Range(0, residents).Select(_ => AddPerson(world, away, 30)).ToList();
        Years(world, 1);
        int[] Shift(int[] values) => [.. values.Select(v => v >= 5000 ? v - 2000 : v + 2000)];
        away.SetCulture(away.Culture with { Values = Shift(away.Culture.Values!) });
        foreach (var npc in others) npc.SetCultureValues(Shift(npc.CultureValues!));

        Years(world, years);
        Assert.Equal(splits, away.Culture.Dominant != mother.Culture.Dominant);
    }

    private static (WorldState World, Sink Sink) FirstSplit()
    {
        for (ulong seed = 1; seed <= Seeds; seed++)
        {
            var world = TwoCities(seed, Harsh with { ContactRangeHours = 0 }, true, 10, out var sink);
            if (sink.Count(WorldEventKind.CultureEmerged) > 0) return (world, sink);
        }
        throw new InvalidOperationException("nenhuma seed teve cisão");
    }

    private static int AxisOf(WorldState world, string id) => world.CultureRules!.Axes.ToList().FindIndex(a => a.Id == id);

    // --- Cenário ---

    [Fact]
    public void The_scenario_block_turns_culture_on_and_refuses_what_it_does_not_know_naming_the_field()
    {
        var scenario = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "default.json")))!.AsObject();
        LivingWorld.Domain.Shared.Result<(WorldState World, WorldClock Clock)> Load(string? block)
        {
            var copy = scenario.DeepClone().AsObject();
            if (block is not null) copy[CultureScenarioBlock.BlockName] = JsonNode.Parse(block);
            return ScenarioLoaderV2.LoadWorld(copy.ToJsonString());
        }
        Assert.Null(Load(null).Value.World.CultureRules);
        Assert.Null(Load("""{"Enabled":false}""").Value.World.CultureRules);
        Assert.Equal(Rules.Axes.Count, Load("{}").Value.World.CultureRules!.Axes.Count);
        Assert.Single(Load("""{"Axes":[{"Id":"honra"}],"Effects":[{"Target":"aid.give","Axis":"honra","Weight":0.5}],"Experiences":[]}""").Value.World.CultureRules!.Axes);
        Assert.Contains("Effects", Load("""{"Effects":[{"Target":"aid.give","Axis":"honra","Weight":0.5}]}""").Error);
        Assert.Contains("Effects", Load("""{"Effects":[{"Target":"decision:Voar","Axis":"tradicao","Weight":0.5}]}""").Error);
        Assert.Contains("Experiences", Load("""{"Experiences":[{"Event":"NaoExiste","Of":"npc:0","Push":{"tradicao":1}}]}""").Error);
        Assert.Contains("DriftPerYear", Load("""{"DriftPerYear":2}""").Error);
        Assert.Contains("Deriva", Load("""{"Deriva":2}""").Error);
    }

    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("raiz do repositório não encontrada");
    }
}
