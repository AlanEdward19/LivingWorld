using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using LivingWorld.Api.Periods;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Api.World;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Queries;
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

    [Fact]
    public async Task The_look_of_hidden_places_and_the_train_only_go_to_who_can_find_them()
    {
        var (client, world, outsider, folk, _) = await Begin();
        const string path = "/extraordinary/presentation";
        foreach (string blind in new[] { path, $"{path}?playerNpcId={outsider.Id.Value}" })
        {
            var seen = await client.GetFromJsonAsync<JsonElement>(blind);
            Assert.False(seen.TryGetProperty("rails", out _), blind);
            var types = seen.TryGetProperty("places", out var places) ? places.EnumerateArray().Select(p => p.GetProperty("type").GetInt32()).ToList() : [];
            Assert.All(types, t => Assert.Contains(world.Workplaces, w => w.LocationType.Id == t && !world.Extraordinary.Study!.Hidden.Any(h => h.Has(w.Location))));
        }

        foreach (string open in new[] { $"{path}?playerNpcId=-1", $"{path}?playerNpcId={folk.Id.Value}" })
        {
            var seen = await client.GetFromJsonAsync<JsonElement>(open);
            Assert.True(seen.GetProperty("rails").GetArrayLength() > 0, open);
            Assert.Equal(world.Presentation!.Places!.Count, seen.GetProperty("places").GetArrayLength());
        }
    }

    [Fact]
    public async Task The_moving_pictures_come_with_their_people_and_only_to_who_can_find_them()
    {
        var (client, world, outsider, folk, _) = await Begin();
        const string path = "/extraordinary/pictures";
        foreach (string blind in new[] { path, $"{path}?playerNpcId={outsider.Id.Value}" })
            Assert.Equal(System.Net.HttpStatusCode.NoContent, (await client.GetAsync(blind)).StatusCode);
        foreach (string open in new[] { $"{path}?playerNpcId=-1", $"{path}?playerNpcId={folk.Id.Value}" })
        {
            var seen = await client.GetFromJsonAsync<JsonElement>(open);
            var shown = seen.GetProperty("shown");
            var drawn = seen.GetProperty("people").EnumerateArray().ToDictionary(p => p.GetProperty("id").GetInt64());
            Assert.False(string.IsNullOrEmpty(shown.GetProperty("paper").GetString()));
            Assert.NotEmpty(shown.GetProperty("walls").EnumerateArray());
            Assert.NotEmpty(shown.GetProperty("keys").EnumerateArray());
            var portraits = shown.GetProperty("portraits").EnumerateArray().Select(p => p.GetInt64()).ToList();
            Assert.NotEmpty(portraits);
            Assert.All(portraits, id => Assert.Equal(world.FindNpc(new NpcId(id))!.Name, drawn[id].GetProperty("observable").GetProperty("name").GetString()));
        }
    }

    /// <summary>#1600: a cidade vista de longe também não mostra o bairro a quem não o acha.</summary>
    [Fact]
    public async Task The_city_seen_from_afar_keeps_the_hidden_street_from_who_cannot_find_it()
    {
        var (client, world, outsider, folk, _) = await Begin();
        const string path = "/world/far-cities";
        async Task<int> Veiled(string url)
        {
            var seen = await client.GetFromJsonAsync<JsonElement>(url);
            return seen.GetProperty("cities").EnumerateArray().SelectMany(c => c.GetProperty("buildings").EnumerateArray()).Count(b => Inside(b, world, outsider.Id.Value));
        }

        foreach (string blind in new[] { path, $"{path}?playerNpcId={outsider.Id.Value}" }) Assert.Equal(0, await Veiled(blind));
        foreach (string open in new[] { $"{path}?playerNpcId=-1", $"{path}?playerNpcId={folk.Id.Value}" }) Assert.True(await Veiled(open) > 0, open);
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

    /// <summary>O mundo nasce pausado e pode ser aberto assim: a rua já está coberta antes da primeira hora, e quem tem o dom já a acha, com a escola inteira em cena.</summary>
    [Fact]
    public async Task The_street_is_covered_before_the_first_hour_of_the_world()
    {
        var client = _factory.CreateAdminClient();
        var fresh = System.Text.Json.Nodes.JsonNode.Parse(DefaultPeriodSeeder.DataPayloadFor("ladeira-das-andorinhas")!)!;
        fresh["Seed"] = 1494; // outro mundo: o dos outros testes da classe já pode estar salvo
        var started = await client.PostAsJsonAsync("/worlds/create?startRunning=false", new CreateWorldRequest(fresh.ToJsonString(), "Ladeira nova", "ladeira-das-andorinhas"));
        Assert.True(started.IsSuccessStatusCode, await started.Content.ReadAsStringAsync());
        var world = _factory.Services.GetRequiredService<WorldHost>().Current;
        var folk = world.Npcs.Single(n => n.GivenName == "Pedro");
        var outsider = world.Npcs.First(n => ScopeVeil.PlacesFor(world, n.Id.Value).Count > 0);
        string path = $"/visual/subscribe?scope=City&refId={world.ActiveCities().First().Id.Value}&mode=Spectator&playerNpcId=";
        var hidden = world.Workplaces.Where(w => ScopeVeil.Covers(ScopeVeil.PlacesFor(world, outsider.Id.Value), w.Location)).Select(w => w.Building!.Value.Value).ToHashSet();
        Assert.True(hidden.Count >= 10, $"{hidden.Count} lugares escondidos");

        Assert.Subset(await Buildings(folk.Id.Value), hidden);
        Assert.Empty(hidden.Intersect(await Buildings(outsider.Id.Value)));
        await client.PostAsync("/simulation/pause", null);
        await Step(client); // os outros testes da classe partem da primeira hora

        async Task<HashSet<long>> Buildings(long viewer) =>
            [.. JsonDocument.Parse(await client.GetStringAsync(path + viewer)).RootElement.GetProperty("payload").GetProperty("livingState").GetProperty("buildings").EnumerateArray().Select(b => b.GetProperty("id").GetProperty("value").GetInt64())];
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
    public async Task Hearsay_about_the_hidden_folk_does_not_reach_an_outsider_but_open_magic_does()
    {
        var (_, world, outsider, folk, _) = await Begin();
        Assert.True(ScopeVeil.Hushes(world, outsider, WorldEventKind.PowerSchoolFell, hops: 1));
        Assert.False(ScopeVeil.Hushes(world, outsider, WorldEventKind.PowerSchoolFell, hops: 0)); // viu com os próprios olhos
        Assert.False(ScopeVeil.Hushes(world, outsider, WorldEventKind.PowerSecretBroken, hops: 2));
        Assert.False(ScopeVeil.Hushes(world, outsider, WorldEventKind.Marriage, hops: 2));
        Assert.False(ScopeVeil.Hushes(world, folk, WorldEventKind.PowerSchoolFell, hops: 1));
    }

    [Fact]
    public async Task The_map_and_the_files_tell_an_outsider_nothing_of_the_hidden_street()
    {
        var (client, world, outsider, _, _) = await Begin();
        var places = ScopeVeil.PlacesFor(world, outsider.Id.Value);
        string map = "/visual/subscribe?scope=World&mode=Spectator";
        Assert.True(RoadsInside(await client.GetFromJsonAsync<JsonElement>(map)) > 0);
        Assert.Equal(0, RoadsInside(await client.GetFromJsonAsync<JsonElement>($"{map}&playerNpcId={outsider.Id.Value}")));

        const string player = "fora";
        outsider.Incarnate(player);
        try
        {
            var names = _factory.Services.GetRequiredService<PresentationNameResolver>().For(world);
            EntityInspection? Whole(string kind, long id) => EntityInspectionQuery.Inspect(world, kind, id.ToString(), names, null, player);
            var shop = world.Workplaces.First(w => ScopeVeil.Covers(places, w.Location));
            Assert.NotNull(Whole("workplace", shop.Id.Value));
            Assert.Null(ScopeVeil.Read(world, player, Whole("workplace", shop.Id.Value)));
            var neighbour = world.Npcs.First(n => n.IsAlive && n.Id != outsider.Id && !ScopeVeil.Covers(places, n.CurrentLocation));
            var file = Whole("npc", neighbour.Id.Value)!;
            var link = new EntityLink("workplace", "workplace", shop.Id.Value.ToString(), Shop); // quem trabalha lá: o vínculo some
            Assert.Equal(file.Links, ScopeVeil.Read(world, player, file with { Links = [.. file.Links, link] })!.Links);
            var job = new NpcEmploymentDto(shop.Id, shop.LocationType.Id, shop.Building, null);
            var working = file with { State = new NpcEntityState(((NpcEntityState)file.State).Npc with { Employment = job }, null) };
            Assert.Null(((NpcEntityState)ScopeVeil.Read(world, player, working)!.State).Npc.Employment);
        }
        finally { outsider.ReleaseController(); }

        int RoadsInside(JsonElement scene) => scene.GetProperty("payload").GetProperty("layers").GetProperty("Roads").GetProperty("payload").EnumerateArray()
            .Concat(scene.GetProperty("payload").GetProperty("livingState").GetProperty("roads").EnumerateArray())
            .Count(r => Inside(r.GetProperty("cell"), world, outsider.Id.Value));
    }

    [Fact]
    public async Task Who_stops_knowing_is_told_nothing_more_and_asks_for_a_new_scene()
    {
        var (_, world, outsider, folk, _) = await Begin();
        var names = _factory.Services.GetRequiredService<PresentationNameResolver>().For(world);
        var scene = LivingWorld.Api.Visual.Projection.CityProjector.Build(world, folk.City, names).Value!;
        var (payload, veil) = ScopeVeil.Open(world, folk.Id.Value, scene, 5);
        Assert.Same(scene, payload);
        var delta = new VisualDeltaEnvelope<object?>(new VisualScope(VisualScopeKind.City, ""), new VisualCursor(0, "c", 5), new VisualCursor(0, "c", 6), ScopeTickDelta.Empty(0));
        Assert.Same(delta, veil!.Next(delta, () => null)); // sabe de tudo: a de todos

        var carrier = world.CarrierOf(folk.Id)!;
        var home = folk.Household;
        folk.JoinHousehold(outsider.Household!.Value); // de quem mora, agora, com gente de fora
        world.UpsertExtraordinaryCarrier(carrier with { PowerIds = [.. carrier.PowerIds.Where(p => p != "dom-de-dentro")] });
        try
        {
            Assert.NotEmpty(ScopeVeil.PlacesFor(world, folk.Id.Value));
            Assert.Null(veil.Next(delta with { FromCursor = delta.ToCursor, ToCursor = delta.ToCursor with { Sequence = 7 } }, () => (scene.LivingState, 7)));
            var next = veil.Next(delta with { FromCursor = delta.ToCursor with { Sequence = 7 }, ToCursor = delta.ToCursor with { Sequence = 8 } }, () => null);
            Assert.Equal(7, next!.FromCursor.Sequence); // o cliente parou no 6: vê a lacuna
        }
        finally
        {
            world.UpsertExtraordinaryCarrier(carrier);
            folk.JoinHousehold(home!.Value);
        }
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
