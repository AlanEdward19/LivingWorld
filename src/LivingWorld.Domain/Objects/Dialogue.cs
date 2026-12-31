using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Objects;

/// <summary>#455 (AD-342): as falas que o jogador escolhe na conversa, como dado do cenário (<c>Social.dialogue</c>). O motor só tem os mecanismos (quando a fala
/// aparece e o que ela dispara); o texto, a ordem e as condições são do catálogo. <c>Max</c>: quantas falas cabem (as teclas 1 a 9). <c>Texts</c>: os motivos
/// das falas que não valem agora (<c>noMoney</c>) e as frases do resultado (<c>repaid</c>, <c>collected</c>, <c>cannotPay</c>), com <c>{actor}</c>, <c>{target}</c> e <c>{coins}</c>.</summary>
public sealed record DialogueRules(int Max, IReadOnlyList<DialogueLineDef> Lines, IReadOnlyDictionary<string, string> Texts);

/// <summary>Uma fala: <c>Say</c> é o que o jogador diz (com <c>{target}</c>, <c>{place}</c>, <c>{title}</c>, <c>{coins}</c>, <c>{relative}</c>). <c>Interaction</c>: a interação social
/// do catálogo que a fala dispara (nula: só conversa). <c>Topic</c>: o estado que faz a fala aparecer, de uma lista fechada do motor (<see cref="DialogueTopics"/>).
/// <c>States</c>: só para quem está num destes estados de relação com o jogador. <c>FromHour</c>/<c>ToHour</c>: só nesta faixa da hora do dia (pode virar a meia-noite).
/// <c>End</c>: a despedida (encerra a conversa depois de dita).</summary>
public sealed record DialogueLineDef(
    string Id, string Say,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Interaction = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Topic = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? States = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? FromHour = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ToHour = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool End = false);

/// <summary>#455: os estados que o motor sabe ler para uma fala aparecer. <c>hungry</c>: a meta de fome do jogador. <c>job</c>: o jogador sem emprego e uma vaga
/// aberta onde a outra pessoa trabalha. <c>owe</c>/<c>owed</c>: a dívida do aperto entre os dois (o jogador deve / devem ao jogador). <c>relative</c>: um parente do
/// jogador, fora da casa dele, que a outra pessoa conhece. <c>quarrel</c>: a última coisa entre os dois a magoou (a interação tira afeto de quem a recebe).
/// <c>favor</c>/<c>favorOwed</c> (#206): a ajuda numa obra sem volta há mais que a carência (a casa dela deve à do jogador / a do jogador deve à dela).</summary>
public static class DialogueTopics
{
    public const string Hungry = "hungry", Job = "job", Owe = "owe", Owed = "owed", Relative = "relative", Quarrel = "quarrel", Favor = "favor", FavorOwed = "favorOwed";

    public static readonly IReadOnlyList<string> All = [Hungry, Job, Owe, Owed, Relative, Quarrel, Favor, FavorOwed];
}
