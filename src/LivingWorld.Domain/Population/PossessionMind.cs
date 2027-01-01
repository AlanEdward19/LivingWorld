using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Population;

/// <summary>#207: como a pessoa presa põe em palavras o que o motor sabe dela. Dado de cenário (<c>Players.Possession.Mind</c>), todo
/// opcional: <see cref="Texts"/> troca frases por chave, <see cref="Words"/> soma palavras a um assunto e <see cref="Plain"/> soma
/// palavras sem fato ao vocabulário. Só apresentação: nada daqui muda o mundo.</summary>
public sealed record PossessionMind
{
    /// <summary>A partir de quanto (0..1) uma emoção da psique é dita.</summary>
    public double FeelingFloor { get; init; } = 0.2;

    /// <summary>Abaixo de quanto (0..100) uma necessidade é dita.</summary>
    public int NeedBelow { get; init; } = 50;

    /// <summary>Abaixo de quanto (0..100) a saúde é sentida como fraqueza.</summary>
    public int WeakBelow { get; init; } = 50;

    /// <summary>Quantas falas da conversa e pensamentos ficam guardados (só na sessão, nunca no mundo).</summary>
    public int Keep { get; init; } = 40;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyDictionary<string, string>? Texts { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyDictionary<string, IReadOnlyList<string>>? Words { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<string>? Plain { get; init; }

    public static readonly PossessionMind Default = new();

    /// <summary>As frases, na voz da pessoa. <c>{name}</c>, <c>{time}</c> e <c>{place}</c> são preenchidos com o estado;
    /// <c>{ele|ela}</c> concorda com o sexo de quem fala.</summary>
    private static readonly SortedDictionary<string, string> DefaultTexts = new(StringComparer.Ordinal)
    {
        ["since"] = "Estou {preso|presa} aqui dentro há {time}.",
        ["objection"] = "Fizeram o meu corpo agir contra {name}.",
        ["objection.any"] = "Fizeram o meu corpo fazer o que eu nunca faria.",
        ["distress.high"] = "Eu não aguento mais isto.",
        ["distress.some"] = "Isto está acabando comigo.",
        ["resist"] = "Eu ainda resisto.",
        ["spent"] = "Já não tenho forças para resistir.",
        ["hunger"] = "Estou com fome.",
        ["thirst"] = "Estou com sede.",
        ["sleep"] = "Estou com sono.",
        ["social"] = "Eu me sinto {sozinho|sozinha}.",
        ["grief"] = "Sinto uma tristeza enorme.",
        ["fear"] = "Estou com medo.",
        ["anger"] = "Estou com raiva.",
        ["joy"] = "Sinto alegria, apesar de tudo.",
        ["shame"] = "Sinto vergonha.",
        ["weak"] = "O meu corpo está fraco, eu sinto.",
        ["spouse"] = "Sou {casado|casada} com {name}.",
        ["child"] = "{name} depende de mim: é da minha família.",
        ["parent"] = "{name} me criou.",
        ["housemate"] = "Moro com {name}.",
        ["spouse.any"] = "Sou {casado|casada}.",
        ["child.any"] = "A minha família depende de mim.",
        ["parent.any"] = "Ainda tenho a família que me criou.",
        ["housemate.any"] = "Eu não moro só.",
        ["home"] = "A minha casa fica em {place}.",
        ["secret.love"] = "Gosto muito de {name}, e nunca contei a ninguém.",
        ["want.body"] = "Quero o meu corpo de volta.",
        ["want.stop"] = "Quero que isto pare.",
        ["order.against"] = "Não! {name}, não! Não sou eu que faço isto.",
        ["order.against.any"] = "Não! Eu nunca faria isto.",
        ["order.relief"] = "Ao menos disto eu precisava.",
        ["order.habit"] = "Isto eu faria por minha vontade.",
        ["order.other"] = "Não fui eu que quis isto.",
        ["unsure"] = "Não sei dizer. Daqui de dentro eu só sei o que sinto.",
        ["time.now"] = "pouco tempo",
        ["time.hours"] = "{time} horas",
        ["time.hour"] = "uma hora",
        ["time.day"] = "um dia",
        ["time.days"] = "{time} dias",
    };

    /// <summary>As palavras de cada assunto, sem acento: dizer uma delas é afirmar aquele fato. Cada uma é o começo da palavra; com <c>=</c>
    /// na frente, a palavra inteira ("=casa" não é "casada"). O que o fato nega ("não moro só", "já não resisto") fica fora daqui.</summary>
    private static readonly SortedDictionary<string, string[]> DefaultWords = new(StringComparer.Ordinal)
    {
        ["hunger"] = ["fome", "famint", "=comer", "comida"],
        ["thirst"] = ["sede", "sedent", "beber", "agua"],
        ["sleep"] = ["sono", "sonolent", "dormir", "cansad", "cansac", "descansar"],
        ["social"] = ["sozinh", "solidao", "companhia"],
        ["grief"] = ["trist", "luto", "chor", "saudade"],
        ["fear"] = ["medo", "pavor", "assustad", "apavorad", "terror"],
        ["anger"] = ["raiva", "furios", "furia", "odio", "irritad"],
        ["joy"] = ["alegr", "feliz", "contente"],
        ["shame"] = ["vergonh", "envergonhad", "culpa"],
        ["weak"] = ["fraco", "fraca", "fraqu"],
        ["spouse"] = ["casad", "casamento"],
        ["child"] = ["famili"],
        ["parent"] = ["famili"],
        ["housemate"] = ["famili"],
        ["home"] = ["=casa", "=lar"],
        ["resist"] = ["resist", "=lutar", "=lutando"],
        ["spent"] = ["exaust", "esgotad"],
        ["since"] = ["=preso", "=presa", "prisao"],
        ["distress.high"] = ["sofr", "=dor", "=dores", "=doi"],
        ["distress.some"] = ["sofr", "=dor", "=dores", "=doi"],
    };

    /// <summary>Palavras que perguntam por um assunto mas não dizem que ele existe: "comida" responde pela fome, e "tenho comida" não é fome.</summary>
    private static readonly HashSet<string> AskOnly = new(StringComparer.Ordinal)
        { "=comer", "comida", "beber", "agua", "dormir", "descansar", "companhia", "luto", "saudade", "chor", "culpa" };

    /// <summary>Os assuntos de que só a frase exata do motor fala: parentesco, casa e prazo. Uma palavra trocada já é outro fato.</summary>
    private static readonly HashSet<string> ExactTopics = new(StringComparer.Ordinal) { "spouse", "child", "parent", "housemate", "home", "since", "secret.love" };

    /// <summary>Palavras simples que tocam prazo, lugar, o que ela quer ou a ordem que o corpo cumpriu: com elas, também só a frase exata.</summary>
    private static readonly HashSet<string> ExactWords = Set("""
        há tempo desde hoje longe perto fora lugar quero queria querer corpo faria fiz fez faço feito fui agir precisava vontade ordem ordens
        obedeço obedece obedecer consinto aceito aceitar tomou tirou mando controlo controla
        """);

    /// <summary>As poucas palavras que cercam um assunto quando a pessoa o diz a seu modo ("ainda sinto muito medo aqui dentro").</summary>
    private static readonly HashSet<string> Frame = Set("eu me estou sinto tenho muito muita ainda aqui dentro com de e um uma o a sim ah oh ai");

    /// <summary>Quem sente é ela: sem uma destas palavras, o assunto solto não diz de quem é.</summary>
    private static readonly HashSet<string> Self = Set("eu estou sinto tenho");

    private static HashSet<string> Set(string words) =>
        words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Fold).ToHashSet(StringComparer.Ordinal);

    /// <summary>A palavra toca algum assunto do estado (com fato ou não)?</summary>
    public bool Touches(string folded) => ExactWords.Contains(folded) || Topics.Any(t => WordsOf(t).Any(stem => Matches(stem, folded)));

    public static bool Frames(string folded) => Frame.Contains(folded);

    /// <summary>A frase dita a seu modo só afirma os assuntos <paramref name="known"/>, em primeira pessoa e com as palavras permitidas?</summary>
    public bool Affirms(IReadOnlyList<string> words, IReadOnlySet<string> known) => words.Any(Self.Contains)
        && words.All(w => Frame.Contains(w) || !ExactWords.Contains(w)
            && known.Any(t => !ExactTopics.Contains(t) && WordsOf(t).Any(stem => !AskOnly.Contains(stem) && Matches(stem, w))));

    /// <summary>As palavras que não afirmam fato nenhum do mundo: sem gente ("alguém"), sem prazo ("dias") e sem o que se viu ou aconteceu
    /// ("vi", "entrou"). O texto que usa outra é recusado.</summary>
    private const string DefaultPlain = """
        a à ao aos as às o os um uma uns umas de do da dos das em no na nos nas num numa por pelo pela pelos pelas para pra pro com sem sob
        sobre até desde contra e ou mas nem que se porque pois como quando onde quem qual quais quanto porquê então assim também
        só somente apenas mais menos muito muita pouco pouca tão tanto tanta tudo nada algo ninguém cada outro outra mesmo mesma
        próprio própria todo toda ainda já agora hoje sempre nunca jamais talvez aqui ali aí lá cá dentro fora perto longe antes depois
        enquanto eu você me mim comigo te ti contigo ele ela eles elas nós lhe se si isso isto esse essa este esta esses essas estes estas
        aquilo aquele aquela meu minha meus minhas seu sua seus suas teu tua não sim oh ah ai ei hum
        é era és sou somos são foi fui ser sendo seja está estou estar estava esteja tem tenho ter tinha tenha há haver
        vai vou ir vá volta voltar volte devolva devolver devolve pare parar para parem deixa deixar deixe solta soltar solte
        larga largar largue quero quer querer queria queira posso pode poder possa podia consigo consegue conseguir preciso precisa
        precisar precisava devo deve dever sei sabe saber soube saiba sinto sente sentir senti vejo vê ver veja ouço ouve ouvir
        ouça escuto escuta escutar escute olho olha olhar olhe digo diz dizer diga falo fala falar fale 
        respondo responder responda pergunto pergunta perguntar pergunte peço pede pedir peça imploro implorar suplico faço faz fazer fez
        fiz faça faria fazendo feito agir penso pensa pensar pense entendo entende entender entenda acredito acreditar lembro lembrar
        esqueço esquecer espero esperar espere fico fica ficar fique continuo continua continuar continue consinto aceito aceitar
        obedeço obedece obedecer mando manda mandar mande controlo controla controlar controle uso usa usar use tomou tomar tirou tirar
        tire existo importo importa importar
        corpo mente voz boca mãos mão olhos cabeça pés pernas braços coração vontade vida escolha escolher ordem ordens
        nome vez vezes tempo momento coisa coisas jeito lugar silêncio escuro resposta
        daqui dali daí dele dela deles delas desse dessa deste desta nesse nessa neste nesta nele nela disto disso nisto nisso daquilo naquilo
        favor obrigado obrigada desculpe perdão socorro ajude difícil fácil certo errado possível impossível estranho estranha
        apesar mesmo aliás enfim logo grande pequeno enorme
        """;

    /// <summary>#859: perguntado com estas palavras, o assunto se responde com sim ou não? Parentesco, casa e prazo, não; nem "tem comida?", que pergunta outra coisa.</summary>
    public bool YesOrNo(string topic, IReadOnlyList<string> words) => !ExactTopics.Contains(topic) && !words.Any(ExactWords.Contains)
        && !WordsOf(topic).Any(stem => AskOnly.Contains(stem) && words.Any(w => Matches(stem, w)));

    /// <summary>A frase de uma chave (a do cenário, senão a padrão).</summary>
    public string Text(string key) => Texts is { } own && own.TryGetValue(key, out var said) ? said : DefaultTexts[key];

    /// <summary>As palavras de um assunto: as padrão mais as do cenário.</summary>
    public IEnumerable<string> WordsOf(string topic) =>
        (DefaultWords.TryGetValue(topic, out var known) ? known : []).Concat(Words is { } own && own.TryGetValue(topic, out var more) ? more.Select(Fold) : []);

    [JsonIgnore] public IEnumerable<string> Topics => DefaultWords.Keys;

    /// <summary>A palavra <paramref name="folded"/> é do assunto da raiz <paramref name="stem"/>?</summary>
    public static bool Matches(string stem, string folded) =>
        stem.StartsWith('=') ? string.Equals(stem[1..], folded, StringComparison.Ordinal) : folded.StartsWith(stem, StringComparison.Ordinal);

    /// <summary>O vocabulário sem fato, sem acento.</summary>
    public HashSet<string> PlainWords() =>
        (Plain ?? []).Concat(DefaultPlain.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Select(Fold).ToHashSet(StringComparer.Ordinal);

    /// <summary>Minúsculas e sem acento: "Não" e "nao" são a mesma palavra.</summary>
    public static string Fold(string text)
    {
        var plain = new StringBuilder(text.Length);
        foreach (char c in text.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) plain.Append(char.ToLowerInvariant(c));
        return plain.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>Valida na borda: o erro cita o campo.</summary>
    public Result<Unit> Validate()
    {
        const string at = "Players.Possession.Mind";
        if (double.IsNaN(FeelingFloor) || FeelingFloor is < 0 or > 1) return Result<Unit>.Fail($"{at}.FeelingFloor: de 0 a 1");
        if (NeedBelow is < 0 or > 100) return Result<Unit>.Fail($"{at}.NeedBelow: de 0 a 100");
        if (WeakBelow is < 0 or > 100) return Result<Unit>.Fail($"{at}.WeakBelow: de 0 a 100");
        if (Keep is < 1 or > 400) return Result<Unit>.Fail($"{at}.Keep: de 1 a 400");
        foreach (var (key, text) in Texts ?? new Dictionary<string, string>())
        {
            if (!DefaultTexts.TryGetValue(key, out var original)) return Result<Unit>.Fail($"{at}.Texts.{key}: chave desconhecida");
            if (string.IsNullOrWhiteSpace(text)) return Result<Unit>.Fail($"{at}.Texts.{key}: vazio");
            foreach (string slot in (string[])["{name}", "{time}", "{place}"])
                if (text.Contains(slot, StringComparison.Ordinal) && !original.Contains(slot, StringComparison.Ordinal))
                    return Result<Unit>.Fail($"{at}.Texts.{key}: {slot} não existe nesta frase");
        }
        foreach (var (topic, words) in Words ?? new Dictionary<string, IReadOnlyList<string>>())
        {
            if (!DefaultWords.ContainsKey(topic)) return Result<Unit>.Fail($"{at}.Words.{topic}: assunto desconhecido");
            if (words is null || words.Any(w => string.IsNullOrWhiteSpace(w) || w.Trim() == "=")) return Result<Unit>.Fail($"{at}.Words.{topic}: palavra vazia");
        }
        if (Plain?.Any(string.IsNullOrWhiteSpace) == true) return Result<Unit>.Fail($"{at}.Plain: palavra vazia");
        return Result<Unit>.Ok(Unit.Value);
    }
}
