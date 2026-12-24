using LivingWorld.Domain.Cities;
using LivingWorld.Domain.History;
using LivingWorld.Domain.History.Distortion;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History;
using LivingWorld.Simulation.History.Books;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Narrative;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Hosting;

/// <summary>#62, fatias B e C: eventos marcantes, os documentos de cada um e a marca de versões que se contradizem.</summary>
public class AdminHistoryTests
{
    private static readonly AdminAccess Admin = AdminAccess.TryGrant("t", "t", "alguém")!;

    private static WorldState World() => ScenarioRunner.Create(3, historyRules: HistoryRules.Default).World;

    private static City NewCity(WorldState world)
    {
        var city = new City(world.NextCityId(), ScenarioRunner.DefaultVillageLocation, 0, null, AggregatePopulationPool.Empty);
        world.AddCity(city);
        return city;
    }

    private static Fact NewFact(WorldState world, double significance = 0.9, long tick = 5)
    {
        var fact = new Fact(world.NextFactIdAndAdvance(), tick, WorldEventKind.Death, [world.Npcs[0].Id, world.Npcs[1].Id], null, significance, "p");
        world.AddFact(fact);
        return fact;
    }

    private static ReportState Tell(WorldState world, City city, Fact fact, int hops, TransmissionMediumType medium = TransmissionMediumType.OralTradition)
    {
        var report = new ReportState(world.NextReportIdAndAdvance(), fact.Id, city.Id, medium, hops, 0.9, 7, 7);
        world.RegisterReport(report);
        CanonSlotManager.Admit(city, report, world.HistoryRules, 7);
        return report;
    }

