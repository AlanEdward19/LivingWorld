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

    /// <summary>Por que a fala foi recusada, ou nulo se ela só diz o que o estado diz. Vocabulário fechado: cada palavra tem de estar num fato do
    /// estado, ser do assunto de um deles, ou não afirmar nada (o vocabulário simples). Nome, número, lugar ou acontecimento fora do
    /// estado não passa, com ou sem maiúscula. Negar um fato do estado ("não tenho medo", com medo) também é inventar.</summary>
    public static string? Check(string text, MindSnapshot mind)
    {
        if (string.IsNullOrWhiteSpace(text)) return "vazia";
        if (text.Length > 400) return "comprida demais";
        var spoken = mind.Facts.Select(f => f.Text).ToList();
        if (mind.Order is not null) spoken.Add(Thought(mind).Text);
        var said = spoken.Select(s => string.Join(' ', Words(s))).ToList();
        var stated = spoken.SelectMany(Words).ToHashSet(StringComparer.Ordinal);
        var plain = mind.Rules.PlainWords();
        var stems = mind.Facts.Select(f => f.Topic).Distinct(StringComparer.Ordinal).SelectMany(mind.Rules.WordsOf).ToList();
        foreach (string clause in text.Split(ClauseEnds, StringSplitOptions.RemoveEmptyEntries))
        {
            string whole = string.Join(' ', Words(clause));
            if (said.Any(s => $" {s} ".Contains($" {whole} ", StringComparison.Ordinal))) continue; // a frase do motor, tal e qual
            bool denied = false;
            foreach (string word in Words(clause))
            {
                bool claims = stems.Any(s => word.StartsWith(s, StringComparison.Ordinal));
                if (!claims && !stated.Contains(word) && !plain.Contains(word)) return $"fora do estado: {word}";
                if (claims && denied) return $"nega o estado: {word}";
                denied |= word is "nao" or "nem" or "nunca" or "jamais" or "sem";
            }
        }
        return null;
    }

    /// <summary>A resposta do motor: os fatos do assunto perguntado; senão, um dos que mais pesam, que muda a cada fala.</summary>
    public static MindLine Reply(MindSnapshot mind, string utterance, int turn)
    {
        var asked = Words(utterance).ToList();
        var topics = mind.Rules.Topics.Where(t => mind.Rules.WordsOf(t).Any(stem => asked.Any(w => w.StartsWith(stem, StringComparison.Ordinal)))).ToHashSet(StringComparer.Ordinal);
        var about = mind.Facts.Where(f => topics.Contains(f.Topic) || Words(f.Text).Any(w => w.Length > 3 && char.IsLetter(w[0]) && Named(f, w) && asked.Contains(w))).Take(2).ToList();
        if (about.Count > 0) return Say(mind, string.Join(' ', about.Select(f => f.Text)));
        if (topics.Count > 0 || mind.Facts.Count == 0) return Say(mind, MindState.Fill(mind.Rules.Text("unsure"), mind.Sex));
        return Say(mind, mind.Facts[turn % mind.Facts.Count].Text);

        static bool Named(MindFact fact, string folded) => // nome próprio citado no fato
            fact.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(raw => char.IsUpper(raw[0]) && Words(raw).Contains(folded));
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
