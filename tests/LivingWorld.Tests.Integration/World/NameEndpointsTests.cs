using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Naming;
using LivingWorld.Simulation.Cultures;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.World;

/// <summary>#61: o que nasceu no mundo e tem nome aparece em <c>GET /names</c> e na ficha da peça; ler não muda o mundo.</summary>
public sealed class NameEndpointsTests : IClassFixture<LivingWorldApiFactory>
{
    private readonly LivingWorldApiFactory _factory;

    public NameEndpointsTests(LivingWorldApiFactory factory) => _factory = factory;

    [Fact]
    public async Task A_named_invention_is_listed_with_its_culture_and_shows_the_same_name_on_its_card()
    {
        var client = _factory.CreateClient();
        var scenario = JsonNode.Parse(File.ReadAllText(Path.Combine(WorldCreateEndpointsTests.FindRepoRoot(), "scenarios", "test-living-village.json")))!.AsObject();
        scenario["Seed"] = 9611;
        scenario["EmergentNames"] = new JsonObject { ["Enabled"] = true };
        var created = await client.PostAsJsonAsync("/worlds/create", new { scenarioJson = scenario.ToJsonString(), name = "Nomes" });
        Assert.True(created.StatusCode == HttpStatusCode.OK, await created.Content.ReadAsStringAsync());
        Assert.Empty(JsonNode.Parse(await client.GetStringAsync("/names"))!.AsArray());

        var world = _factory.Services.GetRequiredService<WorldHost>().Current;
        var maker = world.Npcs.First(n => n.IsAlive);
        var parts = new[] { new DesignPart(PartShape.Box, 2000, 400, 200, 0, 1, 0, JointKind.Fixed, -1, 0, 0, 0) };
        var design = Design.Create(parts, maker.Id.Value, 0, 0, 0, DesignOrigin.Invented);
        world.Invention!.AddDesign(design);
        world.DenominationsToWrite().Add(new Denomination($"design:{design.Id}", maker.Culture.Id, 4242, 0, maker.Id.Value));

        var named = Assert.Single(JsonNode.Parse(await client.GetStringAsync("/names"))!.AsArray())!;
        Assert.Equal(($"design:{design.Id}", maker.Culture.Id, "composed", maker.Name),
            (named["entity"]!.GetValue<string>(), named["culture"]!.GetValue<int>(), named["source"]!.GetValue<string>(), named["byName"]!.GetValue<string>()));
        string text = named["text"]!.GetValue<string>();
        Assert.False(string.IsNullOrWhiteSpace(text));

        var card = JsonNode.Parse(await client.GetStringAsync($"/designs/{design.Id}"))!;
        Assert.Equal((text, 0), (card["name"]?.GetValue<string>(), card["variationOf"]!.GetValue<int>())); // 0 = é uma invenção própria
        Assert.Equal(text, JsonNode.Parse(await client.GetStringAsync("/names"))![0]!["text"]!.GetValue<string>());
    }

    /// <summary>Os nomes crescem no laço de tick: a ficha da peça espera a trava da biblioteca, como <c>/names</c>.</summary>
    [Theory]
    [InlineData("/names")]
    [InlineData("/designs/1")]
    [InlineData("/designs/by-fact/1")]
    public async Task Names_are_read_under_the_lock_of_the_tick_loop(string route)
    {
        var client = _factory.CreateClient();
        await client.GetAsync(route); // a primeira chamada paga a subida do servidor
        var library = _factory.Services.GetRequiredService<LivingWorld.Api.World.SavedWorldLibrary>();
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var tick = new Thread(() => { lock (library.Gate) { held.Set(); release.Wait(); } });
        tick.Start();
        held.Wait();
        var read = client.GetAsync(route);
        try { Assert.NotSame(read, await Task.WhenAny(read, Task.Delay(500))); }
        finally { release.Set(); tick.Join(); }
        await read;
    }

    /// <summary>#61: ideologia, cultura, remédio e organização também têm nome e uma frase que diz o que são; a ideologia aparece em <c>GET /cultures</c>.</summary>
    [Fact]
    public async Task What_people_believe_make_and_found_is_named_and_said_in_words()
    {
        var client = _factory.CreateClient();
        var scenario = JsonNode.Parse(File.ReadAllText(Path.Combine(WorldCreateEndpointsTests.FindRepoRoot(), "scenarios", "test-living-village.json")))!.AsObject();
        scenario["Seed"] = 9612;
        scenario["EmergentNames"] = new JsonObject();
        scenario["CultureValues"] = new JsonObject { ["Ideologies"] = new JsonObject() };
        var created = await client.PostAsJsonAsync("/worlds/create", new { scenarioJson = scenario.ToJsonString(), name = "Ideias" });
        Assert.True(created.StatusCode == HttpStatusCode.OK, await created.Content.ReadAsStringAsync());

        var world = _factory.Services.GetRequiredService<WorldHost>().Current;
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        new CultureSystem().Tick(world, ctx);
        Assert.Empty(JsonNode.Parse(await client.GetStringAsync("/cultures"))!["ideologies"]!.AsArray());
        var founder = world.Npcs.First(n => n is { IsAlive: true, CultureValues: not null });
        IdeologySystem.Preach(world, ctx, world.CultureRules!.Ideologies!, world.Cultures!, founder, new SortedDictionary<int, int> { [0] = 9_000, [1] = 500 }, null);
        var remedy = Preparation.Create(ChemistryRules.Fertility, [new Ingredient(1, 2)], founder.Id.Value, 0, 0);
        (world.Invention!.Chemistry ??= new ChemistryLedger()).Add(remedy);
        world.Cultures!.Ensure(77, _ => (int[])world.CultureModel!.Norm.Clone()).City = founder.City.Value;
        world.DenominationsToWrite().Add(new Denomination($"remedy:{remedy.Id}", founder.Culture.Id, 11, 0, founder.Id.Value));
        world.DenominationsToWrite().Add(new Denomination("culture:77", 77, 12, 0, null));

        var ideology = Assert.Single(JsonNode.Parse(await client.GetStringAsync("/cultures"))!["ideologies"]!.AsArray())!;
        Assert.Equal((founder.Id.Value, founder.Name, 1, 1), (ideology["founderId"]!.GetValue<long>(), ideology["founder"]!.GetValue<string>(),
            ideology["followers"]!.GetValue<int>(), ideology["ever"]!.GetValue<int>()));
        Assert.Equal(["individualismo", "coletivismo"], ideology["preaches"]!.AsArray().Select(p => p!["axis"]!.GetValue<string>()));

        var names = JsonNode.Parse(await client.GetStringAsync("/names"))!.AsArray().ToDictionary(n => n!["entity"]!.GetValue<string>(), n => n!["what"]?.GetValue<string>());
        Assert.EndsWith(": mais individualismo, menos coletivismo", names["ideology:1"]);
        Assert.Equal("um preparado para não engravidar", names[$"remedy:{remedy.Id}"]);
        Assert.StartsWith("o povo que nasceu em ", names["culture:77"]);
    }
}
