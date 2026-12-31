using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;

namespace LivingWorld.Simulation.Players;

/// <summary>O que a pessoa presa disse ou pensou. <c>Source</c>: <c>engine</c> (as frases do motor) ou o provedor que as pôs em palavras.</summary>
public sealed record MindLine(string Text, string Emotion, string Source, LlmFallbackReason Fallback = LlmFallbackReason.None);

/// <summary>#207: a voz da mente presa. O motor tem sempre uma resposta (<see cref="Reply"/>, <see cref="Thought"/>), feita das frases do
/// estado; uma LLM pode reescrevê-la, e <see cref="Check"/> recusa inteira a que afirma o que o estado não diz. Nada aqui toca o mundo.</summary>
public static class MindSpeech
{
    private const string SentenceEnds = ".!?…\n", ClauseEnds = SentenceEnds + ",;:()[]\"“”«»—–";
    private static readonly HashSet<string> Denials = new(StringComparer.Ordinal) { "nao", "nem", "nunca", "jamais", "sem", "nada", "ninguem", "nenhum", "nenhuma" };

    /// <summary>Palavras que, sozinhas depois de um fato, o desdizem ou o passam a outro: "Estou com medo. Você também."</summary>
    private static readonly HashSet<string> Turns = new(StringComparer.Ordinal)
        { "voce", "ele", "ela", "eles", "elas", "dele", "dela", "deles", "delas", "outro", "outra", "quem", "talvez", "antes", "era", "pouco", "pouca", "isso", "isto", "disso", "disto" };

    private static readonly HashSet<string> States = new(StringComparer.Ordinal) { "estou", "estava", "sinto", "tenho", "tinha", "sou", "era", "fico" };

    /// <summary>Um pedaço da fala entre pontuações: as palavras sem acento, como veio escrito, a frase a que pertence e se ela pergunta.</summary>
    private sealed record Clause(string[] Words, string Raw, int Sentence, bool Asks);

    /// <summary>Por que a fala foi recusada, ou nulo se ela só diz o que o estado diz. A regra é o que se permite, não o que se proíbe:
    /// a frase que toca um assunto do estado ou é a exata do motor, ou usa só as palavras permitidas em volta de um assunto que ela tem
    /// (<see cref="PossessionMind.Affirms"/>), sem negar nem perguntar; parentesco, prazo, lugar, ordem e o que ela quer, só a exata. O que
    /// não toca assunto nenhum segue livre dentro do vocabulário sem fato. <paramref name="asked"/>, a pergunta que ela responde: um "Sim" ou
    /// "Não" sozinho afirma ou nega o assunto perguntado (#859).</summary>
    public static string? Check(string text, MindSnapshot mind, string? asked = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return "vazia";
        if (text.Length > 400) return "comprida demais";
        var plain = mind.Rules.PlainWords();
        var facts = mind.Order is null ? mind.Facts : [.. mind.Facts, new MindFact("", Thought(mind).Text, mind.Order.Target)];
        var topics = facts.Select(f => f.Topic).ToHashSet(StringComparer.Ordinal);
        var bound = facts.SelectMany(f => Words(f.Slot ?? "")).ToHashSet(StringComparer.Ordinal);
        var phrases = facts.Select(f => Clauses(f.Text)).SelectMany(Phrases).ToList();
        var clauses = Clauses(text);

        var exact = new bool[clauses.Count];
        for (int i = 0; i < clauses.Count;)
        {
            int run = phrases.Where(p => Says(clauses, i, p)).Select(p => p.Count).DefaultIfEmpty(0).Max();
            for (int k = 0; k < run; k++) exact[i + k] = true;
            i += Math.Max(1, run);
        }
        bool Bound(Clause c) => c.Raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Any(raw => Words(raw).Any(w => bound.Contains(w) && (!plain.Contains(w) || char.IsUpper(raw[0]))));
        bool[] touches = [.. clauses.Select((c, i) => exact[i] || Bound(c) || c.Words.Any(mind.Rules.Touches))];
        if (asked is not null && ShortAnswer(clauses, exact, touches) is { } answer && !Agrees(answer, asked, mind)) return $"a resposta curta não combina com o estado: {asked}";
        var stating = clauses.Where((_, i) => touches[i]).Select(c => c.Sentence).ToHashSet();

        bool after = false; // acabou de dizer um fato: um "não" ou um "você também" solto o desdiz
        for (int i = 0; i < clauses.Count; i++)
        {
            var clause = clauses[i];
            string said = string.Join(' ', clause.Words);
            if (exact[i]) { after = true; continue; }
            if (touches[i])
            {
                if (clause.Asks || !mind.Rules.Affirms(clause.Words, topics)) return $"fora da frase do motor: {said}";
                after = true;
                continue;
            }
            if (clause.Words.FirstOrDefault(w => !plain.Contains(w)) is { } unknown) return $"fora do estado: {unknown}";
            bool denies = clause.Words.Any(Denials.Contains), turns = clause.Words.Any(Turns.Contains);
            if (denies && clause.Words.Any(States.Contains)) return $"nega o estado: {said}"; // "não sinto nada" nega todos os fatos sem citar nenhum
            if (after && (clause.Words.Length <= 3 && (denies || turns) || denies && turns)) return $"desdiz o estado: {said}";
            bool opens = said == "nao" && (i == 0 || clauses[i - 1].Sentence != clause.Sentence); // "Não, estou com medo": responde à pergunta
            if (stating.Contains(clause.Sentence) && !opens && (clause.Asks || !clause.Words.All(PossessionMind.Frames))) return $"cerca o estado: {said}";
            if (clause.Words.Length > 2) after = false;
        }
        return null;
    }

