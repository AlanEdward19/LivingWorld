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
        Assert.Empty(Off(JsonNode.Parse(DefaultPeriodSeeder.DataPayloadFor(id) ?? DefaultPeriodSeeder.PayloadFor(id))!).Except(ChosenOff.GetValueOrDefault(id, [])));

    /// <summary>O que um mundo pode deixar de fora por escolha de conteúdo, e não por esquecimento: a vida íntima entre os moradores (#1367).</summary>
    private static readonly Dictionary<string, string[]> ChosenOff = new() { ["porto-aurora"] = ["$.Unions.Intimacy.Enabled"], ["serra-clara"] = ["$.Unions.Intimacy.Enabled"] };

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
        Assert.All(all, c => Assert.Equal(all[0].Has.Except(ByPlace), c.Has.Except(ByPlace)));
        Assert.All(all, c => Assert.Equal(DefaultPeriodSeeder.DataPayloadFor(c.Id)!.Contains("\"Buildings\":", StringComparison.Ordinal), c.Has.Contains(CityFurniture))); // #1369: só quem tem cidade desenhada tem redação, hospital e banco para mobiliar
        Assert.All(all, c => Assert.Equal(DefaultPeriodSeeder.DataPayloadFor(c.Id)!.Contains("\"hero-statue\"", StringComparison.Ordinal), c.Has.Contains(HeroFurniture))); // #1505: só quem tem um museu de herói no mapa tem o que pôr nele
        Assert.All(all, c => Assert.Equal(HasStation(c.Id), c.Has.Contains(Firefighters))); // #748: bombeiro empregado pede um quartel no mapa; a ladeira e a noite do berço ainda não têm (#1435)
        Assert.All(all, c => Assert.Equal(TradePlaces.Where(t => Employs(c.Id, t)), c.Has.Contains(HeroTrades) ? TradePlaces : [])); // #1426: com o catálogo, o mapa emprega nos seis lugares; sem ele, em nenhum

        static string[] Catalogs(string id) => [.. JsonNode.Parse(DefaultPeriodSeeder.DataPayloadFor(id)!)!["CatalogExtends"]!.AsArray().Select(n => (string)n!).Order(StringComparer.Ordinal)];
        static bool Employs(string id, int type) => JsonNode.Parse(DefaultPeriodSeeder.DataPayloadFor(id)!)!["Workplaces"] is JsonArray places && places.Any(w => (int)w!["LocationTypeId"]! == type);
        static bool HasStation(string id) => JsonNode.Parse(DefaultPeriodSeeder.DataPayloadFor(id)!)! is var world && world["Fire"]?["Brigade"]?["Station"] is { } station
            && world["Workplaces"]!.AsArray().Any(w => (int)w!["LocationTypeId"]! == (int)station);
    }

    private const string Firefighters = "firefighters";
    private const string CityFurniture = "work-places";
    private const string HeroFurniture = "hero-places";
    private const string HeroTrades = "hero-trades";
    private static readonly int[] TradePlaces = [27, 40, 43, 50, 62, 81]; // mercado da avenida, hospital, delegacia, restaurante, lanchonete e barbearia: os prédios dos seis ofícios
    private static readonly string[] ByPlace = [Firefighters, CityFurniture, HeroFurniture, HeroTrades]; // seguem o que o mapa tem

    /// <summary>Caça ligada sem bicho de caça não é caça: quem a liga diz o que se caça.</summary>
    [Theory]
    [MemberData(nameof(Careers))]
    public void A_world_with_hunting_has_game(string id)
    {
        var opened = new LivingWorld.Api.Packs.PackLibrary(null).Open(DefaultPeriodSeeder.DataPayloadFor(id)!); // estes mundos abrem com o pacote deles
        Assert.True(opened.IsSuccess, opened.Error);
        var wild = LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(opened.Value!).Value!.World.WildlifeRules;
        Assert.True(wild is not { Hunting.Enabled: true } || wild.Species.Any(s => s.Game && s.InitialCount > 0), id);
        Assert.True(wild is not { Hunting: { Enabled: true, Right: LivingWorld.Domain.Ecology.HuntRight.Lord } }, id); // são mundos de hoje: não há senhor da caça que mande prender quem caça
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
