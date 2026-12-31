using System.Text.Json.Serialization;
using LivingWorld.Api.Visual.Observable;

namespace LivingWorld.Api.Visual.Events;

/// <summary>#1465: o acontecimento contado: a frase com quem, o quê e onde, sem a hora. Campo novo e opcional: quem não o conhece segue com o rótulo.</summary>
/// <param name="Text">A frase inteira.</param>
/// <param name="Topic">O assunto: <c>familia</c>, <c>trabalho</c>, <c>crime</c>, <c>clima</c>, <c>poderes</c> ou <c>cidade</c>.</param>
/// <param name="Weight">Quanto importa, de 0 a 100.</param>
/// <param name="Group">Os de mesmo grupo se juntam numa frase só.</param>
/// <param name="Many">A frase de vários do grupo, com <c>{n}</c> no lugar da conta.</param>
public sealed record EventTold(string Text, string Topic, int Weight, string Group, string Many)
{
    /// <summary>Miudeza: vem recolhida.</summary>
    public bool Small { get; init; }

    /// <summary>Quantos iguais desta mesma hora esta linha reúne (só miudeza). Ausente = um só.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Count { get; init; }

    /// <summary>As pessoas que a frase diz, na ordem; clicar leva à primeira. Ausente quando não diz nenhuma.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ValueList<long>? People { get; init; }

    /// <summary>Só nas notícias do personagem: como ele soube («Você viu», «Dunela lhe contou»).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Source { get; init; }
}
