using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Api.World;

/// <summary>#1437: o banco solto do host (<c>mundo.db</c>), aberto sem que um arquivo ruim impeça a API de ligar. Um banco que não se lê fica
/// como está e o host usa o vizinho (<c>mundo-2.db</c>, …). Se o banco está são e só o mundo dentro dele não abre, o banco segue em uso (guarda
/// os períodos de quem joga) e o mundo dele não é lido nem regravado.</summary>
public sealed class HostStore
{
    private const int MaxFiles = 20;
    public required WorldDatabase Database { get; init; }
    public required string DataSource { get; init; }
    public required WorldDbContext Context { get; init; }
    public required IWorldRepository Repository { get; init; }

    /// <summary>O mundo gravado ou, sem nenhum que abra, um recém-criado.</summary>
    public required WorldState World { get; init; }

    /// <summary>O mundo gravado neste banco não abre: o de <see cref="World"/> é outro, e nada dele está aqui.</summary>
    public required bool Refused { get; init; }

    /// <summary>O que não abriu, para o registro e para a lista de mundos (<see cref="SavedWorldLibrary.ReportLoose"/>).</summary>
    public required IReadOnlyList<LooseProblem> Problems { get; init; }

    public static bool InMemory(string dataSource) => dataSource is ":memory:" or "";

    public static HostStore Open(string configured, BufferingWorldEventSink sink)
    {
        var builder = new SqliteConnectionStringBuilder(configured);
        string first = builder.DataSource;
        var problems = new List<LooseProblem>();
        for (int n = 1; ; n++)
        {
            if (n > 1) builder.DataSource = Path.Combine(Path.GetDirectoryName(first) ?? "", $"{Path.GetFileNameWithoutExtension(first)}-{n}{Path.GetExtension(first)}");
            try { return OpenOne(builder, sink, problems); }
            catch (Exception error) when (!InMemory(first) && n < MaxFiles && IsUnreadable(error)) { problems.Add(new(builder.DataSource, error, OnlyWorld: false)); }
        }
    }

    private static HostStore OpenOne(SqliteConnectionStringBuilder builder, BufferingWorldEventSink sink, List<LooseProblem> problems)
    {
        string source = builder.DataSource;
        if (!InMemory(source) && File.Exists(source)) Check(builder);
        var database = WorldDatabase.Open(builder.ToString());
        WorldDbContext? context = null;
        try
        {
            using (var migration = new WorldDbContext(database.Options)) migration.Database.Migrate();
            context = new WorldDbContext(database.Options);
            var repository = new SqliteWorldRepository(context);
            var cold = InMemory(source) ? null : new ColdTierPersistence(source + ".coldtier");
            var runner = new PersistentWorldRunner(repository, BranchId.Root, snapshotIntervalTicks: 24, cold);
            WorldState? world = null;
            bool refused = false;
            try { world = runner.LoadLatest(); }
            catch (Exception error) when (error is not OutOfMemoryException && !SavedWorldLibrary.IsPassing(error) && !IsUnreadable(error))
            {
                problems.Add(new(source, error, OnlyWorld: true));
                refused = true;
            }
            if (world is null)
            {
                world = NewWorld(SavedWorldLibrary.BootstrapSeed);
                if (!refused) runner.Snapshot(world, sink); // sem isto, reiniciar antes do primeiro save diário sorteava outro mundo
            }
            return new HostStore { Database = database, DataSource = source, Context = context, Repository = repository, World = world, Refused = refused, Problems = problems };
        }
        catch
        {
            context?.Dispose();
            database.Dispose();
            throw;
        }
    }

    /// <summary>Confere o arquivo antes de qualquer escrita (o WAL e a migração mudariam um arquivo estragado).</summary>
    private static void Check(SqliteConnectionStringBuilder builder)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder(builder.ToString()) { Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA quick_check(1);";
        string? found = command.ExecuteScalar() as string;
        if (found != "ok") throw new SqliteException($"quick_check: {found}", 11);
    }

    /// <summary>O arquivo está estragado (11) ou não é um banco (26).</summary>
    private static bool IsUnreadable(Exception error)
    {
        for (Exception? at = error; at is not null; at = at.InnerException)
            if (at is SqliteException { SqliteErrorCode: 11 or 26 }) return true;
        return false;
    }

    /// <summary>O mundo que a API cria sozinha. 20 pessoas, não <c>DefaultInitialPopulation</c> (100): no mapa 10x10 padrão, 100 residentes
    /// passam do tamanho da cidade e empilham famílias na mesma célula; 20 casa com o preset "Pequeno".</summary>
    public static WorldState NewWorld(ulong seed)
    {
        var (world, _) = ScenarioRunner.Create(seed: seed, initialPopulation: 20, historyRules: HistoryRules.Default);
        world.UsePlayers(LivingWorld.Domain.Population.PlayerRules.ForNewWorld(null)); // #1383: como todo mundo novo
        return world;
    }
}

/// <summary>#1437: um banco solto que não abre. <paramref name="OnlyWorld"/>: o arquivo está são, e só o mundo dentro dele não abre.</summary>
public sealed record LooseProblem(string File, Exception Error, bool OnlyWorld);
