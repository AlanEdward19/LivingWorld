using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using LivingWorld.Api.Players;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Invention;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Visual;

/// <summary>#179: a ficha de um objeto (<c>GET /entities/object/{id}</c>) diz a qualquer um a ideia geral (quanto leva, o quanto está gasto) e só dá
/// peso, carga máxima e vida que resta a quem o usa ou possui. Sem o bloco do transporte, a resposta é a de antes.</summary>
public sealed class ObjectReadingTests : IClassFixture<LivingWorldApiFactory>
{
    private const string Player = "quem-olha";
    private readonly LivingWorldApiFactory _factory;

    public ObjectReadingTests(LivingWorldApiFactory factory) => _factory = factory;

    private WorldState World => _factory.Services.GetRequiredService<WorldHost>().Current;

    /// <summary>Um pote da casa da primeira pessoa, com a vida que se pede (‰); devolve a pessoa, alguém de outra casa e a peça.</summary>
    private (Npc Owner, Npc Stranger, long Item) Scene(bool haul = true, int lifePm = 1000)
    {
        _factory.ResetCanonicalWorld();
        var world = World;
        world.UseInvention(world.InventionRules! with { Haul = haul ? new HaulRules() : null }, world.Invention);
        var adults = world.Npcs.Where(n => n.IsAlive && n.Household is not null && n.AgeYears(world.CurrentDate) >= 20).OrderBy(n => n.Id.Value).ToList();
        var owner = adults[0];
        var ledger = world.Invention!;
        var m = world.InventionRules!.Materials.First(x => x.Formable && !x.CoatingOnly);
        var design = Design.Create([CarryInvention.NeedSized(m, 8000)!.Value], owner.Id.Value, 1, 0, 0, DesignOrigin.Invented);
        ledger.AddDesign(design);
        ledger.MarkCarryDesign(design.Id);
        long now = world.CurrentDate.TotalHours, life = (long)m.LifetimeMonths * world.Calendar.HoursPerMonth;
        long id = ledger.NextItemId++;
        ledger.Items.Add(new CraftedItem(id, design.Id, owner.Household!.Value.Value, owner.City, now, now + life * lifePm / 1000, 1000));
        ledger.Touch();
        return (owner, adults.First(n => n.Household != owner.Household), id);
    }

    private async Task<JsonNode?> Reading(long item, string query = "")
    {
        var body = await _factory.CreateClient().GetStringAsync($"/entities/object/{item}{query}");
        return JsonNode.Parse(body)!["state"]!["reading"];
    }

    [Fact]
    public async Task Object_of_the_viewers_house_shows_weight_capacity_and_life_left()
    {
        var (owner, _, item) = Scene(lifePm: 500);
        owner.Incarnate(Player);
        string before = WorldSnapshot.CanonicalHash(World);

        var reading = await Reading(item, $"?playerId={Player}");

        Assert.True(reading?["massG"]?.GetValue<long>() > 0 && reading["capacityG"]?.GetValue<long>() > 0
            && reading["lifeLeftPm"]?.GetValue<int>() is >= 498 and <= 500 && reading["hoursLeft"]?.GetValue<long>() > 0
            && reading["wear"]!.GetValue<string>() == "worn" && WorldSnapshot.CanonicalHash(World) == before, reading?.ToJsonString());
    }

    [Theory]
    [InlineData(true)] // o jogador, no corpo de alguém de outra casa
    [InlineData(false)] // quem só observa o mundo
    public async Task Object_of_someone_else_shows_only_the_general_idea(bool asStranger)
    {
        var (_, stranger, item) = Scene();
        if (asStranger) stranger.Incarnate(Player);

        var reading = (await Reading(item, asStranger ? $"?playerId={Player}" : ""))!.AsObject();

        Assert.True(reading.Count == 2 && reading["load"]!.GetValue<string>() is "less" or "same" or "more" && reading["wear"]!.GetValue<string>() == "good",
            reading.ToJsonString());
    }

    [Fact]
    public async Task Object_in_the_viewers_hands_shows_the_numbers_even_from_another_house()
    {
        var (_, stranger, item) = Scene();
        stranger.Incarnate(Player);
        World.Invention!.Hold(stranger.Id.Value, item);

        Assert.NotNull((await Reading(item, $"?playerId={Player}"))!["massG"]);
    }

    [Theory]
    [InlineData(1000, "good")]
    [InlineData(600, "worn")]
    [InlineData(200, "failing")]
    public async Task Wear_follows_the_life_left(int lifePm, string wear)
    {
        var (_, _, item) = Scene(lifePm: lifePm);

        Assert.Equal(wear, (await Reading(item))!["wear"]!.GetValue<string>());
    }

    [Fact]
    public async Task Without_the_haul_block_the_answer_has_no_reading()
    {
        var (owner, _, item) = Scene(haul: false);
        owner.Incarnate(Player);

        Assert.Null(await Reading(item, $"?playerId={Player}"));
    }

    [Fact]
    public async Task Asking_as_a_player_with_the_token_of_another_is_refused()
    {
        var (_, _, item) = Scene();
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            _factory.Services.GetRequiredService<PlayerSessionTokens>().Create("outra-pessoa").Token);

        var response = await client.GetAsync($"/entities/object/{item}?playerId={Player}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
