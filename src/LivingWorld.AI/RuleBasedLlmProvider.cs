using System.Globalization;
using System.Text;
using LivingWorld.Domain.Llm;

namespace LivingWorld.AI;

/// <summary>#237: o provider de "jogo sem LLM". Monta a fala do NPC por regra, só a partir do que o motor já sabe
/// (<see cref="NpcDialogueState"/>: necessidade mais urgente, saúde, afeto por quem fala, temperamento; crenças do próprio
/// NPC) e da intenção da fala do jogador (saudação, novidade, pedido de ajuda, oferta, despedida). Determinístico (sem
/// relógio nem Random: a variação vem de um hash estável do contexto), nunca ecoa o jogador, nunca chama rede e não afirma
/// nada que o motor não saiba (rules/llm-boundary.md). Quem tem uma LLM de verdade usa <c>LLM_PROVIDER=ollama</c>.</summary>
public sealed class RuleBasedLlmProvider : ILlmProvider
{
    public Task<LlmResponse> GetResponseAsync(LlmContext context, CancellationToken cancellationToken = default)
    {
        string heard = SpeechCues.Heard(context.PlayerUtterance, context.Language); // #1373: as regras procuram palavras em português
        var kind = Classify(heard);
        var state = context.State;
        ulong variety = StableHash(context.NpcKnowledgeSummary + context.PlayerUtterance + (context.RelevantMemories?.Count ?? 0) + context.SessionId);

        bool warm = state is not null && (state.Affection >= 40 || state.Relation == "spouse" || (state.Agreeableness >= 70 && (state.Affection is null || state.Affection >= 10)));
        string? need = state?.UrgentNeed;
        bool unwell = state is not null && state.Health < 40;

        string dialogue = kind switch
        {
            Kind.Farewell => Pick(variety, warm
                ? ["Até logo! Passe aqui de novo.", "Vá com cuidado, e volte para conversarmos."]
                : ["Passe bem.", "Até mais, e cuide-se.", "Vá em paz."]),
            Kind.Offer => OfferReply(variety, need, unwell, warm),
            Kind.Help => HelpReply(variety, need, unwell, warm, state?.Altruism ?? 50),
            Kind.News => NewsReply(variety, need, unwell, context.BeliefFacts, state?.Relation == "spouse"),
            Kind.Day => DayReply(variety, need, unwell, warm, state?.Relation == "spouse", PartOfDay(state), state?.Activity),
            Kind.Meet => Pick(variety, ["Prazer! Bom conhecer gente nova.", "Prazer. A gente ainda não tinha se falado, não é?"]),
            Kind.AskName => Pick(variety, warm ? ["Ora, você sabe muito bem! Está tudo bem com você?", "Que pergunta! Esqueceu de mim?"] : ["Já esqueceu? Eu te disse outro dia.", "Estranho você perguntar isso."]),
            Kind.Comfort => ComfortReply(variety, need, unwell, warm),
            Kind.Unwell => unwell ? "Não ando me sentindo bem, mas vou levando." : NeedLine(need) ?? "Estou bem, foi só impressão sua.",
            Kind.Work => state?.Activity == "Work" ? Pick(variety, ["Vai andando. Ainda tenho o que fazer aqui.", "O de sempre. Quando acabar, descanso."]) : "Agora não estou no trabalho.",
            Kind.Play => NeedLine(need) ?? (unwell ? "Hoje não, não estou me sentindo bem." : Pick(variety, ["Vamos! Do que você quer brincar?", "Vamos! Eu escolho a brincadeira."])),
            Kind.Tease => (state?.Agreeableness ?? 50) >= 50 ? Pick(variety, ["Ha! Isso é o que vamos ver.", "Você não tem jeito mesmo."]) : Pick(variety, ["Não achei graça.", "Me deixe em paz."]),
            Kind.Fond => warm ? "Eu também gosto. Apareça mais." : "Que bom. Eu não esperava ouvir isso.",
            Kind.Greeting => GreetingReply(variety, need, unwell, warm, state?.Relation, PartOfDay(state), AsksHow(heard)),
            _ => Pick(variety, ["Hum... não sei bem o que dizer a respeito.", "Não entendi direito. Pode falar de outro jeito?"]),
        };

        // #1186: quem espera um casamento, ou desistiu dele, fala disso
        if (state?.Betrothal is { } wait && kind != Kind.Offer) dialogue = kind == Kind.Farewell ? $"{wait} {dialogue}" : $"{dialogue} {wait}";

        string emotion = unwell || need is "hunger" or "thirst" ? "concerned"
            : need == "sleep" ? "annoyed"
            : warm ? "friendly"
            : kind == Kind.News ? "curious"
            : "neutral";
        string intent = Choose(context.AllowedIntents, kind switch
        {
            Kind.Greeting => "greet",
            Kind.Farewell => "farewell",
            Kind.Day => "ask",
            _ => "ask",
        });

        return Task.FromResult(new LlmResponse(dialogue, emotion, intent, [], []));
    }

