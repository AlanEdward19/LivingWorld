using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LivingWorld.Api.Creator;
using LivingWorld.Api.World;
using LivingWorld.Domain.History;
using LivingWorld.Simulation.Authoring;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Integration.World;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Creator;

/// <summary>#46: os modelos do criador guardam o bloco como ele foi escrito; usar um dá o mundo de montar à mão, e o que não serve é recusado no servidor.</summary>
public class CreatorTemplateEndpointsTests : IClassFixture<LivingWorldApiFactory>
{
    /// <summary>Com espaços e ordem próprios de propósito: tem de voltar igual.</summary>
    private const string Family = """
        { "Members":[ {"Name":"Ana","Sex":"Female","AgeYears":30,"ProfessionId":1,"Spouse":1},
          {"Name":"Beto","Sex":"Male","AgeYears":32,"ProfessionId":1,"Spouse":0} ],
          "Plan":{"Floors":[{"Rows":["aaaaa","aaaaa","aaaaa","aaaaa"],"Rooms":{"a":"quarto"}}],"Door":[2,3],
            "Furniture":[{"Id":"bed","Floor":0,"X":0,"Y":0},{"Id":"table","Floor":0,"X":4,"Y":0}]} }
        """;

    private const string Power = """
        {"Id":"Mão que cura","Source":"dom de nascença","Effects":["npc.health:+7"],"Mode":"Active","Costs":["carrier.sleep:4"],"Reliability":"Guaranteed",
         "Genetics":{"Mode":"Recessive","AlleleFrequency":0.05}}
        """;

    private readonly LivingWorldApiFactory _factory;
    public CreatorTemplateEndpointsTests(LivingWorldApiFactory factory) => _factory = factory;
    private WorldState Current => _factory.Services.GetRequiredService<WorldHost>().Current;

    private static Task<HttpResponseMessage> Save(HttpClient client, string kind, string name, string block) =>
        client.PostAsJsonAsync("/creator/templates", new SaveTemplateRequest(kind, name, block));

    private static async Task<string> ErrorOf(HttpResponseMessage answer, HttpStatusCode expected = HttpStatusCode.BadRequest)
    {
        string body = await answer.Content.ReadAsStringAsync();
        Assert.True(answer.StatusCode == expected, body);
        return (string)JsonNode.Parse(body)!["error"]!;
    }

    [Theory]
    [InlineData("family", Family)]
    [InlineData("power", Power)]
    [InlineData("building", """{"Name":"Casa de chá","Furnishings":["table"],"Rooms":["sala"]}""")]
    [InlineData("magic", """{"Say":{"wands":"Varetas da Nair"}}""")] // #1371
    [InlineData("plan", """{"Floors":[{"Rows":["aaa","aaa","aaa"]}],"Door":[1,2]}""")]
    public async Task A_saved_template_comes_back_byte_for_byte(string kind, string block)
    {
        var client = _factory.CreateClient();
        string name = $"Ida e volta {kind}";

        var saved = await Save(client, kind, name, block);
        Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync());

