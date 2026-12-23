using LivingWorld.Api.Realtime;
using LivingWorld.Api.Visual.Scope;

namespace LivingWorld.Tests.Unit.Visual;

/// <summary>Fase 15.1, T4 (VTT2-26, viabilidade operacional): janela de retenção do log de
/// replay do gateway — descarta entradas abaixo do menor cursor que um assinante ativo ainda
/// possa precisar, e nunca acumula histórico em escopo sem nenhum assinante.</summary>
public class RealtimeGatewayRetentionTests
{
    private static readonly VisualScope WorldScope = new(VisualScopeKind.World, "");

    [Fact]
    public void Log_does_not_grow_past_the_retention_window_after_many_publishes()
    {
        var gateway = new RealtimeGateway(() => 0, retentionPerScope: 5);
        var (_, unsubscribe) = gateway.SubscribeChannel(WorldScope);

        for (int i = 0; i < 20; i++)
            gateway.Publish(WorldScope, payload: i);

        var everything = gateway.Replay(WorldScope, ViewerMode.Spectator, new VisualCursor(0, WorldScope.ScopeKey, 0));

        Assert.Equal(5, everything.Value!.Count);
        unsubscribe();
    }

    [Fact]
    public void Replay_of_an_active_subscriber_still_returns_everything_not_yet_seen_after_pruning()
    {
        var gateway = new RealtimeGateway(() => 0, retentionPerScope: 5);
        var (_, unsubscribe) = gateway.SubscribeChannel(WorldScope);

        for (int i = 0; i < 20; i++)
            gateway.Publish(WorldScope, payload: i);

        // As últimas 5 publicações (sequências 16..20) sobrevivem à poda; um assinante que já
        // viu até a sequência 17 ainda deve receber exatamente as 3 que faltam (18, 19, 20).
        var pending = gateway.Replay(WorldScope, ViewerMode.Spectator, new VisualCursor(0, WorldScope.ScopeKey, 17));

        Assert.Equal(3, pending.Value!.Count);
        Assert.All(pending.Value!, e => Assert.True(e.ToCursor.Sequence > 17));
        unsubscribe();
    }

    [Fact]
    public void Scope_without_any_subscriber_never_accumulates_history()
    {
        var gateway = new RealtimeGateway(() => 0);

        for (int i = 0; i < 10; i++)
            gateway.Publish(WorldScope, payload: i);

        var everything = gateway.Replay(WorldScope, ViewerMode.Spectator, new VisualCursor(0, WorldScope.ScopeKey, 0));

        Assert.Empty(everything.Value!);
    }

    [Fact]
    public void A_subscriber_that_reads_slowly_keeps_only_the_newest_deltas()
    {
        var gateway = new RealtimeGateway(() => 0, queuePerSubscriber: 4);
        var (reader, unsubscribe) = gateway.SubscribeChannel(WorldScope);

        for (int i = 0; i < 20; i++)
            gateway.Publish(WorldScope, payload: i);

        var queued = new List<long>();
        while (reader.TryRead(out var delta)) queued.Add(delta.ToCursor.Sequence);
        Assert.Equal([17, 18, 19, 20], queued);
        unsubscribe();
    }

    /// <summary>#679: sem assinante nada é publicado; o cursor de antes não pode emendar no primeiro delta de quem volta.</summary>
    [Fact]
    public void Returning_after_the_last_subscriber_left_shows_a_gap_to_the_old_cursor()
    {
        var gateway = new RealtimeGateway(() => 0);
        var (_, unsubscribe) = gateway.SubscribeChannel(WorldScope);
        gateway.Publish(WorldScope, payload: "antes");
        long oldCursor = gateway.Snapshot(WorldScope, ViewerMode.Spectator).Value!.Cursor.Sequence;
        unsubscribe();
        gateway.Publish(WorldScope, payload: "ninguém ouviu");

        var (reader, leave) = gateway.SubscribeChannel(WorldScope);
        long newCursor = gateway.Snapshot(WorldScope, ViewerMode.Spectator).Value!.Cursor.Sequence;
        gateway.Publish(WorldScope, payload: "depois");

        Assert.True(reader.TryRead(out var delta));
        Assert.NotEqual(oldCursor, delta.FromCursor.Sequence);
        Assert.Equal(newCursor, delta.FromCursor.Sequence);
        leave();
    }

    [Fact]
    public void One_of_two_subscribers_leaving_keeps_the_sequence_and_the_log()
    {
        var gateway = new RealtimeGateway(() => 0);
        var (_, leaveFirst) = gateway.SubscribeChannel(WorldScope);
        var (_, leaveSecond) = gateway.SubscribeChannel(WorldScope);
        gateway.Publish(WorldScope, payload: 1);
        leaveFirst();
        leaveFirst(); // encerrar duas vezes não conta duas saídas

        Assert.Equal(1, gateway.Snapshot(WorldScope, ViewerMode.Spectator).Value!.Cursor.Sequence);
        Assert.Single(gateway.Replay(WorldScope, ViewerMode.Spectator, new VisualCursor(0, WorldScope.ScopeKey, 0)).Value!);
        leaveSecond();
    }
}
