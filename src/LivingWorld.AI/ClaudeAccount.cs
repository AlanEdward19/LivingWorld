using System.Text.Json;
using LivingWorld.Domain.Llm;

namespace LivingWorld.AI;

/// <summary>#1458: o que a tela sabe da conta: nunca a chave, só se há uma. <c>SpentMicros</c>: gasto de hoje em microdólares, pela tabela de
/// preços e com o uso que a API informou. <c>LastTest</c>: o código do último teste de conexão, vazio antes dele.</summary>
public sealed record ClaudeAccountView(
    bool Enabled, bool Accepted, bool KeySaved, string Vault, string Model, int DailyCapCents, long SpentMicros, string LastTest, bool Chronicles = false);

/// <summary>#1458: a conta Claude do jogador que abriu este servidor: a chave dele (Console, no cofre do sistema), o aceite, o modelo e o teto
/// por dia. Liga, desliga, troca e esquece sem reiniciar. <see cref="Voice"/> só existe com a conta ligada, aceita e com chave: sem ela não há
/// provedor, e nada sai do computador. O que não é segredo fica em <paramref name="settingsPath"/>, fora do save.</summary>
public sealed class ClaudeAccount
{
    public const int DefaultCapCents = 25, MaxCapCents = 2_000;
    private const long MicrosPerCent = 10_000;

    private sealed record Saved(bool Enabled = false, bool Accepted = false, string Model = AnthropicOptions.DefaultModel,
        int DailyCapCents = DefaultCapCents, string Day = "", long SpentMicros = 0, bool Chronicles = false);

    private readonly IKeyVault _vault;
    private readonly string? _path;
    private readonly HttpMessageHandler? _handler;
    private readonly AnthropicOptions _options;
    private readonly Action<string> _log;
    private readonly TimeProvider? _time;
    private readonly LlmUsageMeter _meter = new();
    private readonly LlmSpendCap _spend;
    private readonly object _gate = new();
    private Saved _saved;
    private bool _keySaved;
    private AnthropicLlmProvider? _voice;
    private string _lastTest = "";

    public ClaudeAccount(IKeyVault vault, string? settingsPath = null, AnthropicOptions? options = null, HttpMessageHandler? handler = null,
        Action<string>? log = null, TimeProvider? time = null)
    {
        (_vault, _path, _options, _handler, _log, _time) = (vault, settingsPath, options ?? new AnthropicOptions(), handler, log ?? (_ => { }), time);
        _saved = Load();
        _spend = new LlmSpendCap(_saved.DailyCapCents * MicrosPerCent, _saved.Day, _saved.SpentMicros, time, Save);
        lock (_gate) Rebuild();
    }

    /// <summary>Quem fala pelo Claude agora, ou nulo (desligada, sem aceite ou sem chave).</summary>
    public AnthropicLlmProvider? Voice { get { lock (_gate) return _voice; } }

    /// <summary>#1458 (decisão do dono, 31/12): quem reescreve as crônicas da cidade, ou nulo. À parte da conversa e desligado de fábrica.</summary>
    public AnthropicLlmProvider? Chronicler { get { lock (_gate) return _saved.Chronicles ? _voice : null; } }

    /// <summary><c>not-linked</c> (sem chave), <c>off</c> (com chave, desligada), <c>expired</c> (a API recusou a chave) ou <c>linked</c>.</summary>
    public string State
    {
        get
        {
            lock (_gate)
                return !_keySaved ? "not-linked" : _voice is null ? "off" : _voice.LastFallback == LlmFallbackReason.AuthExpired ? "expired" : "linked";
        }
    }

    public LlmUsageMeter Meter => _meter;

    public ClaudeAccountView View()
    {
        lock (_gate)
            return new(_voice is not null, _saved.Accepted, _keySaved, _vault.Code, _saved.Model, _saved.DailyCapCents, _spend.Spent.Micros, _lastTest, _saved.Chronicles);
    }

    /// <summary>Liga com a chave que o jogador colou. Confere antes numa rota que não gasta tokens; a que a API recusa não é guardada.
    /// Devolve nulo se ligou, ou o código do que impediu.</summary>
    public async Task<string?> LinkAsync(string? key, bool accepted, string? model, int? capCents, CancellationToken cancel = default)
    {
        if (!accepted) return "not-accepted";
        key = key?.Trim();
        if (WhyNotKey(key) is { } wrong) return wrong;
        if (WhyNotSettings(model, capCents) is { } invalid) return invalid;
        string outcome = await Provider(key!, model ?? AnthropicOptions.DefaultModel).CheckAsync(cancel);
        if (outcome is "auth-expired" or "no-workspace" or "forbidden") return outcome == "auth-expired" ? "key-refused" : outcome;
        lock (_gate)
        {
            try { _vault.Write(key!); }
            catch (Exception error)
            {
                _log($"claude: o cofre não guardou a chave ({error.GetType().Name})");
                return "vault";
            }
            _saved = _saved with { Enabled = true, Accepted = true, Chronicles = false }; // ligar uma chave não volta a gastar nas crônicas sozinho
            _lastTest = outcome;
            Apply(model, capCents);
        }
        return null;
    }

