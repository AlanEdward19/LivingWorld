using LivingWorld.Simulation.Core;

namespace LivingWorld.Infrastructure.EventLog;

/// <summary>Acumula eventos de história em memória entre duas fronteiras de snapshot
/// — o banco só é tocado quando <see cref="DrainAll"/> é escrito, nunca durante o tick
/// (rules/database-entities.md: "zero round-trips de banco durante o tick").</summary>
public sealed class BufferingWorldEventSink : IWorldEventSink
{
    private readonly List<WorldEvent> _buffer = [];

    /// <summary>#1466: quem acompanha os acontecimentos à medida que chegam (o avanço de tempo); só lê.</summary>
    public Action<WorldEvent>? Heard { get; set; }

    public void Record(WorldEvent evt)
    {
        _buffer.Add(evt);
        Heard?.Invoke(evt);
    }

    public IReadOnlyList<WorldEvent> EventsAt(long tick) => _buffer.Where(evt => evt.Tick == tick).ToList();

    /// <summary>#1466: os últimos <paramref name="most"/> eventos depois de <paramref name="tick"/>, sem os de ruído (<see cref="EventLogCompactor.IsNoise"/>): o que
    /// contar a quem vê o mundo em saltos.</summary>
    public IReadOnlyList<WorldEvent> EventsAfter(long tick, int most)
    {
        var found = new List<WorldEvent>();
        for (int i = _buffer.Count - 1; i >= 0 && found.Count < most && _buffer[i].Tick > tick; i--)
            if (!EventLogCompactor.IsNoise(_buffer[i].Kind)) found.Add(_buffer[i]);
        found.Reverse();
        return found;
    }

    /// <summary>AD-170: os eventos mais novos primeiro que casam com <paramref name="match"/>, olhando no máximo
    /// <paramref name="scanLimit"/> do fim do buffer (leitura para a inspeção; não esvazia nada).</summary>
    public IReadOnlyList<WorldEvent> NewestMatching(Func<WorldEvent, bool> match, int take, int scanLimit)
    {
        var found = new List<WorldEvent>();
        for (int i = _buffer.Count - 1, seen = 0; i >= 0 && seen < scanLimit && found.Count < take; i--, seen++)
            if (match(_buffer[i])) found.Add(_buffer[i]);
        return found;
    }

    /// <summary>Cópia do que ainda não foi gravado; não esvazia nada.</summary>
    public IReadOnlyList<WorldEvent> Pending() => _buffer.ToList();

    /// <summary>Devolve e esvazia o buffer — chamado só na fronteira de snapshot.</summary>
    public IReadOnlyList<WorldEvent> DrainAll()
    {
        var copy = _buffer.ToList();
        _buffer.Clear();
        return copy;
    }
}
