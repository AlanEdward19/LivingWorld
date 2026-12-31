using LivingWorld.AI;
using LivingWorld.Domain.Narrative;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Narrative;

namespace LivingWorld.Api.Narrative;

/// <summary>#1458 (decisão do dono, 31/12): as crônicas da cidade reescritas pela IA, só com a opção ligada pelo dono da conta, que é o
/// administrador deste mundo. O texto do motor sai sempre na hora; o da IA é pedido à parte, um por vez, com teto por dia, e entra no lugar
/// quando fica pronto. Se falhar, demorar ou citar nome ou número que os fatos não têm, fica o do motor. Nada daqui entra no estado do mundo:
/// o texto vive só nesta memória, presa ao mundo e aos fatos que conta.</summary>
public sealed class ChronicleRetelling(ClaudeAccount account, TimeProvider? clock = null)
{
    public const int PerDay = 20;
    private const int Kept = 200, Longest = 4_000;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly object _gate = new();
    private readonly Dictionary<string, string?> _told = new(StringComparer.Ordinal); // nulo = tentou e não serviu: não se gasta de novo
    private readonly WeakReference<WorldState?> _world = new(null);
    private string? _writing;
    private DateTime _day;
    private int _asked;

    /// <summary>O pedido em curso, para os testes esperarem.</summary>
    public Task Work { get; private set; } = Task.CompletedTask;

    /// <summary>O texto da IA para o que o motor contou, se já existe. Senão, com a opção ligada e <paramref name="mayAsk"/> (quem lê é o dono da
    /// conta), pede em segundo plano. <paramref name="names"/>: os nomes próprios deste mundo, lidos só quando há pedido.</summary>
    public (string? Text, bool Writing) Of(WorldState world, string engine, bool mayAsk, Func<IReadOnlySet<string>> names)
    {
        if (account.Chronicler is not { } writer) return (null, false);
        lock (_gate)
        {
            if (!_world.TryGetTarget(out var mine) || !ReferenceEquals(mine, world))
            {
                _world.SetTarget(world);
                _told.Clear();
            }
            if (_told.TryGetValue(engine, out string? text)) return (text, false);
            if (_writing == engine) return (null, true);
            var today = _clock.GetLocalNow().Date;
            if (today != _day) (_day, _asked) = (today, 0);
            if (!mayAsk || _writing is not null || _asked >= PerDay) return (null, false);
            if (_told.Count >= Kept) _told.Clear();
            _asked++;
            _writing = engine;
            var known = names();
            Work = Task.Run(() => WriteAsync(world, writer, engine, known));
            return (null, true);
        }
    }

    private async Task WriteAsync(WorldState world, AnthropicLlmProvider writer, string engine, IReadOnlySet<string> names)
    {
        string? text = null;
        try
        {
            string answer = await writer.RetellAsync(engine);
            if (Faithful(answer, engine, names)) text = answer;
        }
        catch (Exception) { } // o provedor já registrou o motivo pelo tipo; a crônica do motor continua no lugar
        lock (_gate)
        {
            _writing = null;
            if (_world.TryGetTarget(out var mine) && ReferenceEquals(mine, world)) _told[engine] = text;
        }
    }

    /// <summary>Só o que os fatos dizem: nenhum nome ou número a mais, nenhum nome a menos, e um tamanho de crônica.</summary>
    public static bool Faithful(string answer, string engine, IReadOnlySet<string> names)
    {
        if (answer.Length is 0 or > Longest || answer.Length > engine.Length * 3 || answer[^1] is not ('.' or '!' or '…')) return false; // sem ponto final: cortada no meio
        var evidence = Words(engine);
        var said = Words(answer);
        if (said.Any(w => char.IsDigit(w[0]) && !evidence.Contains(w))) return false;
        if (names.Any(n => said.Contains(n) != evidence.Contains(n))) return false; // também no começo da frase
        return ClaimAnchorValidator.ValidateProse(answer, [new NarrativeClaim(engine, [0])]).IsSuccess;
    }

    private static HashSet<string> Words(string text) =>
        [.. System.Text.RegularExpressions.Regex.Matches(text, @"\d+|\p{L}+").Select(m => m.Value)];
}