    private enum Answer { Yes, No, Unsure }

    private static readonly HashSet<string> Assents = new(StringComparer.Ordinal)
        { "sim", "claro", "certo", "muito", "muita", "demais", "bastante", "sempre", "estou", "tenho", "sinto", "sou", "ainda", "tanto", "tanta" };

    private static readonly HashSet<string> Doubts = new(StringComparer.Ordinal) { "talvez", "pouco", "pouca", "quase", "vezes", "sei" };

    /// <summary>O que ela respondeu antes de dizer qualquer fato: a primeira fala de até três palavras que concorda, nega ou hesita.</summary>
    private static Answer? ShortAnswer(List<Clause> clauses, bool[] exact, bool[] touches)
    {
        for (int i = 0; i < clauses.Count && !exact[i] && !touches[i]; i++)
        {
            string[] words = clauses[i].Words;
            if (words.Length > 3) continue;
            if (words.Any(Doubts.Contains)) return Answer.Unsure;
            if (words.Any(Denials.Contains)) return Answer.No;
            if (words.Any(Assents.Contains)) return Answer.Yes;
        }
        return null;
    }

    /// <summary>A resposta curta diz a verdade sobre o que foi perguntado? "Sim" pede todos os assuntos no estado; "Não", nenhum. A pergunta negada, a que
    /// fala de outra pessoa e a de parentesco, casa, prazo ou vontade têm resposta que uma palavra não dá: aí vale a frase do motor.</summary>
    private static bool Agrees(Answer answer, string asked, MindSnapshot mind)
    {
        var words = Words(asked).ToList();
        var topics = mind.Rules.Topics.Where(t => mind.Rules.WordsOf(t).Any(stem => words.Any(w => PossessionMind.Matches(stem, w)))).ToList();
        bool names = mind.Facts.SelectMany(f => Words(f.Slot ?? "")).Any(s => s.Length > 3 && char.IsLetter(s[0]) && words.Contains(s));
        if (topics.Count == 0 && !names) return !words.Any(mind.Rules.Touches);
        if (answer == Answer.Unsure || names || words.Any(w => Denials.Contains(w) || w is "ele" or "ela" or "eles" or "elas" or "dele" or "dela" or "deles" or "delas")
            || topics.Any(t => !mind.Rules.YesOrNo(t, words))) return false;
        var known = mind.Facts.Select(f => f.Topic).ToHashSet(StringComparer.Ordinal);
        return answer == Answer.Yes ? topics.All(known.Contains) : !topics.Any(known.Contains);
    }

    /// <summary>A frase do motor inteira, e cada frase dela que diga algo por si ("Não!" sozinho não diz).</summary>
    private static IEnumerable<List<Clause>> Phrases(List<Clause> fact)
    {
        yield return fact;
        var parts = fact.GroupBy(c => c.Sentence).Select(g => g.ToList()).ToList();
        if (parts.Count > 1)
            foreach (var part in parts)
                if (part.Sum(c => c.Words.Length) >= 3) yield return part;
    }

    /// <summary>A partir de <paramref name="at"/> a fala é esta frase do motor, pontuada igual e sem virar pergunta?</summary>
    private static bool Says(List<Clause> clauses, int at, List<Clause> phrase)
    {
        if (phrase.Count == 0 || at + phrase.Count > clauses.Count) return false;
        for (int k = 0; k < phrase.Count; k++)
            if (!clauses[at + k].Words.AsSpan().SequenceEqual(phrase[k].Words) || clauses[at + k].Asks != phrase[k].Asks
                || clauses[at + k].Sentence - clauses[at].Sentence != phrase[k].Sentence - phrase[0].Sentence) return false;
        return true;
    }

