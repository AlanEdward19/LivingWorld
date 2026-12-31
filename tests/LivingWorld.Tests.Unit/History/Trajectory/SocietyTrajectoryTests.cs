using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Emergence;
using LivingWorld.Domain.History;
using LivingWorld.Domain.History.Distortion;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Founding;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History;
using LivingWorld.Simulation.History.Books;
using LivingWorld.Simulation.History.Causality;
using LivingWorld.Simulation.History.Queries;
using LivingWorld.Simulation.History.Trajectory;
using LivingWorld.Simulation.Narrative;
using LivingWorld.Simulation.Observation;
using LivingWorld.Simulation.Population.Archive;
using LivingWorld.Simulation.Population.Naming;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.History.Trajectory;

/// <summary>Issue #125, fatias A e D: a trajetória verdadeira de uma cidade, o que os moradores contam e o que sobra dela.</summary>
public class SocietyTrajectoryTests
{
    private static readonly EngineScope Engine = EngineScope.TryGrant("motor", "motor")!;

    private sealed class Log : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    /// <summary>A vila-mãe, uma filha fundada por gente de verdade, e um contexto que grava num log.</summary>
    private sealed class Story
    {
        public WorldState World { get; }
        public City Mother { get; }
        public City Daughter { get; }
        public Npc Founder { get; }
        public Log Log { get; } = new();
        public long Year => World.Calendar.HoursPerYear;

        public Story(long? founder = null)
        {
            World = ScenarioRunner.Create(3, historyRules: HistoryRules.Default).World;
            Mother = World.FindCity(World.Npcs[0].City) ?? Added(new City(World.Npcs[0].City, ScenarioRunner.DefaultVillageLocation, 0, null, AggregatePopulationPool.Empty));
            Daughter = Added(new City(World.NextCityId(), ScenarioRunner.DefaultVillageLocation, 0, Mother.Id, AggregatePopulationPool.Empty, founderId: founder));
            Founder = World.Npcs[0];
            Founder.JoinCity(Daughter.Id);
        }

        private City Added(City city) { World.AddCity(city); return city; }

        public long Log1(long tick, WorldEventKind kind, string payload, long? cause = null, string system = "teste")
        {
            long id = World.NextHistoryEventIdAndAdvance();
            Log.Record(new WorldEvent(tick, kind, payload, id, cause, system));
            return id;
        }

        public void Found() => Founders.Record(World, new TickContext(World, World.Rng, World.Scheduler, Log), Daughter, Mother, Founder, "lugar");

        public IReadOnlyList<SocietyMilestone> All(City city, IReadOnlyList<WorldYearSample>? series = null) =>
            SocietyTrajectoryQuery.Of(World, city.Id, Log.Events, Engine, series).Value!;

        public WorldYearSample Sample(City city, long tick, double people) => new((int)(tick / Year), tick, new Dictionary<string, double>(),
            [new CitySample("outra", new Dictionary<string, double> { ["population"] = -1 }), new CitySample(city.Id.ToString(), new Dictionary<string, double> { ["population"] = people })]);

        /// <summary>Só o que veio do log: a filha desta história nasce sem evento, e o marco dela tem teste próprio.</summary>
        public IReadOnlyList<SocietyMilestone> Of(City city, IReadOnlyList<WorldYearSample>? series = null) =>
            All(city, series).Where(m => m.EventId is not null).ToList();
    }

    private static Story FoundedStarvedAndLeft(out long starvation)
    {
        var s = new Story();
        s.Found();
        long lost = s.Log1(s.Year * 2, WorldEventKind.Fired, "7|1", system: "EmploymentSystem");
        starvation = s.Log1(s.Year * 2 + 100, WorldEventKind.Starvation, $"7|fome|{s.Daughter.Id.Value}", lost, "NpcDeath");
        s.Log1(s.Year * 2 + 300, WorldEventKind.Emigrated, $"8|{s.Mother.Id.Value}|{s.Daughter.Id.Value}", starvation, "emigration");
        return s;
    }

