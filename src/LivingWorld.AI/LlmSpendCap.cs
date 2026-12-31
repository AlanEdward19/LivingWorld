namespace LivingWorld.AI;

/// <summary>#1458: o teto de gasto por dia que o jogador escolheu, em microdólares (relógio e fuso do computador dele, nunca do motor). Antes de
/// chamar, <see cref="TryReserve"/> separa o máximo que a chamada pode custar: sem lugar, ela não sai. Depois, <see cref="Settle"/> troca a
/// reserva pelo que custou. Pedidos em paralelo nunca passam do teto juntos.</summary>
public sealed class LlmSpendCap(long capMicros, string day = "", long spentMicros = 0, TimeProvider? clock = null, Action? changed = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly object _gate = new();
    private long _cap = capMicros, _spent = spentMicros;
    private string _day = day;

    public long Cap
    {
        get { lock (_gate) return _cap; }
        set { lock (_gate) _cap = value; }
    }

    /// <summary>O dia e o gasto dele, com as reservas em curso (é o que se guarda: um servidor que cai no meio não esquece a chamada).</summary>
    public (string Day, long Micros) Spent
    {
        get { lock (_gate) { Roll(); return (_day, _spent); } }
    }

    /// <summary>Separa <paramref name="worst"/>; devolve o dia da reserva, ou nulo se não cabe no teto.</summary>
    public string? TryReserve(long worst)
    {
        string day;
        lock (_gate)
        {
            Roll();
            if (_spent + worst > _cap) return null;
            _spent += worst;
            day = _day;
        }
        changed?.Invoke();
        return day;
    }

    public void Settle(string reservedOn, long worst, long actual)
    {
        lock (_gate)
        {
            Roll();
            if (_day != reservedOn) return; // virou o dia com a chamada no ar: a reserva ficou no dia dela
            _spent = Math.Max(0, _spent - worst + actual);
        }
        changed?.Invoke();
    }

    private void Roll()
    {
        string today = _clock.GetLocalNow().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        if (today == _day) return;
        _day = today;
        _spent = 0;
    }
}
