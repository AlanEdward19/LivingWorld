using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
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
        ApiContractTests.AssertMatchesContract("shape.player-goals.json", GoalsShape(goalsBody));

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

    /// <summary>#1462: o alcance da mente e a suspeita só existem numa pessoa possuída, e o que cada um traz depende do nível: vão como opcionais com a forma deles.</summary>
    private static JsonNode GoalsShape(JsonNode body)
    {
        Assert.NotNull(body["mindAccess"]); // o corpo do teste é possuído
        Assert.NotNull(body["suspicion"]);
        var shape = ApiContractTests.ShapeOf(body)!;
        var mind = shape["mindAccess"]!;
        ApiContractTests.Optional(mind, "next", "string");
        ApiContractTests.Optional(mind, "nextAt", "number");
        ApiContractTests.Optional(mind, "how", "string");
        var suspicion = shape["suspicion"]!;
        ApiContractTests.Optional(suspicion, "next", "string");
        ApiContractTests.Optional(suspicion, "usual", "string");
        if (suspicion["who"] is JsonArray who)
        {
            ApiContractTests.Optional(who[0]!, "say", "string");
            ApiContractTests.Optional(who[0]!, "why", "string");
        }
        else suspicion["who"] = JsonNode.Parse("""[{"id":"number","label":"string","level":"string","say?":"string","value":"number","why?":"string"}]""");
        ApiContractTests.Optional(shape, "strangers", JsonNode.Parse("""[{"id":"number","label":"string"}]""")!); // só com alguém sem nome à vista
        ApiContractTests.Optional(shape, "borrowed", shape["borrowed"]!.DeepClone()); // #1447: o personagem próprio sabe tudo, e o campo não vem
        ApiContractTests.Optional(shape, "mindAccess", mind.DeepClone());
        ApiContractTests.Optional(shape, "suspicion", suspicion.DeepClone());
        return shape;
    }

    /// <summary>#1444: o pedido de um vizinho chega na resposta de metas e se responde pelo <c>interact</c> de sempre; o que já não está de pé dá 409.</summary>
    [Fact]
    public async Task A_neighbours_request_arrives_with_the_goals_and_is_answered_through_interact()
    {
        var client = _factory.CreateClient();
        var world = _factory.Services.GetRequiredService<WorldHost>().Current;
        var adults = world.Npcs.Where(n => n.IsAlive && n.ControllerId is null && n.AgeYears(world.CurrentDate) >= 18).Take(2).ToList();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/players/{adults[0].Id.Value}/incarnate", new { playerId = "pedidos" })).StatusCode);
        world.FavorBook().Entries.Add(new LivingWorld.Simulation.Favors.Favor
        {
            Id = 900,
            Kind = "loss",
            From = adults[1].Id.Value,
            Subject = adults[1].Id.Value,
            Amount = 1,
            AtTick = world.CurrentDate.TotalHours,
            UntilTick = world.CurrentDate.TotalHours + 72,
            Oaths = [new() { Npc = adults[0].Id.Value, AtTick = world.CurrentDate.TotalHours }],
        });
        async Task<JsonNode> Card() => JsonNode.Parse(await client.GetStringAsync("/players/pedidos/goals"))!["favors"]!["cards"]!.AsArray().Single(c => c!["id"]!.GetValue<long>() == 900)!;
        var card = await Card();
        Assert.Equal("open", card["state"]!.GetValue<string>());
        ApiContractTests.AssertMatchesContract("shape.player-favor.json", ApiContractTests.ShapeOf(card));
        var yes = await client.PostAsJsonAsync("/players/pedidos/interact", new { kind = "favor", id = 900, verb = "accept" });
        Assert.Equal(HttpStatusCode.OK, yes.StatusCode);
        Assert.Equal("favor.900", (await Card())["goal"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/players/pedidos/interact", new { kind = "favor", id = 900, verb = "accept" })).StatusCode);
        await client.PostAsync("/players/pedidos/logout", null);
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
        var shape = ApiContractTests.ShapeOf(body)!;
        ApiContractTests.Optional(shape, "name", "string"); // o cliente aceita servidor sem ele
        ApiContractTests.Optional(shape["choices"]![0]!, "more", "boolean"); // só na que fica em "Mais"
        ApiContractTests.Optional(shape, "unreached", "string"); // #1462: quem possui ainda não alcança o nome
        foreach (string key in new[] { "effect", "interaction", "reason", "odd" })
            if (shape["choices"]![0]!.AsObject().ContainsKey(key) || key == "odd") ApiContractTests.Optional(shape["choices"]![0]!, key, "string"); // #1462: `odd`, só no que foge do jeito dela
        ApiContractTests.AssertMatchesContract("shape.player-dialogue.json", shape);

        string id = choices[^1]!["id"]!.GetValue<string>(); // a despedida só se diz; a primeira fala entre estranhos já muda o mundo (#1462: passam a se conhecer)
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
