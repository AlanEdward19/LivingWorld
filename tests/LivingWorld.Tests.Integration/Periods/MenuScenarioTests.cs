using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;

namespace LivingWorld.Tests.Integration.Periods;

/// <summary>#1435: em todo mundo do menu os sistemas estão todos ligados: não há um mundo que funciona menos que o outro.</summary>
public class MenuScenarioTests
{
    public static TheoryData<string> Offered =>
    [
        .. DefaultPeriodSeeder.PresetIds,
        .. DefaultPeriodSeeder.DataPeriodIds.Where(id => (string?)JsonNode.Parse(DefaultPeriodSeeder.DataPayloadFor(id)!)!["Presentation"]!["Menu"] != PeriodCards.Hidden),
    ];

    [Theory]
    [MemberData(nameof(Offered))]
    public void A_world_of_the_menu_turns_no_system_off(string id) =>
        Assert.Empty(Off(JsonNode.Parse(DefaultPeriodSeeder.DataPayloadFor(id) ?? DefaultPeriodSeeder.PayloadFor(id))!));

    private static readonly string[] CareerIds =
        [.. DefaultPeriodSeeder.DataPeriodIds.Where(id => (string?)JsonNode.Parse(DefaultPeriodSeeder.DataPayloadFor(id)!)!["Presentation"]!["Menu"] == PeriodCards.Career)];

    public static TheoryData<string> Careers => [.. CareerIds];

    /// <summary>Os mundos de carreira têm os mesmos catálogos: o celular de um não falta no outro.</summary>
    [Fact]
    public void The_career_worlds_live_by_the_same_catalogs()
    {
        var all = CareerIds.Select(id => (Id: id, Has: Catalogs(id))).ToList();
        Assert.Contains(all, c => c.Id == "ladeira-das-andorinhas");
        Assert.True(all.Count >= 5);
        Assert.All(all, c => Assert.Equal(all[0].Has, c.Has));

        static string[] Catalogs(string id) => [.. JsonNode.Parse(DefaultPeriodSeeder.DataPayloadFor(id)!)!["CatalogExtends"]!.AsArray().Select(n => (string)n!).Order(StringComparer.Ordinal)];
    }

    /// <summary>Caça ligada sem bicho de caça não é caça: quem a liga diz o que se caça.</summary>
    [Theory]
    [MemberData(nameof(Careers))]
    public void A_world_with_hunting_has_game(string id)
    {
        var opened = new LivingWorld.Api.Packs.PackLibrary(null).Open(DefaultPeriodSeeder.DataPayloadFor(id)!); // estes mundos abrem com o pacote deles
        Assert.True(opened.IsSuccess, opened.Error);
        var wild = LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(opened.Value!).Value!.World.WildlifeRules;
        Assert.True(wild is not { Hunting.Enabled: true } || wild.Species.Any(s => s.Game && s.InitialCount > 0), id);
    }

    /// <summary>O cartão diz quem se é em duas linhas, tem foto, e o texto existe em inglês.</summary>
    [Theory]
    [MemberData(nameof(Careers))]
    public void A_career_card_is_short_has_a_picture_and_speaks_english(string id)
    {
        var card = PeriodCards.From(id, id, DefaultPeriodSeeder.DataPayloadFor(id)!);
        Assert.InRange(card.Description!.Length, 100, 160);
        string client = Path.Combine(LivingWorld.Tests.Integration.World.WorldCreateEndpointsTests.FindRepoRoot(), "client", "godot");
        Assert.True(File.Exists(Path.Combine(client, "Scenes", "menu", "places", id + ".webp")), id);
        var english = JsonNode.Parse(File.ReadAllText(Path.Combine(client, "lang", "en_US", "worlds.json")))!.AsObject();
        Assert.All([card.Name!, card.Description, card.Era!, card.StartingTechnology!], text => Assert.True(english.ContainsKey(text), text));
    }

    /// <summary>Quem ainda tem aula não sai à caça: as duas coisas são no mesmo dia. No mesmo mundo, com a idade do padrão (14), um aluno seria escolhido.</summary>
    [Fact]
    public void Who_still_has_lessons_does_not_go_hunting()
    {
        var opened = new LivingWorld.Api.Packs.PackLibrary(null).Open(DefaultPeriodSeeder.DataPayloadFor("ladeira-das-andorinhas")!);
        var world = LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(opened.Value!).Value!.World;
        var rules = world.WildlifeRules!.Hunting;
        int oldest = world.Extraordinary.Study!.Classes.Max(c => c.ToAgeYears);
        IEnumerable<int> Ages(LivingWorld.Domain.Ecology.HuntingRules r) => world.Households
            .Select(h => LivingWorld.Simulation.Wildlife.HuntingSystem.Hunter(world, r, h, hungry: true)).OfType<LivingWorld.Domain.Population.Npc>().Select(n => n.AgeYears(world.CurrentDate));
        Assert.Contains(Ages(rules with { MinAgeYears = 14 }), age => age <= oldest);
        Assert.NotEmpty(Ages(rules));
        Assert.DoesNotContain(Ages(rules), age => age <= oldest);
    }

    [Fact]
    public void An_unknown_place_in_the_menu_is_told()
    {
        Assert.Equal("carreira", PeriodCards.UnknownMenu("""{"Presentation":{"Menu":"carreira"}}"""));
        Assert.Null(PeriodCards.UnknownMenu("""{"Presentation":{"Menu":"career"}}"""));
        Assert.Null(PeriodCards.UnknownMenu("""{"Presentation":{}}"""));
        Assert.Null(PeriodCards.From("x", "X", """{"Presentation":{"Menu":"carreira"}}""").Menu);
    }

    private static IEnumerable<string> Off(JsonNode node) => node switch
    {
        JsonObject block => block.SelectMany(p => p.Key.EndsWith("Enabled", StringComparison.Ordinal) && p.Value is JsonValue v && v.TryGetValue(out bool on) && !on
            ? [p.Value.GetPath()] : p.Value is null ? [] : Off(p.Value)),
        JsonArray list => list.OfType<JsonNode>().SelectMany(Off),
        _ => [],
    };
}
