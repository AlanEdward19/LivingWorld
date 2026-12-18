namespace LivingWorld.Api.Visual.Observable;

/// <summary>#557 (AD-396): o ano como o jogador o lê, nos textos que o servidor monta (troca de ofício, diário do jogador). O motor
/// conta os anos já passados desde o começo do mundo (<c>WorldDate.Year</c>: 0 no primeiro ano) e é esse número que a API manda nos
/// campos <c>year</c> do relógio, dos mundos salvos e da ficha; a frase conta como um calendário, a partir de 1, como o mês e o dia.
/// A mesma regra do cliente (<c>client/godot/Scenes/calendar_text.gd</c>). Só apresentação: o motor e os hashes não mudam.</summary>
public static class CalendarText
{
    /// <summary>O número que o primeiro ano do mundo tem na tela.</summary>
    public const long FirstYear = 1;

    /// <summary>O ano mostrado a partir do ano do motor: 0 → 1, 5 → 6.</summary>
    public static long ShownYear(long engineYear) => engineYear + FirstYear;
}
