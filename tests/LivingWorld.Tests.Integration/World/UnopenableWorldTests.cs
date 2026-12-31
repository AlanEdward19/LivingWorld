using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LivingWorld.Api.World;
using LivingWorld.Simulation.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.World;

/// <summary>#1437: um mundo salvo que não abre não impede a API de ligar, não se perde e não é sobrescrito.</summary>
public sealed class UnopenableWorldTests : IDisposable
{
    private static readonly JsonSerializerOptions Web = LivingWorld.Api.Realtime.WireMillis.Apply(new(JsonSerializerDefaults.Web));
    private readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "lw-1437-" + Path.GetRandomFileName())).FullName;
    private string Loose => Path.Combine(_root, "mundo.db");
    private string Saved(Guid id) => Path.Combine(_root, "worlds", $"{id:D}.db");
    private string Card(Guid id) => Path.Combine(_root, "worlds", $"{id:D}.json");
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private WebApplicationFactory<global::Program> Start() => new WebApplicationFactory<global::Program>().WithWebHostBuilder(b =>
    {
        b.UseSetting("ConnectionStrings:World", $"Data Source={Loose}");
        b.UseSetting("WorldsDirectory", Path.Combine(_root, "worlds"));
        b.UseSetting("TICK_LOOP_ENABLED", "false");
    });

    private static async Task<SavedWorldSummary[]> Worlds(HttpClient client) => (await client.GetFromJsonAsync<SavedWorldSummary[]>("/worlds", Web))!;

    /// <summary>Liga, cria os mundos pedidos e desliga (o que grava tudo). Devolve o que ficou salvo, com o último criado aberto.</summary>
    private async Task<SavedWorldSummary[]> Play(params ulong[] seeds)
    {
        await using var factory = Start();
        var client = factory.CreateClient();
        foreach (ulong seed in seeds)
            (await client.PostAsJsonAsync("/worlds/create", new CreateWorldRequest(WorldCreateEndpointsTests.FullValidScenario(seed).ToJsonString(), $"Mundo {seed}"), Web)).EnsureSuccessStatusCode();
        return await Worlds(client);
    }

    private static void SwapHash(string file)
    {
        using var connection = new SqliteConnection($"Data Source={file};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE Snapshots SET CanonicalHash = 'outra-versao'; PRAGMA wal_checkpoint(TRUNCATE);";
        Assert.True(command.ExecuteNonQuery() > 0);
    }

    private static void Truncate(string file)
    {
        using var stream = File.OpenWrite(file);
        stream.SetLength(stream.Length / 2);
    }

    private static void Damage(string file, string how)
    {
        if (how == "hash") SwapHash(file);
        else Truncate(file);
    }

    [Theory]
    [InlineData("hash")]
    [InlineData("truncated")]
    public async Task The_newest_save_does_not_open_so_the_next_one_does_and_the_bad_file_stays_listed_and_untouched(string how)
    {
        var bad = Assert.Single(await Play(71, 72), w => w.IsCurrent);
        Assert.Equal(72ul, bad.Seed);
        Damage(Saved(bad.WorldId), how);
        byte[] before = File.ReadAllBytes(Saved(bad.WorldId));

        for (int start = 0; start < 2; start++) // o aviso continua na partida seguinte, em que o ruim já nem é tentado
        {
            await using var factory = Start();
            var client = factory.CreateClient();
            var worlds = await Worlds(client);

            Assert.Equal(71ul, Assert.Single(worlds, w => w.IsCurrent).Seed);
            Assert.Equal(SavedWorldLibrary.UnopenableText, Assert.Single(worlds, w => w.Unopenable is not null).Unopenable);
            Assert.Equal(bad.Name, Assert.Single(worlds, w => w.WorldId == bad.WorldId).Name);
            // a mesma semente não toma o lugar dele
            var again = await client.PostAsJsonAsync("/worlds/create", new CreateWorldRequest(WorldCreateEndpointsTests.FullValidScenario(72).ToJsonString(), "Outro"), Web);
            Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        }

        Assert.Equal(before, File.ReadAllBytes(Saved(bad.WorldId)));
    }

    [Theory]
    [InlineData("hash")]
    [InlineData("truncated")]
    [InlineData("card")]
    public async Task With_a_single_save_and_it_bad_a_new_world_starts_without_taking_its_file(string how)
    {
        var bad = Assert.Single(await Play()); // a semente dele é a do mundo que a API cria sozinha
        string file = how == "card" ? Card(bad.WorldId) : Saved(bad.WorldId);
        Damage(file, how);
        byte[] before = File.ReadAllBytes(file);

        await using (var factory = Start())
        {
            var client = factory.CreateClient();
            var worlds = await Worlds(client);
            Assert.Equal(2, worlds.Length);
            Assert.NotNull(Assert.Single(worlds, w => w.WorldId == bad.WorldId).Unopenable);
            Assert.Null(Assert.Single(worlds, w => w.IsCurrent).Unopenable);
            (await client.PostAsync("/world/save", null)).EnsureSuccessStatusCode();
        }

        Assert.Equal(before, File.ReadAllBytes(file));
        await using var next = Start();
        Assert.Equal(2, (await Worlds(next.CreateClient())).Length); // volta ao mundo novo, sem criar outro
    }

    [Theory]
    [InlineData("hash")]
    [InlineData("truncated")]
    public async Task Opening_a_bad_world_from_the_menu_says_why_keeps_the_open_one_and_lets_it_be_deleted(string how)
    {
        var worlds = await Play(71, 72);
        var bad = Assert.Single(worlds, w => w.Seed == 71);
        Damage(Saved(bad.WorldId), how);
        byte[] before = File.ReadAllBytes(Saved(bad.WorldId));

        await using var factory = Start();
        var client = factory.CreateClient();
        var open = factory.Services.GetRequiredService<WorldHost>().Current;
        var answer = await client.PostAsync($"/worlds/{bad.WorldId}/load", null);

        Assert.Equal(HttpStatusCode.Conflict, answer.StatusCode);
        Assert.Equal(SavedWorldLibrary.UnopenableText, (await answer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        Assert.Same(open, factory.Services.GetRequiredService<WorldHost>().Current);
        worlds = await Worlds(client);
        Assert.Equal(72ul, Assert.Single(worlds, w => w.IsCurrent).Seed);
        Assert.NotNull(Assert.Single(worlds, w => w.WorldId == bad.WorldId).Unopenable);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"/worlds/{bad.WorldId}/rename", new RenameWorldRequest("Novo"))).StatusCode);
        Assert.Equal(before, File.ReadAllBytes(Saved(bad.WorldId)));

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/worlds/{bad.WorldId}")).StatusCode);
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "worlds"), $"{bad.WorldId:D}*"));
    }

    [Theory]
    [InlineData("hash", true)]
    [InlineData("hash", false)]
    [InlineData("truncated", true)]
    [InlineData("truncated", false)]
    public async Task A_bad_loose_database_does_not_stop_the_api_and_is_not_rewritten(string how, bool withSaves)
    {
        var saved = Assert.Single(await Play());
        Damage(Loose, how);
        string hash = how == "hash" ? HashIn(Loose) : "";
        byte[] before = File.ReadAllBytes(Loose);
        if (!withSaves) Directory.Delete(Path.Combine(_root, "worlds"), recursive: true);

        for (int start = 0; start < 2; start++)
        {
            await using var factory = Start();
            var client = factory.CreateClient();
            var world = Assert.Single(await Worlds(client));
            Assert.True(world.IsCurrent);
            Assert.Equal(saved.WorldId, world.WorldId);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/periods")).StatusCode);
        }

        // só o mundo não abre: o banco segue guardando os períodos, e o mundo dele fica como estava. Estragado: nem um byte muda
        if (how == "hash") Assert.Equal(hash, HashIn(Loose));
        else Assert.Equal(before, File.ReadAllBytes(Loose));
    }

    private static string HashIn(string file)
    {
        using var connection = new SqliteConnection($"Data Source={file};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT group_concat(Tick || CanonicalHash || hex(Binary)) FROM Snapshots;";
        return (string)command.ExecuteScalar()!;
    }
}
