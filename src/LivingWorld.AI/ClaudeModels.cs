namespace LivingWorld.AI;

/// <summary>#1458: um modelo que o jogador pode escolher, com o preço em dólares por milhão de tokens (o mesmo número é microdólares por
/// token). <paramref name="LongFrom"/>: a partir de quantos tokens de entrada vale <paramref name="LongFactor"/> vezes o preço.
/// <paramref name="TypicalOutput"/>: a saída estimada de uma conversa de <see cref="ClaudeModels.TypicalTurns"/> falas (com o que o modelo pensa).</summary>
public sealed record ClaudeModel(string Id, string Name, decimal Input, decimal CacheWrite, decimal CacheRead, decimal Output,
    int MaxTokens, int TypicalOutput, long LongFrom = long.MaxValue, decimal LongFactor = 1)
{
    /// <summary>O que uma chamada custou, em microdólares, arredondado para cima.</summary>
    public long Cost(long input, long cacheWrite, long cacheRead, long output)
    {
        decimal factor = input + cacheWrite + cacheRead > LongFrom ? LongFactor : 1;
        return (long)Math.Ceiling(factor * (input * Input + cacheWrite * CacheWrite + cacheRead * CacheRead + output * Output));
    }

    /// <summary>O máximo que uma chamada pode custar: tudo gravado no cache (o mais caro) e a saída inteira.</summary>
    public long Worst(long inputTokens) => Cost(0, inputTokens, 0, MaxTokens);

    /// <summary>Estimativa de uma conversa curta, em microdólares: conta sobre os preços, não medida na conta de ninguém.</summary>
    public long PerConversation => Cost(ClaudeModels.TypicalInput, 0, 0, TypicalOutput);
}

/// <summary>#1458: os modelos oferecidos e os preços de https://platform.claude.com/docs/en/about-claude/pricing, lidos em 2026-12-31. Preço
/// novo entra aqui; o que vale para a conta do jogador é sempre a fatura da Anthropic.</summary>
public static class ClaudeModels
{
    public const int TypicalTurns = 6;
    public const int TypicalInput = 10_800; // 6 falas de uns 1.800 tokens de regras, estado do morador e fio da conversa, sem contar com o cache

    public static readonly IReadOnlyList<ClaudeModel> All =
    [
        new(AnthropicOptions.DefaultModel, "Haiku 5.5", 0.10m, 0.125m, 0.01m, 0.50m, MaxTokens: 400, TypicalOutput: 600, LongFrom: 100_000, LongFactor: 5),
        new("claude-sonnet-5-6", "Sonnet 5.6", 2m, 2.50m, 0.10m, 10m, MaxTokens: 1_500, TypicalOutput: 2_400), // não aceita desligar o pensamento: a saída o inclui
    ];

    public static ClaudeModel? Find(string? id) => All.FirstOrDefault(m => m.Id == id);
}
