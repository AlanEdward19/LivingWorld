using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using LivingWorld.Api.Periods;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Api.World;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Visual;

/// <summary>#1371: o bairro escondido não chega a quem não pode saber dele: nem no retrato da cidade, nem nas atualizações, nem na ficha, nem no interior. Quem é do povo e quem
/// assiste sem corpo veem tudo. Factory própria: começa outro mundo.</summary>
public class HiddenPlacesEndpointTests : IClassFixture<LivingWorldApiFactory>
{
    private const string Shop = "Vassouras e Vapores";
    private readonly LivingWorldApiFactory _factory;

    public HiddenPlacesEndpointTests(LivingWorldApiFactory factory) => _factory = factory;

    private async Task<(HttpClient Client, WorldState World, Npc Outsider, Npc Folk, Guid City)> Begin()
    {
        var client = _factory.CreateAdminClient();
        if (_factory.Services.GetRequiredService<WorldHost>().Current.PowerStudy is null) // os testes desta classe dividem o mundo
        {
            var started = await client.PostAsJsonAsync("/worlds/create", new CreateWorldRequest(DefaultPeriodSeeder.DataPayloadFor("ladeira-das-andorinhas")!, "Ladeira", "ladeira-das-andorinhas"));
            Assert.True(started.IsSuccessStatusCode, await started.Content.ReadAsStringAsync());
            await client.PostAsync("/simulation/pause", null);
            await Step(client); // o povo abre o mundo na primeira hora
        }
        var world = _factory.Services.GetRequiredService<WorldHost>().Current;
        bool Gift(Npc n) => world.CarrierOf(n.Id)?.PowerIds.Contains("dom-de-dentro") == true;
        var folk = world.Npcs.First(Gift);
        var outsider = world.Npcs.First(n => !Gift(n) && ScopeVeil.PlacesFor(world, n.Id.Value).Count > 0);
        return (client, world, outsider, folk, world.ActiveCities().First().Id.Value);
    }

    private static async Task Step(HttpClient client)
    {
        var response = await client.PostAsync("/simulation/step", null);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    private static bool Inside(JsonElement cell, WorldState world, long viewer) =>
        ScopeVeil.Covers(ScopeVeil.PlacesFor(world, viewer), new CellCoord(cell.GetProperty("x").GetInt32(), cell.GetProperty("y").GetInt32()));

    [Fact]
    public async Task The_hidden_street_reaches_its_folk_and_the_spectator_but_no_one_else()
    {
        var (client, world, outsider, folk, city) = await Begin();
        string path = $"/visual/subscribe?scope=City&refId={city}&mode=Spectator";
        string all = await client.GetStringAsync(path), known = await client.GetStringAsync($"{path}&playerNpcId={folk.Id.Value}"), covered = await client.GetStringAsync($"{path}&playerNpcId={outsider.Id.Value}");

        Assert.Contains(Shop, all);
        Assert.Contains(Shop, known);
        Assert.DoesNotContain(Shop, covered);
        var state = JsonDocument.Parse(covered).RootElement.GetProperty("payload").GetProperty("livingState");
        foreach (string list in new[] { "npcs", "buildings" })
        {
            Assert.NotEmpty(state.GetProperty(list).EnumerateArray());
            Assert.DoesNotContain(state.GetProperty(list).EnumerateArray(), e => Inside(e.GetProperty("location"), world, outsider.Id.Value));
        }
        Assert.Contains(JsonDocument.Parse(all).RootElement.GetProperty("payload").GetProperty("livingState").GetProperty("buildings").EnumerateArray(), e => Inside(e.GetProperty("location"), world, outsider.Id.Value));
        Assert.True((await client.GetFromJsonAsync<JsonElement>("/world/info")).GetProperty("veil").GetBoolean());
    }

    [Fact]
    public async Task The_replay_and_the_inside_of_a_hidden_building_are_refused()
    {
        var (client, world, outsider, folk, city) = await Begin();
        string replay = $"/visual/replay?scope=City&refId={city}&mode=Spectator&sinceMs=0&sinceSequence=0";
        Assert.Equal(HttpStatusCode.Conflict, (await client.GetAsync($"{replay}&playerNpcId={outsider.Id.Value}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"{replay}&playerNpcId={folk.Id.Value}")).StatusCode);

        var places = ScopeVeil.PlacesFor(world, outsider.Id.Value);
        var shut = world.Buildings.First(b => b.Position is { } at && ScopeVeil.Covers(places, at));
        string inside = $"/visual/subscribe?scope=Interior&refId={shut.Id.Value}&mode=Spectator";
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(inside)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{inside}&playerNpcId={outsider.Id.Value}")).StatusCode);
    }

    [Fact]
    public async Task Every_update_stays_covered_and_in_order()
    {
        var (client, world, outsider, _, city) = await Begin();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var uri = new UriBuilder(new Uri(_factory.Server.BaseAddress, $"/visual/ws?scope=City&refId={city}&mode=Spectator&playerNpcId={outsider.Id.Value}")) { Scheme = "ws" }.Uri;
        using var socket = await _factory.Server.CreateWebSocketClient().ConnectAsync(uri, stop.Token);
        long sequence = Cursor((await Read()).GetProperty("cursor"));

        for (int hour = 0; hour < 6; hour++)
        {
            await Step(client);
            var delta = await Read();
            Assert.Equal(sequence, Cursor(delta.GetProperty("fromCursor")));
            sequence = Cursor(delta.GetProperty("toCursor"));
            Assert.DoesNotContain(Shop, delta.GetRawText());
            foreach (var seen in Placed(delta.GetProperty("payload"))) Assert.False(Inside(seen, world, outsider.Id.Value), delta.GetRawText());
        }

        static long Cursor(JsonElement cursor) => cursor.GetProperty("sequence").GetInt64();

        async Task<JsonElement> Read()
        {
            using var whole = new MemoryStream();
            var buffer = new byte[65536];
            WebSocketReceiveResult part;
            do
            {
                part = await socket.ReceiveAsync(buffer, stop.Token);
                whole.Write(buffer, 0, part.Count);
            } while (!part.EndOfMessage);
            return JsonDocument.Parse(Encoding.UTF8.GetString(whole.ToArray())).RootElement;
        }

        // o lugar de cada coisa que a atualização traz ("location" com x e y), em qualquer lista
        static IEnumerable<JsonElement> Placed(JsonElement at) => at.ValueKind switch
        {
            JsonValueKind.Object => at.EnumerateObject().SelectMany(p => p.Name == "location" && p.Value.ValueKind == JsonValueKind.Object && p.Value.TryGetProperty("x", out _) ? [p.Value] : Placed(p.Value)),
            JsonValueKind.Array => at.EnumerateArray().SelectMany(Placed),
            _ => [],
        };
    }
}