    [Fact]
    public void Two_communities_with_incompatible_versions_bring_both_documents_and_the_divergence_mark()
    {
        var world = World();
        City here = NewCity(world), there = NewCity(world);
        var fact = NewFact(world);
        Tell(world, here, fact, hops: 0);
        Tell(world, there, fact, hops: 40); // boca a boca: 1 em 4 recontos distorce
        string hash = WorldSnapshot.CanonicalHash(world), aside = WorldSnapshot.VolatileHash(world);

        var detail = AdminHistory.Event(world, Admin, fact.Id).Value!;

        Assert.True(detail.Divergent);
        Assert.Equal((fact.Tick, fact.Significance), (detail.Fact.Tick, detail.Fact.Significance));
        Assert.Equal([here.Id.Value, there.Id.Value], detail.Documents.Select(d => d.Community!.Value));
        Assert.Equal([1, 2], detail.Documents.Select(d => d.Version!.Value));
        Assert.All(detail.Documents, d => Assert.Equal(("report", nameof(TransmissionMediumType.OralTradition), 7L, true), (d.Type, d.Medium, d.Tick, d.InCanon)));
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(world));
        Assert.Equal(aside, WorldSnapshot.VolatileHash(world));
    }

    /// <summary>Cada sinal sozinho basta: a data, o tamanho, quem participou e a lição.</summary>
    [Theory]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, false, false, true)]
    public void One_different_detail_is_enough_to_make_another_version(bool date, bool size, bool people, bool lesson)
    {
        DistortedReport Told(bool other) => new(new ReportId(1), other && people ? [new NpcId(2)] : [new NpcId(1)],
            other && size ? 2 : 1, other && date ? 9 : 5, other && lesson ? "hunger" : "loss", 0);
        var versions = new List<DistortedReport>();
        Assert.Equal([1, 2, 1], new[] { Told(false), Told(true), Told(false) }.Select(t => AdminHistory.VersionOf(versions, t)));
    }

    [Fact]
    public void Communities_that_tell_the_same_version_do_not_diverge()
    {
        var world = World();
        var fact = NewFact(world);
        Tell(world, NewCity(world), fact, hops: 0);
        Tell(world, NewCity(world), fact, hops: 0);

        var detail = AdminHistory.Event(world, Admin, fact.Id).Value!;

        Assert.False(detail.Divergent);
        Assert.Equal([1, 1], detail.Documents.Select(d => d.Version!.Value));
    }

    [Fact]
    public void Books_chronicles_and_reports_that_left_the_canon_are_attached_with_their_origin()
    {
        var world = World();
        var city = NewCity(world);
        Fact fact = NewFact(world), other = NewFact(world);
        var report = Tell(world, city, fact, hops: 0, TransmissionMediumType.Book);
        Tell(world, city, other, hops: 0);
        world.AddBook(new Book(world.NextBookIdAndAdvance(), report.Id, null, true, 9, null));
        city.SetCanonSlots([]);
        var chronicles = new ChronicleGenerationSystem();
        chronicles.GenerateChronicle(world, null, 0, 100);
        chronicles.GenerateChronicle(world, null, 100, 200); // janela sem o fato

        var detail = AdminHistory.Event(world, Admin, fact.Id, chronicles).Value!;

        Assert.Equal(["report", "book", "chronicle"], detail.Documents.Select(d => d.Type));
        Assert.False(detail.Documents[0].InCanon);
        Assert.True(detail.Documents[1].Lost);
        Assert.Equal(city.Id.Value, detail.Documents[1].Community);
        Assert.Equal(100, detail.Documents[2].Tick);
        Assert.Null(detail.Documents[2].Version);
    }

    [Fact]
    public void Notable_events_come_by_significance_then_tick_then_id()
    {
        var world = World();
        long from = 1_000_000; // só os fatos deste teste
        var facts = new[] { NewFact(world, 0.6, from + 9), NewFact(world, 0.9, from + 8), NewFact(world, 0.9, from + 7), NewFact(world, 0.9, from + 7), NewFact(world, 0.2, from) };

        IEnumerable<long> Ids(double min, long tick, int? take) => AdminHistory.Notable(world, Admin, min, tick, take).Value!.Items.Select(f => f.Id);

        Assert.Equal(new[] { 2, 3, 1, 0 }.Select(i => facts[i].Id.Value), Ids(0.5, from, null));
        Assert.Equal(new[] { 1, 0 }.Select(i => facts[i].Id.Value), Ids(0.5, from + 8, null));
        Assert.Equal([facts[2].Id.Value], Ids(0, from, 1));
        Assert.False(AdminHistory.Notable(world, Admin, 0, 0, 0).IsSuccess);
        Assert.False(AdminHistory.Notable(world, Admin, 0, 0, AdminHistory.MaxTake + 1).IsSuccess);
        Assert.False(AdminHistory.Notable(world, Admin, double.NaN, 0, 1).IsSuccess);
    }

    [Fact]
    public void An_unknown_fact_fails_and_the_truth_lists_every_fact()
    {
        var world = World();
        var fact = NewFact(world);
        Assert.False(AdminHistory.Event(world, Admin, new FactId(999_999)).IsSuccess);
        Assert.Equal(world.Facts.Count, AdminHistory.Truth(world, Admin, 0).Value!.Total);
        Assert.Contains(AdminHistory.Truth(world, Admin, 5).Value!.Items, f => f.Id == fact.Id.Value);
    }

    /// <summary>Mundo salvo antes da #856: a ninhada foi gravada com o número de uma pessoa. O console não a mostra como se fosse de gente.</summary>
    [Fact]
    public void An_animal_recorded_as_a_person_in_an_old_world_shows_in_no_list_and_has_no_event()
    {
        var old = World();
        var person = NewFact(old);
        var litter = SignificanceCalculator.TryRecord(new WorldEvent(5, WorldEventKind.Birth, $"{old.Npcs[0].Id.Value}|900|901"), old,
            HistoryRules.Default with { SkeletonSignificanceThreshold = 0 }).Value!;
        var world = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(old));
        Assert.NotNull(world.FindFact(litter.Id)); // continua gravado

        var notable = AdminHistory.Notable(world, Admin, 0, 0).Value!;

        Assert.Equal((1, person.Id.Value), (notable.Total, Assert.Single(notable.Items).Id));
        Assert.False(AdminHistory.Event(world, Admin, litter.Id).IsSuccess);
        Assert.True(AdminHistory.Event(world, Admin, person.Id).IsSuccess);
    }

    /// <summary>Página a página, com o mundo andando no meio, vem tudo, uma vez só e na ordem.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Following_the_cursor_brings_every_fact_once_even_while_the_world_goes_on(bool truth)
    {
        var world = World();
        long from = 1_000_000;
        var facts = Enumerable.Range(0, 7).Select(i => NewFact(world, i % 2 == 0 ? 0.9 : 0.6, from + 10 - i)).ToList();
        AdminFactPage Read(string? after) => (truth ? AdminHistory.Truth(world, Admin, from, 3, after) : AdminHistory.Notable(world, Admin, 0, from, 3, after)).Value!;

        var first = Read(null);
        Assert.Equal((7, 3), (first.Total, first.Items.Count));
        var late = NewFact(world, 0.1, from + 50); // o último nas duas ordens
        var second = Read(first.Next);
        var third = Read(second.Next);

        var expected = truth ? facts.OrderBy(f => f.Id.Value) : facts.OrderByDescending(f => f.Significance).ThenBy(f => f.Tick);
        Assert.Equal(expected.Append(late).Select(f => f.Id.Value), first.Items.Concat(second.Items).Concat(third.Items).Select(f => f.Id));
        Assert.Equal(8, third.Total);
        Assert.Null(third.Next);
        var another = ScenarioRunner.Create(4, historyRules: HistoryRules.Default).World; // onde os mesmos números existem
        foreach (var _ in facts) NewFact(another);
        string elsewhere = AdminHistory.Truth(another, Admin, 0, 1).Value!.Next!;
        Assert.True(AdminHistory.Truth(another, Admin, 0, 1, elsewhere).IsSuccess);
        foreach (string foreign in new[] { first.Next + "99999", "x", first.Items[0].Id.ToString(), elsewhere })
            Assert.False((truth ? AdminHistory.Truth(world, Admin, 0, 3, foreign) : AdminHistory.Notable(world, Admin, 0, 0, 3, foreign)).IsSuccess);
        Assert.False(AdminHistory.Truth(world, Admin, 0, AdminHistory.MaxTruthTake + 1).IsSuccess);
    }

    /// <summary>Fatos empatados em tudo menos no id, com o corte da página no meio deles.</summary>
    [Fact]
    public void A_page_that_ends_inside_a_tie_skips_nobody()
    {
        var world = World();
        long from = 1_000_000;
        var tied = Enumerable.Range(0, 5).Select(_ => NewFact(world, 0.9, from).Id.Value).ToList();
        var first = AdminHistory.Notable(world, Admin, 0, from, 2).Value!;
        var second = AdminHistory.Notable(world, Admin, 0, from, 9, first.Next).Value!;
        Assert.Equal(tied, first.Items.Concat(second.Items).Select(f => f.Id));
    }

    [Fact]
    public void The_chronicle_of_another_world_never_shows_in_the_event_of_this_one()
    {
        WorldState before = World(), now = World();
        Fact old = NewFact(before), mine = NewFact(now);
        Assert.Equal(old.Id, mine.Id); // o mesmo número em dois mundos
        var chronicles = new ChronicleGenerationSystem();
        chronicles.GenerateChronicle(before, null, 0, 100);
        IEnumerable<string> Types(WorldState world) => AdminHistory.Event(world, Admin, mine.Id, chronicles).Value!.Documents.Select(d => d.Type);

        Assert.Equal(["chronicle"], Types(before));
        Assert.Empty(Types(now)); // trocou de mundo e nada foi publicado ainda
        chronicles.GenerateChronicle(now, null, 0, 50);
        Assert.Equal(["chronicle"], Types(now));
        Assert.Single(chronicles.Chronicles);
        Assert.Empty(Types(before));
    }
}
