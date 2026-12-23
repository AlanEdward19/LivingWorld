using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;

namespace LivingWorld.Simulation.Players;

/// <summary>O que a pessoa presa disse ou pensou. <c>Source</c>: <c>engine</c> (as frases do motor) ou o provedor que as pôs em palavras.</summary>
public sealed record MindLine(string Text, string Emotion, string Source, LlmFallbackReason Fallback = LlmFallbackReason.None);

/// <summary>#207: a voz da mente presa. O motor tem sempre uma resposta (<see cref="Reply"/>, <see cref="Thought"/>), feita das frases do
/// estado; uma LLM pode reescrevê-la, e <see cref="Check"/> recusa inteira a que afirma o que o estado não diz. Nada aqui toca o mundo.</summary>
public static class MindSpeech
{
    private static readonly char[] ClauseEnds = ['.', ',', ';', ':', '!', '?', '…', '\n', '(', ')', '"', '“', '”'];
    private static readonly char[] SentenceEnds = ['.', '!', '?', '…', '\n'];
    private static readonly HashSet<string> Denials = new(StringComparer.Ordinal) { "nao", "nem", "nunca", "jamais", "sem", "nada", "ninguem" };
    private static readonly HashSet<string> Others = new(StringComparer.Ordinal) { "ele", "ela", "eles", "elas", "outro", "outra", "quem" };

    /// <summary>Por que a fala foi recusada, ou nulo se ela só diz o que o estado diz. A frase do motor passa tal e qual. Fora dela:
    /// nome, prazo e lugar do estado não valem (trocá-los de frase inventa uma relação); toda palavra tem de ser do assunto de um fato, estar
    /// num fato afirmado, ou não afirmar nada (o vocabulário simples); e a oração que fala de um fato não o nega nem o dá a outra pessoa.</summary>
    public static string? Check(string text, MindSnapshot mind)
    {
        if (string.IsNullOrWhiteSpace(text)) return "vazia";
        if (text.Length > 400) return "comprida demais";
        var plain = mind.Rules.PlainWords();
        var facts = mind.Order is null ? mind.Facts : [.. mind.Facts, new MindFact("", Thought(mind).Text, mind.Order.Target)];
        var bound = facts.SelectMany(f => Words(f.Slot ?? "")).ToHashSet(StringComparer.Ordinal);
        var sentences = facts.SelectMany(f => f.Text.Split(SentenceEnds)).Select(Joined).Where(s => s.Length > 0).ToHashSet(StringComparer.Ordinal);
        var said = facts.SelectMany(f => f.Text.Split(ClauseEnds)).Select(Joined).ToList();
        var stated = said.Select(s => s.Split(' ')).Where(s => !s.Any(w => Denials.Contains(w) || bound.Contains(w) && !plain.Contains(w))).SelectMany(s => s).ToHashSet(StringComparer.Ordinal);
        var stems = facts.Select(f => f.Topic).Distinct(StringComparer.Ordinal).SelectMany(mind.Rules.WordsOf).ToList();

        var clauses = text.Split(ClauseEnds).Where(c => Joined(c).Length > 0).ToList();
        for (int i = 0; i < clauses.Count; i++)
        {
            int run = clauses.Count - i; // a frase inteira do motor, mesmo com vírgula no meio
            while (run > 0 && !sentences.Contains(Joined(string.Join(' ', clauses.Skip(i).Take(run))))) run--;
            if (run > 0) { i += run - 1; continue; }

            string whole = Joined(clauses[i]);
            var words = whole.Split(' ');
            foreach (string raw in clauses[i].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                foreach (string word in Words(raw))
                    if (bound.Contains(word) && (!plain.Contains(word) || char.IsUpper(raw[0]))) return $"fora da frase do motor: {word}";
            bool denies = words.Any(Denials.Contains);
            var claims = words.Where(w => stems.Any(s => PossessionMind.Matches(s, w))).ToList();
            if (claims.Count > 0 && words.Length <= 2 && (Denies(i + 1) || Denies(i - 1))) return $"nega o estado: {claims[0]}"; // "Medo, eu não tenho": o assunto solto é da oração vizinha
            if (said.Any(s => $" {s} ".Contains($" {whole} ", StringComparison.Ordinal) && denies == s.Split(' ').Any(Denials.Contains))) continue;

            if (words.FirstOrDefault(w => !claims.Contains(w) && !stated.Contains(w) && !plain.Contains(w)) is { } unknown) return $"fora do estado: {unknown}";
            if (claims.Count == 0) continue;
            if (denies) return $"nega o estado: {claims[0]}";
            if (words[0] == "voce" || words.Any(Others.Contains)) return $"dá o estado a outra pessoa: {claims[0]}";
        }
        return null;

        bool Denies(int at) => at >= 0 && at < clauses.Count && Joined(clauses[at]).Split(' ') is { Length: > 1 } near && near.Any(Denials.Contains);
    }

    private static string Joined(string text) => string.Join(' ', Words(text));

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
        ILlmProvider provider, string providerName, MindSnapshot mind, LlmContext context, IReadOnlyList<string> emotions, TimeSpan budget, TimeProvider? time = null)
    {
        using var cut = new CancellationTokenSource(budget, time ?? TimeProvider.System);
        try
        {
            var said = await provider.GetResponseAsync(context, cut.Token);
            bool words = said is { Dialogue: { } text, Emotion: { } emotion, ProposedActions: { Count: 0 }, MemoryCandidates: { Count: 0 } }
                && emotions.Contains(emotion) && Check(text, mind) is null;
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
