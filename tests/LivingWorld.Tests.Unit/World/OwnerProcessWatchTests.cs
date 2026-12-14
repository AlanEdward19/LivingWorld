using LivingWorld.Api.World;
using Microsoft.Extensions.Hosting;

namespace LivingWorld.Tests.Unit.World;

/// <summary>#432: a API ligada pelo jogo exportado para sozinha quando o jogo some sem desligá-la, e só então.</summary>
public class OwnerProcessWatchTests
{
    private sealed class FakeLifetime : IHostApplicationLifetime
    {
        public int Stops;
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() => Interlocked.Increment(ref Stops);
    }

    [Fact]
    public async Task The_api_stops_once_the_game_that_started_it_is_gone()
    {
        var lifetime = new FakeLifetime();
        bool gameAlive = true;
        var watch = new OwnerProcessWatch(4242, _ => Volatile.Read(ref gameAlive), lifetime, TimeSpan.FromMilliseconds(5));
        await watch.StartAsync(CancellationToken.None);

        await Task.Delay(60);
        Assert.Equal(0, lifetime.Stops); // jogo aberto: segue ligada

        Volatile.Write(ref gameAlive, false);
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (lifetime.Stops == 0 && DateTime.UtcNow < deadline) await Task.Delay(5);
        await watch.StopAsync(CancellationToken.None);

        Assert.Equal(1, lifetime.Stops);
    }

    [Fact]
    public void A_pid_that_does_not_exist_is_not_alive_and_this_process_is()
    {
        Assert.True(OwnerProcessWatch.IsAlive(Environment.ProcessId));
        Assert.False(OwnerProcessWatch.IsAlive(int.MaxValue));
    }
}
