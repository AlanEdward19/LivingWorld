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

    /// <summary>O arquivo como as versões antes do WAL (#1194) o deixavam.</summary>
    private static void AsBefore(string file) => Assert.Equal("delete", Mode(file, "journal_mode=DELETE"));

    private static string? Mode(string file, string pragma = "journal_mode")
    {
        using var connection = new SqliteConnection($"Data Source={file};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA {pragma};";
        return command.ExecuteScalar() as string;
    }

    private static void Damage(string file, string how)
    {
        AsBefore(file);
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
    public async Task With_a_single_save_and_it_bad_a_new_world_starts_without_taking_its_file(string how)
    {
        var bad = Assert.Single(await Play()); // a semente dele é a do mundo que a API cria sozinha
        string file = Saved(bad.WorldId);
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
            var worlds = await Worlds(client);
            // o motivo na lista: o arquivo estragado sempre; o mundo dele, só quando não há mundo salvo que o tenha trazido
            var notice = worlds.SingleOrDefault(w => w.Unopenable is not null);
            Assert.Equal(how == "truncated" ? SavedWorldLibrary.LooseFileText : withSaves ? null : SavedWorldLibrary.LooseWorldText, notice?.Unopenable);
            if (notice is not null)
            {
                Assert.Equal(("mundo.db", SavedWorldLibrary.FileCause), (notice.Name, notice.UnopenableCause));
                Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/worlds/{notice.WorldId}")).StatusCode);
            }
            var world = Assert.Single(worlds, w => w.Unopenable is null);
            Assert.True(world.IsCurrent);
            Assert.Equal(saved.WorldId, world.WorldId);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/periods")).StatusCode);
        }

        // só o mundo não abre: o banco segue guardando os períodos, e o mundo dele fica como estava. Estragado: nem um byte muda
        if (how == "hash") Assert.Equal(hash, HashIn(Loose));
        else Assert.Equal(before, File.ReadAllBytes(Loose));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{\"WorldId\":")]
    public async Task A_lost_card_is_remade_from_a_good_database(string left)
    {
        var worlds = await Play(71, 72);
        foreach (var world in worlds) File.WriteAllText(Card(world.WorldId), left);

        for (int start = 0; start < 2; start++)
        {
            await using var factory = Start();
            var again = await Worlds(factory.CreateClient());
            Assert.Equal(worlds.Select(w => (w.WorldId, w.Name, w.Seed, w.Population, w.IsCurrent, w.Origin)).OrderBy(w => w.Seed),
                again.Select(w => (w.WorldId, w.Name, w.Seed, w.Population, w.IsCurrent, w.Origin)).OrderBy(w => w.Seed));
            Assert.All(again, w => Assert.Null(w.Unopenable));
        }
    }

    [Theory]
    [InlineData("card")]
    [InlineData("database")]
    public async Task A_world_whose_file_is_busy_at_start_is_not_called_old_and_opens_when_the_file_is_free(string which)
    {
        var last = Assert.Single(await Play(71, 72), w => w.IsCurrent);
        await using (var factory = Start())
        {
            HttpClient client;
            using (Hold(which == "card" ? Card(last.WorldId) : Saved(last.WorldId)))
            {
                client = factory.CreateClient();
                var busy = Assert.Single(await Worlds(client), w => w.WorldId == last.WorldId);
                Assert.Equal((SavedWorldLibrary.BusyFileText, SavedWorldLibrary.BusyCause, false), (busy.Unopenable, busy.UnopenableCause, busy.IsCurrent));
                Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync($"/worlds/{last.WorldId}")).StatusCode);
                (await client.PostAsync("/world/save", null)).EnsureSuccessStatusCode();
            }
            Assert.Equal(last.WorldId.ToString("D"), File.ReadAllText(Path.Combine(_root, "worlds", "current"))); // a próxima partida volta a ele
            (await client.PostAsync($"/worlds/{last.WorldId}/load", null)).EnsureSuccessStatusCode();
            var open = Assert.Single(await Worlds(client), w => w.IsCurrent);
            Assert.Equal((last.WorldId, last.Name, null), (open.WorldId, open.Name, open.Unopenable));
        }
    }

    /// <summary>O modo novo do arquivo só entra no mundo que abriu: nem o banco trocado muda, nem o cartão refeito ganha a data de hoje.</summary>
    [Fact]
    public async Task An_old_file_takes_the_new_mode_only_after_its_world_opened()
    {
        var worlds = await Play(71, 72, 73);
        (Guid good, Guid swapped) = (worlds.Single(w => w.Seed == 72).WorldId, worlds.Single(w => w.Seed == 73).WorldId);
        AsBefore(Saved(good));
        File.Copy(Saved(good), Saved(swapped), overwrite: true); // o banco de outro mundo com o nome deste
        var long_ago = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        foreach (var id in (Guid[])[good, swapped])
        {
            File.WriteAllText(Card(id), "{");
            File.SetLastWriteTimeUtc(Card(id), long_ago);
        }
        File.SetLastWriteTimeUtc(Saved(good), long_ago);
        byte[] before = File.ReadAllBytes(Saved(swapped));

        await using (var factory = Start())
        {
            var listed = await Worlds(factory.CreateClient());
            Assert.NotNull(listed.Single(w => w.WorldId == swapped).Unopenable);
            var remade = listed.Single(w => w.WorldId == good);
            Assert.Null(remade.Unopenable);
            Assert.Equal(long_ago, remade.LastSavedAtUtc.UtcDateTime);
        }

        Assert.Equal(before, File.ReadAllBytes(Saved(swapped)));
        Assert.Equal("wal", Mode(Saved(good)));
    }

    /// <summary>Prende o arquivo como um antivírus: sem partilha. No Linux isso só barra o .NET, e o banco perde a permissão de leitura.</summary>
    private static IDisposable Hold(string file)
    {
        if (OperatingSystem.IsWindows() || !file.EndsWith(".db", StringComparison.Ordinal)) return new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var mode = File.GetUnixFileMode(file);
        File.SetUnixFileMode(file, UnixFileMode.None);
        return new Release(() => { if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file, mode); });
    }

    private sealed class Release(Action free) : IDisposable { public void Dispose() => free(); }

    [Fact]
    public async Task A_mark_that_cannot_be_written_does_not_stop_the_api()
    {
        var bad = Assert.Single(await Play(71, 72), w => w.IsCurrent);
        SwapHash(Saved(bad.WorldId));
        Directory.CreateDirectory(Path.Combine(_root, "worlds", $"{bad.WorldId:D}.unopenable.tmp")); // a escrita da marca falha

        await using var factory = Start();
        var worlds = await Worlds(factory.CreateClient());
        Assert.Equal(71ul, Assert.Single(worlds, w => w.IsCurrent).Seed);
        Assert.Equal(SavedWorldLibrary.VersionCause, Assert.Single(worlds, w => w.WorldId == bad.WorldId).UnopenableCause);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_database_without_a_card_is_set_aside_and_not_written_over(bool damaged)
    {
        var first = Assert.Single(await Play());
        if (damaged) Truncate(Saved(first.WorldId));
        byte[] before = File.ReadAllBytes(Saved(first.WorldId));
        File.Delete(Card(first.WorldId));

        await using var factory = Start();
        Assert.True(Assert.Single(await Worlds(factory.CreateClient())).IsCurrent);
        Assert.Equal(before, File.ReadAllBytes(Saved(first.WorldId) + ".sem-ficha"));
    }

    [Fact]
    public async Task Creating_a_world_whose_seed_has_a_database_without_a_card_sets_it_aside()
    {
        var old = Assert.Single(await Play(71, 72), w => w.Seed == 71);
        byte[] before = File.ReadAllBytes(Saved(old.WorldId));
        File.Delete(Card(old.WorldId));

        var made = Assert.Single(await Play(71), w => w.IsCurrent); // liga sem saber do antigo e cria outro com a mesma semente
        Assert.Equal((71ul, old.WorldId), (made.Seed, made.WorldId));
        Assert.Equal(before, File.ReadAllBytes(Saved(old.WorldId) + ".sem-ficha"));
    }

    [Fact]
    public async Task A_card_with_an_old_line_name_is_listed_with_the_new_one()
    {
        var world = Assert.Single(await Play(71), w => w.IsCurrent);
        File.WriteAllText(Card(world.WorldId), File.ReadAllText(Card(world.WorldId)).Replace("Mundo 71", "Isgard \\u00B7 linha 1", StringComparison.Ordinal));

        await using var factory = Start();
        Assert.Equal("Isgard, 1ª mudança", Assert.Single(await Worlds(factory.CreateClient()), w => w.WorldId == world.WorldId).Name);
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
