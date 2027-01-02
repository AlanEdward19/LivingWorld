using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LivingWorld.Api.Packs;
using LivingWorld.Api.World;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Packs;
using LivingWorld.Tests.Integration.World;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Packs;

/// <summary>#106: escolher pacotes ao criar o mundo, pela API.</summary>
public class PackEndpointsTests : IClassFixture<LivingWorldApiFactory>
{
    private const string Example = "vigia-do-farol";
    private readonly LivingWorldApiFactory _factory;

    public PackEndpointsTests(LivingWorldApiFactory factory) => _factory = factory;

    private WorldState Current => _factory.Services.GetRequiredService<WorldHost>().Current;

    [Fact]
    public async Task The_list_says_what_each_pack_is_and_what_it_touches()
    {
        var packs = JsonNode.Parse(await _factory.CreateClient().GetStringAsync("/packs"))!.AsArray();

        var pack = packs.Single(p => (string)p!["id"]! == Example)!;
        Assert.True((bool)pack["builtIn"]!);
        Assert.Null(pack["error"]);
        Assert.Equal(["Extraordinary", "Presentation"], pack["blocks"]!.AsArray().Select(b => (string)b!));
        Assert.NotEmpty((string)pack["description"]!);
    }

    [Fact]
    public async Task A_world_created_with_a_pack_carries_its_content_and_says_so()
    {
        var client = _factory.CreateClient();
        var scenario = WorldCreateEndpointsTests.FullValidScenario(seed: 10601).ToJsonString();

        var created = await client.PostAsJsonAsync("/worlds/create", new CreateWorldRequest(scenario, "Farol", PackIds: [Example]));
        Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());

        Assert.Contains(Current.Extraordinary.Descriptors, d => d.Id == "lume-do-farol");
        var info = JsonNode.Parse(await client.GetStringAsync("/world/info"))!;
        Assert.Equal("""[{"id":"vigia-do-farol","version":1,"name":"Os que curam com luz"}]""", System.Text.RegularExpressions.Regex.Unescape(info["packs"]!.ToJsonString()));
        var catalog = JsonNode.Parse(await client.GetStringAsync("/extraordinary/presentation"))!;
        Assert.Equal(["lume-aura", "lume-pulso"], catalog["effects"]!.AsArray().Select(e => (string)e!["id"]!));
        Assert.Equal("lume-aura", (string)catalog["forms"]![0]!["auraId"]!);

