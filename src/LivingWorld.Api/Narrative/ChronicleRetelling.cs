using LivingWorld.AI;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Narrative;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Narrative;

namespace LivingWorld.Api.Narrative;

/// <summary>#1458 (decisão do dono, 31/12): as crônicas da cidade reescritas pela IA, só com a opção ligada pelo dono da conta, que é o
/// administrador deste mundo. O texto do motor sai sempre na hora; o da IA é pedido à parte, um por vez, com teto por dia, e entra no lugar
/// quando fica pronto. Texto com nome ou número que os fatos não têm é jogado fora e não se paga de novo; falta de rede, demora, limite, crédito ou
/// teto dizem o motivo, e a IA volta a ser chamada depois de uma espera que cresce. Enquanto isso, fica o do motor. Nada daqui entra no estado do mundo:
/// o texto vive só nesta memória, presa ao mundo e aos fatos que conta.</summary>
public sealed class ChronicleRetelling(ClaudeAccount account, TimeProvider? clock = null)
{
    public const int PerDay = 20;
    public const string DayLimit = "day-limit"; // o motivo que é daqui; os outros são os de LlmFallbackCodes
    private static readonly TimeSpan FirstWait = TimeSpan.FromSeconds(30), LongestWait = TimeSpan.FromMinutes(15);
    private const int Kept = 200, Longest = 4_000;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly object _gate = new();
    private readonly Dictionary<string, string?> _told = new(StringComparer.Ordinal); // nulo = a IA escreveu o que os fatos não dizem: não se gasta de novo
    private readonly WeakReference<WorldState?> _world = new(null);
    private string? _writing;
    private DateTime _day;
    private int _asked, _failures;
    private string? _why; // por que a última chamada não deu certo; nulo quando deu
    private DateTimeOffset _notBefore;
    private AnthropicLlmProvider? _writer; // outra chave, modelo ou teto: outra conta para tentar, sem a espera da anterior

    /// <summary>O pedido em curso, para os testes esperarem.</summary>
    public Task Work { get; private set; } = Task.CompletedTask;

    /// <summary>O texto da IA para o que o motor contou, se já existe. Senão, com a opção ligada e <paramref name="mayAsk"/> (quem lê é o dono da
    /// conta), pede em segundo plano. <c>Why</c>: por que ela não está escrevendo, dito só a esse dono. <paramref name="names"/>: os nomes próprios deste mundo, lidos só quando há pedido.</summary>
    public (string? Text, bool Writing, string? Why) Of(WorldState world, string engine, bool mayAsk, Func<IReadOnlySet<string>> names)
    {
        if (account.Chronicler is not { } writer) return (null, false, null);
        lock (_gate)
        {
            if (!_world.TryGetTarget(out var mine) || !ReferenceEquals(mine, world))
            {
                _world.SetTarget(world);
                _told.Clear();
            }
            if (_told.TryGetValue(engine, out string? text)) return (text, false, null);
            if (_writing == engine) return (null, true, null);
            if (!mayAsk) return (null, false, null);
            if (!ReferenceEquals(_writer, writer)) (_writer, _failures, _why, _notBefore) = (writer, 0, null, default);
            if (_why is not null && _clock.GetUtcNow() < _notBefore) return (null, false, _why);
            var today = _clock.GetLocalNow().Date;
            if (today != _day) (_day, _asked) = (today, 0);
            if (_writing is not null) return (null, false, null);
            if (_asked >= PerDay) return (null, false, DayLimit);
            if (_told.Count >= Kept) _told.Clear();
            _asked++;
            _writing = engine;
            var known = names();
            Work = Task.Run(() => WriteAsync(world, writer, engine, known));
            return (null, true, null);
        }
    }

    private async Task WriteAsync(WorldState world, AnthropicLlmProvider writer, string engine, IReadOnlySet<string> names)
    {
        string? text = null, why = null;
        TimeSpan wait = default;
        try
        {
            string answer = await writer.RetellAsync(engine);
            if (Faithful(answer, engine, names)) text = answer;
        }
        catch (LlmUnavailableException error) when (error.Reason == LlmFallbackReason.Invalid) { } // recusada ou cortada: foi cobrada, e pedir de novo daria no mesmo
        catch (LlmUnavailableException error) { (why, wait) = (LlmFallbackCodes.Of(error.Reason), error.RetryAfter ?? default); }
        catch (Exception) { why = LlmFallbackCodes.Of(LlmFallbackReason.Error); } // o provedor já registrou o tipo
        lock (_gate)
        {
            _writing = null;
            if (ReferenceEquals(_writer, writer))
            {
                _why = why;
                _failures = why is null ? 0 : Math.Min(_failures + 1, 10);
                var grown = TimeSpan.FromTicks(Math.Min(LongestWait.Ticks, FirstWait.Ticks << Math.Max(0, _failures - 1)));
                _notBefore = _clock.GetUtcNow() + (wait > grown ? wait : grown);
            }
            if (why is not null)
            {
                if (why != LlmFallbackCodes.Of(LlmFallbackReason.Timeout)) _asked = Math.Max(0, _asked - 1); // só a demora pode ter sido cobrada
                return;
            }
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
