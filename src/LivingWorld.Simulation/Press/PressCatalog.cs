using System.Text.Json;
using LivingWorld.Domain.Press;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Press;

/// <summary>Uma frase nas duas línguas do jogo.</summary>
public sealed record PressText(string Pt, string En);

/// <summary>#1566: um assunto: o peso, o tom (<c>grave</c>, <c>odd</c> = o que espanta, <c>soft</c> = a vida comum) e as frases.</summary>
public sealed record PressTopic(int Weight, string Tone, PressText Title, PressText Body)
{
    public const string Grave = "grave", Odd = "odd";

    public PressText? Suspect { get; init; }

    /// <summary>Outros jeitos de contar o mesmo, para a mesma manchete não sair todo dia.</summary>
    public IReadOnlyList<PressPiece> Also { get; init; } = [];

    private IReadOnlyList<PressPiece>? _ways;

    internal IReadOnlyList<PressPiece> Ways => _ways ??= [new PressPiece(Title, Body), .. Also];

    /// <summary>Assunto que só o povo escondido conta.</summary>
    public bool Folk { get; init; }
}

public sealed record PressStyle(IReadOnlyDictionary<string, int> Weights, PressText Open)
{
    /// <summary>As frases que este meio diz do jeito dele: o arauto não é «este jornal».</summary>
    public IReadOnlyDictionary<string, PressText> Lines { get; init; } = new Dictionary<string, PressText>();

    /// <summary>A voz própria: os modos de contar que tomam o lugar dos comuns nesses assuntos.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<PressPiece>> Voice { get; init; } = new Dictionary<string, IReadOnlyList<PressPiece>>();
}

/// <summary>#1566: as palavras da imprensa (<c>scenarios/catalog/press.json</c>). Nenhuma frase mora no código nem no estado do mundo.</summary>
public sealed record PressWords(IReadOnlyDictionary<string, PressTopic> Topics, IReadOnlyDictionary<string, PressStyle> Styles,
    IReadOnlyDictionary<string, PressText> Who, IReadOnlyDictionary<string, PressText> Lines, IReadOnlyDictionary<string, PressText> Words)
{
    private static readonly Lazy<PressWords> Data = new(() => HomeLifeLoader.Embedded("press")?["Press"].Deserialize<PressWords>(new JsonSerializerOptions(JsonSerializerDefaults.Web))
        ?? throw new InvalidOperationException("catálogo press ausente"));

    public static PressWords Default => Data.Value;

    /// <summary>Os modos de contar este assunto neste jornal.</summary>
    internal IReadOnlyList<PressPiece> Ways(PressOutlet outlet, string topic) => Styles[outlet.Style].Voice.TryGetValue(topic, out var own) ? own : Topics[topic].Ways;

    /// <summary>O peso do assunto neste jornal: o do cenário, o do jeito dele ou o do catálogo.</summary>
    public int WeightOf(PressRules rules, PressOutlet outlet, string topic) =>
        rules.Weights?.TryGetValue(topic, out int set) == true ? set : Styles[outlet.Style].Weights.TryGetValue(topic, out int own) ? own : Topics[topic].Weight;
}
