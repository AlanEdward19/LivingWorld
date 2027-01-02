using System.Text.Json.Nodes;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Packs.Arcana;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Packs;

/// <summary>#1371: o que a pessoa muda no mundo mágico pela tela do criador chega ao mundo, e o resto continua como a semente sorteou.</summary>
public class ArcanaEditsTests
{
    private const string Mine = """
        {"Say": {"wands": "Varetas da Nair", "school": "Liceu do Jatobá", "street": "Rua do Sumiço", "platform": "Plataforma Três e Pouco", "line": "Trem do Jatobá", "prison": "A Gaveta", "match": "roda-vento", "lord": "O Sem-Sombra", "relic-arm": "a Vara de Ontem", "relic-cloak": "o Xale Vazio"},
         "Shops": ["herbs"],
         "Houses": {"school": [{"Name": "Jatobá", "Trait": "Loyalty", "Motto": "raiz funda"}, {"Name": "Sabiá", "Trait": "Openness"}]},
         "Coin": [{"Name": "grão", "Plural": "grãos", "Worth": 1}, {"Name": "espiga", "Plural": "espigas", "Worth": 30}],
         "Kin": {"Outside": "gente do claro"},
         "Train": {"Price": 9, "EveryMinutes": 5}}
        """;

    private static JsonObject Expand(string period, string? edits)
    {
        var root = JsonNode.Parse(PackFixtures.Read("periods", $"{period}.json"))!.AsObject();
        var ids = (root[PeriodPacks.Key]?.AsArray() ?? []).Select(p => (string)p!).Append("varinha-e-vassoura").Distinct().ToList();
        root.Remove(PeriodPacks.Key);
        if (edits is not null)
            foreach (var (field, value) in JsonNode.Parse(edits)!.AsObject()) (root["Arcana"] ??= new JsonObject())[field] = value!.DeepClone();
        var packed = WorldPackMerger.Apply(root.ToJsonString(), [.. ids.Select(id => WorldPack.Parse(PackFixtures.Read("packs", id, "pack.json")).Value!)]);
        Assert.True(packed.IsSuccess, packed.Error);
        var made = ArcanaGenesis.Expand(packed.Value!.Json);
        Assert.True(made.IsSuccess, made.Error);
        return JsonNode.Parse(made.Value!)!.AsObject();
    }

    private static string Label(JsonObject root, int type) => (string)root["Descriptors"]!["LocationType"]!.AsArray().Single(d => (int)d!["Id"]! == type)!["Name"]!;

