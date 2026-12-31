using System.Net;
using LivingWorld.AI;
using LivingWorld.Domain.Llm;

namespace LivingWorld.Api.Conversation;

/// <summary>#303: quem responde na conversa do jogador com um morador. <c>LLM_PROVIDER</c> escolhe o provedor sem conta: vazio ou <c>rules</c> =
/// regras (#237), <c>ollama</c>, <c>fake</c>, <c>null</c>. #1458 (ADR-0057): o Claude não se liga por aqui, nem por chave no ambiente: só pela
/// conta do próprio jogador (<see cref="Account"/>), e só responde à fala dele.</summary>
public static class LlmProviderFactory
{
    public static readonly string[] KnownEmotions =
        ["neutral", "concerned", "happy", "annoyed", "curious", "afraid", "friendly", "angry", "sad", "suspicious"];

    public sealed record Choice(ILlmProvider Provider, TimeSpan Budget, string Name);

    public static Choice Create(IConfiguration config, ILogger logger)
    {
        string name = config["LLM_PROVIDER"] ?? "rules";
        var budget = TimeSpan.FromSeconds(5);
        switch (name)
        {
            case "ollama":
                return new Choice(new OllamaLlmProvider(new HttpClient(EgressGuard.Handler())), budget, name);
            case "null":
                return new Choice(new NullLlmProvider(), budget, name);
            case "fake":
                return new Choice(new FakeLlmProvider(), budget, name);
            default:
                if (name == "claude") logger.LogWarning("LLM: LLM_PROVIDER=claude não liga mais nada: cada jogador liga a conta dele em Opções, Conta Claude");
                return new Choice(new RuleBasedLlmProvider(), budget, "rules");
        }
    }

    /// <summary>A conta do jogador deste computador. <paramref name="dataDirectory"/>: onde ficam os mundos; nula (mundo só em memória) = nada em
    /// disco nem no cofre. <c>LLM_KEY_VAULT=memory</c> deixa a chave fora do cofre do sistema (provas); <c>LLM_CLAUDE_BASE_URL</c> troca a
    /// API por uma de mentira, e só neste computador: a chave nunca vai a outro endereço.</summary>
    public static ClaudeAccount Account(IConfiguration config, ILogger logger, string? dataDirectory)
    {
        IKeyVault vault = OperatingSystem.IsWindows() && dataDirectory is not null && config["LLM_KEY_VAULT"] != "memory" ? new WindowsKeyVault() : new MemoryKeyVault();
        var options = new AnthropicOptions { Emotions = KnownEmotions };
        if (Uri.TryCreate(config["LLM_CLAUDE_BASE_URL"], UriKind.Absolute, out var fake) && IPAddress.TryParse(fake.Host, out var ip) && IPAddress.IsLoopback(ip))
            options = options with { BaseUrl = fake.ToString().TrimEnd('/') };
        return new ClaudeAccount(vault, dataDirectory is null ? null : Path.Combine(dataDirectory, "conta-claude.json"), options,
            log: line => logger.LogInformation("LLM {Line}", line));
    }
}