    /// <summary>Liga ou desliga, troca o modelo e o teto. Ligar pede o aceite, agora ou antes.</summary>
    public string? Configure(bool? enabled, bool accepted, string? model, int? capCents, bool? chronicles = null)
    {
        if (WhyNotSettings(model, capCents) is { } invalid) return invalid;
        lock (_gate)
        {
            if (enabled == true && !_keySaved) return "no-key";
            if (enabled == true && !accepted && !_saved.Accepted) return "not-accepted";
            if (chronicles == true && _voice is null) return "off";
            _saved = _saved with
            {
                Enabled = enabled ?? _saved.Enabled,
                Accepted = _saved.Accepted || (accepted && enabled == true),
                Chronicles = enabled != false && (chronicles ?? (_saved.Enabled && _saved.Chronicles)), // desligar a conta desliga as crônicas; religar não as traz
            };
            Apply(model, capCents);
        }
        return null;
    }

    /// <summary>Apaga a chave do cofre e desliga. O gasto de hoje fica: esquecer a conta não abre outro teto.</summary>
    public string? Forget()
    {
        lock (_gate)
        {
            _saved = _saved with { Enabled = false, Accepted = false, Chronicles = false };
            _lastTest = "";
            string? failed = null;
            try { _vault.Delete(); }
            catch (Exception error)
            {
                _log($"claude: o cofre não apagou a chave ({error.GetType().Name})");
                failed = "vault";
            }
            Apply(null, null);
            return failed;
        }
    }

    /// <summary>Testa a chave guardada sem gastar tokens. Só com a conta ligada: desligada, nada sai do computador.</summary>
    public async Task<string?> TestAsync(CancellationToken cancel = default)
    {
        if (Voice is not { } voice) return "off";
        string outcome = await voice.CheckAsync(cancel);
        lock (_gate) if (ReferenceEquals(_voice, voice)) _lastTest = outcome;
        return null;
    }

    /// <summary>Só chave de desenvolvedor do Console. A de administrador e o token de login de uma assinatura não servem nem são guardados.</summary>
    public static string? WhyNotKey(string? key) =>
        string.IsNullOrEmpty(key) ? "no-key"
        : key.StartsWith("sk-ant-admin", StringComparison.Ordinal) || key.StartsWith("sk-ant-oat", StringComparison.Ordinal) || key.StartsWith("sk-ant-ort", StringComparison.Ordinal) ? "wrong-key-kind"
        : !key.StartsWith("sk-ant-", StringComparison.Ordinal) || key.Length > 512 || !key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') ? "not-a-key"
        : null;

    private static string? WhyNotSettings(string? model, int? capCents) =>
        model is not null && ClaudeModels.Find(model) is null ? "unknown-model" : capCents is < 1 or > MaxCapCents ? "bad-cap" : null;

    private void Apply(string? model, int? capCents)
    {
        _saved = _saved with { Model = model ?? _saved.Model, DailyCapCents = capCents ?? _saved.DailyCapCents };
        _spend.Cap = _saved.DailyCapCents * MicrosPerCent;
        Rebuild();
        Save();
    }

    private void Rebuild()
    {
        string? key = null;
        try { key = _vault.Read(); }
        catch (Exception error) { _log($"claude: o cofre não abriu ({error.GetType().Name})"); }
        _keySaved = !string.IsNullOrEmpty(key);
        _voice = _keySaved && _saved is { Enabled: true, Accepted: true } ? Provider(key!, _saved.Model) : null;
    }

    private AnthropicLlmProvider Provider(string key, string model) => new(
        _options with { ApiKey = key, Model = model, MaxTokensPerReply = ClaudeModels.Find(model)!.MaxTokens },
        _handler, new LlmTokenBudget(long.MaxValue, long.MaxValue), _log, time: _time, meter: _meter, spend: _spend); // o teto é em dinheiro

    private Saved Load()
    {
        try
        {
            if (_path is null || !File.Exists(_path)) return new();
            var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(_path)) ?? new();
            return WhyNotSettings(saved.Model, saved.DailyCapCents) is null ? saved : saved with { Model = AnthropicOptions.DefaultModel, DailyCapCents = DefaultCapCents };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            _log($"claude: configuração da conta ilegível ({error.GetType().Name}); começa desligada");
            return new();
        }
    }

    private void Save()
    {
        if (_path is null) return;
        lock (_gate)
        {
            var (day, micros) = _spend.Spent;
            _saved = _saved with { Day = day, SpentMicros = micros };
            try
            {
                File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(_saved));
                File.Move(_path + ".tmp", _path, overwrite: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                _log($"claude: a configuração da conta não foi gravada ({error.GetType().Name})");
            }
        }
    }
}
