namespace LivingWorld.Domain.Naming;

/// <summary>#61, dado de cenário (bloco opcional <c>EmergentNames</c>): cada cultura dá o seu nome ao que nasceu no mundo quando o conhece, e
/// ter palavra para a coisa ajuda a ensiná-la. Sem o bloco ninguém dá nome a nada e se ensina como antes.</summary>
public sealed record EmergentNameRules
{
    public bool Enabled { get; init; } = true;

    /// <summary>Quanto se perde ao aprender uma coisa para a qual o povo de quem aprende não tem palavra, em milésimos da fidelidade.</summary>
    public int NoWordLossPm { get; init; } = 200;

    /// <summary>Quanto se perde quando os dois lados a chamam por nomes diferentes, em milésimos da fidelidade.</summary>
    public int OtherWordLossPm { get; init; } = 60;

    /// <summary>O primeiro campo fora do limite (nulo = válido).</summary>
    public string? Validate()
    {
        if (NoWordLossPm is < 0 or > 900) return $"{nameof(NoWordLossPm)}: de 0 a 900";
        if (OtherWordLossPm < 0 || OtherWordLossPm > NoWordLossPm) return $"{nameof(OtherWordLossPm)}: de 0 a {nameof(NoWordLossPm)}";
        return null;
    }
}
