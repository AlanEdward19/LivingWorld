using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LivingWorld.Api.Admin;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Snapshot;
using LivingWorld.Tests.Shared;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.World;

/// <summary>#732: o nome que um pacote ou um cenário editado dá a um ofício, uma habilidade, um tipo de local ou um recurso chega às telas do mundo
/// aberto, e o mundo que não difere do período fica como era.</summary>
public sealed class DeclaredNamesTests : IDisposable
{
    private const string Period = "vila-pequena";
    private const string Blocks = """
        {"ProfessionIds":[91],"LocationTypeByProfession":{"91":77},"WageByProfession":{"91":50},
         "Dynamics":{"ProfessionBiases":[{"ProfessionId":91,"Weight":300,"Name":"Faroleiro","NameFemale":"Zeladora do farol"}],
                     "SkillBiases":[{"SkillId":41,"Weight":1.0,"Name":"Guarda do lume"}]},
         "Descriptors":{"LocationType":[{"Id":77,"Name":"Casa do farol"}],"Resource":[{"Id":78,"Name":"Azeite de lume"}]}}
        """;

    private readonly string _packs = Directory.CreateTempSubdirectory("lw-names-").FullName;
    private readonly LivingWorldApiFactory _factory = new();

    public DeclaredNamesTests()
    {
        Directory.CreateDirectory(Path.Combine(_packs, "farol-732"));
        File.WriteAllText(Path.Combine(_packs, "farol-732", "pack.json"),
            $$"""{"format":1,"id":"farol-732","version":1,"name":"Farol","blocks":{{Blocks}}}""");
    }

    public void Dispose()
    {
        _factory.Dispose();
        Directory.Delete(_packs, recursive: true);
    }

    private WebApplicationFactory<Program> Server() => _factory.WithWebHostBuilder(b => b.UseSetting("PacksDirectory", _packs));

    private static async Task<JsonObject> Definition(HttpClient client, ulong seed)
    {
        var scenario = JsonNode.Parse(await client.GetStringAsync($"/periods/{Period}"))!["periodDefinition"]!.DeepClone().AsObject();
        scenario["Seed"] = seed;
        return scenario;
    }

