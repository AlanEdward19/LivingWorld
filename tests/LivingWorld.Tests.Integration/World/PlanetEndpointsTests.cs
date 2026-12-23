using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Tectonics;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.World;

/// <summary>#311: <c>GET /planet/{bodyId}/surface</c> e <c>GET /planet/{bodyId}/weather</c> (contrato do épico #687).</summary>
public sealed class PlanetEndpointsTests : IClassFixture<LivingWorldApiFactory>
{
    private const string Air = """{ "LatitudeDeg": 45, "Planet": { "Tectonics": {}, "Atmosphere": {}, "Ocean": {} } }""";
    private readonly LivingWorldApiFactory _factory;

    public PlanetEndpointsTests(LivingWorldApiFactory factory) => _factory = factory;

    private HttpClient WithWeather(string? weather)
    {
        var client = _factory.CreateClient();
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(FindRepoRoot(), "scenarios", "test-living-village.json")))!.AsObject();
        root["Climate"] = new JsonObject { ["Enabled"] = true };
        if (weather is not null) root["Climate"]!["Weather"] = JsonNode.Parse(weather);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        _factory.Services.GetRequiredService<WorldHost>().Replace(loaded.Value.World, loaded.Value.Clock);
        return client;
    }

    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "LivingWorld.sln"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("LivingWorld.sln não encontrado");
    }

    private static byte[] Bytes(JsonNode body, string name) => Convert.FromBase64String(body[name]!.GetValue<string>());

    [Fact]
    public async Task Surface_gives_the_grid_of_the_planet_the_world_runs_on()
    {
        var client = WithWeather(Air);
        var body = (await client.GetFromJsonAsync<JsonObject>("/planet/home/surface"))!;
        int w = body["w"]!.GetValue<int>(), h = body["h"]!.GetValue<int>(), n = w * h;
        Assert.Equal((180, 90), (w, h));
        byte[] height = Bytes(body, "height"), biome = Bytes(body, "biome"), water = Bytes(body, "water");
        Assert.Equal((2 * n, n, n, 2 * n, 2 * n), (height.Length, biome.Length, water.Length, Bytes(body, "temperature").Length, Bytes(body, "rain").Length));

        // o relevo é o da tectônica do mundo, e a água e o bioma combinam com ele
        ulong seed = _factory.Services.GetRequiredService<WorldHost>().Current.Map.Seed;
        var map = PlanetTectonics.Generate(TectonicsRules.Earth, 6371, seed);
        var names = body["biomes"]!.AsArray().Select(x => x!.GetValue<string>()).ToArray();
        for (int i = 0; i < n; i++)
        {
            Assert.Equal((int)Math.Round(map.ElevationM(i)), BinaryPrimitives.ReadInt16LittleEndian(height.AsSpan(2 * i)));
            Assert.Equal(map.IsLand(i), water[i] == 0);
            Assert.Equal(water[i] != 0, names[biome[i]] is "Ocean" or "SeaIce");
        }
        // a linha do equador é mais quente que a do polo
        byte[] temperature = Bytes(body, "temperature");
        double Row(int row) => Enumerable.Range(row * w, w).Average(i => BinaryPrimitives.ReadInt16LittleEndian(temperature.AsSpan(2 * i)) / 10.0);
        Assert.InRange(Row(h / 2), 20, 32);
        Assert.True(Row(0) < -5);

        var again = (await client.GetFromJsonAsync<JsonObject>("/planet/home/surface"))!;
        Assert.Equal(body["version"]!.GetValue<string>(), again["version"]!.GetValue<string>());
    }

    [Fact]
    public async Task Surface_is_sent_once_and_compressed()
    {
        var client = WithWeather(Air);
        var first = await client.GetAsync("/planet/home/surface");
        byte[] plain = await first.Content.ReadAsByteArrayAsync();
        Assert.Empty(first.Content.Headers.ContentEncoding);

        var asked = new HttpRequestMessage(HttpMethod.Get, "/planet/home/surface");
        asked.Headers.AcceptEncoding.ParseAdd("gzip");
        var packed = await client.SendAsync(asked);
        Assert.Equal(["gzip"], packed.Content.Headers.ContentEncoding);
        byte[] small = await packed.Content.ReadAsByteArrayAsync();
        Assert.True(small.Length < plain.Length / 2, $"{small.Length} de {plain.Length}");
        using var open = new MemoryStream();
        using (var gzip = new System.IO.Compression.GZipStream(new MemoryStream(small), System.IO.Compression.CompressionMode.Decompress)) gzip.CopyTo(open);
        Assert.Equal(plain, open.ToArray());

        async Task<HttpResponseMessage> Known()
        {
            var again = new HttpRequestMessage(HttpMethod.Get, "/planet/home/surface");
            again.Headers.IfNoneMatch.Add(first.Headers.ETag!);
            return await client.SendAsync(again);
        }
        var same = await Known();
        Assert.Equal(HttpStatusCode.NotModified, same.StatusCode);
        Assert.Empty(await same.Content.ReadAsByteArrayAsync());
        WithWeather(Air.Replace("\"Ocean\": {}", "\"Ocean\": { \"SeaLevelM\": 60 }")); // outro planeta na mesma rota
        Assert.Equal(HttpStatusCode.OK, (await Known()).StatusCode);
    }

    [Fact]
    public async Task Weather_answers_any_hour_and_a_storm_moves_between_two_of_them()
    {
        var client = WithWeather(Air);
        const long hour = 3_600_000;
        async Task<JsonObject> At(long ms) => (await client.GetFromJsonAsync<JsonObject>($"/planet/home/weather?atMs={ms}"))!;
        JsonObject a = await At(1000 * hour), b = await At(1012 * hour);
        int n = a["w"]!.GetValue<int>() * a["h"]!.GetValue<int>();
        Assert.Equal((2 * n, 2 * n, n), (Bytes(a, "windEast").Length, Bytes(a, "windNorth").Length, Bytes(a, "cloud").Length));

        var before = a["storms"]!.AsArray().ToDictionary(s => s!["id"]!.GetValue<long>(), s => s!);
        Assert.NotEmpty(before);
        int moved = 0;
        foreach (var s in b["storms"]!.AsArray())
        {
            Assert.InRange(s!["lat"]!.GetValue<double>(), -90, 90);
            Assert.InRange(s["lon"]!.GetValue<double>(), -180, 180);
            Assert.InRange(s["intensity"]!.GetValue<double>(), 0, 1);
            Assert.InRange(s["headingDeg"]!.GetValue<double>(), 0, 360);
            Assert.True(s["radiusKm"]!.GetValue<double>() > 0);
            Assert.Contains(s["kind"]!.GetValue<string>(), new[] { "cyclone", "tropicalDepression", "tropicalStorm", "hurricane" });
            if (!before.TryGetValue(s["id"]!.GetValue<long>(), out var was)) continue;
            double dLat = s["lat"]!.GetValue<double>() - was["lat"]!.GetValue<double>();
            Assert.InRange(Math.Abs(dLat), 0, 12); // 12 h de caminho, sem pulo
            if (s["lon"]!.GetValue<double>() != was["lon"]!.GetValue<double>()) moved++;
        }
        Assert.True(moved > 0, "nenhuma tempestade andou em 12 h");
        // a mesma hora dá a mesma resposta, e sem atMs vale a hora do mundo
        Assert.Equal(a.ToJsonString(), (await At(1000 * hour)).ToJsonString());
        long now = _factory.Services.GetRequiredService<WorldHost>().Current.CurrentDate.TotalHours * hour;
        Assert.Equal(now, (await client.GetFromJsonAsync<JsonObject>("/planet/home/weather"))!["atMs"]!.GetValue<long>());
    }

    [Fact]
    public async Task World_without_atmosphere_and_unknown_body_answer_404_with_the_reason()
    {
        var bare = WithWeather(null);
        var missing = await bare.GetAsync("/planet/home/surface");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Contains("Atmosphere", await missing.Content.ReadAsStringAsync());

        var client = WithWeather(Air);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/planet/kepler/surface")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/planet/home/weather?atMs={long.MaxValue}")).StatusCode);
    }
}
