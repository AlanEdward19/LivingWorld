using LivingWorld.Api.Visual.Observable;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Integration.Visual;

/// <summary>AD-170: envolvidos estruturados dos eventos, lidos do payload que o motor já grava.</summary>
public class EventInvolvementTests
{
    private static readonly WorldState World = ScenarioRunner.Create(42, initialPopulation: 20).World;

    private static EventInvolved Read(WorldEventKind kind, string payload) =>
        EventInvolvementReader.Read(World, new WorldEvent(10, kind, payload));

    [Fact]
    public void Support_paid_names_payer_receiver_and_coins()
    {
        var involved = Read(WorldEventKind.SupportPaid, "3|7|12|500|2");

        Assert.Equal(((long?)3, (long?)7, (long?)500), (involved.SubjectId, involved.OtherId, involved.Amount));
    }

    /// <summary>#205: a ajuda na obra traz horas no lugar do valor: o cliente não a mostra como moeda.</summary>
    [Fact]
    public void Aid_in_work_hours_has_no_amount_of_coin()
    {
        var hours = Read(WorldEventKind.AidGiven, "3|7|40|work");
        Assert.Equal(((long?)3, (long?)7, (long?)null), (hours.SubjectId, hours.OtherId, hours.Amount));
        Assert.Equal(40, Read(WorldEventKind.AidGiven, "3|7|40|money").Amount);
    }

    [Fact]
    public void Theft_names_author_victim_case_and_outcome_without_a_description()
    {
        var involved = Read(WorldEventKind.TheftCommitted, "3|7|casa|fome|moeda|5|5|levou|0|42");

        Assert.Equal(((long?)3, (long?)7, (long?)42, "levou"), (involved.AuthorId, involved.VictimId, involved.CaseId, involved.Outcome));
    }

    [Fact]
    public void Theft_from_the_city_has_no_victim_person()
    {
        Assert.Null(Read(WorldEventKind.TheftCommitted, "3|-1|caixa|fome|moeda|5|5|levou|0|42").VictimId);
    }

    [Theory]
    [InlineData(WorldEventKind.SexualAssault, "3|7|adulto|0|9|0")]
    [InlineData(WorldEventKind.DomesticViolence, "3|7|conjuge|ciume|10|ferido|0|9")]
    [InlineData(WorldEventKind.Kidnapped, "3|7|posse|crianca|0|0|9")]
    public void Sexual_domestic_and_child_violence_are_record_only(WorldEventKind kind, string payload)
    {
        Assert.True(Read(kind, payload).RecordOnly);
    }

    [Fact]
    public void Plain_assault_on_an_adult_is_not_record_only()
    {
        long adult = World.Npcs.First(n => n.IsAlive && n.AgeYears(World.CurrentDate) > 20).Id.Value;

        Assert.False(Read(WorldEventKind.Assault, $"3|{adult}|ofensa|10|ferido|0|9").RecordOnly);
    }

    [Theory]
    [InlineData(LivingWorld.Simulation.Ecology.FaunaLifecycleSystem.SystemName, WorldEventKind.Starvation, "3")]
    [InlineData(LivingWorld.Simulation.Ecology.FaunaLifecycleSystem.SystemName, WorldEventKind.Birth, "3|4|5")]
    [InlineData(LivingWorld.Simulation.Ecology.FloraLifecycleSystem.SystemName, WorldEventKind.Death, "3")]
    public void An_animal_or_a_plant_is_not_the_person_with_its_number(string source, WorldEventKind kind, string payload)
    {
        var evt = new WorldEvent(10, kind, payload, SourceSystem: source);
        var involved = EventInvolvementReader.Read(World, evt);

        Assert.Empty(EventInvolvementReader.People(involved)); // #898
        Assert.Null(EventInvolvementReader.LocationOf(World, evt, involved));
    }

    /// <summary>#969: no mapa, o número de uma coisa punha o evento onde está a pessoa de mesmo número.</summary>
    [Theory]
    [InlineData(LivingWorld.Simulation.Ecology.FaunaLifecycleSystem.SystemName, WorldEventKind.Starvation, "3")]
    [InlineData("WorldState", WorldEventKind.Minted, "3|motivo")]
    [InlineData("ProductionSystem", WorldEventKind.ResourceLost, "3|1|5")]
    [InlineData("OutbreakSystem", WorldEventKind.OutbreakEnded, "3|cidade|5")]
    [InlineData("SkyDamage", WorldEventKind.AsteroidImpact, "3|1|2|5")]
    public void An_event_about_a_thing_is_not_placed_on_the_person_with_its_number(string source, WorldEventKind kind, string payload)
    {
        var visual = Assert.Single(LivingScopeProjector.Build(World, new VisualScope(VisualScopeKind.World, ""), [new WorldEvent(10, kind, payload, SourceSystem: source)]).Events,
            e => e.Kind == kind);

        Assert.Null(visual.Location);
        Assert.Empty(EventInvolvementReader.People(visual.Involved!));
    }

    [Fact]
    public void Birth_names_baby_parents_and_household()
    {
        var involved = Read(WorldEventKind.Birth, "30|3|4|8");

        Assert.Equal(((long?)30, "3,4", (long?)8), (involved.SubjectId, string.Join(',', involved.RelatedIds!), involved.HouseholdId));
    }

