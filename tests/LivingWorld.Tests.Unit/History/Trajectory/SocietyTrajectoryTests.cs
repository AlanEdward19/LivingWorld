using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Emergence;
using LivingWorld.Domain.History;
using LivingWorld.Domain.History.Distortion;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History.Books;
using LivingWorld.Simulation.History.Queries;
using LivingWorld.Simulation.History.Trajectory;
using LivingWorld.Simulation.Observation;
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

        public IReadOnlyList<SocietyMilestone> Of(City city, IReadOnlyList<WorldYearSample>? series = null) =>
            SocietyTrajectoryQuery.Of(World, city.Id, Log.Events, Engine, series).Value!;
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

    [Fact]
    public void Consecutive_years_of_famine_are_one_milestone_and_a_year_of_plenty_starts_another()
    {
        var s = new Story();
        foreach (long year in new long[] { 1, 1, 2, 4 }) s.Log1(year * s.Year, WorldEventKind.Starvation, $"7|fome|{s.Daughter.Id.Value}");

        var famines = s.Of(s.Daughter);

        Assert.Equal([(3, s.Year, 2 * s.Year), (1, 4 * s.Year, 4 * s.Year)], famines.Select(m => (m.Count, m.FirstTick, m.LastTick)));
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
        WorldYearSample Year(int y, double people) => new(y, y * s.Year, new Dictionary<string, double>(),
            [new CitySample(s.Daughter.Id.ToString(), new Dictionary<string, double> { ["population"] = people }), new CitySample("outra", new Dictionary<string, double> { ["population"] = -1 })]);

        var famine = Assert.Single(s.Of(s.Daughter, [Year(1, 50), Year(2, 40), Year(3, 30), Year(4, 20)]));
        Assert.Equal(40, famine.Before!["population"]);
        Assert.Equal(30, famine.After!["population"]);

        var bare = Assert.Single(s.Of(s.Daughter));
        Assert.Null(bare.Before);
        Assert.Null(bare.After);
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

    private static Fact Tell(Story s, City? teller, WorldEventKind kind, int hops = 0)
    {
        var fact = new Fact(s.World.NextFactIdAndAdvance(), 5, kind, [s.Founder.Id], s.Daughter.Id, 0.9, "segredo");
        s.World.AddFact(fact);
        if (teller is not null)
            CanonSlotManager.Admit(teller, new ReportState(s.World.NextReportIdAndAdvance(), fact.Id, teller.Id, TransmissionMediumType.OralTradition, hops, 0.9, 5, 5), s.World.HistoryRules, 5);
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

    [Fact]
    public void A_tale_carries_the_distorted_date_and_size_and_nothing_that_points_to_the_fact()
    {
        var s = new Story();
        var fact = Tell(s, s.Daughter, WorldEventKind.Death, hops: 4);
        var tale = Assert.Single(SocietyTaleQuery.Of(s.World, s.Daughter.Id).Value!);
        var belief = HistoryBeliefQuery.BeliefOf(s.World, s.Daughter.Id, fact.Id).Value!;
        Assert.Equal((belief.DistortedTick, belief.DistortedMagnitude), (tale.ToldTick, tale.ToldMagnitude));
        Assert.Equal(["Kind", "Narrative", "ReportId", "ToldMagnitude", "ToldTick"], typeof(SocietyTale).GetProperties().Select(p => p.Name).Order());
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
        Assert.Null(SocietyLegacyQuery.Of(s.World, s.Daughter.Id, s.Log.Events, Engine).Value); // viva: sem legado

        s.World.MergeCityInto(s.Daughter, s.Mother);
        long merged = s.Log1(50, WorldEventKind.CityMerged, $"{s.Daughter.Id.Value}|{s.Mother.Id.Value}");
        s.Log1(50, WorldEventKind.TechnologyAdopted, $"{s.Mother.Id.Value}|{s.Founder.Culture.Id}|{vector.Key}", merged);

        var legacy = SocietyLegacyQuery.Of(s.World, s.Daughter.Id, s.Log.Events, Engine).Value!;
        Assert.Equal((s.Mother.Id.Value, 50L), (legacy.Heir!.Value, legacy.EndedAtTick!.Value));
        var daughter = Assert.Single(legacy.Daughters);
        Assert.Equal((granddaughter.Id.Value, granddaughter.Id.Value), (daughter.City, daughter.LivesOnIn!.Value));
        var tech = Assert.Single(legacy.Technologies);
        Assert.True(tech.FromHere && tech.PassedToHeir);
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
    public void Descendants_are_counted_through_dead_who_already_left_the_world()
    {
        long founder = 9_001, child = 9_002;
        var s = new Story(founder);
        // Fundador e filho já arquivados: só os nascimentos guardados ligam o neto, que está vivo.
        s.World.AddFact(new Fact(s.World.NextFactIdAndAdvance(), 1, WorldEventKind.Birth, [new NpcId(child), new NpcId(1), new NpcId(founder)], null, 0.8, ""));
        s.World.AddFact(new Fact(s.World.NextFactIdAndAdvance(), 2, WorldEventKind.Birth, [s.World.Npcs[3].Id, new NpcId(child), new NpcId(1)], null, 0.8, ""));
        s.Founder.JoinCity(s.Mother.Id);
        Assert.Equal(1, SocietyLegacyQuery.Of(s.World, s.Daughter.Id, [], Engine).Value!.FounderDescendants);
    }
}
