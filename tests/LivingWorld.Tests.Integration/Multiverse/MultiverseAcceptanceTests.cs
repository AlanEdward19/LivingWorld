using System.Security.Cryptography;
using LivingWorld.Api.Multiverse;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared;
using Microsoft.Data.Sqlite;

namespace LivingWorld.Tests.Integration.Multiverse;

/// <summary>O aceite da #690 que pede tempo longo, disco de verdade ou outro processo.</summary>
[Trait("Speed", "Slow")]
public class MultiverseAcceptanceTests
{
    private const long DayMs = MultiverseHost.DayMs;

    /// <summary>Todas as linhas que a mãe tem no arquivo, byte a byte (as da filha têm outro ramo).</summary>
    private static string RowsOfRoot(string directory, Guid mother)
    {
        using var connection = new SqliteConnection($"Data Source={Path.Combine(directory, $"{mother:D}.db")};Mode=ReadOnly;Pooling=False");
        connection.Open();
        var tables = new List<string>();
        using (var list = connection.CreateCommand())
        {
            list.CommandText = "SELECT m.name FROM sqlite_master m WHERE m.type = 'table' AND EXISTS (SELECT 1 FROM pragma_table_info(m.name) c WHERE c.name = 'BranchId') ORDER BY m.name";
            using var reader = list.ExecuteReader();
            while (reader.Read()) tables.Add(reader.GetString(0));
        }
        Assert.NotEmpty(tables);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long rows = 0;
        foreach (string table in tables)
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT * FROM \"{table}\" WHERE BranchId = 0 ORDER BY rowid";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                rows++;
                for (int i = 0; i < reader.FieldCount; i++)
                    hash.AppendData(reader.GetValue(i) is byte[] bytes ? bytes : System.Text.Encoding.UTF8.GetBytes($"{table}|{i}|{reader.GetValue(i)}\n"));
            }
        }
        Assert.True(rows > 0);
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    [Fact]
    public void Mother_stays_byte_for_byte_the_same_during_ten_years_of_a_child()
    {
        string directory = Directory.CreateTempSubdirectory("lw-multiverso-").FullName;
        try
        {
            using var host = new MultiverseHost(directory, new MultiverseRules { Travel = new TravelRules { BaseDifficulty = 0, PerDecade = 0, FactWeight = 0 } });
            host.Live(20);
            var mother = host.Library.CurrentId;
            var traveler = host.World.Npcs.First(n => n.IsAlive && n.AgeYears(host.World.CurrentDate) is > 20 and < 45);
            Assert.True(host.Service.Jump(5 * DayMs, true, null, "admin", new Voyager(traveler.Id, ByOrder: true)).Ok);
            string rows = RowsOfRoot(directory, mother);
            string world = WorldSnapshot.Serialize(host.Library.LoadDormant(mother));

            for (int day = 0; day < 10 * 360; day++) // dez anos, gravando uma vez por mês
            {
                for (int h = 0; h < MultiverseHost.Day; h++) host.Host.Clock.Tick(host.World);
                if (day % 30 == 29) host.Library.Save(host.World);
            }

            Assert.Equal(3605 * DayMs, host.World.CurrentDate.TotalMilliseconds);
            Assert.Equal(rows, RowsOfRoot(directory, mother));
            Assert.Equal(world, WorldSnapshot.Serialize(host.Library.LoadDormant(mother)));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task Same_branching_in_two_processes_gives_the_same_line()
    {
        string[] runs = await Task.WhenAll(new[] { "voltar-1", "voltar-1", "voltar-2" }
            .Select(intervention => Task.Run(() => WorkersProcess.RunDigest($"branch-hash 690 20 8 40 {intervention}"))));
        Assert.Equal(runs[0], runs[1]);
        Assert.Equal(runs[0].Split(';')[0], runs[2].Split(';')[0]); // a mesma mãe
        Assert.NotEqual(runs[0].Split(';')[1], runs[2].Split(';')[1]);
    }

    [Fact]
    public void Dormant_universe_weighs_less_than_a_megabyte_and_does_not_run()
    {
        string directory = Directory.CreateTempSubdirectory("lw-multiverso-").FullName;
        try
        {
            using var host = new MultiverseHost(directory, new MultiverseRules { MaxUniverses = 16, AbandonDays = 100000 }, population: 60);
            host.Live(6);
            host.Service.Universes();
            long before = Settled();
            const int Lines = 8;
            var opened = new List<Guid>();
            for (int i = 0; i < Lines; i++) opened.Add(host.Service.Jump(2 * DayMs, enter: false, null, "admin").Value!.Universe!.Id);
            long each = (Settled() - before) / Lines;
            Assert.True(each < 1_000_000, $"cada universo parado pesa {each} bytes");

            host.Live(5); // o aberto anda; os parados só devem tempo
            foreach (var id in opened)
            {
                Assert.Equal(2 * DayMs, host.View(id).SimulatedToMs);
                Assert.Equal(7 * DayMs, host.View(id).NowMs);
            }
        }
        finally { Directory.Delete(directory, recursive: true); }

        static long Settled()
        {
            for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
            return GC.GetTotalMemory(forceFullCollection: true);
        }
    }
}
