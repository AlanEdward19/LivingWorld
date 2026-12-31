using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LivingWorld.Api.Packs;
using LivingWorld.Api.World;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Tests.Integration.World;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Packs;

/// <summary>#64: <c>GET /authoring/extraordinary/primitives</c> diz tudo o que um poder em dado pode usar.</summary>
public class PowerPrimitivesEndpointTests : IClassFixture<LivingWorldApiFactory>
{
    private const string Route = "/authoring/extraordinary/primitives";
    private readonly LivingWorldApiFactory _factory;

    public PowerPrimitivesEndpointTests(LivingWorldApiFactory factory) => _factory = factory;

    private WorldState Current => _factory.Services.GetRequiredService<WorldHost>().Current;

    private static List<string> MechanicsMissingFrom(IEnumerable<string> answered)
    {
        var known = answered.ToHashSet();
        return [.. typeof(IExtraordinaryMechanic).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IExtraordinaryMechanic).IsAssignableFrom(t) && !known.Contains(t.Name))
            .Select(t => t.Name)];
    }

    [Fact]
    public async Task Every_mechanic_of_the_engine_is_in_the_answer()
    {
        var answer = JsonNode.Parse(await _factory.CreateClient().GetStringAsync(Route))!;

        Assert.Empty(MechanicsMissingFrom(answer["primitives"]!.AsArray().Select(p => (string)p!["mechanic"]!)));

        // o próprio teste reprova quando uma só fica de fora
        foreach (var left in ExtraordinaryMechanicRegistry.Default.All)
        {
            var partial = new ExtraordinaryMechanicRegistry([.. ExtraordinaryMechanicRegistry.Default.All.Where(m => m.GetType() != left.GetType())]);
            Assert.Equal([left.GetType().Name], MechanicsMissingFrom(PowerPrimitivesEndpoints.Build(partial).Primitives.Select(p => p.Mechanic)));
        }
    }

    [Fact]
    public async Task Each_primitive_says_how_to_write_it_and_the_named_keys_it_takes()
    {
        var primitives = JsonNode.Parse(await _factory.CreateClient().GetStringAsync(Route))!["primitives"]!.AsArray();

        Assert.All(primitives, p =>
        {
            Assert.StartsWith((string)p!["prefix"]!, (string)p["format"]!);
            Assert.Contains((string)p["kind"]!, new[] { "effect", "cost" });
            Assert.NotEmpty((string)p["target"]!);
        });
        var health = primitives.Single(p => (string)p!["prefix"]! == "npc.health")!;
        Assert.Equal(("effect", true, "target"), ((string)health["kind"]!, (bool)health["signed"]!, (string)health["target"]!));
        Assert.Equal("cost", (string)primitives.Single(p => (string)p!["prefix"]! == "carrier.sleep")!["kind"]!);

        // nomes que o motor aceita, e só eles
        var trait = primitives.Single(p => (string)p!["prefix"]! == "mind.alter-trait:")!["keys"]!["traço"]!.AsArray().Select(k => (string)k!).ToList();
        Assert.Contains("agreeableness", trait);
        Assert.All(trait, t => Assert.True(ExtraordinaryPrimitiveCatalog.Validate(ExtraordinaryMechanicRegistry.Default, $"mind.alter-trait:{t}:5", ExtraordinaryMechanicKind.Effect).IsSuccess, t));
        Assert.Contains("Sleep", primitives.Single(p => (string)p!["prefix"]! == "control.possess")!["keys"]!["ActionType"]!.AsArray().Select(k => (string)k!));
    }

    [Fact]
    public async Task The_answer_is_the_catalog_of_the_engine_line_by_line()
    {
        var primitives = JsonNode.Parse(await _factory.CreateClient().GetStringAsync(Route))!["primitives"]!.AsArray();

        Assert.Equal(
            ExtraordinaryPrimitiveCatalog.Describe(ExtraordinaryMechanicRegistry.Default).Select(p =>
                (p.Mechanic, p.Head, p.Format, p.Kind == ExtraordinaryMechanicKind.Cost ? "cost" : "effect", p.SignedMagnitude, p.Target)),
            primitives.Select(p => ((string)p!["mechanic"]!, (string)p["prefix"]!, (string)p["format"]!, (string)p["kind"]!, (bool)p["signed"]!, (string)p["target"]!)));
    }

    [Fact]
    public async Task The_heritable_fields_are_the_ones_the_scenario_accepts()
    {
        var fields = JsonNode.Parse(await _factory.CreateClient().GetStringAsync(Route))!["genetics"]!.AsArray();

        var settable = typeof(PowerGenetics).GetProperties().Where(p => p.CanWrite).Select(p => p.Name).Order();
        Assert.Equal(settable, fields.Select(f => (string)f!["name"]!).Order());
        Assert.Equal(Enum.GetNames<PowerInheritanceMode>(), fields.Single(f => (string)f!["name"]! == "Mode")!["values"]!.AsArray().Select(v => (string)v!));

        // um poder herdável escrito só com esses nomes e os padrões deles é aceito
        var genetics = new JsonObject(fields.Where(f => f!["default"] is not null).Select(f => KeyValuePair.Create((string)f!["name"]!, f["default"]?.DeepClone())));
        var created = await Create(10641, "npc.health:5", "carrier.sleep:3", genetics);
        Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());
        Assert.NotNull(Current.Extraordinary.InheritanceRules);
    }

    [Fact]
    public async Task A_power_written_only_from_the_answer_is_accepted_granted_and_used()
    {
        var client = _factory.CreateClient();
        var primitives = JsonNode.Parse(await client.GetStringAsync(Route))!["primitives"]!.AsArray();
        // escolhe pela resposta: um efeito com sinal sobre o alvo e um custo do portador, os dois só com um número
        string Write(Func<JsonNode, bool> fits, string number)
        {
            string format = (string)primitives.First(p => ((string)p!["format"]!).Count(c => c == '<') == 1 && fits(p!))!["format"]!;
            return System.Text.RegularExpressions.Regex.Replace(format, "<[^>]+>", number);
        }
        string effect = Write(p => (string)p["kind"]! == "effect" && (bool)p["signed"]! && (string)p["target"]! == "target" && ((string)p["prefix"]!).EndsWith("thirst"), "-15");
        string cost = Write(p => (string)p["kind"]! == "cost" && (string)p["target"]! == "carrier", "2");

        var created = await Create(10642, effect, cost);
        Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());
        long id = Current.Npcs.First(n => n.IsAlive).Id.Value;
        Current.FindNpc(new NpcId(id))!.SetThirst(60, Current.CurrentDate.TotalHours);

        var granted = await client.PostAsJsonAsync($"/authoring/npcs/{id}/extraordinary/grant", new { powerId = "do-catalogo" });
        Assert.True(granted.IsSuccessStatusCode, await granted.Content.ReadAsStringAsync());
        var used = await client.PostAsJsonAsync($"/authoring/npcs/{id}/extraordinary/invoke", new { powerId = "do-catalogo" });
        Assert.True(used.IsSuccessStatusCode, await used.Content.ReadAsStringAsync());

        Assert.Equal(45, Current.FindNpc(new NpcId(id))!.ThirstAt(Current.CurrentDate.TotalHours));
    }

    [Theory]
    [InlineData("npc.mana:5", "carrier.sleep:2", "npc.mana:5")]
    [InlineData("npc.health:5", "carrier.mana:2", "carrier.mana:2")]
    public async Task A_token_that_is_not_in_the_answer_is_refused(string effect, string cost, string culprit)
    {
        var refused = await Create(10643, effect, cost);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains(culprit, await refused.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Reading_the_catalog_does_not_touch_the_world()
    {
        string before = WorldSnapshot.CanonicalHash(Current);

        await _factory.CreateClient().GetStringAsync(Route);

        Assert.Equal(before, WorldSnapshot.CanonicalHash(Current));
    }

    private Task<HttpResponseMessage> Create(ulong seed, string effect, string cost, JsonObject? genetics = null)
    {
        var scenario = WorldCreateEndpointsTests.FullValidScenario(seed);
        var power = new JsonObject
        {
            ["Id"] = "do-catalogo",
            ["Source"] = "dom",
            ["Effects"] = new JsonArray(effect),
            ["Mode"] = "Active",
            ["Costs"] = new JsonArray(cost),
            ["Reliability"] = "Guaranteed",
        };
        if (genetics is not null) power["Genetics"] = genetics;
        scenario["Extraordinary"] = new JsonObject { ["Enabled"] = true, ["Descriptors"] = new JsonArray(power) };
        return _factory.CreateClient().PostAsJsonAsync("/worlds/create", new CreateWorldRequest(scenario.ToJsonString(), "Catálogo"));
    }
}