    /// <summary>#1195: a virada de cada ano anota como a cidade está, e o marco do meio ganha o antes e o depois. O que se anota não muda o mundo.</summary>
    [Fact]
    public void The_turn_of_each_year_writes_how_the_city_is_and_the_milestones_get_their_numbers()
    {
        var s = new Story();
        long year = s.Year;
        foreach (int turn in new[] { 1, 2, 3 })
        {
            s.World.CurrentDate = WorldDate.FromHours(s.World.Calendar, turn * year);
            string hash = WorldSnapshot.CanonicalHash(s.World);
            CityYearbook.Write(s.World);
            Assert.Equal(hash, WorldSnapshot.CanonicalHash(s.World));
        }
        s.Log1(2 * year + 50, WorldEventKind.Starvation, $"7|fome|{s.Daughter.Id.Value}");

        var famine = Assert.Single(s.Of(s.Daughter, CityYearbook.SeriesOf(s.World, s.Daughter.Id)));
        Assert.Equal(1, famine.Before!["population"]);
        Assert.Equal(1, famine.After!["population"]);
        Assert.Contains("food", famine.After!.Keys);
        var mother = CityYearbook.SeriesOf(s.World, s.Mother.Id);
        Assert.Equal([1, 2, 3], mother.Select(y => y.Year));
        Assert.Equal(s.World.Npcs.Count(n => n.IsAlive && n.City == s.Mother.Id), mother[^1].Cities[0].Metrics["population"]);

        var again = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(s.World));
        Assert.Equal(mother[1].Cities[0].Metrics, CityYearbook.SeriesOf(again, s.Mother.Id)[1].Cities[0].Metrics);
    }

    /// <summary>Séculos não enchem o mundo: do passado distante fica um ano sim, um não, sempre com o primeiro e os últimos.</summary>
    [Fact]
    public void The_yearbook_of_a_city_never_grows_past_its_cap()
    {
        var s = new Story();
        var book = new List<CityYear>();
        for (int year = 1; year <= 1000; year++)
        {
            book.Add(new CityYear(s.Mother.Id, year, year * s.Year, new Dictionary<string, double> { ["population"] = year }));
            book = CityYearbook.Thin(book);
            Assert.True(book.Count <= CityYearbook.MaxYearsPerCity);
        }
        Assert.Equal(1, book[0].Year);
        Assert.Equal(Enumerable.Range(1000 - 39, 40), book.TakeLast(40).Select(y => y.Year));
        Assert.Equal(book.Select(y => y.Year).Order(), book.Select(y => y.Year));
    }

    /// <summary>#1194: o que se separa do log antes de olhar o mundo dá a mesma história que o log inteiro.</summary>
    [Fact]
    public void What_is_set_aside_from_the_log_tells_the_same_story_as_the_whole_log()
    {
        var s = FoundedStarvedAndLeft(out _);
        long hunger = s.Log1(s.Year * 3, WorldEventKind.Starvation, $"9|fome|{s.Mother.Id.Value}");
        s.Log1(s.Year * 3 + 1, WorldEventKind.Emigrated, $"9|{s.Daughter.Id.Value}|{s.Mother.Id.Value}", hunger, "emigration"); // da mãe para a filha: é história das duas
        s.Log1(s.Year * 3 + 2, WorldEventKind.Starvation, "7|fome"); // o de antes da #125 não diz a cidade
        s.Log1(s.Year * 3 + 3, WorldEventKind.AsteroidImpact, "1|2|3|0");

        s.Log1(s.Year * 5, WorldEventKind.Starvation, $"9|fome|{s.Mother.Id.Value}");
        s.Log1(s.Year * 5, WorldEventKind.Starvation, $"9|fome|{s.Daughter.Id.Value}");

        foreach (var city in new[] { s.Mother, s.Daughter })
        {
            var aside = SocietyTrajectoryQuery.OnlyOf(city.Id, s.Log.Events);
            Assert.True(aside.Count < s.Log.Events.Count, $"{aside.Count} de {s.Log.Events.Count}");
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(s.All(city)), System.Text.Json.JsonSerializer.Serialize(SocietyTrajectoryQuery.Of(s.World, city.Id, aside, Engine).Value));
        }
    }

    [Fact]
    public void A_daughter_city_tells_its_founding_its_famine_and_the_departures_the_famine_caused()
    {
        var s = FoundedStarvedAndLeft(out long starvation);

        var milestones = s.Of(s.Daughter);

        Assert.Equal([SocietyMilestones.Founded, SocietyMilestones.Famine, SocietyMilestones.Emigration], milestones.Select(m => m.Kind));
        Assert.Equal(s.Mother.Id.Value, milestones[0].OtherCity);
        var left = milestones[2];
        Assert.Equal(starvation, left.Causes[0].EventId);
        Assert.Equal([nameof(WorldEventKind.Starvation), nameof(WorldEventKind.Fired)], left.Causes.Select(c => c.Kind));
        Assert.Equal(["EmploymentSystem", "NpcDeath", "emigration"], left.Systems);
        Assert.True(left.ChainComplete);
        Assert.Equal([SocietyMilestones.DaughterFounded, SocietyMilestones.Arrival], s.Of(s.Mother).Select(m => m.Kind));
    }

    /// <summary>Um dos sistemas que fundam cidade não grava o evento: a cidade ainda assim diz como surgiu, uma vez só, e a mãe também.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Every_daughter_city_tells_its_founding_with_or_without_the_event(bool told)
    {
        var s = new Story();
        s.World.AddCity(new City(s.World.NextCityId(), ScenarioRunner.DefaultVillageLocation, 50, s.Daughter.Id, AggregatePopulationPool.Empty)); // neta
        if (told) s.Found();
        s.Log1(s.Year, WorldEventKind.Starvation, $"7|fome|{s.Daughter.Id.Value}");

        var daughter = s.All(s.Daughter);
        Assert.Equal([SocietyMilestones.Founded, SocietyMilestones.DaughterFounded, SocietyMilestones.Famine], daughter.Select(m => m.Kind));
        Assert.Equal((s.Daughter.FoundedAtTick, (Guid?)s.Mother.Id.Value, told), (daughter[0].FirstTick, daughter[0].OtherCity, daughter[0].EventId is not null));
        Assert.Equal((50L, false), (daughter[1].FirstTick, daughter[1].ChainComplete));
        var mother = Assert.Single(s.All(s.Mother));
        Assert.Equal((SocietyMilestones.DaughterFounded, (Guid?)s.Daughter.Id.Value), (mother.Kind, mother.OtherCity));
    }

    /// <summary>Na mãe, a fundação que o log não conta tem o antes e o depois como qualquer marco, e é um acontecimento só.</summary>
    [Fact]
    public void An_untold_founding_has_its_day_its_count_and_the_indicators_around_it()
    {
        var s = new Story();
        s.World.AddCity(new City(s.World.NextCityId(), ScenarioRunner.DefaultVillageLocation, s.Year + 50, s.Mother.Id, AggregatePopulationPool.Empty));

        var founding = s.All(s.Mother, [s.Sample(s.Mother, s.Year, 30), s.Sample(s.Mother, 2 * s.Year, 24)]).Last();

        Assert.Equal((SocietyMilestones.DaughterFounded, s.Year + 50, s.Year + 50, 1), (founding.Kind, founding.FirstTick, founding.LastTick, founding.Count));
        Assert.Equal((30, 24), (founding.Before!["population"], founding.After!["population"]));
    }

    /// <summary>O caso real: a filha que `SettlementFoundingSystem` cria sai, hoje, sem evento no log.</summary>
    [Fact]
    public void The_daughter_the_engine_founds_in_silence_has_its_founding()
    {
        var s = new Story();
        var known = s.World.Cities.Select(c => c.Id).ToHashSet();
        new SettlementFoundingSystem().HandleEvent(s.World, new TickContext(s.World, s.World.Rng, s.World.Scheduler, s.Log),
            new ScheduledEvent(0, 0, SettlementFoundingSystem.SystemName, s.Mother.Id.Value.ToString()));

        var born = Assert.Single(s.World.Cities, c => !known.Contains(c.Id));
        Assert.Equal((SocietyMilestones.Founded, (Guid?)s.Mother.Id.Value), Assert.Single(s.All(born)) is var m ? (m.Kind, m.OtherCity) : default);
    }

    [Fact]
    public void Consecutive_years_of_famine_are_one_milestone_and_a_year_of_plenty_starts_another()
    {
        var s = new Story();
        foreach (long year in new long[] { 1, 1, 2, 4 }) s.Log1(year * s.Year, WorldEventKind.Starvation, $"7|fome|{s.Daughter.Id.Value}");

        var famines = s.Of(s.Daughter);

        Assert.Equal([(3, s.Year, 2 * s.Year), (1, 4 * s.Year, 4 * s.Year)], famines.Select(m => (m.Count, m.FirstTick, m.LastTick)));
    }

    [Fact]
    public void Departures_in_the_same_year_to_two_places_are_two_milestones()
    {
        var s = new Story();
        s.Log1(5, WorldEventKind.Emigrated, $"7|{s.Mother.Id.Value}|{s.Daughter.Id.Value}");
        s.Log1(6, WorldEventKind.Emigrated, $"8|fora|{s.Daughter.Id.Value}");
        s.Log1(7, WorldEventKind.Emigrated, $"9|{s.Mother.Id.Value}|{s.Daughter.Id.Value}");
        Assert.Equal([(s.Mother.Id.Value, 2), ((Guid?)null, 1)], s.Of(s.Daughter).Select(m => (m.OtherCity, m.Count)));
    }

    [Fact]
    public void The_log_may_come_in_any_order()
    {
        var s = FoundedStarvedAndLeft(out _);
        var straight = s.Of(s.Daughter).Select(m => (m.Kind, m.EventId));
        s.Log.Events.Reverse();
        Assert.Equal(straight, s.Of(s.Daughter).Select(m => (m.Kind, m.EventId)));
    }

    [Fact]
    public void Indicators_before_and_after_are_the_samples_around_the_milestone()
    {
        var s = new Story();
        s.Log1(s.Year * 2 + 5, WorldEventKind.Starvation, $"7|fome|{s.Daughter.Id.Value}");
        WorldYearSample Year(int y, double people) => s.Sample(s.Daughter, y * s.Year, people);

        var famine = Assert.Single(s.Of(s.Daughter, [Year(1, 50), Year(2, 40), Year(3, 30), Year(4, 20)]));
        Assert.Equal(40, famine.Before!["population"]);
        Assert.Equal(30, famine.After!["population"]);

        // Dois anos de fome: o depois é o da primeira amostra a partir do fim dela, e a amostra do próprio tick do começo não é "antes".
        s.Log1(s.Year * 3, WorldEventKind.Starvation, $"8|fome|{s.Daughter.Id.Value}");
        s.Log1(s.Year * 3 + 5, WorldEventKind.Starvation, $"9|fome|{s.Daughter.Id.Value}");
        var longer = Assert.Single(s.Of(s.Daughter, [Year(1, 50), new(2, s.Year * 2 + 5, new Dictionary<string, double>(), Year(2, 45).Cities), Year(3, 30), Year(4, 20)]));
        Assert.Equal((50, 20), (longer.Before!["population"], longer.After!["population"]));

        var bare = Assert.Single(s.Of(s.Daughter));
        Assert.Null(bare.Before);
        Assert.Null(bare.After);
    }

    /// <summary>A fome começa sem causa conhecida e o segundo morto traz a dele: é essa que explica o episódio.</summary>
    [Fact]
    public void The_first_event_with_a_known_cause_explains_the_whole_episode()
    {
        var s = new Story();
        long lost = s.Log1(1, WorldEventKind.Fired, "7|1");
        s.Log1(5, WorldEventKind.Starvation, $"7|fome|{s.Daughter.Id.Value}");
        long explained = s.Log1(6, WorldEventKind.Starvation, $"8|fome|{s.Daughter.Id.Value}", lost);
        s.Log1(7, WorldEventKind.Starvation, $"9|fome|{s.Daughter.Id.Value}", cause: 999_999);

        var famine = Assert.Single(s.Of(s.Daughter));
        Assert.Equal((5L, 7L, explained), (famine.FirstTick, famine.LastTick, famine.EventId));
        Assert.Equal(lost, Assert.Single(famine.Causes).EventId);
    }

    /// <summary>O id 0 é do primeiro evento do mundo e também de quem não tem id: a causa 0 é o mais antigo, em qualquer ordem do log.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_cause_with_id_zero_is_the_first_event_of_the_world(bool reversed)
    {
        var s = new Story();
        s.Log.Record(new WorldEvent(1, WorldEventKind.Fired, "7|1", 0, null, "primeiro"));
        s.Log.Record(new WorldEvent(4, WorldEventKind.Hired, "7|1", 0, null, "sem id"));
        s.Log.Record(new WorldEvent(5, WorldEventKind.Starvation, $"7|fome|{s.Daughter.Id.Value}", 77, 0, "NpcDeath"));
        if (reversed) s.Log.Events.Reverse();
        Assert.Equal("primeiro", Assert.Single(Assert.Single(s.Of(s.Daughter)).Causes).SourceSystem);
    }

    [Fact]
    public void A_cause_that_left_the_log_is_reported_as_an_incomplete_chain()
    {
        var s = new Story();
        s.Log1(5, WorldEventKind.Starvation, $"7|fome|{s.Daughter.Id.Value}", cause: 999_999);
        var famine = Assert.Single(s.Of(s.Daughter));
        Assert.Empty(famine.Causes);
        Assert.False(famine.ChainComplete);
    }

    [Fact]
    public void A_chain_stops_at_the_limit_and_when_it_turns_back_on_itself()
    {
        WorldEvent Link(long id, long? cause) => new(id, WorldEventKind.Fired, "7|1", id, cause, "teste");
        var log = new[] { Link(1, null), Link(2, 1), Link(3, 2), Link(8, 9), Link(9, 8) }.ToDictionary(e => e.EventId);
        void Check(long id, int depth, long[] expected, bool whole)
        {
            var (causes, complete) = CausalProvenance.ChainOf(log, log[id], depth);
            Assert.Equal(expected, causes.Select(c => c.EventId));
            Assert.Equal(whole, complete);
        }

        Check(3, 2, [2, 1], true);
        Check(3, 1, [2], false);
        Check(8, 50, [9], false);
    }

    [Fact]
    public void A_log_without_the_city_still_places_who_left_the_world_and_the_dead_where_they_lived()
    {
        var s = new Story();
        s.Log1(5, WorldEventKind.Starvation, $"{s.Founder.Id.Value}");
        s.Log1(6, WorldEventKind.Emigrated, $"{s.Founder.Id.Value}|fora");
        Assert.Equal([SocietyMilestones.Famine, SocietyMilestones.Emigration], s.Of(s.Daughter).Select(m => m.Kind));
    }

    [Fact]
    public void What_strikes_the_whole_world_is_a_milestone_of_every_city_that_stood()
    {
        var s = new Story();
        s.Log1(5, WorldEventKind.AsteroidImpact, "1|9|2|3");
        Assert.Equal(SocietyMilestones.SkyImpact, Assert.Single(s.Of(s.Mother)).Kind);
        Assert.Equal(SocietyMilestones.SkyImpact, Assert.Single(s.Of(s.Daughter)).Kind);
    }

    [Fact]
    public void The_truth_needs_the_engine_scope_and_a_known_city()
    {
        var s = new Story();
        Assert.Equal(HistoryTruthGateway.ForbiddenError, SocietyTrajectoryQuery.Of(s.World, s.Daughter.Id, [], null).Error);
        Assert.Equal(HistoryTruthGateway.ForbiddenError, SocietyLegacyQuery.Of(s.World, s.Daughter.Id, [], null).Error);
        Assert.False(SocietyTrajectoryQuery.Of(s.World, new CityId(Guid.Empty), [], Engine).IsSuccess);
    }

    [Fact]
    public void Reading_the_three_views_leaves_the_world_hash_as_it_was()
    {
        var s = FoundedStarvedAndLeft(out _);
        Tell(s, s.Daughter, WorldEventKind.Death, hops: 4);
        string before = WorldSnapshot.CanonicalHash(s.World), aside = WorldSnapshot.VolatileHash(s.World);

        Assert.NotEmpty(s.Of(s.Daughter));
        Assert.NotEmpty(SocietyTaleQuery.Of(s.World, s.Daughter.Id).Value!);
        Assert.True(SocietyLegacyQuery.Of(s.World, s.Daughter.Id, s.Log.Events, Engine).IsSuccess);

        Assert.Equal(before, WorldSnapshot.CanonicalHash(s.World));
        Assert.Equal(aside, WorldSnapshot.VolatileHash(s.World));
    }

    private static Fact Tell(Story s, City? teller, WorldEventKind kind, int hops = 0, long tick = 5)
    {
        var fact = new Fact(s.World.NextFactIdAndAdvance(), tick, kind, [s.Founder.Id], s.Daughter.Id, 0.9, "segredo");
        s.World.AddFact(fact);
        if (teller is not null)
            CanonSlotManager.Admit(teller, new ReportState(s.World.NextReportIdAndAdvance(), fact.Id, teller.Id, TransmissionMediumType.OralTradition, hops, 0.9, tick, tick), s.World.HistoryRules, tick);
        return fact;
    }

    /// <summary>O par de mutação do vazamento (Fase 10): o mesmo fato some quando ninguém o conta e aparece quando a cidade o conta.</summary>
    [Fact]
    public void The_tales_never_carry_a_fact_no_resident_knows()
    {
        var hidden = new Story();
        Tell(hidden, teller: null, WorldEventKind.Homicide);
        Tell(hidden, hidden.Mother, WorldEventKind.Homicide); // a mãe sabe; a filha, onde aconteceu, não
        Assert.Empty(SocietyTaleQuery.Of(hidden.World, hidden.Daughter.Id).Value!);

        var told = new Story();
        Tell(told, told.Daughter, WorldEventKind.Homicide);
        Assert.Equal(nameof(WorldEventKind.Homicide), Assert.Single(SocietyTaleQuery.Of(told.World, told.Daughter.Id).Value!).Kind);
    }

    /// <summary>O registro lê o primeiro número do evento como o de uma pessoa (#856, #969, #970). O par de mutação: a linha de gente entra.</summary>
    [Theory]
    [InlineData(WorldEventKind.OutbreakStarted, "0|1|x", false)] // a doença 0 não é a pessoa 0
    [InlineData(WorldEventKind.OutbreakEnded, "0|x|5", false)]
    [InlineData(WorldEventKind.Evicted, "0|3", true)] // #827: a casa 0 é onde esta pessoa mora; de quem não mora nela, o teste do despejo
    [InlineData(WorldEventKind.AsteroidImpact, "0|12|300|250", false)] // nem o impacto 0
    [InlineData(WorldEventKind.DistantWorldEnded, "0|asteroid|1|x|9|5|4", false)] // nem o fim de um mundo longe, nem quem caiu de lá e se perdeu
    [InlineData(WorldEventKind.StrangerFell, "0|1|5|3|4|2|2|0|5", false)]
    [InlineData(WorldEventKind.StrangerLost, "0|died", false)]
    [InlineData(WorldEventKind.RelicFell, "0|7|2|2", false)]
    [InlineData(WorldEventKind.RelicFound, "0|7|3|fall", true)] // quem achou é a pessoa
    [InlineData(WorldEventKind.GridFailure, "0|600|40", false)]
    [InlineData(WorldEventKind.WorldEnded, "0|impact", false)]
    [InlineData(WorldEventKind.SkySign, "0|Comet|400", false)]
    [InlineData(WorldEventKind.WindStorm, "0|3", false)] // nem a força do vento
    [InlineData(WorldEventKind.Birth, "9|0|1", false)] // ninhada
    [InlineData(WorldEventKind.Birth, "9|0", false)] // muda
    [InlineData(WorldEventKind.Starvation, "0", false)] // o bicho 0 morreu; a pessoa 0 está viva
    [InlineData(WorldEventKind.Death, "0", false)]
    [InlineData(WorldEventKind.OutbreakStarted, "7|0|x", true)] // gravado com o primeiro doente
    [InlineData(WorldEventKind.OutbreakStarted, "0|0|x", true)] // a doença e o doente têm o mesmo número
    [InlineData(WorldEventKind.Evicted, "7|3", true)]
    [InlineData(WorldEventKind.Birth, "9|0|1|2", true)]
    [InlineData(WorldEventKind.Starvation, "0|fome|x", true)]
    public void The_tales_leave_out_what_the_record_pins_on_the_wrong_person(WorldEventKind kind, string payload, bool told)
    {
        var s = new Story();
        var fact = new Fact(s.World.NextFactIdAndAdvance(), 5, kind, [s.Founder.Id], s.Daughter.Id, 0.9, payload);
        s.World.AddFact(fact);
        CanonSlotManager.Admit(s.Daughter, new ReportState(s.World.NextReportIdAndAdvance(), fact.Id, s.Daughter.Id, TransmissionMediumType.OralTradition, 0, 0.9, 5, 5), s.World.HistoryRules, 5);
        Assert.Equal(told, SocietyTaleQuery.Of(s.World, s.Daughter.Id).Value!.Count == 1);
        Assert.Equal(told, NpcBiographyQuery.Timeline(s.World, s.Founder.Id).Value!.Any(f => f.Id == fact.Id)); // e a biografia dela também não
    }

    /// <summary>#827: despejo de quem mora só numa casa de mesmo número que o seu é dele; o fato antigo, que lia a casa como pessoa, não.</summary>
    [Fact]
    public void The_eviction_of_someone_who_lives_alone_in_the_house_of_the_same_number_is_theirs()
    {
        var world = ScenarioRunner.Create(5, initialPopulation: 12).World;
        bool AtHome(Npc npc) => world.FindHousehold(new HouseholdId(npc.Id.Value))?.Members.Contains(npc.Id) == true;
        Fact Evicted(Npc npc) => new(new FactId(1), 5, WorldEventKind.Evicted, [npc.Id], npc.City, 0.5, $"{npc.Id.Value}");
        Assert.True(FactPeople.AreRight(Evicted(world.Npcs.First(AtHome)), world));
        Assert.False(FactPeople.AreRight(Evicted(world.Npcs.First(n => !AtHome(n))), world));
    }

    /// <summary>A correção começa pelo número do fato corrigido, e as pessoas dela quem corrigiu disse: vale também quando os números coincidem.</summary>
    [Fact]
    public void A_correction_keeps_its_people_even_when_the_corrected_fact_has_the_same_number()
    {
        var world = ScenarioRunner.Create(5, initialPopulation: 12).World;
        var who = world.Npcs[^1];
        Assert.True(FactPeople.AreRight(new Fact(new FactId(99), 5, WorldEventKind.CompensatingCorrection, [who.Id], who.City, 0.5, $"{who.Id.Value}|x|motivo"), world));
    }

    [Fact]
    public void A_real_death_written_with_only_the_number_is_still_told()
    {
        var s = new Story();
        s.Founder.Die(s.World.CurrentDate);
        var fact = SignificanceCalculator.TryRecord(new WorldEvent(s.World.CurrentDate.TotalHours, WorldEventKind.Death, $"{s.Founder.Id.Value}"), s.World,
            HistoryRules.Default with { SkeletonSignificanceThreshold = 0 }).Value!;
        Assert.True(FactPeople.AreRight(fact, s.World));
        Assert.False(FactPeople.AreRight(fact with { Tick = fact.Tick + 1 }, s.World));
    }

    /// <summary>#217: quem voltou dos mortos vive, mas a morte de antes foi dela. A do bicho de mesmo número, noutro dia, não.</summary>
    [Fact]
    public void The_death_of_who_came_back_is_still_theirs()
    {
        var s = new Story();
        long id = s.Founder.Id.Value, now = s.World.CurrentDate.TotalHours, day = s.World.Calendar.HoursPerDay;
        Fact Record(long tick, WorldEventKind kind, string payload) => SignificanceCalculator.TryRecord(
            new WorldEvent(tick, kind, payload), s.World, HistoryRules.Default with { SkeletonSignificanceThreshold = 0 }).Value!;
        var own = Record(now, WorldEventKind.Starvation, $"{id}");
        var animal = Record(now + 3 * day, WorldEventKind.Starvation, $"{id}");
        Assert.False(FactPeople.AreRight(own, s.World)); // ainda ninguém voltou: ela vive, e a morte não é a dela
        Record(now + 5 * day + 2, WorldEventKind.DeadReturned, $"{id}|1|5|0");
        Assert.Equal((true, false), (FactPeople.AreRight(own, s.World), FactPeople.AreRight(animal, s.World)));
    }

    /// <summary>A pessoa morreu e foi para o arquivo frio; dois anos depois morreu a planta de mesmo número. Só a primeira morte é dela. No mundo reaberto sem
    /// o arquivo, vale o peso: fato escrito com alguém vivo não é a morte de ninguém, e número que ainda não foi de pessoa também não.</summary>
    [Fact]
    public void After_the_dead_go_to_the_archive_only_their_own_death_is_theirs()
    {
        var s = new Story();
        long year = s.World.Calendar.HoursPerYear, id = s.Founder.Id.Value;
        var free = HistoryRules.Default with { SkeletonSignificanceThreshold = 0 };
        Fact Number(long tick, long number) => SignificanceCalculator.TryRecord(new WorldEvent(tick, WorldEventKind.Death, $"{number}"), s.World, free).Value!;
        var whileAlive = Number(s.World.CurrentDate.TotalHours, id);
        s.World.CurrentDate = s.World.CurrentDate.AddHours(24);
        s.Founder.Die(s.World.CurrentDate);
        var own = Number(s.World.CurrentDate.TotalHours, id);
        var plant = Number(s.World.CurrentDate.TotalHours + 2 * year, id);
        s.World.CurrentDate = s.World.CurrentDate.AddHours(3 * year);

        var ctx = new TickContext(s.World, s.World.Rng, s.World.Scheduler);
        s.World.AliveNpcIndex.OnDied(s.Founder);
        // nada pode segurá-la fora do arquivo: casa, trabalho ou parente vivo
        foreach (var home in s.World.Households.Where(h => h.Members.Contains(s.Founder.Id))) home.RemoveMember(s.Founder.Id);
        foreach (var npc in s.World.AliveNpcIndex.Alive.ToList()) { npc.Die(s.World.CurrentDate); s.World.AliveNpcIndex.OnDied(npc); }
        Assert.True(s.World.ColdArchive.TryArchive(s.World, ctx, s.Founder, s.World.CurrentDate.TotalHours, s.World.PerfRules with { ColdArchiveAfterYears = 1 }));
        Assert.Equal((true, false, false), (FactPeople.AreRight(own, s.World), FactPeople.AreRight(plant, s.World), FactPeople.AreRight(whileAlive, s.World)));

        s.World.ColdArchive.RestoreNpcSummaries(new Dictionary<long, ColdTierArchive.NpcSummary>());
        Assert.Equal((true, false), (FactPeople.AreRight(own, s.World), FactPeople.AreRight(whileAlive, s.World)));
        Assert.False(FactPeople.AreRight(own with { Payload = $"{s.World.NextNpcId + 5}" }, s.World));
    }

    [Fact]
    public void A_tale_carries_the_distorted_date_and_size_and_nothing_that_points_to_the_fact()
    {
        var s = new Story();
        var fact = Tell(s, s.Daughter, WorldEventKind.Death, hops: 4);
        var tale = Assert.Single(SocietyTaleQuery.Of(s.World, s.Daughter.Id).Value!);
        var belief = HistoryBeliefQuery.BeliefOf(s.World, s.Daughter.Id, fact.Id).Value!;
        Assert.Equal((belief.DistortedTick, belief.DistortedMagnitude), (tale.ToldTick, tale.ToldMagnitude));
        for (int i = 0; i < 12; i++) Tell(s, s.Daughter, WorldEventKind.Birth, hops: 4, tick: 500 + i * 100);
        var tales = SocietyTaleQuery.Of(s.World, s.Daughter.Id).Value!;
        var told = s.World.Facts.ToDictionary(f => HistoryBeliefQuery.BeliefOf(s.World, s.Daughter.Id, f.Id).Value!.ReportId.Value,
            f => (True: f.Tick, Told: HistoryBeliefQuery.BeliefOf(s.World, s.Daughter.Id, f.Id).Value!.DistortedTick));
        Assert.All(tales, t => Assert.Equal(told[t.ReportId].Told, t.ToldTick));
        Assert.Contains(tales, t => told[t.ReportId].True != t.ToldTick); // o povo erra a data, e é a errada que a cidade conta
        Assert.Equal(["Kind", "Milestone", "ReportId", "ToldMagnitude", "ToldTick"], typeof(SocietyTale).GetProperties().Select(p => p.Name).Order());
    }

    [Fact]
    public void A_merged_city_leaves_an_heir_daughters_techniques_and_the_founders_line()
    {
        var s = new Story(founder: 0);
        s.Found();
        var vector = new TechnologyVector([4, 2]);
        s.World.AddTechnology(new Technology(s.Founder.Culture, "ferramenta", vector, 5, s.Daughter.Id, null, [s.Daughter.Id]));
        var granddaughter = new City(s.World.NextCityId(), ScenarioRunner.DefaultVillageLocation, 9, s.Daughter.Id, AggregatePopulationPool.Empty);
        s.World.AddCity(granddaughter);
        s.World.Npcs[1].JoinCity(granddaughter.Id);
        var copied = new TechnologyVector([5, 3]); // nasceu aqui, e a mãe a pegou por outro caminho, não pela fusão
        s.World.AddTechnology(new Technology(s.Founder.Culture, "ferramenta", copied, 5, s.Daughter.Id, null, [s.Daughter.Id, s.Mother.Id]));
        long absorbed = s.Log1(40, WorldEventKind.CityMerged, $"{Guid.NewGuid()}|{s.Mother.Id.Value}");
        s.Log1(40, WorldEventKind.TechnologyAdopted, $"{s.Mother.Id.Value}|{s.Founder.Culture.Id}|{copied.Key}", absorbed);
        Assert.Null(SocietyLegacyQuery.Of(s.World, s.Daughter.Id, s.Log.Events, Engine).Value); // viva: sem legado

        s.World.MergeCityInto(s.Daughter, s.Mother);
        long merged = s.Log1(50, WorldEventKind.CityMerged, $"{s.Daughter.Id.Value}|{s.Mother.Id.Value}");
        s.Log1(50, WorldEventKind.TechnologyAdopted, $"{s.Mother.Id.Value}|{s.Founder.Culture.Id}|{vector.Key}", merged);

        var legacy = SocietyLegacyQuery.Of(s.World, s.Daughter.Id, s.Log.Events, Engine).Value!;
        Assert.Equal((s.Mother.Id.Value, 50L), (legacy.Heir!.Value, legacy.EndedAtTick!.Value));
        var daughter = Assert.Single(legacy.Daughters);
        Assert.Equal((granddaughter.Id.Value, granddaughter.Id.Value), (daughter.City, daughter.LivesOnIn!.Value));
        Assert.Equal([(vector.Key, true), (copied.Key, false)], legacy.Technologies.Select(t => (t.Key, t.PassedToHeir)));
        var tech = legacy.Technologies[0];
        Assert.True(tech.FromHere);
        Assert.Equal([s.Mother.Id.Value], tech.UsedBy);
        Assert.Equal(0, s.Founder.Id.Value);
        Assert.Equal(1, legacy.FounderDescendants);
        Assert.Equal([SocietyMilestones.Founded, SocietyMilestones.MergedInto], s.Of(s.Daughter).Select(m => m.Kind));
        Assert.Contains(s.Of(s.Mother), m => m.Kind == SocietyMilestones.Absorbed && m.OtherCity == s.Daughter.Id.Value);
    }

    [Fact]
    public void A_city_left_without_people_is_extinct_and_has_no_heir()
    {
        var s = new Story();
        s.Founder.JoinCity(s.Mother.Id);
        var legacy = SocietyLegacyQuery.Of(s.World, s.Daughter.Id, [], Engine).Value!;
        Assert.Null(legacy.Heir);
        Assert.Null(legacy.EndedAtTick);
        Assert.Null(legacy.FounderDescendants);
    }

    [Fact]
    public void A_city_whose_people_are_only_a_count_is_alive()
    {
        var s = new Story();
        var counted = new City(s.World.NextCityId(), ScenarioRunner.DefaultVillageLocation, 9, s.Mother.Id, new AggregatePopulationPool(3, 0, 0));
        s.World.AddCity(counted);
        Assert.Null(SocietyLegacyQuery.Of(s.World, counted.Id, [], Engine).Value);
    }

    [Fact]
    public void Descendants_are_counted_through_dead_who_already_left_the_world()
    {
        long founder = 9_001, child = 9_002;
        var s = new Story(founder);
        // Fundador e filho já arquivados: só os nascimentos guardados ligam o neto, que está vivo.
        s.World.AddFact(new Fact(s.World.NextFactIdAndAdvance(), 1, WorldEventKind.Birth, [], null, 0.8, $"{child}|1|{founder}|5"));
        s.World.AddFact(new Fact(s.World.NextFactIdAndAdvance(), 2, WorldEventKind.Birth, [], null, 0.8, $"{s.World.Npcs[3].Id.Value}|1|{child}|6"));
        s.World.AddFact(new Fact(s.World.NextFactIdAndAdvance(), 2, WorldEventKind.Birth, [], null, 0.8, $"{s.World.Npcs[5].Id.Value}|1|{child}|6"));
        s.World.Npcs[5].Die(s.World.CurrentDate); // neto morto: é da linhagem, mas não está vivo
        // Cria de bicho, com três ids de animal iguais aos de gente: não é da linhagem.
        s.World.AddFact(new Fact(s.World.NextFactIdAndAdvance(), 3, WorldEventKind.Birth, [], null, 0.8, $"{founder}|{child}|{s.World.Npcs[4].Id.Value}"));
        s.Founder.JoinCity(s.Mother.Id);
        Assert.Equal(1, SocietyLegacyQuery.Of(s.World, s.Daughter.Id, [], Engine).Value!.FounderDescendants);
    }

    /// <summary>A linha segue pela mãe como pelo pai, e quem nasceu antes de a história começar entra pelos pais que ainda traz.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_founders_line_follows_mothers_and_the_parents_a_person_still_carries(bool byRecord)
    {
        long founder = 9_001;
        var s = new Story(founder);
        var child = s.World.Npcs[3];
        if (byRecord) s.World.AddFact(new Fact(s.World.NextFactIdAndAdvance(), 1, WorldEventKind.Birth, [], null, 0.8, $"{child.Id.Value}|{founder}|1|5"));
        else child.RecordParents(new NpcId(founder), null);
        s.World.Npcs[4].RecordParents(null, child.Id);
        s.Founder.JoinCity(s.Mother.Id);
        Assert.Equal(2, SocietyLegacyQuery.Of(s.World, s.Daughter.Id, [], Engine).Value!.FounderDescendants);
    }

    /// <summary>Só mortos não habitam: a cidade está extinta, não serve de herdeira nem aparece entre as que ainda usam a técnica.</summary>
    [Fact]
    public void A_city_with_only_the_dead_is_extinct_everywhere_in_the_legacy()
    {
        var s = new Story();
        var ghost = new City(s.World.NextCityId(), ScenarioRunner.DefaultVillageLocation, 9, s.Daughter.Id, AggregatePopulationPool.Empty);
        s.World.AddCity(ghost);
        s.Founder.JoinCity(ghost.Id);
        s.Founder.Die(s.World.CurrentDate);
        Technology Tech(int axis, CityId origin, params CityId[] by) => new(s.Founder.Culture, "ferramenta", new TechnologyVector([axis, 0]), 5, origin, null, by);
        s.World.AddTechnology(Tech(1, s.Daughter.Id, s.Daughter.Id, ghost.Id, s.Mother.Id));
        s.World.AddTechnology(Tech(2, s.Mother.Id, s.Mother.Id)); // só segundo o log a filha a usou
        s.World.AddTechnology(Tech(3, s.Mother.Id, s.Mother.Id)); // nunca foi dela
        s.World.AddTechnology(Tech(4, s.Mother.Id, s.Mother.Id, s.Daughter.Id)); // só segundo o mundo
        long other = s.Log1(4, WorldEventKind.TechnologyDiscovered, $"{s.Mother.Id.Value}|{s.Founder.Culture.Id}|2.0");
        s.Log1(5, WorldEventKind.TechnologyAdopted, $"{s.Daughter.Id.Value}|{s.Founder.Culture.Id}|2.0", other); // a causa não é a fusão

        var legacy = SocietyLegacyQuery.Of(s.World, s.Daughter.Id, s.Log.Events, Engine).Value!;
        Assert.Null(Assert.Single(legacy.Daughters).LivesOnIn);
        Assert.Equal([("1.0", true), ("2.0", false), ("4.0", false)], legacy.Technologies.Select(t => (t.Key, t.FromHere)));
        Assert.All(legacy.Technologies, t => { Assert.Equal([s.Mother.Id.Value], t.UsedBy); Assert.False(t.PassedToHeir); });
        Assert.NotNull(SocietyLegacyQuery.Of(s.World, ghost.Id, [], Engine).Value);

        s.World.MergeCityInto(s.Daughter, ghost);
        Assert.Null(SocietyLegacyQuery.Of(s.World, s.Daughter.Id, [], Engine).Value!.Heir);
    }

    [Fact]
    public void The_birth_record_of_the_engine_names_the_child_the_mother_and_the_father()
    {
        var (world, _) = ScenarioRunner.Create(42, historyRules: HistoryRules.Default);
        new WorldClock(ScenarioRunner.DefaultSystems()).Run(world, 3 * world.Calendar.HoursPerYear);
        var births = world.Facts.Where(f => f.Kind == WorldEventKind.Birth).Select(SocietyLegacyQuery.BirthOf).OfType<(long Child, long Mother, long Father)>().ToList();
        Assert.NotEmpty(births);
        Assert.All(births, b =>
        {
            if (world.FindNpc(new NpcId(b.Child)) is not { } child) return;
            Assert.Equal(b.Mother, child.MotherId!.Value.Value);
            if (child.FatherId is { } father) Assert.Equal(b.Father, father.Value);
            else Assert.False(world.FindNpc(new NpcId(b.Father))?.IsAlive ?? false); // órfão de pai antes de nascer: só o registro diz quem foi
        });
        Assert.Contains(births, b => world.FindNpc(new NpcId(b.Child)) is not null);
    }

    [Theory]
    [InlineData(WorldEventKind.Starvation)]
    [InlineData(WorldEventKind.Dehydration)]
    public void An_animal_that_dies_of_hunger_is_no_famine_of_the_city(WorldEventKind kind)
    {
        var s = new Story();
        s.Log1(5, kind, $"{s.Founder.Id.Value}", system: "fauna-lifecycle"); // o id é de bicho, e há gente com o mesmo número
        Assert.Empty(s.Of(s.Daughter));
        s.Log1(6, kind, $"{s.Founder.Id.Value}", system: "Unknown"); // log antigo de gente
        Assert.Single(s.Of(s.Daughter));
    }

    /// <summary>Cada formato é o do emissor; a cidade errada no lugar da outra reprova.</summary>
    [Theory]
    [InlineData(WorldEventKind.Dehydration, "7|sede|{0}", "thirst")]
    [InlineData(WorldEventKind.OutbreakStarted, "3|7|{0}", "outbreak_started")]
    [InlineData(WorldEventKind.OutbreakEnded, "3|{0}|120", "outbreak_ended")]
    [InlineData(WorldEventKind.TechnologyDiscovered, "{0}|1|4.2|", "technology_discovered")]
    [InlineData(WorldEventKind.TechnologyAdopted, "{0}|1|4.2", "technology_adopted")]
    [InlineData(WorldEventKind.GridFailure, "9|2|6", "grid_failure")]
    [InlineData(WorldEventKind.WorldEnded, "9|supernova", "world_ended")]
    public void Each_event_becomes_its_milestone_in_the_city_it_names(WorldEventKind kind, string payload, string milestone)
    {
        var s = new Story();
        s.Log1(5, kind, string.Format(System.Globalization.CultureInfo.InvariantCulture, payload, s.Daughter.Id.Value));
        Assert.Equal(milestone, Assert.Single(s.Of(s.Daughter)).Kind);
        Assert.Equal(payload.Contains("{0}", StringComparison.Ordinal) ? 0 : 1, s.Of(s.Mother).Count);
    }

    [Fact]
    public void A_city_keeps_what_the_world_lived_while_it_stood_and_nothing_from_before_or_after()
    {
        var s = new Story();
        var late = new City(s.World.NextCityId(), ScenarioRunner.DefaultVillageLocation, 100, s.Mother.Id, AggregatePopulationPool.Empty);
        s.World.AddCity(late);
        s.Log1(50, WorldEventKind.AsteroidImpact, "1|9|2|3"); // antes de ela existir
        s.Log1(150, WorldEventKind.GridFailure, "2|9|6");
        s.World.MergeCityInto(late, s.Mother);
        s.Log1(200, WorldEventKind.GridFailure, "2|9|6"); // no mesmo tick em que é absorvida: ainda viveu
        s.Log1(200, WorldEventKind.CityMerged, $"{late.Id.Value}|{s.Mother.Id.Value}");
        s.Log1(250, WorldEventKind.AsteroidImpact, "3|9|2|3"); // depois de absorvida
        Assert.Equal([SocietyMilestones.GridFailure, SocietyMilestones.GridFailure, SocietyMilestones.MergedInto], s.Of(late).Select(m => m.Kind));
        Assert.Equal(5, s.Of(s.Mother).Count);
        s.Log.Events.RemoveAll(e => e.Kind == WorldEventKind.CityMerged);
        Assert.Empty(s.Of(late)); // sem a data da fusão no log, não se afirma o que ela viveu
    }
}
