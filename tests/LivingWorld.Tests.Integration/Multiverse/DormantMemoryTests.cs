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

    /// <summary>#870: a thread que viveu a linha parada acaba com ela, e o mundo que o motor guarda por thread vai junto.</summary>
    [Fact]
    public void A_line_lived_in_part_leaves_no_world_behind()
    {
        using var host = new MultiverseHost(rules: new MultiverseRules { CatchUpMaxDays = 2 });
        host.Live(2);
        var line = host.Service.Jump(DayMs, enter: false, null, "admin").Value!.Universe!.Id;
        host.Live(5); // a linha nasce sem dever nada; agora deve cinco dias
        var lived = Visit(host, line);
        for (int i = 0; i < 20 && Held(lived); i++)
        {
            Thread.Sleep(50); // a thread ainda pode estar a terminar
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Assert.False(Held(lived), "o mundo da linha fechada continua preso");
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static bool Held(WeakReference<LivingWorld.Simulation.Core.WorldState> world) => world.TryGetTarget(out _); // à parte: a pilha do teste não o segura

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference<LivingWorld.Simulation.Core.WorldState> Visit(MultiverseHost host, Guid line)
    {
        WeakReference<LivingWorld.Simulation.Core.WorldState>? lived = null;
        host.Service.Visiting = world => lived = new(world);
        Assert.True(host.Enter(line).Partial);
        return lived!;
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
