namespace LivingWorld.Api.Players;

/// <summary>#271: quem ainda está do outro lado. Estado do hospedeiro, fora de <c>LivingWorld.Simulation</c>, do snapshot e do hash: o relógio é
/// real (<see cref="TimeProvider"/>) e o motor nunca o lê, só recebe o comando <c>Release</c> depois. O jogador está vivo com canal aberto ou
/// com qualquer pedido seu dentro do prazo do cenário (<c>Players.SessionDeadAfterSeconds</c>). Quem nunca foi visto neste processo (a API
/// reiniciou com o corpo preso no mundo salvo) começa a contar na primeira conferência.</summary>
public sealed class PlayerPresence(TimeProvider clock)
{
    private readonly object _gate = new();
    private readonly Dictionary<string, int> _sockets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> _seen = new(StringComparer.Ordinal);

    public void Touch(string playerId)
    {
        lock (_gate) _seen[playerId] = clock.GetUtcNow();
    }

    public void Connected(string playerId)
    {
        lock (_gate)
        {
            _sockets[playerId] = _sockets.GetValueOrDefault(playerId) + 1;
            _seen[playerId] = clock.GetUtcNow();
        }
    }

    public void Disconnected(string playerId)
    {
        lock (_gate)
        {
            if (_sockets.GetValueOrDefault(playerId) > 1) _sockets[playerId]--;
            else _sockets.Remove(playerId);
            _seen[playerId] = clock.GetUtcNow(); // o prazo conta do último sinal, que foi agora
        }
    }

    /// <summary>#691: este processo já teve sinal do jogador (depois de uma queda, ninguém está do outro lado até reconectar).</summary>
    public bool Knows(string playerId)
    {
        lock (_gate) return _sockets.GetValueOrDefault(playerId) > 0 || _seen.ContainsKey(playerId);
    }

    /// <summary>Os de <paramref name="controllers"/> sem canal e sem sinal há mais que <paramref name="after"/>.</summary>
    public List<string> Dead(IEnumerable<string> controllers, TimeSpan after)
    {
        var dead = new List<string>();
        var now = clock.GetUtcNow();
        lock (_gate)
            foreach (string id in controllers)
            {
                if (_sockets.GetValueOrDefault(id) > 0) continue;
                if (!_seen.TryGetValue(id, out var seen)) { _seen[id] = now; continue; }
                if (now - seen > after) dead.Add(id);
            }
        return dead;
    }

    /// <summary>Solta o que se sabe do jogador (trocou de mundo ou foi solto).</summary>
    public void Forget(string playerId)
    {
        lock (_gate) _seen.Remove(playerId);
    }
}