    /// <summary>#166: o primeiro campo é o id da doença (ou da casa); a pessoa de mesmo número não é envolvida nem dá o lugar.</summary>
    [Fact]
    public void A_disease_event_is_pinned_to_its_city_and_never_to_the_person_with_the_same_number()
    {
        var person = World.Npcs.First(n => n.IsAlive);
        var city = World.Cities[0];
        NotableVisualEvent Seen(WorldEventKind kind, string payload) => Assert.Single(LivingScopeProjector.Build(
            World, new VisualScope(VisualScopeKind.World, ""), [new WorldEvent(10, kind, payload)]).Events, e => e.Kind == kind);
        foreach (var (kind, payload) in new[]
        {
            (WorldEventKind.DiseaseEmerged, $"{person.Id.Value}|febre de lobo|Animal||wolf|{city.Id.Value}"),
            (WorldEventKind.DiseaseIntroduced, $"{person.Id.Value}|febre|{city.Id.Value}|999999"),
            (WorldEventKind.OutbreakEnded, $"{person.Id.Value}|{city.Id.Value}|5"),
        })
        {
            var visual = Seen(kind, payload);
            Assert.Equal(city.Location, visual.Location);
            Assert.DoesNotContain(person.Id.Value, EventInvolvementReader.People(visual.Involved!));
        }

        foreach (var kind in new[] { WorldEventKind.DiseaseBecameEndemic, WorldEventKind.DiseaseExtinct })
            Assert.Null(Seen(kind, $"{person.Id.Value}|febre|40|3|900").Location);
        var home = World.Households.First(h => World.FindNpc(new(h.Id.Value)) is not null); // há gente com o número desta casa
        Assert.Equal(home.Location, Seen(WorldEventKind.HouseholdQuarantined, $"{home.Id.Value}|999998|999999|3").Location);
        Assert.Equal("veio de um bicho", Read(WorldEventKind.DiseaseEmerged, $"7|febre|Animal||wolf|{city.Id.Value}").Motive);
        Assert.Equal("mudou de outra doença", Read(WorldEventKind.DiseaseEmerged, $"7|febre|Mutation|1||{city.Id.Value}").Motive);
    }

    [Fact]
    public void Leavings_left_is_placed_on_the_cell_where_they_lie()
    {
        var evt = new WorldEvent(10, WorldEventKind.LeavingsLeft, "5|3|8|-1|12|9|4|0");

        var visual = Assert.Single(LivingScopeProjector.Build(World, new VisualScope(VisualScopeKind.World, ""), [evt]).Events,
            e => e.Kind == WorldEventKind.LeavingsLeft);

        Assert.Equal((new CellCoord(12, 9), (long?)5), (visual.Location!.Value, visual.Involved!.LeavingId));
    }

    [Fact]
    public void Scope_event_carries_its_log_id()
    {
        var evt = new WorldEvent(10, WorldEventKind.Marriage, "3|4", EventId: 77);

        var visual = Assert.Single(LivingScopeProjector.Build(World, new VisualScope(VisualScopeKind.World, ""), [evt]).Events,
            e => e.Kind == WorldEventKind.Marriage);

        Assert.Equal(77, visual.EventId);
    }

    [Fact]
    public void Rent_unpaid_is_placed_at_the_household_not_at_a_person_with_that_id()
    {
        var home = World.Households.First(h => !h.IsEmpty);
        var evt = new WorldEvent(10, WorldEventKind.RentUnpaid, $"{home.Id.Value}|1|50|1");

        Assert.Equal(home.Location, EventInvolvementReader.LocationOf(World, evt, EventInvolvementReader.Read(World, evt)));
    }

    /// <summary>AD-184: todo evento de obra leva o id da obra e a célula (o cliente marca no mapa), mesmo sem ninguém envolvido.</summary>
    [Theory]
    [InlineData(WorldEventKind.BuildWorkStarted, "12|00000000-0000-0000-0000-000000000001|casa|4|9|3|640|6|0", 12L, 4, 9)]
    [InlineData(WorldEventKind.BuildWorkDone, "12|00000000-0000-0000-0000-000000000001|oficina|4|9|77|100|50|300|60", 12L, 4, 9)]
    [InlineData(WorldEventKind.WorkStalled, "13|00000000-0000-0000-0000-000000000001|predio-10|5|6|8", 13L, 5, 6)]
    [InlineData(WorldEventKind.WorkResumed, "13|00000000-0000-0000-0000-000000000001|calcamento|5|6|3", 13L, 5, 6)]
    [InlineData(WorldEventKind.WorkAbandoned, "13|00000000-0000-0000-0000-000000000001|casa|5|6|sem-mao|250", 13L, 5, 6)]
    [InlineData(WorldEventKind.StreetWorkStarted, "14|00000000-0000-0000-0000-000000000001|Gravel|0|2|80|tesouro|7|8", 14L, 7, 8)]
    [InlineData(WorldEventKind.StreetWorkDone, "14|00000000-0000-0000-0000-000000000001|Gravel|0|2|240|7|8", 14L, 7, 8)]
    public void Work_events_carry_the_work_id_and_where_it_is(WorldEventKind kind, string payload, long work, int x, int y)
    {
        var evt = new WorldEvent(10, kind, payload);
        var involved = EventInvolvementReader.Read(World, evt);

        Assert.Equal(work, involved.WorkId);
        Assert.Equal(new CellCoord(x, y), EventInvolvementReader.LocationOf(World, evt, involved));
    }
}
