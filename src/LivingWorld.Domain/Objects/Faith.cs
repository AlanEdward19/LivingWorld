using System.Text.Json.Serialization;
using LivingWorld.Domain.Population;

namespace LivingWorld.Domain.Objects;

/// <summary>#305: a fé de cada pessoa como dado do cenário (bloco <c>Faith</c>). O nível (0 a 100) nasce do caráter: <c>Base</c>, mais o peso de cada traço (<c>Traits</c>, peso × (traço − 50)/50), mais <c>PerYear</c> por
/// ano de vida acima de <c>FromAge</c>, mais um sorteio fixo da pessoa de até <c>Jitter</c> para cada lado. O que ela vive o desloca (<c>Practices</c>: id do uso, do passatempo ou da interação → pontos; <c>witness</c>: ver um dom;
/// <c>relief</c>: ser aliviada por um) e o deslocamento volta <c>DriftPerDay</c> pontos por dia ao que o caráter pede. Cada prática
/// rende menos quanto mais a pessoa já se deslocou no mesmo sentido, até nada em <c>ShiftMax</c>: o hábito mantém a fé, não a leva ao teto (nulo: sem isso, como nos mundos salvos antes dele). <c>Levels</c>: como a tela chama cada faixa. O código não conhece religião nenhuma: só lê números.</summary>
public sealed record FaithRules(
    double Base, double Jitter, IReadOnlyDictionary<string, double> Traits, double PerYear, int FromAge, double DriftPerDay,
    IReadOnlyDictionary<string, double> Practices, IReadOnlyList<FaithLevel> Levels,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? ShiftMax = null)
{
    public const string Witness = "witness", Relief = "relief";

    /// <summary>Os pesos em lista, na ordem do dado: a fé é lida a cada despertar, e percorrer o dicionário aloca um enumerador por leitura.</summary>
    [JsonIgnore] public KeyValuePair<string, double>[] Weights { get; } = [.. Traits];
}

/// <summary>Uma faixa da fé: do nível <c>From</c> em diante a tela a chama de <c>Label</c> (<c>LabelFemale</c> para a mulher).</summary>
public sealed record FaithLevel(double From, string Label, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LabelFemale = null)
{
    public string LabelFor(Sex sex) => Gendered.Pick(Label, LabelFemale, sex);
}

/// <summary>#305: a interação social que usa um dom (o poder <c>Power</c> do bloco <c>Extraordinary</c>) em quem está doente. <c>By</c>: quem porta o dom, <c>actor</c> (oferece) ou <c>target</c> (é procurado); o outro é o
/// doente. A interação só aparece no menu de quem tem alguém com o dom à frente, e vale para jogador e NPC pela mesma regra; o uso paga o custo do poder.
/// Quem ninguém conduz decide com a vontade <c>Will</c> (0 a 100, os termos da aceitação do ponto de vista de quem começa), uma vez por doença, com o sintoma em <c>FeltAbove</c> ou mais.
/// <c>VisitM</c> (só <c>target</c>): o doente sai para a casa de quem tem o dom a até essa distância, porta a porta; 0 = só quem está ao alcance. <c>Texts</c>: os motivos de não valer agora
/// (<c>notSick</c>, <c>eased</c>, <c>resting</c>, <c>tired</c>).</summary>
public sealed record SocialGift(
    string Power, string By, SocialAccept Will, double FeltAbove, double VisitM, IReadOnlyDictionary<string, string> Texts)
{
    public const string Actor = "actor", Target = "target";
    public static readonly IReadOnlyList<string> TextKeys = ["notSick", "eased", "resting", "tired"];
}