    private enum Kind { Other, Greeting, News, Help, Offer, Farewell, Day, Meet, AskName, Comfort, Unwell, Work, Play, Tease, Fond }

    private static Kind Classify(string utterance)
    {
        string text = Normalize(utterance);
        if (HasAny(text, "ate logo", "tchau", "adeus", "ate mais", "ate a proxima", "preciso ir")) return Kind.Farewell;
        // #1462: as falas prontas dos mundos sem catálogo social, cada uma com a sua resposta
        if (HasAny(text, "nao nos conhecemos", "nao te conheco", "prazer em conhecer")) return Kind.Meet;
        if (HasAny(text, "como e mesmo o seu nome", "como e o seu nome", "qual e o seu nome", "qual seu nome", "como voce se chama")) return Kind.AskName;
        if (HasAny(text, "parece triste", "aconteceu alguma coisa", "pode me contar", "quer conversar")) return Kind.Comfort;
        if (HasAny(text, "nao parece bem", "esta sentindo", "esta doente")) return Kind.Unwell;
        if (HasAny(text, "vamos brincar", "quer brincar")) return Kind.Play;
        if (HasAny(text, "aposto que", "duvido que")) return Kind.Tease;
        if (HasAny(text, "gosto de conversar com voce", "gosto de voce")) return Kind.Fond;
        if (HasAny(text, "vai o trabalho", "da muito trabalho")) return Kind.Work;
        if (HasAny(text, "posso ajudar", "ajudar em algo", "precisa de ajuda", "quer ajuda", "posso fazer algo")) return Kind.Offer;
        if (HasAny(text, "preciso de ajuda", "voce me ajuda", "me ajude", "me ajuda", "socorro", "ajuda")) return Kind.Help;
        if (HasAny(text, "novidade", "noticia", "o que ha de novo", "o que aconteceu", "como andam as coisas")) return Kind.News;
        // #543: "como foi seu dia" vem antes da saudação ("Oi amor, como foi seu dia?" não é só um oi): a resposta segue a hora do mundo
        if (HasAny(text, "como foi seu dia", "como foi o seu dia", "como foi o dia", "como foi hoje", "como esta sendo seu dia", "como esta sendo o seu dia", "como esta sendo o dia",
                "como vai o dia", "como vai seu dia", "como esta o dia", "como esta seu dia", "o que voce fez hoje", "o que fez hoje")) return Kind.Day;
        if (HasAny(text, "bom dia", "boa tarde", "boa noite", "ola", "oi", "como vai", "tudo bem", "salve")) return Kind.Greeting;
        return Kind.Other;
    }

    /// <summary>#260: a parte do dia pela hora do mundo (fração do dia: madrugada e noite, manhã, tarde, começo da noite); nula sem hora no contexto.</summary>
    private enum Part { Morning, Afternoon, Evening, Night }

    private static Part? PartOfDay(NpcDialogueState? state)
    {
        if (state?.HourOfDay is not { } hour || state.HoursPerDay <= 0) return null;
        double f = (double)hour / state.HoursPerDay;
        return f < 0.2 || f >= 0.9 ? Part.Night : f < 0.5 ? Part.Morning : f < 0.75 ? Part.Afternoon : Part.Evening;
    }

    /// <summary>#631: "Como vai?" se responde primeiro ("Vou levando."), e só depois vem o cumprimento da hora e a pergunta de volta; sem a
    /// pergunta, o cumprimento não traz um "vou levando" que ninguém pediu. A fala fecha com no máximo uma pergunta, no fim (antes saía
    /// "Bom dia. Em que posso ajudar? Vou levando.": a oferta de ajuda no meio e a resposta depois dela).</summary>
    private static string GreetingReply(ulong v, string? need, bool unwell, bool warm, string? relation, Part? part, bool asked)
    {
        bool spouse = relation == "spouse", family = relation is not null;
        var (greet, question) = Hello(v, spouse, warm, part);
        if (family && question == OfferHelp) question = null;
        string? how = NeedLine(need) ?? (unwell ? "Não ando me sentindo bem, mas vou levando." : null);
        if (asked)
            how ??= Pick(v >> 7, spouse
                ? ["Estou bem.", "Aqui em casa está tudo em ordem."]
                : warm
                    ? ["Vou bem, agradeço por perguntar.", "Por aqui está tudo em ordem."]
                    : ["Vou levando.", "Tudo em ordem."]);
        string?[] parts = asked ? [how, greet, question] : [greet, how, question];
        return string.Join(" ", parts.Where(p => p is not null));
    }

