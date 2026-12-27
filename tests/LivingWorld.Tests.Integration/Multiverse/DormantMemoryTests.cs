using LivingWorld.Domain.Multiverse;

namespace LivingWorld.Tests.Integration.Multiverse;

/// <summary>Mede o heap do processo: roda sem outro teste ao lado, que somaria a memória dele à conta.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class DormantMemoryCollection
{
    public const string Name = "MultiverseDormantMemory";
}

/// <summary>Aceite da #690: universo parado não roda e pesa menos de 1 MB na memória.</summary>
[Collection(DormantMemoryCollection.Name)]
[Trait("Speed", "Slow")]
public class DormantMemoryTests
{
    private const long DayMs = MultiverseHost.DayMs;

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