        var mine = Assert.Single((await client.GetFromJsonAsync<CreatorTemplate[]>($"/creator/templates?kind={kind}"))!, t => t.Name == name);
        Assert.Equal(block, mine.Block);
        var shape = LivingWorld.Tests.Integration.Visual.ApiContractTests.ShapeOf(JsonNode.Parse(await client.GetStringAsync($"/creator/templates?kind={kind}"))!);
        LivingWorld.Tests.Integration.Visual.ApiContractTests.AssertMatchesContract("shape.creator-templates.json", shape); // o que o cliente confere
        Assert.Contains("Já existe um modelo", await ErrorOf(await Save(client, kind, name.ToUpperInvariant(), block), HttpStatusCode.Conflict));

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/creator/templates/{mine.Id}")).StatusCode);
        Assert.Contains("não existe mais", await ErrorOf(await client.DeleteAsync($"/creator/templates/{mine.Id}"), HttpStatusCode.NotFound));
        Assert.DoesNotContain((await client.GetFromJsonAsync<CreatorTemplate[]>("/creator/templates"))!, t => t.Id == mine.Id);
    }

    [Theory]
    [InlineData("trono", "Ok", "{}", "Kind: use family, plan, power, building, magic")]
    [InlineData("plan", " ", """{"Floors":[]}""", "Name: o modelo precisa de um nome")]
    [InlineData("plan", "Ok", "", "Block: obrigatório")]
    [InlineData("plan", "Ok", "[1]", "Block: precisa ser um objeto JSON")]
    [InlineData("plan", "Ok", """{"Door":[1,2],"Door":[1,2]}""", "sem campo repetido")]
    [InlineData("plan", "Ok", """{"Floors":[{"Rows":["aaa","aaa","aaa"]}],"Door":[1,1]}""", "Plan.Door: a porta em (1, 1) não dá para fora do prédio")]
    [InlineData("family", "Ok", """{"Members":[]}""", "Members: precisa de ao menos um membro")]
    [InlineData("building", "Ok", """{"Name":"Chá","Furnishings":[],"Rooms":[],"Telhado":1}""", "Telhado: campo desconhecido")]
    // os mesmos leitores do cenário (o modelo salvo tem de caber num mundo)
    [InlineData("family", "Ok", """{"Members":[{"Name":"Ana","Sex":"Outro","AgeYears":30,"ProfessionId":1}]}""", "Members[0].Sex: use Female ou Male")]
    [InlineData("family", "Ok", """{"Members":[{"Name":"Ana","Sex":"Female","AgeYears":9}]}""", "a família precisa de ao menos um adulto")]
    [InlineData("family", "Ok", """{"Members":[{"Name":"Ana","Sex":"Female","AgeYears":30,"ProfessionId":1,"Spouse":3}]}""", "Members[0].Spouse: índice 3 não existe na família")]
    [InlineData("family", "Ok", """{"Members":[{"Name":"Ana","Sex":"Female","AgeYears":"trinta","ProfessionId":1}]}""", "campo com o tipo errado")]
    [InlineData("building", "Ok", """{"Name":"Um nome de prédio comprido demais para caber em qualquer linha da ficha","Furnishings":[],"Rooms":[]}""", "Name: até 60 caracteres")]
    [InlineData("building", "Ok", """{"Name":"Chá","Furnishings":[],"Rooms":[],"Recipe":{"Inputs":{}}}""", "Recipe.Outputs: campo obrigatório")]
    [InlineData("building", "Ok", """{"Name":"Chá","Furnishings":[],"Rooms":[],"Recipe":{"Inputs":{},"Outputs":{"1":5}}}""", "Recipe.MaxWorkersPerCycle: campo obrigatório")]
    [InlineData("power", "Ok", """{"Id":"x","Source":"dom","Effects":["npc.health:5"],"Mode":"Triggered","Reliability":"Guaranteed"}""", "ele nunca agiria")]
    [InlineData("power", "Ok", """{"Id":"x","Source":"dom","Effects":["npc.mana:5"],"Mode":"Active","Reliability":"Guaranteed"}""", "npc.mana:5")]
    [InlineData("power", "Ok", """{"Id":"x","Source":"dom","Effects":["npc.health:5"],"Costs":["carrier.mana:2"],"Mode":"Active","Reliability":"Guaranteed"}""", "carrier.mana:2")]
    public async Task What_does_not_serve_is_refused_with_the_reason(string kind, string name, string block, string expected) =>
        Assert.Contains(expected, await ErrorOf(await Save(_factory.CreateClient(), kind, name, block)));

    [Fact]
    public async Task A_world_made_from_templates_is_the_world_made_by_hand()
    {
        var client = _factory.CreateClient();
        foreach (var (kind, block) in new[] { ("family", Family), ("power", Power) }) (await Save(client, kind, "Para o mundo", block)).EnsureSuccessStatusCode();
        string Of(string kind) => client.GetFromJsonAsync<CreatorTemplate[]>($"/creator/templates?kind={kind}").Result!.Single(t => t.Name == "Para o mundo").Block;
        string Scenario(string family, string power)
        {
            var root = JsonNode.Parse(File.ReadAllText(Path.Combine(WorldCreateEndpointsTests.FindRepoRoot(), "scenarios", "test-living-village.json")))!.AsObject();
            DefaultObjects.AddTo(root);
            // o cliente cola o texto do modelo no rascunho
            string text = root.ToJsonString();
            return text[..^1] + $",\"AuthoredHouseholds\":[{family}],\"Extraordinary\":{{\"Enabled\":true,\"Descriptors\":[{power}]}}}}";
        }

        var fromTemplates = ScenarioLoaderV2.LoadWorld(Scenario(Of("family"), Of("power")));
        var byHand = ScenarioLoaderV2.LoadWorld(Scenario(Family, Power));

        Assert.True(fromTemplates.IsSuccess, fromTemplates.Error);
        Assert.Contains(fromTemplates.Value.World.Buildings, b => b.Shape?.Plan is not null);
        Assert.Equal(WorldSnapshot.Serialize(byHand.Value.World), WorldSnapshot.Serialize(fromTemplates.Value.World));
    }

    /// <summary>#1371: a tela do mundo mágico lê daqui o que pode mudar, e a conferência diz o campo errado.</summary>
    [Fact]
    public async Task The_magic_route_says_what_can_be_changed_and_the_check_names_the_wrong_field()
    {
        var client = _factory.CreateClient();
        var options = await client.GetFromJsonAsync<System.Text.Json.Nodes.JsonObject>("/creator/magic");
        Assert.Contains(options!["names"]!.AsArray(), n => (string)n!["key"]! == "tavern" && (string)n["title"]! == "Taverna" && n["examples"]!.AsArray().Count > 1);
        Assert.Equal(9, options["traits"]!.AsArray().Count);
        var check = await client.PostAsJsonAsync("/creator/check", new { kind = "magic", block = """{"Say":{"castelo":"X"}}""" });
        Assert.Contains("Arcana.Say.castelo", await check.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_check_route_counts_what_the_plan_gives_and_saves_nothing()
    {
        var client = _factory.CreateClient();
        int before = (await client.GetFromJsonAsync<CreatorTemplate[]>("/creator/templates"))!.Length;
        string scenario = WithObjects(WorldCreateEndpointsTests.FullValidScenario(4646)).ToJsonString();
        async Task<CheckBlockResponse> Check(string block) =>
            (await (await client.PostAsJsonAsync("/creator/check", new CheckBlockRequest("plan", block, scenario))).Content.ReadFromJsonAsync<CheckBlockResponse>())!;

        const string shop = """{"Floors":[{"Rows":["aaaaa","aaaaa","aaaaa","aaaaa"]}],"Door":[2,3],"Furniture":[{"Id":"counter","Floor":0,"X":0,"Y":0},{"Id":"bed","Floor":0,"X":4,"Y":0}]}""";
        Assert.Equal(new CheckBlockResponse(null, Beds: 1, WorkPosts: 1, UsePoints: 2), await Check(shop));
        Assert.Contains("o lugar não tem o móvel 'trono'", (await Check(shop.Replace("counter", "trono"))).Error);
        Assert.Contains("não dá para fora", (await Check(shop.Replace("[2,3]", "[2,1]"))).Error);
        Assert.Equal(before, (await client.GetFromJsonAsync<CreatorTemplate[]>("/creator/templates"))!.Length);
    }

    [Fact]
    public async Task A_power_made_in_the_editor_is_granted_and_used_with_effects_and_costs_on_the_record()
    {
        var client = _factory.CreateClient();
        (await Save(client, "power", "Cura", Power)).EnsureSuccessStatusCode();
        string block = (await client.GetFromJsonAsync<CreatorTemplate[]>("/creator/templates?kind=power"))!.Single(t => t.Name == "Cura").Block;
        var scenario = WorldCreateEndpointsTests.FullValidScenario(46001);
        scenario["Extraordinary"] = new JsonObject { ["Enabled"] = true, ["Descriptors"] = new JsonArray(JsonNode.Parse(block)) };
        var created = await client.PostAsJsonAsync("/worlds/create", new CreateWorldRequest(scenario.ToJsonString(), "Curandeiros"));
        Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());

        var healer = Current.Npcs.First(n => n.IsAlive);
        long now = Current.CurrentDate.TotalHours;
        healer.SetHealth(50);
        healer.SetSleep(60, now);
        (await client.PostAsJsonAsync($"/authoring/npcs/{healer.Id.Value}/extraordinary/grant", new { powerId = "Mão que cura" })).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync($"/authoring/npcs/{healer.Id.Value}/extraordinary/invoke", new { powerId = "Mão que cura" })).EnsureSuccessStatusCode();
        Assert.Equal((57, 56), ((int)healer.Health, (int)healer.SleepAt(now)));

        var sink = new Recorder();
        var used = new WorldAuthoringService(sink).Invoke(Current, healer.Id, "Mão que cura", healer.Id, null, null);
        Assert.True(used.IsSuccess, used.Error);
        Assert.Equal((1, 1), (used.Value!.CostsPaid, used.Value.EffectsApplied));
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.ExtraordinaryCostPaid && e.Payload.Contains("carrier.sleep:4"));
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.ExtraordinaryEffectApplied && e.Payload.Contains("npc.health:+7"));
    }

    /// <summary>Num servidor que outra máquina alcança, guardar e apagar são de quem administra; ler e conferir, não.</summary>
    [Fact]
    public async Task On_an_exposed_server_only_the_admin_saves_and_deletes()
    {
        using var exposed = _factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) =>
            c.AddInMemoryCollection(new Dictionary<string, string?> { ["PLAYER_AUTH"] = "required", ["ADMIN_TOKEN"] = "chave-do-teste" })));
        const string block = """{"Floors":[{"Rows":["aaa","aaa","aaa"]}],"Door":[1,2]}""";
        HttpClient With(string? token)
        {
            var client = exposed.CreateClient();
            if (token is not null) client.DefaultRequestHeaders.Add("X-Admin-Token", token);
            return client;
        }

        var admin = With("chave-do-teste");
        var saved = await Save(admin, "plan", "Do admin", block);
        Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync());
        string path = $"/creator/templates/{(await saved.Content.ReadFromJsonAsync<CreatorTemplate>())!.Id}";

        foreach (var (token, expected) in new[] { ((string?)null, HttpStatusCode.Unauthorized), ("outra", HttpStatusCode.Forbidden) })
        {
            var client = With(token);
            Assert.Contains("só quem administra", await ErrorOf(await Save(client, "plan", "De fora", block), expected));
            Assert.Contains("só quem administra", await ErrorOf(await client.DeleteAsync(path), expected));
            Assert.Equal("Do admin", Assert.Single((await client.GetFromJsonAsync<CreatorTemplate[]>("/creator/templates"))!).Name);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync(path)).StatusCode);
    }

    private sealed class Recorder : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent worldEvent) => Events.Add(worldEvent);
    }

    private static JsonObject WithObjects(JsonObject scenario)
    {
        DefaultObjects.AddTo(scenario);
        return scenario;
    }
}

