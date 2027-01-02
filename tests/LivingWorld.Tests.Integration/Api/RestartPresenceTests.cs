using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Api.World;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Players;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Api;

/// <summary>#542 (AD-382): reiniciar a API não deixa jogador fantasma. O save traz o corpo conduzido, mas no processo novo ninguém está
/// do outro lado: ele sai pela regra da saída (AD-366) e <c>playersPresent</c> é 0 até um cliente encarnar de novo.</summary>
public class RestartPresenceTests
{
    private static readonly JsonSerializerOptions Web = LivingWorld.Api.Realtime.WireMillis.Apply(new(JsonSerializerDefaults.Web));

    [Fact]
    public async Task After_a_restart_nobody_is_present_until_a_client_comes_back_and_each_body_follows_the_exit_rule()
    {
        string root = Path.Combine(Path.GetTempPath(), "lw-restart-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            long marina, lia;
            (CellCoord Cell, LivingWorld.Domain.Population.InteriorOccupancy? Interior) liaPlace;
            using (var factory = DiskFactory(root))
            {
                var client = factory.CreateClient();
                await Sandbox(factory, client, 54201);
                var world = factory.Services.GetRequiredService<WorldHost>().Current;
                marina = world.Npcs.Single(n => n.Name == "Marina").Id.Value;
                Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/players/{marina}/incarnate", new { playerId = "alan" })).StatusCode);
                var character = await client.PostAsJsonAsync("/players/bia/character", new { cityId = world.ActiveCities().First().Id.Value, name = "Lia Torres" });
                Assert.Equal(HttpStatusCode.OK, character.StatusCode);
                lia = JsonNode.Parse(await character.Content.ReadAsStringAsync())!["npcId"]!.GetValue<long>();
                var own = world.FindNpc(new NpcId(lia))!;
                Assert.Equal((lia, "Lia Torres", false), await OwnOf(client, "bia")); // #1442
                Assert.Null(await OwnOf(client, "alan")); // quem só possuiu alguém não tem personagem aqui
                Assert.Null((await client.GetFromJsonAsync<JsonNode>("/world/info"))!["own"]); // sem dizer quem pergunta, nada
                liaPlace = (own.CurrentLocation, own.Interior);
                Assert.Equal(2, await PlayersPresent(client));
            } // o processo cai com os dois dentro: o encerramento salva o mundo com os corpos conduzidos

            using (var factory = DiskFactory(root))
            {
                var client = factory.CreateClient();
                var world = factory.Services.GetRequiredService<WorldHost>().Current;
                Assert.Equal(0, await PlayersPresent(client)); // ninguém conta como presente até um cliente se registrar
                var taken = world.FindNpc(new NpcId(marina))!;
                Assert.Null(taken.ControllerId); // a vida tomada retoma a vida
                Assert.True(taken.IsAlive);
                var own = world.FindNpc(new NpcId(lia))!;
                Assert.NotNull(own.AwaySinceMs); // o personagem próprio saiu do mundo, à espera de quem o criou
                Assert.False(own.IsAlive);
                Assert.Equal((lia, "Lia Torres", true), await OwnOf(client, "bia")); // #1442: fora do mundo, segue sendo a quem ela volta
                var log = factory.Services.GetRequiredService<LivingWorld.Api.Players.PlayerCommandGateway>().Log.Records;
                Assert.Contains(log, r => r.Kind == PlayerCommandKind.Release && r.PlayerId == "alan"); // a soltura é comando registrado (replay)
                Assert.Contains(log, r => r.Kind == PlayerCommandKind.Release && r.PlayerId == "bia");

                factory.Services.GetRequiredService<SimulationHost>().Resume();
                var back = await client.PostAsJsonAsync($"/players/{lia}/incarnate", new { playerId = "bia" });
                Assert.Equal(HttpStatusCode.OK, back.StatusCode);
                Assert.NotNull(JsonNode.Parse(await back.Content.ReadAsStringAsync())!["returned"]); // volta pelo caminho da volta (AD-366)
                Assert.Equal(liaPlace, (own.CurrentLocation, own.Interior)); // exatamente onde estava
                Assert.Equal(1, await PlayersPresent(client));
                Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/players/{marina}/incarnate", new { playerId = "alan" })).StatusCode);
                Assert.Equal(2, await PlayersPresent(client));
            }
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Loading_a_saved_world_whose_save_carries_a_driven_body_does_not_bring_a_ghost_player()
    {
        string root = Path.Combine(Path.GetTempPath(), "lw-restart-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            using var factory = DiskFactory(root);
            var client = factory.CreateClient();
            var first = await Sandbox(factory, client, 54202);
            var world = factory.Services.GetRequiredService<WorldHost>().Current;
            long marina = world.Npcs.Single(n => n.Name == "Marina").Id.Value;
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/players/{marina}/incarnate", new { playerId = "alan" })).StatusCode);
            await Sandbox(factory, client, 54203); // outro mundo: o primeiro vai ao disco com o corpo conduzido

            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/worlds/{first}/load", null)).StatusCode);

            Assert.Equal(0, await PlayersPresent(client));
            Assert.Null(factory.Services.GetRequiredService<WorldHost>().Current.FindNpc(new NpcId(marina))!.ControllerId);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    /// <summary>Cria e abre o mundo do sandbox (o casal Marina e marido) com a semente dada, rodando; devolve o id do mundo.</summary>
    private static async Task<Guid> Sandbox(WebApplicationFactory<global::Program> factory, HttpClient client, ulong seed)
    {
        var detail = (await client.GetFromJsonAsync<PeriodDetailResponse>("/periods/sandbox-casal", Web))!;
        var definition = JsonNode.Parse(detail.PeriodDefinition.GetRawText())!.AsObject();
        definition["Seed"] = seed;
        var created = await client.PostAsJsonAsync("/worlds/create", new CreateWorldRequest(definition.ToJsonString(), $"Fantasma {seed}", "sandbox-casal"), Web);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        factory.Services.GetRequiredService<SimulationHost>().Resume();
        return factory.Services.GetRequiredService<SavedWorldLibrary>().CurrentId;
    }

    private static async Task<(long Id, string Name, bool Away)?> OwnOf(HttpClient client, string player) =>
        (await client.GetFromJsonAsync<JsonNode>($"/world/info?playerId={player}"))!["own"] is { } own
            ? (own["npcId"]!.GetValue<long>(), own["name"]!.GetValue<string>(), own["away"]!.GetValue<bool>()) : null;

    private static async Task<int> PlayersPresent(HttpClient client) =>
        JsonNode.Parse(await client.GetStringAsync("/simulation/status"))!["playersPresent"]!.GetValue<int>();

    private static WebApplicationFactory<global::Program> DiskFactory(string root) =>
        new WebApplicationFactory<global::Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("ConnectionStrings:World", $"Data Source={Path.Combine(root, "legacy.db")};Pooling=False");
            b.UseSetting("WorldsDirectory", Path.Combine(root, "worlds"));
            b.UseSetting("TICK_LOOP_ENABLED", "false");
        });
}