    private static List<Clause> Clauses(string text)
    {
        var parts = new List<(string[] Words, string Raw, int Sentence)>();
        var asking = new HashSet<int>();
        int sentence = 0, start = 0;
        for (int i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && !ClauseEnds.Contains(text[i])) continue;
            string raw = text[start..i];
            start = i + 1;
            if (Words(raw).ToArray() is { Length: > 0 } words) parts.Add((words, raw, sentence));
            if (i == text.Length || !SentenceEnds.Contains(text[i]) || parts.Count == 0) continue;
            if (text[i] == '?') asking.Add(parts[^1].Sentence);
            sentence = parts[^1].Sentence + 1;
        }
        return [.. parts.Select(p => new Clause(p.Words, p.Raw, p.Sentence, asking.Contains(p.Sentence)))];
    }

    /// <summary>A resposta do motor: os fatos do assunto perguntado; senão, um dos que mais pesam, que muda a cada fala.</summary>
    public static MindLine Reply(MindSnapshot mind, string utterance, int turn)
    {
        var asked = Words(utterance).ToList();
        var topics = mind.Rules.Topics.Where(t => mind.Rules.WordsOf(t).Any(stem => asked.Any(w => PossessionMind.Matches(stem, w)))).ToHashSet(StringComparer.Ordinal);
        if (topics.Contains("resist")) topics.Add("spent"); // "você resiste?" também se responde com "já não tenho forças"
        var about = mind.Facts.Where(f => topics.Contains(f.Topic) || Words(f.Slot ?? "").Any(w => w.Length > 3 && char.IsLetter(w[0]) && asked.Contains(w))).Take(2).ToList();
        if (about.Count > 0) return Say(mind, string.Join(' ', about.Select(f => f.Text)));
        if (topics.Count > 0 || mind.Facts.Count == 0) return Say(mind, MindState.Fill(mind.Rules.Text("unsure"), mind.Sex));
        return Say(mind, mind.Facts[turn % mind.Facts.Count].Text);
    }

    /// <summary>O pensamento sobre a ordem que o corpo acabou de cumprir.</summary>
    public static MindLine Thought(MindSnapshot mind)
    {
        var order = mind.Order ?? new MindOrder(MindState.Other);
        string key = order is { Kind: MindState.Against, Target: null } ? "order.against.any" : order.Kind;
        return Say(mind, MindState.Fill(mind.Rules.Text(key), mind.Sex, order.Target));
    }

    /// <summary>O contexto para a LLM: só os fatos já ditos pelo motor, sem ações, sem crenças do mundo e sem estado cru.</summary>
    public static LlmContext Context(MindSnapshot mind, string utterance, IReadOnlyList<DialogueLine>? transcript = null) => new(
        $"Você é {mind.Name}. Outra vontade tomou o seu corpo e você está aí dentro, sem controle dele; quem fala com você é essa vontade. "
        + "Diga só o que está na lista do que você acredita, com palavras simples; não cite pessoa, lugar, número nem acontecimento que não esteja nela.",
        utterance, ["answer", "ask", "decline", "warn"], BeliefFacts: mind.Facts.Select(f => f.Text).ToList(),
        SessionId: -1 - mind.NpcId, Transcript: transcript); // negativo: o teto de gasto por conversa vale aqui também, sem se misturar com as sessões de fala

    /// <summary>A pergunta que faz a LLM pôr o pensamento em palavras: a frase do motor é o conteúdo.</summary>
    public static string ThoughtPrompt(MindSnapshot mind) => $"O seu corpo acabou de agir. Diga com as suas palavras este pensamento seu: {Thought(mind).Text}";

    /// <summary>Uma tentativa na LLM. Fora do prazo, com erro, com ação ou lembrança proposta, ou com fala fora do estado: nulo e o motivo.</summary>
    public static async Task<(MindLine? Line, LlmFallbackReason Reason)> Ask(
        ILlmProvider provider, string providerName, MindSnapshot mind, LlmContext context, IReadOnlyList<string> emotions, TimeSpan budget, TimeProvider? time = null, string? asked = null)
    {
        using var cut = new CancellationTokenSource(budget, time ?? TimeProvider.System);
        try
        {
            var said = await provider.GetResponseAsync(context, cut.Token);
            bool words = said is { Dialogue: { } text, Emotion: { } emotion, ProposedActions: { Count: 0 }, MemoryCandidates: { Count: 0 } }
                && emotions.Contains(emotion) && Check(text, mind, asked) is null;
            return words ? (new MindLine(said.Dialogue.Trim(), said.Emotion, providerName), LlmFallbackReason.None) : (null, LlmFallbackReason.Invalid);
        }
        catch (OperationCanceledException) { return (null, LlmFallbackReason.Timeout); }
        catch (LlmUnavailableException gone) { return (null, gone.Reason); }
        catch (Exception) { return (null, LlmFallbackReason.Error); } // provedor quebrado degrada, nunca trava quem joga
    }

    private static MindLine Say(MindSnapshot mind, string text) => new(text, mind.Emotion, "engine");

    private static IEnumerable<string> Words(string text)
    {
        string folded = PossessionMind.Fold(text);
        int start = -1;
        for (int i = 0; i <= folded.Length; i++)
        {
            bool part = i < folded.Length && char.IsLetterOrDigit(folded[i]);
            if (part && start < 0) start = i;
            else if (!part && start >= 0) { yield return folded[start..i]; start = -1; }
        }
    }
}