/// <summary>#46: a pasta dos modelos, sem a API no meio.</summary>
public class CreatorTemplateLibraryTests
{
    private const string Plan = """{ "Floors":[{"Rows":["aaa","aaa","aaa"]}], "Door" : [1,2] }""";

    /// <summary>A pasta que não dá para abrir (aqui, um arquivo no lugar dela) não impede a API de subir; guardar diz que não conseguiu.</summary>
    [Fact]
    public void A_folder_that_cannot_be_read_leaves_the_list_empty_and_saving_says_so()
    {
        string folder = Directory.CreateTempSubdirectory("lw-modelos-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "templates"), "não sou uma pasta");

            var library = new CreatorTemplateLibrary(folder);

            Assert.Empty(library.List(null));
            Assert.Equal(TemplateOutcome.Failed, library.Save("plan", "Casinha", Plan).Outcome);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Templates_survive_a_restart_and_a_broken_file_does_not_take_the_others_down()
    {
        string folder = Directory.CreateTempSubdirectory("lw-modelos-").FullName;
        try
        {
            var library = new CreatorTemplateLibrary(folder);
            var (outcome, kept) = library.Save("plan", "Casinha", Plan);
            Assert.Equal(TemplateOutcome.Saved, outcome);
            var (_, gone) = library.Save("plan", "Outra", Plan);
            Assert.Equal(TemplateOutcome.Saved, library.Delete(gone!.Id));
            string Put(string text)
            {
                var id = Guid.NewGuid();
                File.WriteAllText(Path.Combine(folder, "templates", $"{id:D}.json"), text.Replace("ID", id.ToString("D")));
                return id.ToString("D")[..8];
            }

            string broken = Put("{ quebrado");
            string huge = Put("\"" + new string('a', (int)CreatorTemplateLibrary.MaxFileLength) + "\"");
            Put("""{"Id":"ID","Kind":"plan","Name":"Sem porta","Block":"{}","SavedAtUtc":"2026-12-23T00:00:00Z"}""");

            var reopened = new CreatorTemplateLibrary(folder);

            Assert.Equal(kept, Assert.Single(reopened.List(null), t => t.Error is null));
            string? Why(string name) => Assert.Single(reopened.List("plan"), t => t.Name == name).Error;
            Assert.Equal("o arquivo está estragado", Why($"Modelo estragado {broken}"));
            Assert.Contains("grande demais", Why($"Modelo estragado {huge}"));
            Assert.StartsWith("Plan.", Why("Sem porta"));

            foreach (var bad in reopened.List(null).Where(t => t.Error is not null)) Assert.Equal(TemplateOutcome.Saved, reopened.Delete(bad.Id)); // só dá para apagar
            Assert.Single(Directory.GetFiles(Path.Combine(folder, "templates")));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
