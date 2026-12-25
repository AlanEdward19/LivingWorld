using LivingWorld.Api.Multiverse;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Infrastructure;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Integration.Multiverse.Incursions;

/// <summary>#691: os mundos ao lado que ficam montados na véspera do fim. São o mesmo que o disco tem, não dividem nada com ninguém, têm teto, e com o disco à frente deles vale o disco.</summary>
public class ReadyWorldsTests
{
    private static string Hash(WorldState world) => WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world))); // refeito do zero: um cache dividido não o engana

    private static void Days(WorldState world, int days)
    {
        var clock = new WorldClock(ScenarioRunner.DefaultSystems(extraordinary: world.Extraordinary), sink: new BufferingWorldEventSink());
        for (int hour = 0; hour < days * MultiverseHost.Day; hour++) clock.Tick(world);
    }

    /// <summary>Até a véspera da aniquilação, com o outro lado e o refúgio montados.</summary>
    private static MultiverseHost Eve(int population = 16)
    {
        var host = new MultiverseHost(rules: IncursionHostTests.With(IncursionHostTests.Short), population: population);
        host.Live(4);
        var home = host.Library.CurrentId;
        var line = host.Service.Jump(MultiverseHost.DayMs, enter: false, null, "admin").Value!.Universe!.Id;
        host.Enter(line);
        host.Enter(home);
        var started = host.Service.StartIncursion(new StartIncursionRequest(Force: 2));
        Assert.True(started.Ok, started.Error);
        Assert.True(host.Service.EndIncursion(started.Value!.Id, "aniquilacao").Ok);
        for (int hour = 0; hour < 4 * MultiverseHost.Day && host.Service.Mounted.Count < 2; hour++)
        {
            host.LiveWaiting(0, hours: 1);
            host.Library.Settling!();
            Assert.True(host.Service.Mounted.Count <= 2);
        }
        Assert.Equal(2, host.Service.Mounted.Count);
        Assert.Equal(home, host.Library.CurrentId);
        return host;
    }

    [Fact]
    public void Kept_world_is_the_saved_one_now_and_days_later_and_shares_nothing()
    {
        using var host = Eve();
        var (first, second) = (host.Service.Mounted[0], host.Service.Mounted[1]);
        string open = Hash(host.World), other = Hash(second.World);
        foreach (var (id, kept) in host.Service.Mounted)
        {
            Assert.True(host.Library.IsSaved(id, kept));
            Assert.Equal(Hash(RestoredWorld.Of(host.Library.ReadBlocks(id)!).World), Hash(kept));
        }
        var reread = RestoredWorld.Of(host.Library.ReadBlocks(first.Id)!).World;
        string before = Hash(reread);
        Days(first.World, 4);
        Assert.Equal((open, other, before), (Hash(host.World), Hash(second.World), Hash(reread))); // viver um não mexe em nenhum outro
        Days(reread, 4);
        Assert.Equal(Hash(first.World), Hash(reread));
        var refuge = RestoredWorld.Of(host.Library.ReadBlocks(second.Id)!).World;
        Days(refuge, 4);
        Days(second.World, 4);
        Assert.Equal(Hash(refuge), Hash(second.World)); // e o refúgio, que saiu da abertura e nunca do disco, também
        Assert.Equal(open, Hash(host.World));
    }

    [Fact]
    public void With_the_disk_ahead_or_a_save_that_failed_the_disk_wins()
    {
        using var host = Eve();
        var (id, kept) = host.Service.Mounted[0];
        Days(kept, 1); // vivido e não gravado
        Assert.False(host.Library.IsSaved(id, kept));

        var newer = host.Library.LoadDormant(id);
        Assert.DoesNotContain(host.Service.Mounted, m => m.Id == id); // outra cópia do disco: a pronta já não vale
        var stale = RestoredWorld.Of(host.Library.ReadBlocks(id)!).World;
        Days(newer, 1);
        host.Library.SaveDormant(id, newer, new BufferingWorldEventSink());
        Assert.True(host.Library.IsSaved(id, newer));
        Assert.False(host.Library.IsSaved(id, stale));
        Assert.Throws<InvalidOperationException>(() => host.Library.SaveDormant(id, stale, new BufferingWorldEventSink())); // a gravação recusada
        Assert.False(host.Library.IsSaved(id, newer)); // depois dela, só o disco diz o que há
        Assert.Equal(Hash(newer), Hash(RestoredWorld.Of(host.Library.ReadBlocks(id)!).World));
        host.LiveFlight(); // e a colisão acaba do mesmo jeito, relendo o que falta
        Assert.All(host.Service.Universes().Where(u => u.Id == id), u => Assert.NotNull(u.Ended));
    }
}
