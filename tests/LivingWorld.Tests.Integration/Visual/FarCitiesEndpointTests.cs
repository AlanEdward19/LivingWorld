using System.Net.Http.Json;
using System.Text.Json;
using LivingWorld.Api.Visual.Far;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Domain.Shared;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Visual;

/// <summary>#1600: o retrato simples das cidades, para desenhá-las de longe: inteiro para quem chega, só a versão para quem já o tem, novo quando um prédio muda, e sem mexer no mundo.</summary>
public class FarCitiesEndpointTests : IClassFixture<LivingWorldApiFactory>
{
    private const string Path = "/world/far-cities";
    private readonly LivingWorldApiFactory _factory;

    public FarCitiesEndpointTests(LivingWorldApiFactory factory) => _factory = factory;

    private WorldState World => _factory.Services.GetRequiredService<WorldHost>().Current;

    private async Task<JsonElement> Read(string query = "") => await _factory.CreateClient().GetFromJsonAsync<JsonElement>(Path + query);

    private static string Versions(JsonElement view) =>
        string.Join(',', view.GetProperty("cities").EnumerateArray().Select(c => $"{c.GetProperty("id").GetString()}:{c.GetProperty("version").GetString()}"));

    [Fact]
    public async Task Every_standing_building_comes_with_its_place_height_and_plan()
    {
        _factory.ResetCanonicalWorld();
        var view = await Read();

        var drawn = view.GetProperty("cities").EnumerateArray().SelectMany(c => c.GetProperty("buildings").EnumerateArray()).ToDictionary(b => b.GetProperty("id").GetInt64());
        var standing = World.ActiveCities().SelectMany(c => World.BuildingsIn(c.Id)).ToList();
        Assert.NotEmpty(standing);
        Assert.Equal(standing.Select(b => b.Id.Value).Order(), drawn.Keys.Order());
        Assert.All(drawn.Values, b => Assert.True(b.GetProperty("floors").GetInt32() > 0 && b.GetProperty("plan").GetArrayLength() > 0));
    }

    [Fact]
    public async Task Who_already_has_a_city_gets_only_its_version()
    {
        _factory.ResetCanonicalWorld();
        var whole = await Read();

        var again = await Read($"?known={Versions(whole)}");

        Assert.Equal(Versions(whole), Versions(again));
        Assert.All(again.GetProperty("cities").EnumerateArray(), c => Assert.False(c.TryGetProperty("buildings", out _)));
    }

    [Theory]
    [InlineData("queda")]
    [InlineData("fogo")]
    public async Task A_hurt_building_sends_its_city_again(string harm)
    {
        _factory.ResetCanonicalWorld();
        var before = await Read();
        var hurt = World.ActiveCities().SelectMany(c => World.BuildingsIn(c.Id)).First();
        if (harm == "queda") hurt.TakeDamage(600);
        else Burn(hurt);

        var after = await Read($"?known={Versions(before)}");

        var city = after.GetProperty("cities").EnumerateArray().Single(c => c.TryGetProperty("buildings", out _));
        var row = city.GetProperty("buildings").EnumerateArray().Single(b => b.GetProperty("id").GetInt64() == hurt.Id.Value);
        Assert.Equal(625, row.GetProperty(harm == "queda" ? "damagePm" : "burntPm").GetInt32()); // 600 no degrau de 125
    }

    private void Burn(Building building)
    {
        var ledger = new FireLedger();
        ledger.Damage.Add(new FireDamage { Building = building.Id.Value, Pm = 600 });
        World.UseFire(World.FireRules, ledger);
    }

    [Fact]
    public async Task Looking_from_afar_does_not_touch_the_world()
    {
        _factory.ResetCanonicalWorld();
        string before = WorldSnapshot.CanonicalHash(World);

        await Read();
        await Read("?playerNpcId=-1");

        Assert.Equal(before, WorldSnapshot.CanonicalHash(World));
    }

    [Fact]
    public void A_plan_with_a_notch_is_cut_into_boxes_that_cover_it_once()
    {
        var cells = Enumerable.Range(0, 30).Select(i => new CellCoord(i % 6, i / 6)).Where(c => c.X >= 2 || c.Y >= 2).ToList();

        var boxes = FarCities.Rectangles(cells.Select(c => new FootprintCell(c, default)).ToList());

        var covered = boxes.SelectMany(b => Enumerable.Range(0, b[2] * b[3]).Select(i => new CellCoord(b[0] + i % b[2], b[1] + i / b[2]))).ToList();
        Assert.Equal(cells.OrderBy(c => c.Y).ThenBy(c => c.X), covered.OrderBy(c => c.Y).ThenBy(c => c.X));
        Assert.True(boxes.Count <= 2, $"{boxes.Count} caixas");
    }

    [Fact]
    public void What_cannot_be_read_as_a_known_version_is_ignored()
    {
        var id = Guid.Parse("11111111-1111-1111-1111-111111111111");

        var known = FarCities.Known($"{id}:abc,lixo,:,nada:1");

        Assert.Equal([new KeyValuePair<Guid, string>(id, "abc")], known);
    }
}
