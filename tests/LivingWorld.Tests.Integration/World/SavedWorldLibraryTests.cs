using LivingWorld.Api.World;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Scenarios;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Tests.Integration.World;

public class SavedWorldLibraryTests
{
    /// <summary>#222: o registro do jogador (`{mundo}.players.base.json`, outra forma) fica na pasta dos saves; a biblioteca abre
    /// mesmo assim e só lê os cartões dos mundos (antes a API não subia depois de alguém jogar com um personagem).</summary>
    [Fact]
    public void Library_ignores_the_player_log_base_next_to_the_saves()
    {
        string directory = Path.Combine(Path.GetTempPath(), "lw-saves-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, $"{Guid.NewGuid()}.players.base.json"), """{"CurrentDate":{"TotalHours":10}}""");
            using var library = new SavedWorldLibrary(directory, new BufferingWorldEventSink());
            Assert.Equal(directory, library.WorldsDirectory);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    /// <summary>#225: o mundo que nasce sem nome (o inicial da API) não aparece como "Mundo sem nome": ganha a primeira cidade e o dia,
    /// fica com ele nas gravações seguintes e não muda o hash canônico (o nome é metadado volátil).</summary>
    [Fact]
    public void A_world_born_without_a_name_gets_its_city_and_the_day_and_keeps_it()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var context = new WorldDbContext(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(connection).Options);
        context.Database.Migrate();
        var repository = new SqliteWorldRepository(context);
        var sink = new BufferingWorldEventSink();
        var (world, _) = ScenarioRunner.Create(1, initialPopulation: 4);
        Assert.True(string.IsNullOrWhiteSpace(world.Name), "o mundo de código nasce sem nome");
        string hash = WorldSnapshot.CanonicalHash(world);
        new PersistentWorldRunner(repository, BranchId.Root, 24).Snapshot(world, sink);
        using var library = new SavedWorldLibrary(null, sink);

        world = library.Initialize(world, repository);

        string city = world.Cities.Select(c => c.Name).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? "Mundo";
        string named = library.List().Single().Name;
        Assert.StartsWith(char.ToUpperInvariant(city[0]) + city[1..] + " · ", named);
        Assert.Matches(@"\d{2}/\d{2}/\d{4}$", named);
        Assert.Equal(named, world.Name);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(world));
        library.Save(world);
        Assert.Equal(named, library.List().Single().Name);
    }

    /// <summary>#156: o save diário do laço congela o mundo na hora e grava depois. O que fica no banco e no catálogo é o mundo da
    /// hora da gravação, mesmo com ticks no meio; e o nome trocado enquanto ele espera não volta atrás.</summary>
    [Fact]
    public void Daily_save_stores_the_world_of_the_boundary_even_when_ticks_run_before_the_commit()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var context = new WorldDbContext(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(connection).Options);
        context.Database.Migrate();
        var repository = new SqliteWorldRepository(context);
        var sink = new BufferingWorldEventSink();
        var (world, clock) = ScenarioRunner.Create(1, initialPopulation: 20);
        new PersistentWorldRunner(repository, BranchId.Root, 24).Snapshot(world, sink);
        using var library = new SavedWorldLibrary(null, sink);
        world = library.Initialize(world, repository);
        clock.Run(world, 24);
        string atBoundary = WorldSnapshot.CanonicalHash(world);

        library.SaveDaily(world);
        clock.Run(world, 5);
        Assert.NotEqual(atBoundary, WorldSnapshot.CanonicalHash(world));
        Assert.NotEqual(24, library.List().Single().CurrentDate); // o catálogo não anuncia o que ainda não está no banco
        library.FinishDailySave(wait: true);

        Assert.Equal(24, library.List().Single().CurrentDate);
        var stored = library.Runner.LoadLatest()!;
        Assert.Equal(24, stored.CurrentDate.TotalHours);
        Assert.Equal(atBoundary, WorldSnapshot.CanonicalHash(stored));

        library.SaveDaily(world);
        library.Rename(library.CurrentId, "Outra Vila", new WorldHost(world, clock));
        library.FinishDailySave(wait: true);
        Assert.Equal("Outra Vila", library.List().Single().Name);
    }

    /// <summary>#156: o banco recusa o save diário na hora de desligar: a falha sobe, mas nenhum banco fica aberto.</summary>
    [Fact]
    public void Closing_the_library_closes_the_databases_even_when_the_pending_daily_save_fails()
    {
        string directory = Path.Combine(Path.GetTempPath(), "lw-saves-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var connection = new SqliteConnection("Data Source=:memory:");
            connection.Open();
            using var context = new WorldDbContext(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(connection).Options);
            context.Database.Migrate();
            var repository = new SqliteWorldRepository(context);
            var sink = new BufferingWorldEventSink();
            var (world, clock) = ScenarioRunner.Create(1, initialPopulation: 4);
            new PersistentWorldRunner(repository, BranchId.Root, 24).Snapshot(world, sink);
            var library = new SavedWorldLibrary(directory, sink);
            world = library.Initialize(world, repository);
            clock.Run(world, 24);
            library.SaveDaily(world);
            var stored = library.Repository;
            using (var other = new SqliteConnection($"Data Source={Path.Combine(directory, $"{library.CurrentId:D}.db")};Pooling=False"))
            {
                other.Open();
                using var drop = other.CreateCommand();
                drop.CommandText = "DROP TABLE Snapshots";
                drop.ExecuteNonQuery();
            }

            Assert.ThrowsAny<Exception>(library.Dispose);

            Assert.Throws<ObjectDisposedException>(() => stored.LoadLatestSnapshot(BranchId.Root));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void Library_lifecycle_preserves_saved_worlds_and_rejects_invalid_transitions_without_http()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var context = new WorldDbContext(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(connection).Options);
        context.Database.Migrate();
        var repository = new SqliteWorldRepository(context);
        var sink = new BufferingWorldEventSink();
        var (a, clock) = ScenarioRunner.Create(1, initialPopulation: 4);
        new PersistentWorldRunner(repository, BranchId.Root, 24).Snapshot(a, sink);
        using var library = new SavedWorldLibrary(null, sink);
        a = library.Initialize(a, repository);
        var host = new WorldHost(a, clock);
        var simulation = new SimulationHost(host);
        clock.Run(a, 5);
        string hash = WorldSnapshot.CanonicalHash(a);
        Assert.False(library.Create(host, simulation, a, clock));
        Assert.False(library.Load(Guid.Empty, host, simulation, _ => clock));
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(host.Current));
        Assert.Equal(409, library.Delete(WorldIdentity.WorldIdFor(1)));
        Assert.Equal(404, library.Delete(Guid.Empty));
        var (b, bClock) = ScenarioRunner.Create(2, initialPopulation: 4);
        simulation.PauseFor("admin", "old world", 2, a.CurrentDate.TotalHours);
        simulation.SetManualDelta(3_600_000);
        simulation.SetAccelerated(true);
        Assert.True(library.Create(host, simulation, b, bClock));
        Assert.Null(simulation.AdminPause);
        Assert.Equal((null, false), (simulation.ManualDeltaMs, simulation.Accelerated)); // #256: o Δ do admin não passa ao mundo novo
        simulation.CountPausedTime(TimeSpan.FromDays(3).TotalMilliseconds);
        Assert.True(simulation.IsPaused);
        Assert.Equal(new ulong[] { 1, 2 }, library.List().Select(w => w.Seed).Order().ToArray());
        var currentRepository = library.Repository;
        Assert.Throws<InvalidOperationException>(() => library.Load(WorldIdentity.WorldIdFor(1), host, simulation,
            _ => throw new InvalidOperationException("clock assembly failed")));
        Assert.Same(currentRepository, library.Repository);
        Assert.Same(b, host.Current);
        simulation.SetManualDelta(1_000);
        var warmed = new List<(WorldState World, bool Paused)>();
        library.Warming = world => warmed.Add((world, simulation.IsPaused));
        Assert.True(library.Load(WorldIdentity.WorldIdFor(1), host, simulation, _ => clock));
        Assert.Null(simulation.ManualDeltaMs); // #256
        Assert.True(library.Load(WorldIdentity.WorldIdFor(1), host, simulation, _ => clock)); // o que já está aberto (o Continuar logo depois de ligar o jogo)
        Assert.Equal([(host.Current, true), (host.Current, true)], warmed); // #1585: antes de responder que abriu, com o relógio parado
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(host.Current));
        Assert.Equal(204, library.Delete(WorldIdentity.WorldIdFor(2)));
        Assert.Equal(404, library.Delete(WorldIdentity.WorldIdFor(2)));
        Assert.Single(library.List());
    }
}
