using LivingWorld.Domain.Emergence;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Hosting;

/// <summary>#62 fatia A: o que nasceu é achado pelo id estrutural, mesmo sem catálogo; o que só está no cenário não aparece.</summary>
public class AdminEntityIndexTests
{
    private static AdminEntityPage Find(WorldState world, string? kind, string? q, int? take = null, string? after = null) => AdminEntityIndex.Find(world, kind, q, take, after).Value!;

    [Fact]
    public void A_technology_that_emerged_by_itself_is_found_by_its_structural_id()
    {
        var rules = EmergenceRules.Mobility with { PressureTravelTicks = 2 };
        var (world, clock) = ScenarioRunner.Create(2, costWeights: ScenarioRunner.RegionalCostWeights, emergenceRules: rules);
        world.ActiveCities().First().DepositStock(new ResourceType(4), 5000);
        Assert.Equal(0, Find(world, "technique", "").Total);

        clock.Run(world, world.Calendar.HoursPerYear + 1 + rules.PrototypeTicks);

        var born = world.Technologies[0];
        string id = $"{born.Culture.Id}:{born.Vector.Key}";
        var hit = Assert.Single(Find(world, "technique", id).Items, e => e.Id == id);
        Assert.Equal(("technique", null, born.DiscoveredAtTick), (hit.Kind, hit.Label, hit.BornAtTick!.Value));
        Assert.Contains(Find(world, null, born.Vector.Key).Items, e => e == hit);
    }

    /// <summary>O par de mutação do critério: um índice que lesse o catálogo listaria o poder e a doença escritos no cenário e perderia
    /// os que nasceram fora dele.</summary>
    [Fact]
    public void The_scenario_catalogue_neither_adds_nor_hides_anything()
    {
        PowerDescriptor Written(string id) => new(id, "", [], "Active", [], "Guaranteed", [], [], [], []);
        ExtraordinaryCarrierState Carrier(NpcId npc, string power) => new(npc, [power], true, "active", new ExtraordinaryAppearanceState(1, "", ""), null, 1);

        var written = ScenarioRunner.Create(1, extraordinary: new ExtraordinaryScenarioData(true, [Written("só-no-papel")])).World;
        Assert.NotEmpty(written.DiseaseRules.Diseases);
        Assert.Equal(0, Find(written, "power", "").Total);
        Assert.Equal(0, Find(written, "disease", "").Total);

        var empty = ScenarioRunner.Create(1, extraordinary: new ExtraordinaryScenarioData(true, []), diseaseRules: DiseaseRules.Disabled).World;
        empty.UpsertExtraordinaryCarrier(Carrier(empty.Npcs[0].Id, "emergiu"));
        empty.UpsertExtraordinaryCarrier(Carrier(empty.Npcs[1].Id, "emergiu"));
        empty.AddInfection(empty.Npcs[0].Id, 77, 100);
        Assert.Equal("emergiu", Assert.Single(Find(empty, "power", "emerg").Items).Id);
        Assert.Equal("77", Assert.Single(Find(empty, "disease", "77").Items).Id);
    }

    [Fact]
    public void People_and_cities_are_found_by_id_or_name_and_death_does_not_hide_them()
    {
        var world = ScenarioRunner.Create(1).World;
        var npc = world.Npcs[3];
        npc.Die(world.CurrentDate);
        Assert.Contains(Find(world, "npc", npc.Name.ToUpperInvariant()).Items, e => e.Id == npc.Id.Value.ToString());

        var archive = world.ColdArchive;
        archive.RestoreNpcSummaries(new Dictionary<long, Simulation.Population.Archive.ColdTierArchive.NpcSummary>
        {
            [900_001] = new(new NpcId(900_001), "Arquivada Antiga", npc.Sex, npc.BirthDate, world.CurrentDate, npc.Culture, npc.Profession),
        });
        Assert.Equal("900001", Assert.Single(Find(world, "npc", "arquivada").Items).Id);

        var city = world.Cities[0];
        Assert.Equal(city.FoundedAtTick, Assert.Single(Find(world, "CITY", city.Id.Value.ToString()).Items).BornAtTick);
    }

    [Fact]
    public void The_page_tells_the_total_when_it_cuts_and_refuses_what_it_cannot_answer()
    {
        var world = ScenarioRunner.Create(1).World;
        var page = Find(world, "npc", null, take: 2);
        Assert.Equal((world.Npcs.Count, 2), (page.Total, page.Items.Count));

        Assert.False(AdminEntityIndex.Find(world, "planeta", "a", null).IsSuccess);
        Assert.False(AdminEntityIndex.Find(world, " ", "", null).IsSuccess);
        Assert.False(AdminEntityIndex.Find(world, "npc", "", 0).IsSuccess);
        Assert.False(AdminEntityIndex.Find(world, "npc", "", AdminEntityIndex.MaxTake + 1).IsSuccess);
    }

    [Fact]
    public void Every_kind_of_the_registry_answers_with_its_own_kind_and_leaves_the_hash_alone()
    {
        var world = ScenarioRunner.Create(1).World;
        world.AddBook(new Book(world.NextBookIdAndAdvance(), new ReportId(1), null, false, null, null));
        string hash = WorldSnapshot.CanonicalHash(world);
        Assert.Equal(AdminEntityIndex.Registry.Count, AdminEntityIndex.Registry.Select(k => k.Id).Distinct().Count());
        foreach (var kind in AdminEntityIndex.Registry)
            Assert.All(Find(world, kind.Id, "").Items, e => Assert.Equal(kind.Id, e.Kind));
        Assert.Equal(1, Find(world, "book", "").Total);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(world));
    }

    /// <summary>Quem vai para o arquivo frio entre duas páginas não some da lista nem faz a lista pular os outros.</summary>
    [Fact]
    public void Following_the_cursor_brings_everyone_once_even_when_someone_goes_to_the_archive()
    {
        var world = ScenarioRunner.Create(1).World;
        var everything = Find(world, null, "a", AdminEntityIndex.MaxTake).Items;
        var seen = new List<AdminEntity>();
        string? after = null;
        do
        {
            var page = Find(world, null, "a", 7, after);
            Assert.Equal(everything.Count, page.Total);
            seen.AddRange(page.Items);
            after = page.Next;
        } while (after is not null);
        Assert.Equal(everything, seen);

        var first = Find(world, "npc", null, 5);
        var people = world.Npcs.Select(n => n.Id.Value.ToString()).ToList();
        world.ColdArchive.RestoreNpcSummaries(new Dictionary<long, Simulation.Population.Archive.ColdTierArchive.NpcSummary>
        {
            [0] = new(new NpcId(0), "Arquivada", world.Npcs[0].Sex, world.CurrentDate, world.CurrentDate, world.Npcs[0].Culture, world.Npcs[0].Profession),
        });
        Assert.Equal(people.Skip(5), Find(world, "npc", null, null, first.Next).Items.Select(e => e.Id));
        Assert.False(AdminEntityIndex.Find(world, "npc", null, 5, "npc:999999").IsSuccess);
    }
}
