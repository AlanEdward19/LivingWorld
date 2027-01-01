using System.Globalization;
using System.IO.Compression;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Cities;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Tests.Integration.Infrastructure;

/// <summary>#210: um mundo salvo pela <c>main</c> 01cc36d3, antes de o incêndio existir (65 dias de vila-pequena, semente 1, com três casos de crime abertos),
/// abre nos dois formatos com o mesmo hash, sem incêndio nenhum, e vive os dois dias seguintes exatamente como a <c>main</c> os vive
/// (o hash volátil e o de 48 h depois são os da <c>main</c> 19466a0a, que já mudou os dois desde então).</summary>
public class SavedBeforeFire210Tests
{
    private const int CasesOpen = 3;

    private static string File_(string extension) => Path.Combine(RepoRoot(), "tests", "fixtures", "saves", "vila-com-crime-antes-do-incendio" + extension);

    /// <summary>Tick, hash canônico, hash volátil do mundo reaberto e o hash canônico 48 h depois, todos dados pelo código de antes.</summary>
    private static readonly string[] Recorded = File.ReadAllLines(File_(".txt"));

    [Fact]
    public void The_json_save_opens_with_its_hash_and_lives_on_as_it_did_before()
    {
        using var packed = new GZipStream(File.OpenRead(File_(".json.gz")), CompressionMode.Decompress);
        using var reader = new StreamReader(packed);
        var world = WorldSnapshot.Deserialize(reader.ReadToEnd());
        SameAsBefore(world);
        LivesOn(WorldSnapshot.Deserialize(OpenYards(WorldSnapshot.Serialize(world), true)));
    }

    [Fact]
    public void The_positional_save_opens_with_its_hash_through_the_game_and_lives_on_as_it_did_before()
    {
        var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var context = new WorldDbContext(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(connection).Options);
        context.Database.Migrate();
        var repository = new SqliteWorldRepository(context);
        repository.SaveSnapshotWithEvents(BranchId.Root, long.Parse(Recorded[0], CultureInfo.InvariantCulture), string.Empty, Recorded[1], Recorded[2], [], File.ReadAllBytes(File_(".lwsnap")));
        var runner = new PersistentWorldRunner(repository, BranchId.Root, 24);
        var world = runner.LoadLatest()!; // recusa o mundo se o hash não bater
        SameAsBefore(world);
        world.CurrentDate = world.CurrentDate.AddHours(1);
        runner.Snapshot(world, new BufferingWorldEventSink());
        string later = WorldSnapshot.CanonicalHash(world);
        var again = new PersistentWorldRunner(repository, BranchId.Root, 24).LoadLatest()!;
        Assert.Equal(later, WorldSnapshot.CanonicalHash(again));
        Assert.Null(again.FireRules);
    }

    private static void SameAsBefore(WorldState world)
    {
        Assert.Equal(Recorded[1], LivingWorld.Tests.Shared.Snapshot.OldSaves.HashBeforeConversion(world)); // #175: abrir passa a tecnologia por cidade para o calçar das ruas
        Assert.Equal(Recorded[2], WorldSnapshot.VolatileHash(world));
        Assert.Null(world.FireRules);
        Assert.Null(world.Fire);
        Assert.Equal(CasesOpen, world.Crime!.Cases.Count);
        Assert.All(world.Crime.Cases, c => Assert.Null(c.Dead));
    }

    private static void LivesOn(WorldState world)
    {
        var (_, clock) = MenuWorlds.Load("vila-pequena", 1);
        new WorldClock([.. clock.Systems.Where(s => s is not LivingWorld.Simulation.Favors.FavorSystem)] /* #1444 veio depois */, clock.MaxIterationsPerTick).Run(world, 48);
        Assert.Equal(Recorded[3], LivingWorld.Tests.Shared.Snapshot.OldSaves.HashBeforeConversion(WorldSnapshot.Deserialize(OpenYards(WorldSnapshot.Serialize(world), false))));
    }

    /// <summary>#674: a cerca do quintal vale também para o mundo salvo antes dela, e muda por onde se anda. Aqui se mede só o incêndio: os dois dias
    /// são vividos com o quintal aberto, como na <c>main</c>, e a marca sai antes do hash.</summary>
    private static string OpenYards(string save, bool open)
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(save)!;
        var streets = root["CityRules"]!["Layout"]!["Streets"]!.AsObject();
        if (open) streets["OpenYards"] = true;
        else Assert.True(streets.Remove("OpenYards"));
        return root.ToJsonString();
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("LivingWorld.sln não encontrado");
    }
}