    /// <summary>#1462: a pergunta de quem viu que algo não vai bem: conta o que o motor sabe, na medida da confiança.</summary>
    private static string ComfortReply(ulong v, string? need, bool unwell, bool warm) =>
        NeedLine(need) ?? (unwell ? "Não ando me sentindo bem." : warm
            ? Pick(v, ["Não ando nos meus melhores dias. Que bom que você perguntou.", "São dias difíceis. Fique um pouco comigo."])
            : Pick(v, ["Não é nada. Agradeço a preocupação.", "Prefiro não falar disso agora."]));

    private const string OfferHelp = "Em que posso ajudar?";

    /// <summary>O cumprimento pela hora do mundo e por quem é, em duas partes: a frase que cumprimenta e a pergunta que pode vir depois (ou nula).</summary>
    private static (string Greet, string? Question) Hello(ulong v, bool spouse, bool warm, Part? part) => (spouse, part) switch
    {
        (true, Part.Morning) => PickPair(v, [("Bom dia, meu bem.", "Dormiu bem?"), ("Bom dia! Que bom começar o dia com você.", null)]),
        (true, Part.Afternoon) => PickPair(v, [("Oi, meu bem.", "A tarde passa rápido, não é?"), ("Oi! Que bom que você apareceu.", null)]),
        (true, Part.Evening) => PickPair(v, [("Oi, meu bem. Já está anoitecendo.", null), ("Oi!", "Vamos aproveitar a noite juntos?")]),
        (true, Part.Night) => PickPair(v, [("Já é tarde, meu bem.", "Vamos descansar?"), ("Oi, meu bem.", "Ainda de pé a essa hora?")]),
        (true, null) => PickPair(v, [("Oi, meu bem.", null), ("Oi! Que bom estar com você.", null)]),
        (false, Part.Morning) => PickPair(v, warm ? [("Bom dia! Que bom te ver por aqui.", null), ("Bom dia! Fico contente em te encontrar.", null)] : [("Bom dia.", null), ("Bom dia.", OfferHelp)]),
        (false, Part.Afternoon) => PickPair(v, warm ? [("Boa tarde! Que bom te ver por aqui.", null), ("Boa tarde! Fico contente em te encontrar.", null)] : [("Boa tarde.", null), ("Boa tarde.", OfferHelp)]),
        (false, Part.Evening) => PickPair(v, warm ? [("Boa noite! Que bom te ver por aqui.", null), ("Boa noite! Fico contente em te encontrar.", null)] : [("Boa noite.", null), ("Boa noite.", OfferHelp)]),
        (false, Part.Night) => PickPair(v, warm ? [("Boa noite! Já é tarde, mas que bom te ver.", null), ("Olá!", "Tão tarde e ainda de pé?")] : [("Boa noite. Já é tarde.", null), ("Boa noite. Estranho ver alguém de pé a esta hora.", null)]),
        _ => PickPair(v, warm ? [("Olá! Fico contente em te encontrar.", null), ("Olá! Que bom te ver por aqui.", null)] : [("Olá.", null), ("Olá.", OfferHelp)]),
    };

    private static (string, string?) PickPair(ulong v, (string, string?)[] options) => options[(int)(v % (ulong)options.Length)];

    /// <summary>#631: a saudação que pergunta como a pessoa está ("como vai", "tudo bem", "como está você").</summary>
    private static bool AsksHow(string utterance) =>
        HasAny(Normalize(utterance), "como vai", "tudo bem", "tudo bom", "como esta", "como voce esta", "como tem passado", "como tem andado");

    /// <summary>#543: "como foi seu dia?" pela hora do mundo e pelo que o motor diz que o NPC faz agora: às 7 h o dia mal começou (antes a
    /// resposta era um "bom dia" que ignorava a pergunta). Nada do que não está no estado (o que aconteceu de manhã) é afirmado.</summary>
    private static string DayReply(ulong v, string? need, bool unwell, bool warm, bool spouse, Part? part, string? activity)
    {
        string dear = spouse ? ", meu bem" : "";
        string when = part switch
        {
            Part.Morning => $"O dia mal começou{dear}.",
            Part.Afternoon => $"Metade do dia já foi{dear}.",
            Part.Evening => $"O dia já está acabando{dear}.",
            Part.Night => $"Já é noite{dear}: o dia ficou para trás.",
            _ => $"Vai indo{dear}.",
        };
        string? doing = activity switch
        {
            "Work" => "Agora estou no trabalho.",
            "Eat" => "Agora estou comendo.",
            "Buy" => "Agora estou fazendo compras.",
            "Travel" => "Agora estou a caminho.",
            "Idle" => "Agora estou descansando um pouco.",
            _ => null,
        };
        string how = NeedLine(need) ?? (unwell ? "Não ando me sentindo bem." : Pick(v, warm || spouse
            ? ["Por enquanto, tudo em ordem.", "Até aqui, tudo tranquilo."]
            : ["Tudo em ordem por enquanto.", "Nada fora do comum."]));
        return doing is null ? $"{when} {how}" : $"{when} {doing} {how}";
    }

