using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Population;

/// <summary>#209, revista na #1462: o que quem possui alcança da mente da pessoa (<see cref="Access"/>) e o que custa errar um nome em voz alta. Vale em
/// todo mundo, com ou sem o bloco (<c>Players.Possession.Knowledge</c>): ele só troca os números e as frases. Quem conduz o personagem próprio sabe tudo o que ele
/// sabe. Os números são escolhas do modelo.</summary>
public sealed record PossessionKnowledge
{
    /// <summary>Desvio de chamar alguém pelo nome errado: quem foi chamado sempre repara.</summary>
    public double NameDeviation { get; init; } = 25;

    /// <summary>Da adivinhação que saiu na #1462 (porta, ofício e nomes a escolher): lidos do mundo salvo antes, sem efeito.</summary>
    public double HomeDeviation { get; init; } = 20;
    public double CraftDeviation { get; init; } = 20;
    public int NameChoices { get; init; } = 3;

    /// <summary>#1462: desvio de tratar mal, por palavra ou gesto, alguém de quem a pessoa gosta. Quinze, como fugir da rotina: escolha do modelo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? HarshDeviation { get; init; }

    [JsonIgnore] public double HarshAmount => HarshDeviation ?? 15;

    /// <summary>#1462: as contas do acesso; ausente, as do modelo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MindAccessRules? Access { get; init; }

    private static readonly MindAccessRules ModelAccess = new();

    [JsonIgnore] public MindAccessRules AccessRules => Access ?? ModelAccess;

    /// <summary>As regras do modelo, para o mundo sem o bloco.</summary>
    public static readonly PossessionKnowledge Default = new();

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
        ["you"] = "você",
        ["nameRight"] = "{target} respondeu pelo nome",
        ["nameWrong"] = "{target} estranhou ser chamado de {name}: \"Sou {target}, {actor}. Está tudo bem?\"",
        ["toldHome"] = "{actor} cedeu e lembrou onde mora",
        ["toldName"] = "{actor} cedeu e lembrou um nome: {name}",
        ["level.surface"] = "Superfície",
        ["level.memories"] = "Lembranças soltas",
        ["level.most"] = "Memória quase toda",
        ["level.open"] = "Mente aberta",
        ["reach.surface"] = "Só o que se vê e se ouve",
        ["reach.memories"] = "A família e a casa",
        ["reach.most"] = "Quem {actor} conhece e o que faz",
        ["reach.open"] = "Tudo, inclusive os segredos",
        ["unreached"] = "Você ainda não alcança esta lembrança",
        ["how"] = "Precisa de {level}: fique mais tempo no corpo ou vasculhe a memória de {actor}",
        ["how.open"] = "Os segredos só vêm se {actor} ceder de vez",
        ["explain"] = "Quem convive com {actor} pode estranhar se você fugir do jeito de sempre",
        ["odd"] = "Não é do jeito de {actor}",
        ["odd.strike"] = "quem convive vai estranhar um golpe",
        ["odd.harsh"] = "há carinho entre {actor} e {target}",
        ["odd.ask"] = "{actor} já sabe este nome",
        ["why.routine"] = "a esta hora {actor} costuma fazer outra coisa",
        ["why.strike"] = "{actor} não sai batendo nos outros",
        ["why.order"] = "{actor} nunca faria uma coisa dessas",
        ["why.name"] = "errou um nome que {actor} sabe",
        ["why.ask"] = "perguntou um nome que {actor} já sabe",
        ["why.harsh"] = "tratou mal alguém de quem {actor} gosta",
        ["why.told"] = "ouviu em casa que {actor} anda diferente",
        ["say.routine"] = "{actor}? A esta hora, aqui?",
        ["say.strike"] = "O que deu em você, {actor}?",
        ["say.order"] = "Você nunca faria isso, {actor}.",
        ["say.name"] = "Errou meu nome. Está tudo bem, {actor}?",
        ["say.ask"] = "Você sabe o meu nome, {actor}.",
        ["say.harsh"] = "Por que falou assim, {actor}?",
        ["say.told"] = "Dizem que você anda diferente, {actor}.",
        ["suspicion.none"] = "Ninguém desconfia",
        ["suspicion.wary"] = "Desconfiado",
        ["suspicion.almost"] = "Quase certo",
        ["suspicion.sure"] = "Certo da possessão",
        ["after.none"] = "Se estranharem muito, vão comentar em casa",
        ["after.wary"] = "{target} já comenta em casa; mais um pouco e começa a crer em possessão",
        ["after.almost"] = "Se tiver certeza, {target} pode ajudar {actor} a resistir, vigiar você ou atacar",
        ["after.sure"] = "{target} já reage: ajuda {actor} a resistir, vigia ou ataca",
        ["usual.work"] = "A esta hora {actor} costuma trabalhar",
        ["usual.sleep"] = "A esta hora {actor} costuma dormir",
        ["usual.eat"] = "A esta hora {actor} costuma comer",
        ["usual.socialize"] = "A esta hora {actor} costuma ver gente",
        ["how.beyond"] = "Precisa de {level}, e este modo de possuir não chega lá: só se {actor} ceder de vez",
        ["how.swap"] = "{actor} não está aqui para lembrar: o corpo só guarda os hábitos",
    };

    /// <summary>Frases da adivinhação que saiu: o mundo antigo que as troca segue abrindo.</summary>
    private static readonly HashSet<string> Retired =
        ["someone", "enterHome", "homeRight", "homeWrong", "ringOwn", "craftRight", "craftWrong", "craftUnknown", "toldCraft"];

    public string Text(string key) => Texts?.GetValueOrDefault(key) ?? Phrases[key];

    /// <summary>Valida na borda; o erro cita o campo.</summary>
    public Result<Unit> Validate()
    {
        const string at = "Players.Possession.Knowledge.";
        foreach (var (name, value) in new[] { (nameof(NameDeviation), NameDeviation), (nameof(HomeDeviation), HomeDeviation), (nameof(CraftDeviation), CraftDeviation), (nameof(HarshDeviation), HarshAmount) })
            if (!(value is >= 0 and <= 1000)) return Result<Unit>.Fail($"{at}{name}: deve estar entre 0 e 1000");
        if (NameChoices is < 2 or > 6) return Result<Unit>.Fail($"{at}{nameof(NameChoices)}: deve estar entre 2 e 6");
        if (Greetings?.Any(string.IsNullOrWhiteSpace) == true) return Result<Unit>.Fail($"{at}{nameof(Greetings)}: palavra vazia");
        foreach (var key in Texts?.Keys.Order(StringComparer.Ordinal) ?? Enumerable.Empty<string>())
            if (!Phrases.ContainsKey(key) && !Retired.Contains(key)) return Result<Unit>.Fail($"{at}{nameof(Texts)}.{key}: frase desconhecida");
        if (Access?.Problem() is { } wrong) return Result<Unit>.Fail($"{at}{nameof(Access)}.{wrong}");
        return Result<Unit>.Ok(Unit.Value);
    }
}