    private static async Task<WorldState> Create(WebApplicationFactory<Program> server, HttpClient client, JsonObject scenario, string? period, string[]? packs)
    {
        var created = await client.PostAsJsonAsync("/worlds/create", new { scenarioJson = scenario.ToJsonString(), name = "Farol", periodId = period, packIds = packs });
        Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());
        return server.Services.GetRequiredService<WorldHost>().Current;
    }

    /// <summary>O mesmo que o pacote traz, escrito à mão no cenário.</summary>
    private static void Write(JsonObject scenario)
    {
        var blocks = JsonNode.Parse(Blocks)!.AsObject();
        scenario["ProfessionIds"]!.AsArray().Add(91);
        foreach (var map in new[] { "LocationTypeByProfession", "WageByProfession" }) scenario[map]!["91"] = blocks[map]!["91"]!.DeepClone();
        foreach (var list in new[] { "ProfessionBiases", "SkillBiases" })
            scenario["Dynamics"]![list]!.AsArray().Add(blocks["Dynamics"]![list]![0]!.DeepClone());
        if (scenario["Descriptors"] is null) scenario["Descriptors"] = new JsonObject();
        foreach (var list in new[] { "LocationType", "Resource" })
        {
            if (scenario["Descriptors"]![list] is null) scenario["Descriptors"]![list] = new JsonArray();
            scenario["Descriptors"]![list]!.AsArray().Add(blocks["Descriptors"]![list]![0]!.DeepClone());
        }
    }

    [Theory]
    [InlineData(true, Period)]
    [InlineData(false, Period)]
    [InlineData(false, null)]
    public async Task A_trade_a_skill_a_place_and_a_resource_of_this_world_reach_the_screens_by_name(bool byPack, string? period)
    {
        using var server = Server();
        var client = server.CreateClient();
        var scenario = await Definition(client, 73201);
        var place = scenario["Workplaces"]!.AsArray()[0]!.DeepClone();
        place["LocationTypeId"] = 77;
        scenario["Workplaces"]!.AsArray().Add(place);
        if (!byPack) Write(scenario);
        var world = await Create(server, client, scenario, period, byPack ? ["farol-732"] : null);

        async Task<JsonNode> Get(string route) => JsonNode.Parse(await client.GetStringAsync(route))!;
        foreach (var sex in new[] { Sex.Male, Sex.Female })
        {
            var npc = world.Npcs.First(n => n.IsAlive && n.Profession.Id == 91 && n.Sex == sex);
            string expected = sex == Sex.Male ? "Faroleiro" : "Zeladora do farol";
            Assert.Equal(expected, (string?)(await Get($"/npcs/{npc.Id.Value}"))["professionName"]);
            Assert.Contains(expected, (await Get($"/entities/npc/{npc.Id.Value}")).ToJsonString(new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        }

        var farol = world.Workplaces.First(w => w.LocationType.Id == 77);
        Assert.Equal("Casa do farol", (string?)(await Get($"/entities/workplace/{farol.Id.Value}"))["name"]);

        var city = world.ActiveCities().First();
        var trade = (await Get($"/players/origins/{city.Id.Value}"))["professions"]!.AsArray().Single(p => (int)p!["id"]! == 91)!;
        Assert.Equal(("Faroleiro", "Zeladora do farol"), ((string)trade["name"]!, (string)trade["nameFemale"]!));

        var names = (await Get("/world/info"))["names"]!;
        Assert.Equal("Faroleiro", (string?)names["professions"]!["91"]);
        Assert.Equal("Guarda do lume", (string?)names["skills"]!["41"]);
        Assert.Equal("Casa do farol", (string?)names["locationTypes"]!["77"]);
        Assert.Equal("Azeite de lume", (string?)names["resources"]!["78"]);
        if (period is null) Assert.Equal("Lavrador", (string?)names["professions"]!["1"]); // sem período, tudo o que o cenário diz é dele
        else Assert.Single(names["professions"]!.AsObject()); // com período, só o que ele não tem

        // o mundo salvo não depende do pacote nem do período: aberto de novo, os nomes seguem nele
        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        var resolved = server.Services.GetRequiredService<PresentationNameResolver>().For(reopened);
        Assert.Equal(("Faroleiro", "Guarda do lume", "Casa do farol", "Lavrador"),
            (resolved.Profession(91), resolved.Skill(41), resolved.LocationType(77), resolved.Profession(1)));

        // #96: o ofício que o autor criou entra por cima dos nomes do cenário, sem apagar nenhum deles
        reopened.LabelName(LivingWorld.Domain.Naming.NameLabel.AuthoredKey("trade:92"), new("Balseiro", "cenário"));
        var both = server.Services.GetRequiredService<PresentationNameResolver>().For(reopened);
        Assert.Equal(("Balseiro", "Faroleiro", "Guarda do lume", "Casa do farol", "Azeite de lume"),
            (both.Profession(92), both.Profession(91), both.Skill(41), both.LocationType(77), both.Resource(78)));
        Assert.Equal(resolved.Cultures, both.Cultures);
    }

    /// <summary>O universo próprio nasce por outro caminho, com os mesmos nomes; e trocar entre dois mundos com nomes próprios não mistura os de um no outro.</summary>
    [Fact]
    public async Task A_universe_of_its_own_created_with_a_pack_keeps_the_names_of_the_pack()
    {
        using var server = Server();
        var client = server.CreateClient();
        var edited = await Definition(client, 73204);
        edited["Dynamics"]!["ProfessionBiases"]![0]!["Name"] = "Hortelão";
        var home = await Create(server, client, edited, Period, null);
        home.UseMultiverse(new MultiverseRules());

        var foreign = JsonNode.Parse(await Post("/multiverse/universes", new { scenarioJson = (await Definition(client, 73205)).ToJsonString(), name = "Longe", periodId = Period, packIds = new[] { "farol-732" } }))!;
        await Post("/multiverse/enter", new { universeId = (Guid)foreign["id"]! });

        var away = server.Services.GetRequiredService<WorldHost>().Current;
        Assert.Equal(73205UL, away.Seed);
        Assert.Equal("Faroleiro", (string?)JsonNode.Parse(await client.GetStringAsync("/world/info"))!["names"]!["professions"]!["91"]);
        var resolver = server.Services.GetRequiredService<PresentationNameResolver>();
        Assert.Equal(("Hortelão", null, "Lavrador", "Faroleiro"),
            (resolver.For(home).Profession(1), resolver.For(home).Profession(91), resolver.For(away).Profession(1), resolver.For(away).Profession(91)));

        async Task<string> Post(string route, object body)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, route) { Content = JsonContent.Create(body) };
            request.Headers.Add(AdminEndpoints.TokenHeader, LivingWorldApiFactory.AdminToken);
            var response = await client.SendAsync(request);
            string text = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, text);
            return text;
        }
    }

    [Fact]
    public async Task A_world_that_says_what_its_period_says_keeps_the_snapshot_it_had()
    {
        using var server = Server();
        var client = server.CreateClient();
        var world = await Create(server, client, await Definition(client, 73202), Period, null);

        Assert.Null(world.DeclaredNames);
        string saved = WorldSnapshot.Serialize(world);
        Assert.DoesNotContain(nameof(WorldState.DeclaredNames), saved, StringComparison.Ordinal); // é o formato de quem foi salvo antes da #732
        Assert.Null(WorldSnapshot.Deserialize(saved).DeclaredNames);
        // #205: a única que o mundo soma é a habilidade de obra, da regra; a ficha e as metas leem o mesmo nome
        Assert.Equal("{\"skills\":{\"12\":\"Constru\\u00E7\\u00E3o\"}}", JsonNode.Parse(await client.GetStringAsync("/world/info"))!["names"]!.ToJsonString());
        Assert.Equal("Construção", server.Services.GetRequiredService<PresentationNameResolver>().For(world).Skill(world.StreetRules.WorkSkillId!.Value));
        var resolver = server.Services.GetRequiredService<PresentationNameResolver>();
        Assert.Same(resolver.For(Period).Professions, resolver.For(world).Professions);
        Assert.Same(resolver.For(world), resolver.For(world));
    }

    [Fact]
    public async Task A_renamed_trade_wins_over_the_period_and_never_enters_the_hash()
    {
        using var plain = Server();
        var plainClient = plain.CreateClient();
        var before = await Create(plain, plainClient, await Definition(plainClient, 73203), Period, null);
        string hash = WorldSnapshot.CanonicalHash(before);

        using var server = Server();
        var client = server.CreateClient();
        var scenario = await Definition(client, 73203);
        var bias = scenario["Dynamics"]!["ProfessionBiases"]![0]!.AsObject();
        bias["Name"] = "Hortelão";
        bias.Remove("NameFemale");
        var world = await Create(server, client, scenario, Period, null);

        var names = server.Services.GetRequiredService<PresentationNameResolver>().For(world);
        Assert.Equal("Hortelão", names.Profession(1));
        Assert.Equal("Hortelã", names.Profession(1, Sex.Female)); // nunca "Lavradora", o feminino do nome antigo
        Assert.Equal("Artesão", names.Profession(2));
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(world));

        // trocar de mundo aberto troca os nomes, nos dois sentidos
        var resolver = server.Services.GetRequiredService<PresentationNameResolver>();
        Assert.Equal(("Lavrador", "Hortelão", "Lavrador"),
            (resolver.For(before).Profession(1), resolver.For(world).Profession(1), resolver.For(before).Profession(1)));
    }

    /// <summary>Um mundo gravado de verdade, em bloco binário, antes de o campo existir.</summary>
    [Fact]
    public void A_binary_block_saved_before_the_field_opens_with_its_hash_and_without_names_of_its_own()
    {
        string saves = Path.Combine(RepoRoot(), "tests", "fixtures", "saves", "vila-pequena-antes-da-ad421");
        byte[] block = File.ReadAllBytes(saves + ".lwsnap");
        Assert.DoesNotContain("DeclaredNames", System.Text.Encoding.Latin1.GetString(block), StringComparison.Ordinal);

        // gravado também antes de a tecnologia por cidade sair (#175): o hash da época se confere no que se leu, e o mundo já vem convertido
        var world = PositionalSnapshot.Decode(block, 0, null, _ => null, out var _, out string? savedHash);

        Assert.Null(world.DeclaredNames);
        Assert.Equal(File.ReadAllLines(saves + ".txt")[1], savedHash);
        Assert.Null(PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(world, out _)).DeclaredNames);
    }

    [Fact]
    public async Task A_world_whose_names_are_too_long_is_refused_with_the_reason()
    {
        using var server = Server();
        var client = server.CreateClient();
        var scenario = await Definition(client, 73206);
        scenario["Dynamics"]!["ProfessionBiases"]![0]!["Name"] = new string('a', 61);
        var created = await client.PostAsJsonAsync("/worlds/create", new { scenarioJson = scenario.ToJsonString(), name = "Longo", periodId = Period });
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, created.StatusCode);
        Assert.Contains("ProfessionBiases[].Name: até 60 caracteres", await created.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    /// <summary>Biografia, diretório, criador, metas, mapa ao vivo e tick: nenhuma tela pode voltar a ler só o período e perder os nomes do mundo.</summary>
    [Fact]
    public void Every_screen_asks_for_the_names_of_the_world_and_not_of_the_period()
    {
        var files = Directory.GetFiles(Path.Combine(RepoRoot(), "src", "LivingWorld.Api"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")).ToDictionary(f => f, File.ReadAllText);
        var pattern = new System.Text.RegularExpressions.Regex(@"\.For\([^()]*\bPeriodId\b");
        Assert.Empty(files.Where(f => pattern.IsMatch(f.Value)).Select(f => Path.GetFileName(f.Key)));
        Assert.True(files.Values.Sum(text => System.Text.RegularExpressions.Regex.Matches(text, @"(names|resolver|Names\?)\.For\(world").Count) >= 10);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir!.FullName, "AGENTS.md"))) dir = dir.Parent;
        return dir.FullName;
    }

    [Fact]
    public async Task The_period_catalog_shows_what_the_chosen_packs_add()
    {
        using var server = Server();
        var client = server.CreateClient();
        async Task<JsonNode> Catalog(string query) => JsonNode.Parse(await client.GetStringAsync($"/periods/{Period}/catalog{query}"))!;

        var with = await Catalog("?packs=farol-732");
        Assert.Contains(91, with["professionIds"]!.AsArray().Select(i => (int)i!));
        Assert.Equal("Faroleiro", (string?)with["professionNames"]!["91"]);
        Assert.Equal("Casa do farol", with["descriptors"]!["locationType"]!.AsArray().Where(d => (int)d!["id"]! == 77).Select(d => (string?)d!["name"]).Single());

        string today = (await Catalog("")).ToJsonString();
        Assert.DoesNotContain("Faroleiro", today);
        Assert.Equal(today, (await Catalog("?packs=")).ToJsonString()); // tirou todos: o período puro
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, (await client.GetAsync($"/periods/{Period}/catalog?packs=sumido")).StatusCode);
    }
}
