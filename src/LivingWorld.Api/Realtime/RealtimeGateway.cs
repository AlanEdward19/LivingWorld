using System.Threading.Channels;
using LivingWorld.Api.Visual.Layers;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Api.Realtime;

/// <summary>Pub/sub por escopo com replay por cursor — a única
/// porta de leitura visual em tempo real. Nunca escreve no <c>WorldState</c>; <see cref="Publish"/>
/// só é chamado pelos projectors com o resultado de uma leitura já feita.</summary>
public sealed class RealtimeGateway(Func<long> currentTick, int retentionPerScope = 2000, int queuePerSubscriber = 256)
{
    private readonly object _gate = new();
    private readonly Dictionary<string, List<VisualDeltaEnvelope<object?>>> _log = new();
    private readonly Dictionary<string, List<Channel<VisualDeltaEnvelope<object?>>>> _subscribers = new();

    // Sequência acumulada por escopo, independente do que sobra em `_log` depois
    // da poda — `entries.Count` deixou de ser um proxy seguro pro total histórico de publishes
    // assim que passamos a truncar o início da lista.
    private readonly Dictionary<string, long> _sequenceByScope = new();

    /// <summary>Edge case (spec.md): personagem não pode assinar o mapa-múndi global —
    /// aquele escopo é espectador/admin. Única regra de permissão decidível sem depender
    /// de FOW por conhecimento.</summary>
    public Result<Unit> Authorize(VisualScope scope, ViewerMode mode) =>
        mode == ViewerMode.Player && scope.Kind == VisualScopeKind.World
            ? Result<Unit>.Fail("player mode não pode assinar o escopo world")
            : Result<Unit>.Ok(Unit.Value);

    public Result<VisualSnapshotEnvelope<object?>> Snapshot(VisualScope scope, ViewerMode mode)
    {
        var auth = Authorize(scope, mode);
        if (!auth.IsSuccess) return Result<VisualSnapshotEnvelope<object?>>.Fail(auth.Error!);

        lock (_gate)
        {
            long sequence = _sequenceByScope.GetValueOrDefault(scope.ScopeKey);
            var cursor = new VisualCursor(currentTick(), scope.ScopeKey, sequence);
            return Result<VisualSnapshotEnvelope<object?>>.Ok(
                new VisualSnapshotEnvelope<object?>(scope, mode, cursor, LayerProjectionCatalog.ListLayers(), null));
        }
    }

    public Result<IReadOnlyList<VisualDeltaEnvelope<object?>>> Replay(VisualScope scope, ViewerMode mode, VisualCursor since)
    {
        var auth = Authorize(scope, mode);
        if (!auth.IsSuccess) return Result<IReadOnlyList<VisualDeltaEnvelope<object?>>>.Fail(auth.Error!);

        lock (_gate)
        {
            if (!_log.TryGetValue(scope.ScopeKey, out var entries))
                return Result<IReadOnlyList<VisualDeltaEnvelope<object?>>>.Ok(Array.Empty<VisualDeltaEnvelope<object?>>());

            IReadOnlyList<VisualDeltaEnvelope<object?>> pending =
                entries.Where(e => e.ToCursor.Sequence > since.Sequence).ToList();
            return Result<IReadOnlyList<VisualDeltaEnvelope<object?>>>.Ok(pending);
        }
    }

    public Result<VisualReplayState> ReplayState(VisualScope scope, ViewerMode mode, VisualCursor since)
    {
        var auth = Authorize(scope, mode);
        if (!auth.IsSuccess) return Result<VisualReplayState>.Fail(auth.Error!);

        lock (_gate)
        {
            if (!_log.TryGetValue(scope.ScopeKey, out var entries) || entries.Count == 0)
                return Result<VisualReplayState>.Ok(new VisualReplayState(false, []));

            var pending = entries.Where(entry => entry.ToCursor.Sequence > since.Sequence).ToList();
            bool hasGap = pending.Count > 0 && pending[0].FromCursor.Sequence > since.Sequence;
            return Result<VisualReplayState>.Ok(
                hasGap ? new VisualReplayState(true, []) : new VisualReplayState(false, pending));
        }
    }