        // e o mundo comum continua sem nada disso
        await client.PostAsJsonAsync("/worlds/create", new CreateWorldRequest(WorldCreateEndpointsTests.FullValidScenario(seed: 10602).ToJsonString(), "Comum"));
        Assert.Null(Current.Packs);
        Assert.Equal("""{"effects":[],"forms":[]}""", await client.GetStringAsync("/extraordinary/presentation"));
        Assert.Equal("[]", JsonNode.Parse(await client.GetStringAsync("/world/info"))!["packs"]!.ToJsonString());
    }

    [Fact]
    public async Task A_refused_pack_creates_nothing_and_the_open_world_stays()
    {
        var client = _factory.CreateClient();
        var scenario = WorldCreateEndpointsTests.FullValidScenario(seed: 10603);
        scenario["Extraordinary"] = JsonNode.Parse("""
            {"Enabled":true,"Descriptors":[{"Id":"lume-do-farol","Source":"x","Effects":["npc.health:+1"],"Mode":"Active","Reliability":"Guaranteed"}]}
            """);
        var before = Current;

        foreach (var (ids, expected) in new[]
        {
            (new[] { Example }, "pacote 'vigia-do-farol': blocks.Extraordinary.Descriptors[0].Id: 'lume-do-farol' já existe"),
            (["nao-existe"], "pacote 'nao-existe': não encontrado"),
            (["../../etc"], "pacote '../../etc': não encontrado"),
        })
        {
            foreach (var route in new[] { "/worlds/create", "/worlds/preview" })
            {
                var refused = await client.PostAsJsonAsync(route, new { scenarioJson = scenario.ToJsonString(), name = "Não", packIds = ids });
                Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
                Assert.Contains(expected, System.Text.RegularExpressions.Regex.Unescape(await refused.Content.ReadAsStringAsync()));
            }
        }

        Assert.Same(before, Current);
        Assert.DoesNotContain("Não", await client.GetStringAsync("/worlds"));
    }

    [Fact]
    public async Task The_background_creation_takes_the_same_packs()
    {
        var client = _factory.CreateClient();
        var scenario = WorldCreateEndpointsTests.FullValidScenario(seed: 10604).ToJsonString();

        var accepted = await client.PostAsJsonAsync("/worlds/create/async", new CreateWorldRequest(scenario, "Farol 2", PackIds: [Example]));
        string url = (string)JsonNode.Parse(await accepted.Content.ReadAsStringAsync())!["statusUrl"]!;
        JsonNode job;
        do
        {
            await Task.Delay(50);
            job = JsonNode.Parse(await client.GetStringAsync(url))!;
        } while (!(bool)job["done"]!);

        Assert.False((bool)job["failed"]!, job.ToJsonString());
        Assert.Equal(Example, Assert.Single(Current.Packs!).Id);
    }

    [Fact]
    public void The_player_folder_is_read_on_each_request_and_a_bad_file_only_marks_itself()
    {
        string root = Directory.CreateTempSubdirectory("lw-packs-").FullName;
        try
        {
            var library = new PackLibrary(root);
            int builtIn = library.All().Count;
            void Write(string folder, string json)
            {
                Directory.CreateDirectory(Path.Combine(root, folder));
                File.WriteAllText(Path.Combine(root, folder, "pack.json"), json);
            }
            string Theft(string id) => $$"""{"format":1,"id":"{{id}}","version":3,"name":"Meu","blocks":{"Theft":{"Enabled":false} } }""";

            Write("meu", Theft("meu"));
            Write("quebrado", "{");
            Write(Example, "{"); // nem o nome da pasta, com o arquivo quebrado
            Write("clone", Theft(Example)); // o id de um pacote do jogo não pode ser tomado
            Directory.CreateDirectory(Path.Combine(root, "vazia"));

            var mine = library.All().Skip(builtIn).ToList();
            Assert.Equal(["pasta:clone", "meu", "pasta:quebrado", "pasta:" + Example], mine.Select(e => e.Id));
            Assert.Equal(3, mine[1].Pack!.Version);
            Assert.Contains("já é de outro pacote", mine[0].Error);
            Assert.StartsWith("pacote 'quebrado': JSON inválido", mine[2].Error);
            Assert.True(library.Resolve(["meu"]).IsSuccess);
            Assert.Equal(mine[2].Error, library.Resolve(["meu", "pasta:quebrado"]).Error);

            // a cópia do exemplo na pasta do jogador, com o nome dela: o do jogo segue valendo e a lista não repete id
            Write(Example, Theft(Example));
            Assert.Contains("troque o id da sua cópia", library.All().Single(e => e.Id == "pasta:" + Example).Error);
            Assert.Equal(library.All().Count, library.All().DistinctBy(e => e.Id).Count());
            Assert.Contains("Presentation", Assert.Single(library.Resolve([Example]).Value!).Blocks.Select(b => b.Key));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>O validador aceita, e só ao nascerem as pessoas o motor falha: a prévia diz o mesmo que a criação diria.</summary>
    [Fact]
    public async Task What_only_fails_when_the_world_is_built_is_refused_in_the_preview_too()
    {
        string root = Directory.CreateTempSubdirectory("lw-packs-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "fome"));
            File.WriteAllText(Path.Combine(root, "fome", "pack.json"), """
                {"format":1,"id":"fome","version":1,"name":"Fome","replaces":["FoodResourceId"],"blocks":{"FoodResourceId":-2147483648}}
                """);
            using var factory = _factory.WithWebHostBuilder(b => b.UseSetting("PacksDirectory", root));
            var client = factory.CreateClient();
            var village = JsonNode.Parse(LivingWorld.Api.Periods.DefaultPeriodSeeder.PayloadFor("vila-pequena"))!;
            village["Seed"] = 10607;
            var scenario = village.ToJsonString();
            foreach (var route in new[] { "/worlds/create", "/worlds/preview" })
            {
                var refused = await client.PostAsJsonAsync(route, new { scenarioJson = scenario, name = "Não", packIds = new[] { "fome" } });
                Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
                Assert.Contains("pacote 'fome': o mundo não abre com ele", System.Text.RegularExpressions.Regex.Unescape(await refused.Content.ReadAsStringAsync()));
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void The_packs_of_the_game_come_in_id_order_whatever_machine_built_them()
    {
        string Json(string id) => $$"""{"format":1,"id":"{{id}}","version":1,"name":"P","blocks":{"Theft":{"Enabled":false} } }""";
        foreach (var slash in new[] { '/', '\\' })
            Assert.Equal(["a", "a-b", "a2"], PackLibrary.Shipped(new[] { "a2", "a-b", "a" }.Select(id => ($"{id}{slash}pack.json", Json(id)))).Select(e => e.Id));
    }

    [Fact]
    public async Task A_folder_full_of_huge_broken_packs_still_gives_a_small_answer()
    {
        string root = Directory.CreateTempSubdirectory("lw-packs-").FullName;
        try
        {
            using var factory = _factory.WithWebHostBuilder(b => b.UseSetting("PacksDirectory", root));
            var client = factory.CreateClient();
            // a pasta ainda vazia: só os pacotes do jogo, que crescem a cada mundo novo e não contam no teto
            var empty = await client.GetStringAsync("/packs");
            string huge = new('x', 900_000);
            for (int i = 0; i < 20; i++)
            {
                Directory.CreateDirectory(Path.Combine(root, $"p{i}"));
                string replaces = i % 2 == 0 ? $"[\"{huge}\"]" : "[]", field = i % 2 == 0 ? "" : $",\"id2\":\"{huge}\"";
                File.WriteAllText(Path.Combine(root, $"p{i}", "pack.json"),
                    $"{{\"format\":1,\"id\":\"p{i}\",\"version\":1,\"name\":\"P\",\"replaces\":{replaces}{field},\"blocks\":{{\"Theft\":{{\"Enabled\":false}}}}}}");
            }
            var answer = await client.GetStringAsync("/packs");
            Assert.InRange(answer.Length - empty.Length, 1, 6_000); // o que os 20 quebrados acrescentam
            Assert.Equal(20, JsonNode.Parse(answer)!.AsArray().Count(p => p!["error"] is not null));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>Dado ruim num pacote é recusa do pedido (400 com o nome do pacote), nunca erro do servidor.</summary>
    [Fact]
    public async Task Bad_data_in_a_pack_is_a_refusal_that_names_it()
    {
        string root = Directory.CreateTempSubdirectory("lw-packs-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "dobro"));
            File.WriteAllText(Path.Combine(root, "dobro", "pack.json"), """
                {"format":1,"id":"dobro","version":1,"name":"Dobro","replaces":["Dynamics"],
                 "blocks":{"Dynamics":{"ProfessionBiases":[{"ProfessionId":1,"Weight":2},{"ProfessionId":1,"Weight":3}]}}}
                """);
            using var factory = _factory.WithWebHostBuilder(b => b.UseSetting("PacksDirectory", root));
            var client = factory.CreateClient();
            var scenario = WorldCreateEndpointsTests.FullValidScenario(seed: 10606);
            scenario["Dynamics"] = new JsonObject();
            foreach (var route in new[] { "/worlds/create", "/worlds/preview" })
            {
                var refused = await client.PostAsJsonAsync(route, new { scenarioJson = scenario.ToJsonString(), name = "Não", packIds = new[] { "dobro" } });
                Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
                Assert.Contains("pacote 'dobro': blocks.Dynamics.ProfessionBiases[].ProfessionId: 1 aparece duas vezes", System.Text.RegularExpressions.Regex.Unescape(await refused.Content.ReadAsStringAsync()));
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }

        var log = new Logged();
        var library = new PackLibrary(null) { Log = log };
        // e o que nenhum validador previu: o motor lança com o pacote no meio
        var packed = new PackedScenario("{}", [new AppliedPack("azar", 1, "Azar")]);
        Assert.Equal("pacote 'azar': o mundo não abre com ele: conta impossível", library.Guard<int>(packed, () => throw new ArgumentException("conta impossível")).Error);
        Assert.Equal("pacote 'azar': o mundo não abre com ele: Players.Possession: motivo", library.Guard(packed, () => LivingWorld.Domain.Shared.Result<int>.Fail("Players.Possession: motivo")).Error);
        Assert.Throws<ArgumentException>(() => library.Guard<int>(packed with { Packs = [] }, () => throw new ArgumentException("sem pacote, como sempre")));
        Assert.Throws<OperationCanceledException>(() => library.Guard<int>(packed, () => throw new OperationCanceledException()));
        Assert.Throws<OutOfMemoryException>(() => library.Guard<int>(packed, () => throw new OutOfMemoryException()));
        Assert.Equal("conta impossível", Assert.Single(log.Errors).Message); // #812: a exceção fica no log do servidor; a recusa comum, não
    }

    private sealed class Logged : Microsoft.Extensions.Logging.ILogger
    {
        public List<Exception> Errors { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel level) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel level, Microsoft.Extensions.Logging.EventId id, TState state, Exception? error, Func<TState, Exception?, string> text) =>
            Errors.Add(error!);
    }

    /// <summary>#812: quem desistiu da prévia não paga o resto dela: a conta para na etapa seguinte, e nada fica guardado pela metade.</summary>
    [Fact]
    public void The_preview_stops_between_stages_when_nobody_waits_for_it()
    {
        string scenario = WorldCreateEndpointsTests.FullValidScenario(seed: 81210).ToJsonString();
        using var gone = new CancellationTokenSource();
        gone.Cancel();
        Assert.Throws<OperationCanceledException>(() => WorldPreviewEndpoints.PlacedWorkplaces(scenario, draft: false, gone.Token));
        Assert.True(WorldPreviewEndpoints.PlacedWorkplaces(scenario, draft: false, CancellationToken.None).IsSuccess);
    }

    [Fact]
    public async Task The_player_folder_is_untrusted_no_link_is_followed_limits_hold_and_the_server_stays_up()
    {
        string outside = Directory.CreateTempSubdirectory("lw-fora-").FullName;
        string root = Path.Combine(Path.GetDirectoryName(outside)!, Path.GetFileName(outside) + "-packs");
        Directory.CreateDirectory(root);
        try
        {
            const string secret = """{"format":1,"id":"segredo","version":1,"name":"Fora","blocks":{"Theft":{"Enabled":false} } }""";
            string outsideFile = Path.Combine(outside, "pack.json");
            File.WriteAllText(outsideFile, secret);
            string Folder(string name) => Directory.CreateDirectory(Path.Combine(root, name)).FullName;

            Directory.CreateSymbolicLink(Path.Combine(root, "a-pasta-link"), outside);
            File.CreateSymbolicLink(Path.Combine(Folder("b-arquivo-link"), "pack.json"), outsideFile);
            File.WriteAllText(Path.Combine(Folder("c-grande"), "pack.json"), new string(' ', WorldPack.MaxBytes) + secret);
            File.WriteAllText(Path.Combine(Folder("d-fundo"), "pack.json"), new string('[', 100_000));
            File.WriteAllBytes(Path.Combine(Folder("e-lixo"), "pack.json"), [0xff, 0xfe, 0x00, 0xd8, 0x7b]);
            Directory.CreateDirectory(Path.Combine(Folder("f-pasta-no-lugar"), "pack.json"));
            File.WriteAllText(Path.Combine(Folder("f-unicode"), "pack.json"), secret.Replace("Fora", "Fora\\ud800"));
            File.WriteAllText(Path.Combine(Folder("g-bom"), "pack.json"), secret.Replace("segredo", "bom"));

            using var factory = _factory.WithWebHostBuilder(b => b.UseSetting("PacksDirectory", root));
            var client = factory.CreateClient();
            var listed = JsonNode.Parse(await client.GetStringAsync("/packs"))!.AsArray().Where(p => !(bool)p!["builtIn"]!).ToDictionary(p => (string)p!["id"]!, p => (string?)p!["error"]);

            Assert.DoesNotContain("segredo", listed.Keys);
            Assert.Contains("é um link", listed["pasta:a-pasta-link"]);
            Assert.Contains("é um link", listed["pasta:b-arquivo-link"]);
            Assert.Contains("acima do limite", listed["pasta:c-grande"]);
            Assert.Contains("JSON inválido", listed["pasta:d-fundo"]);
            Assert.NotNull(listed["pasta:e-lixo"]);
            Assert.Contains("Unicode incompleto", listed["pasta:f-unicode"]);
            Assert.Null(listed["bom"]);
            var created = await client.PostAsJsonAsync("/worlds/create", new { scenarioJson = WorldCreateEndpointsTests.FullValidScenario(seed: 10605).ToJsonString(), name = "Com vizinho ruim", packIds = new[] { "bom" } });
            Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());

            for (int i = 0; i < PackLibrary.MaxFolders; i++) Folder($"z{i:000}");
            var crowded = new PackLibrary(root).All();
            Assert.Contains(crowded, e => e.Error?.Contains($"só as {PackLibrary.MaxFolders} primeiras") == true);
            Assert.Contains(crowded, e => e.Id == "bom" && e.Pack is not null);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/packs")).StatusCode);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(outside, recursive: true);
        }
    }
}
