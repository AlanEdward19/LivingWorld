using System.Collections.Concurrent;
using LivingWorld.Domain.Llm;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Api.Players;

/// <summary>Uma linha da conversa com a mente presa, como vai ao cliente. <c>Kind</c>: <c>say</c> (quem possui), <c>reply</c> (a pessoa) ou
/// <c>thought</c> (o pensamento dela sobre a ordem que o corpo cumpriu).</summary>
public sealed record MindMessage(string Kind, long NpcId, string Text, string Emotion, string Source, string Fallback, string? About = null);

/// <summary>#207: a conversa de cada jogador com a mente que ele possui. Vive só aqui (some com o processo, com a troca de corpo e com o fim
/// da posse): não é cânone, não entra no save nem no registro. O que a pessoa diz sai só pelo canal persistente do jogador que a possui.</summary>
public sealed class MindHub
{
    private sealed class Session
    {
        public long NpcId = -1;
        public bool Inside; // o painel da mente está aberto: a LLM também põe os pensamentos em palavras
        public bool Asking;
        public int Turn;
        public readonly List<MindMessage> Lines = [];
    }

    private readonly ConcurrentDictionary<string, Session> _sessions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, Action<MindMessage>>> _channels = new(StringComparer.Ordinal);

    /// <summary>A LLM que põe em palavras; nula com as regras (as frases do motor bastam).</summary>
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
        return new Subscription(() =>
        {
            mine.TryRemove(id, out _);
            if (mine.IsEmpty && _sessions.TryGetValue(playerId, out var left)) lock (left) left.Inside = false; // sem canal ninguém está lendo
        });
    }

    private sealed class Subscription(Action end) : IDisposable { public void Dispose() => end(); }

    /// <summary>Entra na mente (ou sai): devolve o que já foi dito e pensado nesta posse.</summary>
    public IReadOnlyList<MindMessage> Enter(string playerId, MindSnapshot mind, bool inside)
    {
        var session = Of(playerId, mind.NpcId);
        lock (session)
        {
            session.Inside = inside;
            return [.. session.Lines];
        }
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

    /// <summary>Quem possui fala; a resposta chega depois, pelo canal. Falso se a pessoa ainda responde à fala anterior.</summary>
    public bool Say(string playerId, MindSnapshot mind, string text, Func<bool> stillHeld)
    {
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
        Later(playerId, session, mind, "reply", () => MindSpeech.Context(mind, text, transcript), () => MindSpeech.Reply(mind, text, turn), null, stillHeld, text);
        return true;
    }

    /// <summary>O corpo cumpriu uma ordem: a pessoa pensa sobre ela. Fora do painel, ou com a LLM ocupada, valem as frases do motor.</summary>
    public void Think(string playerId, MindSnapshot mind, string about, Func<bool> stillHeld)
    {
        var session = Of(playerId, mind.NpcId);
        bool words;
        lock (session)
        {
            words = session.Inside && !session.Asking && Provider is not null;
            if (words) session.Asking = true;
        }
        if (words) Later(playerId, session, mind, "thought", () => MindSpeech.Context(mind, MindSpeech.ThoughtPrompt(mind)), () => MindSpeech.Thought(mind), about, stillHeld);
        else Deliver(playerId, session, mind, "thought", MindSpeech.Thought(mind), about);
    }

    /// <summary>Fora de quem chama: o comando do corpo segura a trava do mundo, e a LLM nunca corre dentro dela.</summary>
    private void Later(string playerId, Session session, MindSnapshot mind, string kind, Func<LlmContext> context, Func<MindLine> engine, string? about, Func<bool> stillHeld, string? asked = null) =>
        _ = Task.Run(() => Speak(playerId, session, mind, kind, context, engine, about, stillHeld, asked));

    private async Task Speak(string playerId, Session session, MindSnapshot mind, string kind, Func<LlmContext> context, Func<MindLine> engine, string? about, Func<bool> stillHeld, string? asked)
    {
        MindLine line;
        try
        {
            var (said, reason) = Provider is { } provider
                ? await MindSpeech.Ask(provider, ProviderName, mind, context(), Emotions, Budget, asked: asked)
                : (null, LlmFallbackReason.None);
            line = said ?? engine() with { Fallback = reason };
        }
        finally { lock (session) session.Asking = false; } // antes de entregar: quem ouve a resposta já pode falar de novo
        if (stillHeld()) Deliver(playerId, session, mind, kind, line, about); // a posse pode ter acabado enquanto a LLM respondia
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