    /// <summary>Anexa uma entrada ao log do escopo e distribui para assinantes conectados
    /// (chamado pelos projectors após montar a projeção de um tick). Escopo sem nenhum
    /// assinante conectado agora não acumula histórico (early return); com assinante, o log é
    /// truncado a <c>retentionPerScope</c> entradas mais recentes — replay de quem está em dia
    /// continua correto (o <see cref="VisualCursor.Sequence"/> gravado em cada entrada é
    /// monotônico e independente de quantas entradas sobram na lista).</summary>
    public void Publish(VisualScope scope, object? payload)
    {
        lock (_gate)
        {
            if (!_subscribers.TryGetValue(scope.ScopeKey, out var channels) || channels.Count == 0)
                return;

            long sequenceBefore = _sequenceByScope.GetValueOrDefault(scope.ScopeKey);
            long sequenceAfter = sequenceBefore + 1;
            _sequenceByScope[scope.ScopeKey] = sequenceAfter;

            var entries = _log.TryGetValue(scope.ScopeKey, out var e) ? e : (_log[scope.ScopeKey] = []);
            var from = new VisualCursor(currentTick(), scope.ScopeKey, sequenceBefore);
            var to = new VisualCursor(currentTick(), scope.ScopeKey, sequenceAfter);
            var envelope = new VisualDeltaEnvelope<object?>(scope, from, to, payload);
            entries.Add(envelope);

            if (entries.Count > retentionPerScope)
                entries.RemoveRange(0, entries.Count - retentionPerScope);

            foreach (var channel in channels)
                channel.Writer.TryWrite(envelope);
        }
    }

    /// <summary>Escopos com pelo menos um assinante conectado agora — usado pelo
    /// loop de tick pra publicar delta só onde alguém está ouvindo, nunca em todo escopo
    /// existente no mundo.</summary>
    public IReadOnlyCollection<string> SubscribedScopeKeys
    {
        get
        {
            lock (_gate)
                return _subscribers.Where(kv => kv.Value.Count > 0).Select(kv => kv.Key).ToList();
        }
    }

    /// <summary>Abre um canal de push para o escopo; o chamador deve invocar o <c>Unsubscribe</c>
    /// devolvido ao encerrar a conexão, ou o canal continua recebendo escritas indefinidamente.
    /// #679: a fila de saída tem teto; quem lê devagar perde os deltas mais velhos, vê a lacuna e pede o replay. Quando o último
    /// assinante sai, nada mais é publicado e a base do delta é refeita: a sequência anda um e o log sai, para quem volta com o cursor
    /// antigo ver a lacuna e pegar um snapshot (senão quem deixou o escopo nesse meio-tempo ficaria parado na tela dele).</summary>
    public (ChannelReader<VisualDeltaEnvelope<object?>> Reader, Action Unsubscribe) SubscribeChannel(VisualScope scope)
    {
        var channel = Channel.CreateBounded<VisualDeltaEnvelope<object?>>(
            new BoundedChannelOptions(queuePerSubscriber) { FullMode = BoundedChannelFullMode.DropOldest });
        lock (_gate)
        {
            var list = _subscribers.TryGetValue(scope.ScopeKey, out var l) ? l : (_subscribers[scope.ScopeKey] = []);
            list.Add(channel);
        }

        void Unsubscribe()
        {
            lock (_gate)
                if (_subscribers.TryGetValue(scope.ScopeKey, out var list) && list.Remove(channel) && list.Count == 0
                    && _log.Remove(scope.ScopeKey))
                    _sequenceByScope[scope.ScopeKey]++;
            channel.Writer.TryComplete();
        }

        return (channel.Reader, Unsubscribe);
    }
}

public sealed record VisualReplayState(
    bool RequiresSnapshot,
    IReadOnlyList<VisualDeltaEnvelope<object?>> Deltas);
