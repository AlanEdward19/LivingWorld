using System.Collections.Concurrent;
using LivingWorld.Domain.Llm;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Api.Players;

/// <summary>Uma linha da conversa com a mente presa, como vai ao cliente. <c>Kind</c>: <c>say</c> (quem possui), <c>reply</c> (a pessoa) ou
/// <c>thought</c> (o pensamento dela sobre a ordem que o corpo cumpriu).</summary>
public sealed record MindMessage(string Kind, long NpcId, string Text, string Emotion, string Source, string Fallback, string? About = null);

/// <summary>#1458: quem põe em palavras a resposta da mente a uma fala do jogador, com o nome que a tela mostra e o prazo.</summary>
public sealed record MindVoice(ILlmProvider Provider, string Name, TimeSpan Budget);

/// <summary>#207: a conversa de cada jogador com a mente que ele possui. Vive só aqui (some com o processo, com a troca de corpo e com o fim
/// da posse): não é cânone, não entra no save nem no registro. O que a pessoa diz sai só pelo canal persistente do jogador que a possui.</summary>
public sealed class MindHub
{
    private sealed class Session
    {
        public long NpcId = -1;
        public bool Asking;
        public int Turn;
        public readonly List<MindMessage> Lines = [];
    }

    private readonly ConcurrentDictionary<string, Session> _sessions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, Action<MindMessage>>> _channels = new(StringComparer.Ordinal);

    /// <summary>A LLM sem conta do servidor (<c>ollama</c>, <c>fake</c>) que põe a resposta em palavras; nula com as regras. #1458: só a fala do
    /// jogador chega a ela; o pensamento sozinho é sempre a frase do motor.</summary>
    public ILlmProvider? Provider { get; set; }
    public string ProviderName { get; set; } = "rules";
    public IReadOnlyList<string> Emotions { get; set; } = [];
    public TimeSpan Budget { get; set; } = TimeSpan.FromSeconds(7);

    /// <summary>O canal do jogador passa a receber o que a pessoa diz, até o retorno ser descartado.</summary>
    public IDisposable Listen(string playerId, Action<MindMessage> push)
    {
        var mine = _channels.GetOrAdd(playerId, _ => new());
        var id = Guid.NewGuid();
        mine[id] = push;
        return new Subscription(() => mine.TryRemove(id, out _));
    }

    private sealed class Subscription(Action end) : IDisposable { public void Dispose() => end(); }

    /// <summary>Entra na mente: devolve o que já foi dito e pensado nesta posse.</summary>
    public IReadOnlyList<MindMessage> Enter(string playerId, MindSnapshot mind)
    {
        var session = Of(playerId, mind.NpcId);
        lock (session) return [.. session.Lines];
    }

    /// <summary>A posse acabou ou o jogador trocou de corpo: a conversa se perde.</summary>
    public void Forget(string playerId) => _sessions.TryRemove(playerId, out _);

    /// <summary>O mundo aberto agora: em outro, ninguém guarda a conversa do anterior (os ids se repetem de mundo em mundo).</summary>
    public void InWorld(Guid world)
    {
        if (_world == world) return;
        _world = world;
        _sessions.Clear();
    }

    private Guid _world;

    /// <summary>Quem possui fala; a resposta chega depois, pelo canal. Falso se a pessoa ainda responde à fala anterior. <paramref name="own"/>:
    /// #1458: a LLM da conta de quem fala; nula = a do servidor. <paramref name="rulesOnly"/>: #1373: em outro idioma responde a frase do motor ao assunto entendido,
    /// que o cliente traduz: a resposta da LLM é conferida palavra por palavra em português.</summary>
    public bool Say(string playerId, MindSnapshot mind, string text, Func<bool> stillHeld, MindVoice? own = null, bool rulesOnly = false)
    {
        var voice = rulesOnly ? null : own ?? (Provider is { } server ? new MindVoice(server, ProviderName, Budget) : null);
        var session = Of(playerId, mind.NpcId);
        int turn;
        List<DialogueLine> transcript;
        lock (session)
        {
            if (session.Asking) return false;
            session.Asking = true;
            turn = session.Turn++;
            transcript = session.Lines.Where(l => l.Kind != "thought").TakeLast(12).Select(l => new DialogueLine(l.Kind == "say", l.Text)).ToList();
            Keep(session, mind, new MindMessage("say", mind.NpcId, text, "neutral", "player", "none"));
        }
        // fora de quem chama: o comando segura a trava do mundo, e a LLM nunca corre dentro dela
        _ = Task.Run(() => Answer(playerId, session, mind, voice, MindSpeech.Context(mind, text, transcript), () => MindSpeech.Reply(mind, rulesOnly ? SpeechCues.Heard(text, SpeechLanguage.English) : text, turn), stillHeld, text));
        return true;
    }

    /// <summary>O corpo cumpriu uma ordem: a pessoa pensa sobre ela, com a frase do motor. #1458: nenhuma LLM: ninguém falou com ela.</summary>
    public void Think(string playerId, MindSnapshot mind, string about) =>
        Deliver(playerId, Of(playerId, mind.NpcId), mind, "thought", MindSpeech.Thought(mind), about);

    private async Task Answer(string playerId, Session session, MindSnapshot mind, MindVoice? voice, LlmContext context, Func<MindLine> engine, Func<bool> stillHeld, string asked)
    {
        MindLine line;
        try
        {
            var (said, reason) = voice is not null
                ? await MindSpeech.Ask(voice.Provider, voice.Name, mind, context, Emotions, voice.Budget, asked: asked)
                : (null, LlmFallbackReason.None);
            line = said ?? engine() with { Fallback = reason };
        }
        finally { lock (session) session.Asking = false; } // antes de entregar: quem ouve a resposta já pode falar de novo
        if (stillHeld()) Deliver(playerId, session, mind, "reply", line, null); // a posse pode ter acabado enquanto a LLM respondia
    }

    private void Deliver(string playerId, Session session, MindSnapshot mind, string kind, MindLine line, string? about)
    {
        var message = new MindMessage(kind, mind.NpcId, line.Text, line.Emotion, line.Source, LlmFallbackCodes.Of(line.Fallback), about);
        if (!_sessions.TryGetValue(playerId, out var now) || !ReferenceEquals(now, session)) return; // a conversa acabou enquanto ela respondia
        lock (session) Keep(session, mind, message);
        if (_channels.TryGetValue(playerId, out var mine))
            foreach (var push in mine.Values) push(message);
    }

    private static void Keep(Session session, MindSnapshot mind, MindMessage message)
    {
        session.Lines.Add(message);
        if (session.Lines.Count > mind.Rules.Keep) session.Lines.RemoveRange(0, session.Lines.Count - mind.Rules.Keep);
    }

    private Session Of(string playerId, long npcId)
    {
        var session = _sessions.GetOrAdd(playerId, _ => new Session());
        lock (session)
        {
            if (session.NpcId == npcId) return session;
            if (session.NpcId < 0) { session.NpcId = npcId; return session; }
        }
        var fresh = new Session { NpcId = npcId }; // outra pessoa: outra conversa (a resposta atrasada da anterior fica com a sessão velha)
        _sessions[playerId] = fresh;
        return fresh;
    }
}
