using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Objects;

/// <summary>#455 (AD-342): as falas que o jogador escolhe na conversa, como dado do cenário (<c>Social.dialogue</c>). O motor só tem os mecanismos (quando a fala
/// aparece e o que ela dispara); o texto, a ordem e as condições são do catálogo. <c>Max</c>: quantas falas cabem (as teclas 1 a 9). <c>Texts</c>: os motivos
/// das falas que não valem agora (<c>noMoney</c>) e as frases do resultado (<c>repaid</c>, <c>collected</c>, <c>cannotPay</c>), com <c>{actor}</c>, <c>{target}</c> e <c>{coins}</c>.
/// #1462: <c>Front</c>: quantas aparecem de saída, com a despedida; as outras ficam em "mais" (nulo: o do modelo, <see cref="ModelFront"/>).</summary>
public sealed record DialogueRules(int Max, IReadOnlyList<DialogueLineDef> Lines, IReadOnlyDictionary<string, string> Texts,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Front = null)
{
    public const int ModelFront = 5;
}

/// <summary>Uma fala: <c>Say</c> é o que o jogador diz (com <c>{target}</c>, <c>{place}</c>, <c>{title}</c>, <c>{coins}</c>, <c>{relative}</c>). <c>Interaction</c>: a interação social
/// do catálogo que a fala dispara (nula: só conversa). <c>Topic</c>: o estado que faz a fala aparecer, de uma lista fechada do motor (<see cref="DialogueTopics"/>).
/// <c>States</c>: só para quem está num destes estados de relação com o jogador. <c>FromHour</c>/<c>ToHour</c>: só nesta faixa da hora do dia (pode virar a meia-noite).
/// <c>End</c>: a despedida (encerra a conversa depois de dita). #1462: <c>Regard</c>: o que a fala muda no apreço da outra pessoa por quem fala, uma vez por hora do par.</summary>
public sealed record DialogueLineDef(
    string Id, string Say,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Interaction = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Topic = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? States = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? FromHour = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ToHour = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool End = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double Regard = 0);

/// <summary>#455: os estados que o motor sabe ler para uma fala aparecer. <c>hungry</c>: a meta de fome do jogador. <c>job</c>: o jogador sem emprego e uma vaga
/// aberta onde a outra pessoa trabalha. <c>owe</c>/<c>owed</c>: a dívida do aperto entre os dois (o jogador deve / devem ao jogador). <c>relative</c>: um parente do
/// jogador, fora da casa dele, que a outra pessoa conhece. <c>quarrel</c>: a última coisa entre os dois a magoou (a interação tira afeto de quem a recebe).
/// #1462: <c>stranger</c>: os dois ainda não se conhecem. <c>known</c>: conhecem-se. <c>forgot</c>: o corpo a conhece e quem o possui não alcança o nome. <c>home</c>: moram
/// juntos. <c>friend</c>: ela gosta do jogador. <c>working</c>: ela está trabalhando. <c>grieving</c>, <c>upset</c>: ela sente luto, ou medo ou raiva. <c>ill</c>: ela está
/// fraca. <c>children</c>: os dois são crianças.
/// <c>favor</c>/<c>favorOwed</c> (#206): a ajuda numa obra sem volta há mais que a carência (a casa dela deve à do jogador / a do jogador deve à dela)</summary>
public static class DialogueTopics
{
    public const string Hungry = "hungry", Job = "job", Owe = "owe", Owed = "owed", Relative = "relative", Quarrel = "quarrel",
        Stranger = "stranger", Known = "known", Forgot = "forgot", Home = "home", Friend = "friend", Working = "working", Grieving = "grieving", Upset = "upset", Ill = "ill", Children = "children",
        Favor = "favor", FavorOwed = "favorOwed";

    /// <summary>#1462: o fundo da conversa: não passa na frente das falas que o momento pediu.</summary>
    public static readonly IReadOnlySet<string> Background = new HashSet<string> { Friend, Working };

    public static readonly IReadOnlyList<string> All = [Hungry, Job, Owe, Owed, Relative, Quarrel, Stranger, Known, Forgot, Home, Friend, Working, Grieving, Upset, Ill, Children, Favor, FavorOwed];
}