    [Theory]
    [InlineData("campina-do-poente")]
    [InlineData("ladeira-das-andorinhas")] // nomes do próprio cenário: o que a pessoa escreve vence também
    [InlineData("vale-da-serra")]
    public void What_the_player_writes_is_what_the_world_has(string period)
    {
        var json = Expand(period, Mine);
        var loaded = ScenarioLoaderV2.LoadWorld(json.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var study = loaded.Value.World.Extraordinary.Study!;
        var society = study.Society!;
        Assert.Equal(("Varetas da Nair", "Liceu do Jatobá", "A Gaveta"), (Label(json, 10), Label(json, 11), Label(json, 16)));
        var school = society.Schools.Single(s => s.Place == 11);
        Assert.Equal("Liceu do Jatobá", school.Name);
        Assert.Equal(["Jatobá", "Sabiá"], school.Houses.Select(h => h.Name));
        Assert.Equal(["espiga", "grão"], society.Coin!.Pieces.Select(p => p.Name));
        Assert.Equal(("A Gaveta", "roda-vento", "gente do claro"), (society.Council!.PrisonName, society.Match!.Name, society.Kin!.Outside));
        Assert.Equal(("Trem do Jatobá", "Plataforma Três e Pouco", 9, 5), (society.Line!.Name, society.Line.Platform, society.Line.Price, society.Line.EveryMinutes));
        Assert.Equal(("O Sem-Sombra", "a Vara de Ontem", "o Xale Vazio"), (society.Figures!.Lord!.Assumed, society.Relics!.Items[0].Name, society.Relics.Items[2].Name));
        Assert.Contains(study.Hidden, h => h.Name == "Rua do Sumiço");
        Assert.Contains(loaded.Value.World.Workplaces, w => w.LocationType.Id == 22);
        Assert.DoesNotContain(loaded.Value.World.Workplaces, w => w.LocationType.Id == 21);
        Assert.Equal("Trem do Jatobá", loaded.Value.World.Presentation!.Rails![0].Name);
    }

    /// <summary>O id da casa é um só no mundo: escolher para uma escola nomes que a outra já tem não pode impedir o mundo de nascer.</summary>
    [Theory]
    [InlineData("ladeira-das-andorinhas", false)]
    [InlineData("ladeira-das-andorinhas", true)]
    [InlineData("campina-do-poente", true)]
    public void The_same_houses_in_both_schools_still_make_a_world(string period, bool both)
    {
        const string Halls = """[{"Name": "Brasa", "Trait": "Impulsivity"}, {"Name": "Raiz", "Trait": "Loyalty"}, {"Name": "Vidro", "Trait": "Openness"}, {"Name": "Lâmina", "Trait": "Ambition"}, {"Name": "Cipó", "Trait": "Altruism"}, {"Name": "Ipê", "Trait": "Extroversion"}]""";
        string edits = "{\"Houses\": {\"college\": " + Halls + (both ? ", \"school\": " + Halls : "") + "}}";
        var loaded = ScenarioLoaderV2.LoadWorld(Expand(period, edits).ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        Assert.Equal(6, loaded.Value.World.Extraordinary.Study!.Society!.Schools.Single(s => s.Place == 15).Houses.Count);
    }

    [Fact]
    public void Changing_one_name_moves_nothing_else_of_the_draw()
    {
        string before = Expand("campina-do-poente", null).ToJsonString(), after = Expand("campina-do-poente", """{"Say": {"books": "Papel Dobrado"}}""").ToJsonString();
        string drawn = Label(JsonNode.Parse(before)!.AsObject(), 17);
        Assert.Equal(JsonNode.Parse(before)!.ToJsonString().Replace(JsonValue.Create(drawn)!.ToJsonString(), "\"*\""), after.Replace(JsonValue.Create("Papel Dobrado")!.ToJsonString(), "\"*\""));
    }

    [Theory]
    [InlineData("""{"Say": {"castle": "X"}}""", "Arcana.Say.castle")]
    [InlineData("""{"Say": {"books": ""}}""", "Arcana.Say.books")]
    [InlineData("""{"Shops": ["sweets", "herbs"]}""", "mesmo lugar da rua")]
    [InlineData("""{"Shops": ["bank"]}""", "Arcana.Shops")]
    [InlineData("""{"Houses": {"school": [{"Name": "Só Uma", "Trait": "Loyalty"}]}}""", "Arcana.Houses.school")]
    [InlineData("""{"Houses": {"school": [{"Name": "A", "Trait": "Loyalty"}, {"Name": "B", "Trait": "Loyalty"}]}}""", "lealdade")]
    [InlineData("""{"Houses": {"school": [{"Name": "Ipê", "Trait": "Loyalty"}, {"Name": "ipê", "Trait": "Openness"}]}}""", "Houses.school[1].Name")]
    [InlineData("""{"Coin": [{"Name": "sol", "Worth": 2}]}""", "a menor peça vale 1")]
    [InlineData("""{"Train": {"EveryMinutes": 0}}""", "Arcana.Train.EveryMinutes")]
    [InlineData("""{"Kin": {"Old": 3}}""", "Arcana.Kin.Old")]
    [InlineData("""{"Say": {"wands": "\ud800"}}""", "Arcana.Say.wands")]
    [InlineData("""{"Houses": {"school": [{"Name": "A", "Trait": "Loyalty", "Motto": "\ud800"}, {"Name": "B", "Trait": "Openness"}]}}""", "Houses.school[0].Motto")]
    [InlineData("""{"\ud800": 1}""", "letra quebrada")]
    public void What_does_not_fit_is_refused_with_the_field(string block, string part) => Assert.Contains(part, ArcanaOptions.ErrorOf(JsonNode.Parse(block)!.AsObject()));

    [Fact]
    public void Every_example_the_screen_offers_is_accepted()
    {
        var options = ArcanaOptions.Current;
        foreach (var name in options.Names)
            foreach (string example in name.Examples)
                Assert.Null(ArcanaOptions.ErrorOf(new JsonObject { ["Say"] = new JsonObject { [name.Key] = example } }));
        foreach (var coin in options.Coins)
            Assert.Null(ArcanaOptions.ErrorOf(new JsonObject { ["Coin"] = new JsonArray([.. coin.Select(p => (JsonNode)new JsonObject { ["Name"] = p.Name, ["Plural"] = p.Plural, ["Worth"] = p.Worth })]) }));
        Assert.All(options.Houses, h => Assert.Contains(options.Traits, t => t.Id == h.Trait));
        Assert.Equal(2, options.Names.Where(n => n.Spot is not null).Select(n => n.Spot).Distinct().Count());
    }
}
