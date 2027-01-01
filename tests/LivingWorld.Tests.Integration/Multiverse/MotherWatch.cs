using System.Globalization;
using LivingWorld.Api.Multiverse;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Simulation.Core;
using Microsoft.Data.Sqlite;

namespace LivingWorld.Tests.Integration.Multiverse;

/// <summary>#1069: vigia as linhas da mãe no arquivo. Um gatilho do próprio banco anota toda escrita nelas, de qualquer conexão, também a que se desfaz depois: olhar uma vez por dia prova
/// o mesmo que comparar a cada tick.</summary>
internal sealed class MotherWatch : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly SqliteCommand _seen;
    private readonly List<string> _tables = [];

    public MotherWatch(string directory, Guid mother)
    {
        _connection = new SqliteConnection($"Data Source={Path.Combine(directory, $"{mother:D}.db")};Pooling=False");
        _connection.Open();
        using (var list = _connection.CreateCommand())
        {
            list.CommandText = "SELECT m.name FROM sqlite_master m WHERE m.type = 'table' AND EXISTS (SELECT 1 FROM pragma_table_info(m.name) c WHERE c.name = 'BranchId') ORDER BY m.name";
            using var reader = list.ExecuteReader();
            while (reader.Read()) _tables.Add(reader.GetString(0));
        }
        Assert.NotEmpty(_tables);
        Run("CREATE TABLE mother_watch (what TEXT)");
        foreach (string table in _tables)
            foreach (var (verb, row) in new[] { ("INSERT", "NEW.BranchId = 0"), ("DELETE", "OLD.BranchId = 0"), ("UPDATE", "NEW.BranchId = 0 OR OLD.BranchId = 0") })
                Run($"CREATE TRIGGER \"watch_{table}_{verb}\" AFTER {verb} ON \"{table}\" WHEN {row} BEGIN INSERT INTO mother_watch VALUES ('{verb} {table}'); END");
        _seen = _connection.CreateCommand();
        _seen.CommandText = "SELECT what FROM mother_watch LIMIT 1";
    }

    /// <summary>As tabelas que têm linhas por ramo.</summary>
    public IReadOnlyList<string> Tables => _tables;

    /// <summary>A primeira escrita nas linhas da mãe; nulo = nenhuma.</summary>
    public string? Written() => _seen.ExecuteScalar() as string;

    public void Run(string sql)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    public void Dispose()
    {
        _seen.Dispose();
        _connection.Dispose();
    }

    /// <summary>Vive <paramref name="days"/> dias numa filha, gravando uma vez por mês e olhando a mãe todo dia. Devolve o dia e a tabela da primeira escrita nela, ou nulo.</summary>
    public static string? LiveTheChild(int days, Action<int, MotherWatch>? meddle = null)
    {
        string directory = Directory.CreateTempSubdirectory("lw-multiverso-").FullName;
        try
        {
            using var host = new MultiverseHost(directory, new MultiverseRules { Travel = new TravelRules { BaseDifficulty = 0, PerDecade = 0, FactWeight = 0 } });
            host.Live(20);
            var mother = host.Library.CurrentId;
            var traveler = host.World.Npcs.First(n => n.IsAlive && n.AgeYears(host.World.CurrentDate) is > 20 and < 45);
            Assert.True(host.Service.Jump(5 * MultiverseHost.DayMs, true, null, "admin", new Voyager(traveler.Id, ByOrder: true)).Ok);
            string world = WorldSnapshot.Serialize(host.Library.LoadDormant(mother));
            using var watch = new MotherWatch(directory, mother);
            for (int day = 0; day < days; day++)
            {
                for (int h = 0; h < MultiverseHost.Day; h++) host.Host.Clock.Tick(host.World);
                if (day % 30 == 29) host.Library.Save(host.World);
                meddle?.Invoke(day, watch);
                if (watch.Written() is { } what) return string.Create(CultureInfo.InvariantCulture, $"dia {day}: {what}");
            }
            Assert.Equal((5L + days) * MultiverseHost.DayMs, host.World.CurrentDate.TotalMilliseconds);
            Assert.Equal(world, WorldSnapshot.Serialize(host.Library.LoadDormant(mother)));
            return null;
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
