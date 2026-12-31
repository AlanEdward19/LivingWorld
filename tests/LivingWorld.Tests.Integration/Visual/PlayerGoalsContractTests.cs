using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Visual;

/// <summary>#235: <c>GET /players/{id}/goals</c> e <c>/diary</c> seguem as formas congeladas e só existem para quem controla um corpo.
/// Factory própria: encarnar mexe no NPC controlado do mundo.</summary>
public class PlayerGoalsContractTests : IClassFixture<LivingWorldApiFactory>
{
    private readonly LivingWorldApiFactory _factory;

    public PlayerGoalsContractTests(LivingWorldApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Goals_and_diary_shapes_match_the_committed_contracts_and_need_a_body()
    {
        var client = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/players/sem-corpo/goals")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/players/sem-corpo/diary")).StatusCode);

        var world = _factory.Services.GetRequiredService<WorldHost>().Current;
        var npc = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 18);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/players/{npc.Id.Value}/incarnate", new { playerId = "metas" })).StatusCode);
        npc.SetHunger(0, world.CurrentDate.TotalHours); // uma meta garantida
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/players/metas/action", new { action = "Work" })).StatusCode); // uma linha do diário

        var goals = await client.GetAsync("/players/metas/goals");
        Assert.Equal(HttpStatusCode.OK, goals.StatusCode);
        var goalsBody = JsonNode.Parse(await goals.Content.ReadAsStringAsync())!;
        Assert.Equal("need.hunger", goalsBody["goals"]![0]!["kind"]!.GetValue<string>());
        ApiContractTests.AssertMatchesContract("shape.player-goals.json", ApiContractTests.ShapeOf(goalsBody));

        var diary = await client.GetAsync("/players/metas/diary");
        Assert.Equal(HttpStatusCode.OK, diary.StatusCode);
        var diaryBody = JsonNode.Parse(await diary.Content.ReadAsStringAsync())!;
        Assert.Contains(diaryBody["entries"]!.AsArray(), e => e!["source"]!.GetValue<string>() == "own");
        ApiContractTests.AssertMatchesContract("shape.player-diary.json", ApiContractTests.ShapeOf(diaryBody));
        Assert.Null(diaryBody["news"]); // #1465: só sob pedido

        // #1465: as notícias do personagem seguem a mesma forma do acontecimento do canal
        var seen = world.Npcs.First(n => n.IsAlive && n.Id != npc.Id);
        var fact = new LivingWorld.Domain.History.Fact(world.NextFactIdAndAdvance(), world.CurrentDate.TotalHours, LivingWorld.Domain.History.WorldEventKind.OldAge, [seen.Id], null, 0.8, $"{seen.Id.Value}");
        world.AddFact(fact);
        npc.SetPsyche((npc.Psyche ?? LivingWorld.Domain.Cognition.PsycheState.Empty) with
        {
            Heard = [new(fact.Id.Value, fact.Kind, LivingWorld.Domain.Cognition.KnowledgeKind.None, seen.Id.Value, -1, fact.Tick, 80, 0, -1, fact.Tick)],
        });
        var withNews = JsonNode.Parse(await (await client.GetAsync("/players/metas/diary?news=true")).Content.ReadAsStringAsync())!;
        var line = Assert.Single(withNews["news"]!.AsArray())!;
        Assert.Equal(fact.Id.Value, line["eventId"]!.GetValue<long>());
        Assert.Equal(fact.Tick * 3_600_000L, line["atMs"]!.GetValue<long>());
        Assert.Equal("Você viu", line["told"]!["source"]!.GetValue<string>());
        Assert.EndsWith("velhice", line["told"]!["text"]!.GetValue<string>().Split(" em ")[0]);
        Assert.NotNull(withNews["entries"]); // o resto da resposta segue igual

        await client.PostAsync("/players/metas/logout", null);
    }

    /// <summary>#1435: <c>GET /players/{id}/campaign</c>: a vida em capítulos vem do dado do mundo; quem não tem uma recebe a lista vazia.</summary>
    [Fact]
    public async Task The_campaign_comes_from_the_data_of_the_world_and_counts_what_the_player_did()
    {
        var client = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/players/sem-corpo/campaign")).StatusCode);
        var world = _factory.Services.GetRequiredService<WorldHost>().Current;
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/players/0/incarnate", new { playerId = "vida" })).StatusCode);
        async Task<JsonNode> Read() => JsonNode.Parse(await client.GetStringAsync("/players/vida/campaign"))!;
        Assert.Empty((await Read())["chapters"]!.AsArray());

        var had = world.PlayerRules;
        void Tell(int works) => world.UsePlayers((had ?? PlayerRules.Default) with
        {
            Campaign = new() { Chapters = [new("um", "Um", "Começo", [new("trabalha", "Trabalhe", "did:work", works)]), new("dois", "Dois", "Depois", [new("vive", "Viva", "age", 9999)])] },
        });
        try
        {
            Tell(99);
            var before = await Read();
            Assert.Equal(0, before["at"]!.GetValue<int>());
            Tell(1 + (int)before["chapters"]![0]!["goals"]![0]!["count"]!.GetValue<double>()); // outro teste já pode ter trabalhado neste corpo
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/players/vida/action", new { action = "Work" })).StatusCode);
            var body = await Read();
            Assert.Equal(1, body["at"]!.GetValue<int>());
            Assert.Equal(["done", "now"], body["chapters"]!.AsArray().Select(c => c!["state"]!.GetValue<string>()));
            Assert.Equal(9999, body["chapters"]![1]!["goals"]![0]!["times"]!.GetValue<double>());
        }
        finally
        {
            world.UsePlayers(had);
            await client.PostAsync("/players/vida/logout", null);
        }
    }

    /// <summary>#455: <c>GET /players/{id}/dialogue/{npcId}</c> segue a forma congelada, só existe para quem controla um corpo, e escolher a fala é o <c>interact</c> de sempre
    /// (kind <c>dialogue</c>): a que só conversa responde <c>said</c> sem mudar o mundo; fora da oferta, 409.</summary>
    [Fact]
    public async Task Dialogue_shape_matches_the_committed_contract_and_choosing_goes_through_interact()
    {
        var client = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/players/sem-corpo/dialogue/1")).StatusCode);
        var world = _factory.Services.GetRequiredService<WorldHost>().Current;
        var adults = world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 18).Take(2).ToList();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/players/{adults[0].Id.Value}/incarnate", new { playerId = "falas" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/players/falas/dialogue/999999")).StatusCode);

        var reply = await client.GetAsync($"/players/falas/dialogue/{adults[1].Id.Value}");
        Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
        var body = JsonNode.Parse(await reply.Content.ReadAsStringAsync())!;
        var choices = body["choices"]!.AsArray();
        Assert.NotEmpty(choices);
        Assert.True(choices[^1]!["end"]!.GetValue<bool>()); // a despedida por último
        ApiContractTests.AssertMatchesContract("shape.player-dialogue.json", ApiContractTests.ShapeOf(body));

        string id = choices[0]!["id"]!.GetValue<string>();
        var said = await client.PostAsJsonAsync("/players/falas/interact", new { kind = "dialogue", id = adults[1].Id.Value, verb = id });
        Assert.Equal(HttpStatusCode.OK, said.StatusCode);
        Assert.Equal("said", JsonNode.Parse(await said.Content.ReadAsStringAsync())!["outcome"]!.GetValue<string>());
        var outside = await client.PostAsJsonAsync("/players/falas/interact", new { kind = "dialogue", id = adults[1].Id.Value, verb = "nao-existe" });
        Assert.Equal(HttpStatusCode.Conflict, outside.StatusCode);

        await client.PostAsync("/players/falas/logout", null);
    }

    /// <summary>#238: o ponto de partida só vem com <c>?start=true</c> (a linha de metas, lida a cada poucos segundos, não paga a busca da
    /// mata), e a pose do passo traz o chão (<c>ground</c>) de forma aditiva.</summary>
    [Fact]
    public async Task The_start_block_is_opt_in_and_the_walk_pose_carries_the_ground()
    {
        var client = _factory.CreateClient();
        var world = _factory.Services.GetRequiredService<WorldHost>().Current;
        var npc = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 18 && n.Household is not null);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/players/{npc.Id.Value}/incarnate", new { playerId = "partida" })).StatusCode);
        npc.SetHunger(0, world.CurrentDate.TotalHours);

        var plain = JsonNode.Parse(await (await client.GetAsync("/players/partida/goals")).Content.ReadAsStringAsync())!;
        Assert.Null(plain["start"]);
        var withStart = JsonNode.Parse(await (await client.GetAsync("/players/partida/goals?start=true")).Content.ReadAsStringAsync())!;
        var start = withStart["start"]!;
        Assert.Equal("hunger", start["pressing"]!.GetValue<string>());
        Assert.False(start["child"]!.GetValue<bool>());
        Assert.NotNull(start["home"]);
        Assert.NotNull(start["home"]!["members"]);
        Assert.NotNull(withStart["goals"]); // o resto da resposta segue igual

        var walk = await client.PostAsJsonAsync("/players/partida/walk", new { dx = 0, dy = 0 });
        Assert.Equal(HttpStatusCode.OK, walk.StatusCode);
        var pose = JsonNode.Parse(await walk.Content.ReadAsStringAsync())!;
        var ground = pose["ground"];
        Assert.NotNull(ground);
        Assert.True(ground!["terrainPct"]!.GetValue<int>() >= 0);
        Assert.Contains(ground["cause"]!.GetValue<string>(), new[] { "none", "load", "tired", "weather", "body", "ground" });

        await client.PostAsync("/players/partida/logout", null);
    }
}