    private static string NewsReply(ulong v, string? need, bool unwell, IReadOnlyList<string>? beliefs, bool spouse)
    {
        if (beliefs is { Count: > 0 })
            return "Corre a notícia: " + Sentence(beliefs[(int)(v % (ulong)beliefs.Count)]);
        return Pick(v, spouse ? ["Nada de novo que eu tenha ouvido, meu bem.", "Por aqui em casa, o dia segue como sempre."]
                : ["Nada de novo que eu tenha ouvido.", "Por aqui, o dia segue como sempre."])
            + (NeedLine(need) is { } line ? " " + line : unwell ? " Só que ando meio doente." : "");
    }

    private static string HelpReply(ulong v, string? need, bool unwell, bool warm, int altruism)
    {
        if (need is not null || unwell)
            return (unwell ? "Eu também não ando bem" : "Eu também ando em aperto") + ", mas conte o que houve."
                + (NeedLine(need) is { } line ? " " + line : "");
        return warm || altruism >= 60
            ? Pick(v, ["Claro, conte comigo. O que você precisa?", "Pode falar, vou ver o que posso fazer."])
            : Pick(v, ["Depende. O que você precisa?", "Não prometo nada, mas diga o que houve."]);
    }

    private static string OfferReply(ulong v, string? need, bool unwell, bool warm) => need switch
    {
        "hunger" => "Aceito, sim. Estou com fome, se tiver algo de comer eu agradeço.",
        "thirst" => "Aceito, sim. Estou com sede, um pouco de água ajudaria.",
        "sleep" => "Agradeço, mas o que eu queria mesmo era dormir um pouco.",
        "social" => "Agradeço! Na verdade, só a companhia já ajuda.",
        _ when unwell => "Agradeço. Não ando bem, qualquer ajuda vale.",
        _ => warm
            ? Pick(v, ["Que gentileza! Por ora estou bem, mas lembro de você.", "Agradeço a pergunta. Por enquanto dou conta."])
            : Pick(v, ["Agradeço, mas por ora dou conta.", "Agradeço. Se precisar, eu aviso."]),
    };

    /// <summary>A fala da necessidade que aperta, ou null se nenhuma.</summary>
    private static string? NeedLine(string? need) => need switch
    {
        "hunger" => "Estou com tanta fome que mal consigo pensar.",
        "thirst" => "Estou com muita sede.",
        "sleep" => "Estou morrendo de sono.",
        "social" => "Andava mesmo precisando de companhia.",
        _ => null,
    };

    private static string Choose(IReadOnlyList<string> allowed, string wanted) =>
        allowed.Count == 0 || allowed.Contains(wanted) ? wanted : allowed[0];

    private static string Pick(ulong v, string[] options) => options[(int)(v % (ulong)options.Length)];

    private static string Sentence(string fact)
    {
        string text = fact.Trim();
        if (text.Length == 0) return "...";
        text = char.ToUpperInvariant(text[0]) + text[1..];
        return text.EndsWith('.') || text.EndsWith('!') || text.EndsWith('?') ? text : text + ".";
    }

    private static bool HasAny(string text, params string[] needles)
    {
        foreach (var needle in needles)
        {
            int at = text.IndexOf(needle, StringComparison.Ordinal);
            // Palavras curtas (oi, ola) só valem inteiras: "oi" não pode casar com "foice".
            if (at >= 0 && (needle.Length > 3 || WholeWord(text, at, needle.Length))) return true;
        }
        return false;
    }

    private static bool WholeWord(string text, int at, int length) =>
        (at == 0 || !char.IsLetter(text[at - 1])) && (at + length >= text.Length || !char.IsLetter(text[at + length]));

    private static string Normalize(string value)
    {
        var decomposed = value.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
        return sb.ToString();
    }

    private static ulong StableHash(string value)
    {
        ulong hash = 14695981039346656037UL;
        foreach (var ch in value) { hash ^= ch; hash *= 1099511628211UL; }
        return hash;
    }
}
