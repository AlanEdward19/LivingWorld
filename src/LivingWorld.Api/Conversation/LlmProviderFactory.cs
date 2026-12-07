using System.Globalization;
using LivingWorld.AI;
using LivingWorld.Domain.Llm;

namespace LivingWorld.Api.Conversation;

/// <summary>#303: escolhe o provedor de diálogo pela configuração (ADR-0056). <c>LLM_PROVIDER</c>: vazio ou <c>rules</c> = regras
/// (#237), <c>claude</c> = API da Anthropic com reserva nas regras, <c>ollama</c>, <c>fake</c>, <c>null</c>. A chave do Claude vem de
/// <c>ANTHROPIC_API_KEY</c> (ambiente) ou de <c>Anthropic:ApiKey</c> (user-secrets do usuário, fora do repositório); nunca é logada.</summary>
public static class LlmProviderFactory
{
    public static readonly string[] KnownEmotions =
        ["neutral", "concerned", "happy", "annoyed", "curious", "afraid", "friendly", "angry", "sad", "suspicious"];

    public sealed record Choice(ILlmProvider Provider, ILlmProvider? Fallback, TimeSpan Budget, string Name);

    public static Choice Create(IConfiguration config, ILogger logger)
    {
        string name = config["LLM_PROVIDER"] ?? "rules";
        switch (name)
        {
            case "claude":
                var options = OptionsFrom(config);
                logger.LogInformation("LLM: {Options}", options.ToString()); // ToString nunca mostra a chave
                var claude = new AnthropicLlmProvider(options, log: line => logger.LogInformation("LLM {Line}", line));
                // O orçamento do orquestrador cobre o tempo da chamada mais folga; a reserva (regras) responde na hora.
                return new Choice(claude, new RuleBasedLlmProvider(), options.Timeout + TimeSpan.FromSeconds(1), name);
            case "ollama":
                return new Choice(new OllamaLlmProvider(new HttpClient(EgressGuard.Handler())), null, TimeSpan.FromSeconds(5), name);
            case "null":
                return new Choice(new NullLlmProvider(), null, TimeSpan.FromSeconds(5), name);
            case "fake":
                return new Choice(new FakeLlmProvider(), null, TimeSpan.FromSeconds(5), name);
            default:
                return new Choice(new RuleBasedLlmProvider(), null, TimeSpan.FromSeconds(5), "rules");
        }
    }

    public static AnthropicOptions OptionsFrom(IConfiguration config)
    {
        string? key = config["ANTHROPIC_API_KEY"];
        if (string.IsNullOrWhiteSpace(key)) key = config["Anthropic:ApiKey"];
        var defaults = new AnthropicOptions();
        return new AnthropicOptions
        {
            ApiKey = string.IsNullOrWhiteSpace(key) ? null : key.Trim(),
            Model = config["LLM_MODEL"] is { Length: > 0 } model ? model : defaults.Model,
            MaxTokensPerReply = Int(config["LLM_MAX_TOKENS_PER_REPLY"], defaults.MaxTokensPerReply),
            MaxTokensPerSession = Int(config["LLM_MAX_TOKENS_PER_SESSION"], (int)defaults.MaxTokensPerSession),
            MaxTokensPerDay = Int(config["LLM_MAX_TOKENS_PER_DAY"], (int)defaults.MaxTokensPerDay),
            Timeout = TimeSpan.FromMilliseconds(Int(config["LLM_TIMEOUT_MS"], (int)defaults.Timeout.TotalMilliseconds)),
            Emotions = KnownEmotions,
        };
    }

    private static int Int(string? value, int fallback) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) && parsed > 0 ? parsed : fallback;
}
