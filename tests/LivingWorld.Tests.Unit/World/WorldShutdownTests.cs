using LivingWorld.Api.World;
using Microsoft.Extensions.Logging.Abstractions;

namespace LivingWorld.Tests.Unit.World;

/// <summary>#351: a parada do host (salvar o mundo, fechar os bancos) roda uma vez e todo <c>StopAsync</c> espera por ela. O
/// <c>WebApplicationFactory</c> e o <c>app.Run()</c> param o mesmo host em duas threads; quem voltasse antes do fim deixava o banco
/// aberto (no Windows, a pasta do teste não saía).</summary>
public class WorldShutdownTests
{
    [Fact]
    public async Task Two_stops_at_once_run_the_work_once_and_both_wait_for_it()
    {
        using var release = new ManualResetEventSlim();
        int runs = 0;
        var shutdown = new WorldShutdown(() =>
        {
            Interlocked.Increment(ref runs);
            release.Wait(); // o salvamento ainda correndo
        }, NullLogger<WorldShutdown>.Instance);

        var first = shutdown.StoppedAsync(CancellationToken.None);
        var second = shutdown.StoppedAsync(CancellationToken.None);

        Assert.Same(first, second);
        Assert.False(second.IsCompleted); // quem chegou depois não volta antes do fim
        release.Set();
        await Task.WhenAll(first, second);
        Assert.Equal(1, runs);
    }

    [Fact]
    public async Task A_failing_save_does_not_break_the_stop()
    {
        var shutdown = new WorldShutdown(() => throw new IOException("disco cheio"), NullLogger<WorldShutdown>.Instance);

        await shutdown.StoppedAsync(CancellationToken.None); // registra e segue: a parada do host não estoura
    }
}
