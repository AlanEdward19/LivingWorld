using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Population;

/// <summary>#209: quem possui não sabe o que a pessoa saberia (os nomes de quem ela conhece, qual é a casa dela, o que ela faz no
/// ofício). Dado de cenário (<c>Players.Possession.Knowledge</c>); ausente, a regra não existe e o mundo tem os bytes de antes. Cada
/// lacuna que aparece é um desvio, na escala de <see cref="PossessionRules.ConcludeAt"/>. Os números são escolhas do modelo.</summary>
public sealed record PossessionKnowledge
{
    /// <summary>Desvio de chamar alguém pelo nome errado: quem foi chamado sempre repara.</summary>
    public double NameDeviation { get; init; } = 25;

    /// <summary>Desvio de errar a casa: entrar na dos outros como se fosse a sua, ou tocar a campainha da própria.</summary>
    public double HomeDeviation { get; init; } = 20;

    /// <summary>Desvio de fazer no trabalho o que não é o ofício da pessoa.</summary>
    public double CraftDeviation { get; init; } = 20;

    /// <summary>Quantos nomes a conversa oferece para quem não sabe o certo (o certo entre eles).</summary>
    public int NameChoices { get; init; } = 3;

    /// <summary>Frases do cenário ({target}, {actor}, {name}); a chave ausente usa a do modelo (<see cref="Text"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, string>? Texts { get; init; }

    /// <summary>#707: saudações e tratamentos que vêm antes do nome de quem se chama ("bom dia, Ana", "oi Ana"), no texto livre da conversa.
    /// Somam às do modelo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Greetings { get; init; }

    private static readonly string[] CommonGreetings =
    [
        "oi", "olá", "opa", "ei", "alô", "ó", "bom dia", "boa tarde", "boa noite", "e aí", "fala", "salve", "tchau", "adeus", "até logo", "até mais",
        "obrigado", "obrigada", "valeu", "desculpe", "desculpa", "escuta", "olha", "querido", "querida", "seu", "dona", "senhor", "senhora",
    ];

    public IEnumerable<string> AllGreetings() => CommonGreetings.Concat(Greetings ?? []);

    private static readonly IReadOnlyDictionary<string, string> Phrases = new Dictionary<string, string>
    {
        ["someone"] = "Alguém que {actor} conhece",
        ["you"] = "você",
        ["nameRight"] = "{target} respondeu pelo nome",
        ["nameWrong"] = "{target} estranhou ser chamado de {name}: \"Sou {target}, {actor}. Está tudo bem?\"",
        ["enterHome"] = "Entrar como quem mora aqui",
        ["homeRight"] = "É a casa de {actor}",
        ["homeWrong"] = "Não é a casa de {actor}",
        ["ringOwn"] = "{actor} tocou a campainha da própria casa",
        ["craftRight"] = "É o ofício de {actor}",
        ["craftWrong"] = "Não é isso que {actor} faz aqui",
        ["craftUnknown"] = "você não sabe o que {actor} faz no trabalho: vá até lá e escolha o serviço",
        ["toldHome"] = "{actor} cedeu e lembrou onde mora",
        ["toldCraft"] = "{actor} cedeu e lembrou o que faz no trabalho",
        ["toldName"] = "{actor} cedeu e lembrou um nome: {name}",
    };

    public string Text(string key) => Texts?.GetValueOrDefault(key) ?? Phrases[key];

    /// <summary>Valida na borda; o erro cita o campo.</summary>
    public Result<Unit> Validate()
    {
        const string at = "Players.Possession.Knowledge.";
        foreach (var (name, value) in new[] { (nameof(NameDeviation), NameDeviation), (nameof(HomeDeviation), HomeDeviation), (nameof(CraftDeviation), CraftDeviation) })
            if (!(value is >= 0 and <= 1000)) return Result<Unit>.Fail($"{at}{name}: deve estar entre 0 e 1000");
        if (NameChoices is < 2 or > 6) return Result<Unit>.Fail($"{at}{nameof(NameChoices)}: deve estar entre 2 e 6");
        if (Greetings?.Any(string.IsNullOrWhiteSpace) == true) return Result<Unit>.Fail($"{at}{nameof(Greetings)}: palavra vazia");
        foreach (var key in Texts?.Keys.Order(StringComparer.Ordinal) ?? Enumerable.Empty<string>())
            if (!Phrases.ContainsKey(key)) return Result<Unit>.Fail($"{at}{nameof(Texts)}.{key}: frase desconhecida");
        return Result<Unit>.Ok(Unit.Value);
    }
}
