using LivingWorld.Api.Multiverse;
using LivingWorld.Api.World;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Tests.Integration.Multiverse;

/// <summary>#156 com #690: ramificar, trocar de linha, cair e desligar enquanto o save do dia ainda é codificado ao lado do relógio.</summary>
public sealed class PendingDailySaveTests : IDisposable
{
    private const int Day = MultiverseHost.Day;
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "lw-pending-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
    }

    /// <summary>O disco é o mesmo de quem esperou cada save: a escolha entre base e diff da linha, a virada do mês e a poda não dependem de
    /// quando a codificação terminou.</summary>
    [Fact]
    public void Branching_and_switching_with_a_save_pending_stores_the_same_as_waiting_for_it()
    {
        Assert.Equal(Story(wait: true), Story(wait: false));

        static string Story(bool wait)
        {
            using var host = new MultiverseHost();
            var mother = host.Library.CurrentId;
            host.Live(3, wait);
            var child = host.Service.Jump(3 * MultiverseHost.DayMs, enter: true, "Outra vila", "admin").Value!.Universe!.Id; // do instante pendente
            Assert.Equal(child, host.Library.CurrentId);
            Assert.Equal(3 * Day, host.Library.Info(child)!.Line!.DivergeTick);
            host.Live(5, wait);
            for (int f = 0; f < 3000; f++) // a filha diverge muito num dia
                host.World.AddFact(new Fact(new FactId(100_000 + f * 7919), host.World.CurrentDate.TotalHours - f, WorldEventKind.Marriage, [new NpcId(f)], null, f % 97, $"{f * 7919}"));
            host.Live(28, wait);
            host.Enter(mother); // troca com o save da filha pendente
            host.Live(2, wait);
            host.Library.FinishDailySave(wait: true);

            var repository = (IBranchRepository)host.Library.Repository;
            // a filha larga a base da mãe quando o diff passa de metade dela: a escolha lê o tamanho do bloco que acabou de ser codificado
            Assert.Contains(repository.SnapshotIndex(new BranchId(1)), r => r.BaseTick is null);
            var rows = new[] { 0, 1 }.SelectMany(b => repository.SnapshotTicks(new BranchId(b)).Select(t => repository.LoadSnapshotAt(new BranchId(b), t)!))
                .Select(r => $"{r.BranchId} {r.Tick} {r.BaseTick} {r.CanonicalHash} {r.VolatileHash} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(r.Binary!))}");
            var cards = new[] { mother, child }.Select(id => host.Library.Info(id)!).Select(i => $"{i.CurrentDate} {i.Population} {i.Line} {i.Universe}");
            return string.Join('\n', rows.Concat(cards));
        }
    }

    [Fact]
    public void Instants_include_the_day_that_is_still_being_encoded()
    {
        using var host = new MultiverseHost();
        host.Live(2);
        Assert.Equal(2 * Day, host.Library.Instants(host.Library.CurrentId)[^1].Tick);
    }

    /// <summary>Os números já usados pelo multiverso, gravados no cartão enquanto o save corria, não voltam atrás.</summary>
    [Fact]
    public void Numbers_marked_while_the_save_is_pending_are_kept()
    {
        using var host = new MultiverseHost();
        var id = host.Library.CurrentId;
        host.Live(1);
        host.Library.Mark(id, forks: 7, events: 900);
        host.Library.FinishDailySave(wait: true);

        Assert.Equal((Day, 7L, 900L), (host.Library.Info(id)!.CurrentDate, host.Library.Info(id)!.Universe!.Forks, host.Library.Info(id)!.Universe!.Events));
    }

    /// <summary>Queda com o save do dia por confirmar, na linha derivada: reabre inteiro no dia anterior, e a mãe não mudou.</summary>
    [Fact]
    public void A_crash_with_the_save_pending_reopens_the_day_before_in_every_line()
    {
        string crashed = _directory + "-queda";
        try
        {
            using var host = new MultiverseHost(_directory);
            var mother = host.Library.CurrentId;
            host.Live(2);
            var child = host.Service.Jump(2 * MultiverseHost.DayMs, enter: true, "Outra vila", "admin").Value!.Universe!.Id;
            host.Live(2);
            host.Library.FinishDailySave(wait: true);
            string dayFour = WorldSnapshot.CanonicalHash(host.World);
            host.LiveHours(Day); // o quinto dia está codificado ou quase, e não entrou no banco
            Directory.CreateDirectory(crashed);
            foreach (string file in Directory.GetFiles(_directory)) File.Copy(file, Path.Combine(crashed, Path.GetFileName(file)));

            using var reopened = new SavedWorldLibrary(crashed, new BufferingWorldEventSink());
            var world = Restore(reopened);
            Assert.Equal((child, 4 * Day), (reopened.CurrentId, world.CurrentDate.TotalHours));
            Assert.Equal(dayFour, WorldSnapshot.CanonicalHash(world));
            Assert.Equal(4 * Day, reopened.Info(child)!.CurrentDate);
            Assert.Equal(2 * Day, reopened.LoadDormant(mother).CurrentDate.TotalHours);
        }
        finally
        {
            if (Directory.Exists(crashed)) Directory.Delete(crashed, true);
        }
    }

    /// <summary>#985: o viajante morre enquanto o save do dia ainda se codifica, e o processo cai antes do seguinte. O registro e o mundo salvo dizem o mesmo: está vivo.</summary>
    [Fact]
    public void A_traveler_who_dies_while_the_save_is_pending_is_not_mourned_before_the_world_knows()
    {
        string crashed = _directory + "-luto";
        try
        {
            using var host = new MultiverseHost(_directory);
            host.Live(3);
            var home = host.Library.CurrentId;
            var me = host.World.Npcs.First(n => n.IsAlive);
            var jump = host.Service.Jump(2 * MultiverseHost.DayMs, true, null, "admin", new Voyager(me.Id, ByOrder: true)).Value!;
            var body = new NpcId(jump.NpcId!.Value);
            host.Live(1); // o save desta virada ainda se codifica
            Assert.True(host.World.FindNpc(body)!.IsAlive);
            host.World.FindNpc(body)!.Die(host.World.CurrentDate);
            host.Library.FinishDailySave(wait: true);
            Assert.Empty(host.Service.Registry()!.Lost);
            Directory.CreateDirectory(crashed);
            foreach (string file in Directory.GetFiles(_directory)) File.Copy(file, Path.Combine(crashed, Path.GetFileName(file)));

            using (var reopened = new SavedWorldLibrary(crashed, new BufferingWorldEventSink()))
                Assert.True(Restore(reopened).FindNpc(body)!.IsAlive);
            Assert.DoesNotContain(Directory.GetFiles(crashed, "*.json").Select(File.ReadAllText), text => text.Contains("\"Person\"", StringComparison.Ordinal) && text.Contains("\"InName\"", StringComparison.Ordinal));

            host.Live(1); // sem queda, o save seguinte leva a morte e a casa sabe
            host.Library.FinishDailySave(wait: true);
            Assert.Equal((home, me.Id), Assert.Single(host.Service.Registry()!.Lost) is var lost ? (lost.Home, lost.Person) : default);
        }
        finally
        {
            if (Directory.Exists(crashed)) Directory.Delete(crashed, true);
        }
    }

    /// <summary>O banco recusa o save do dia na hora de desligar: o save final entra mesmo assim, com os eventos do que foi recusado.</summary>
    [Fact]
    public void Shutdown_still_saves_the_world_when_the_pending_save_is_refused()
    {
        var sink = new BufferingWorldEventSink();
        var library = new SavedWorldLibrary(_directory, sink);
        var world = Restore(library);
        var clock = new WorldClock(ScenarioRunner.DefaultSystems(), sink: sink);
        clock.Run(world, Day);
        sink.Record(new WorldEvent(world.CurrentDate.TotalHours, WorldEventKind.Marriage, "do dia recusado", 987_654, null, "teste"));
        library.SaveDaily(world);
        var id = library.CurrentId;
        using (var other = new SqliteConnection($"Data Source={Path.Combine(_directory, $"{id:D}.db")};Pooling=False"))
        {
            other.Open();
            using var refuse = other.CreateCommand();
            refuse.CommandText = $"CREATE TRIGGER recusa BEFORE INSERT ON Snapshots WHEN NEW.Tick = {Day} BEGIN SELECT RAISE(ABORT, 'disco cheio'); END";
            refuse.ExecuteNonQuery();
        }
        clock.Run(world, 5);
        string final = WorldSnapshot.CanonicalHash(world);
        var refused = new List<Exception>();

        library.Close(world, refused.Add);

        Assert.Single(refused);
        using var reopened = new SavedWorldLibrary(_directory, new BufferingWorldEventSink());
        var stored = Restore(reopened);
        Assert.Equal((Day + 5, final), ((int)stored.CurrentDate.TotalHours, WorldSnapshot.CanonicalHash(stored)));
        Assert.Contains(reopened.Repository.LoadEvents(BranchId.Root), e => e.Payload == "do dia recusado");
    }

    /// <summary>Abre a biblioteca: o mundo que ela guarda ou, vazia, um novo.</summary>
    private static WorldState Restore(SavedWorldLibrary library)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var context = new WorldDbContext(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(connection).Options);
        context.Database.Migrate();
        return library.Initialize(ScenarioRunner.Create(690, initialPopulation: 12).World, new SqliteWorldRepository(context));
    }
}
