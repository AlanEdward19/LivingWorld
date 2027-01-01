namespace LivingWorld.Domain.Llm;

/// <summary>#1373: o idioma em que o morador responde a quem joga. Só a fala muda: o contexto, a validação e os efeitos são os mesmos, e nada
/// disto entra no estado do mundo. O idioma vem do pedido e só vale se for um dos conhecidos; qualquer outro texto é português.</summary>
public static class SpeechLanguage
{
    public const string English = "en-US";

    /// <summary>O idioma pedido no cabeçalho <c>Accept-Language</c>; nulo = português, o do jogo.</summary>
    public static string? Of(string? acceptLanguage) =>
        acceptLanguage?.Split(',', ';')[0].Trim().StartsWith("en", StringComparison.OrdinalIgnoreCase) == true ? English : null;

    /// <summary>A ordem que vai ao provedor; nula em português, e o pedido fica igual ao de antes.</summary>
    public static string? Order(string? language) => language == English
        ? "Idioma da fala: quem fala com você joga em inglês. Escreva \"dialogue\" em inglês dos Estados Unidos, natural e falado, mesmo que o que você sabe esteja em português; os nomes próprios ficam como estão."
        : null;
}
