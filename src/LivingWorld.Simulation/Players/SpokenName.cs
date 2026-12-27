using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Players;

/// <summary>#707: por que nome quem possui chamou a pessoa com quem fala, no texto livre da conversa. É o motor que lê, nunca a LLM, e só
/// reconhece nome de gente do mundo dito <b>a</b> alguém ("Oi Ana", "Como vai, Ana?"), não de quem se fala ("Você viu a Ana?"). Na dúvida,
/// ninguém foi chamado. Só lê; quem escreve é o comando <c>name:&lt;id&gt;</c>, que vai ao registro do jogador.</summary>
public static class SpokenName
{
    private const string SentenceEnds = ".!?…\n";
    private const string ClauseEnds = SentenceEnds + ",;:()\"“”—–";

    private static readonly string[] Possessive = ["meu", "minha", "seu", "sua", "nosso", "nossa", "dele", "dela", "teu", "tua"];

    /// <summary>De quem é o nome por que <paramref name="other"/> foi chamado; nulo se o texto não chama ninguém, ou se não há o que aprender
    /// (<see cref="PossessorLore.NameUnknown"/>). Dito o nome certo em qualquer ponto, vale o certo.</summary>
    public static Npc? Of(WorldState world, Npc body, Npc other, string text)
    {
        if (!PossessorLore.NameUnknown(world, body, other)) return null;
        var greetings = PossessorLore.RulesFor(world, body)!.AllGreetings().Select(Words).Where(g => g.Length > 0).ToList();
        var people = new Dictionary<string, Npc>(StringComparer.Ordinal);
        foreach (var npc in world.AliveNpcIndex.Alive.Where(n => n.Id != body.Id)
                     .OrderByDescending(n => n.Id == other.Id).ThenByDescending(n => n.City == body.City).ThenBy(n => n.Id.Value))
        {
            people.TryAdd(string.Join(' ', Words(npc.Name)), npc);
            people.TryAdd(string.Join(' ', Words(npc.GivenName)), npc);
        }
        if (body.GivenName != other.GivenName) people.Remove(string.Join(' ', Words(body.GivenName))); // "sou eu, Bruno": disse quem é, não chamou ninguém
        people.Remove("");

        Npc? called = null;
        foreach (string sentence in text.Split(SentenceEnds.ToCharArray()))
        {
            string[][] clauses = [.. sentence.Split(ClauseEnds.ToCharArray()).Select(Words).Where(c => c.Length > 0)];
            for (int i = 0; i < clauses.Length; i++)
            {
                var clause = clauses[i];
                int from = Greeted(clause, greetings);
                if (Name(clause, from, people) is not ({ } named, var end)) continue;
                bool alone = end == clause.Length;
                // "Vi Ana, Bruno e Carla": quem está numa lista não foi chamado
                bool listed = end < clause.Length && clause[end] == "e" || from == 0 && (Ends(clauses, i - 1, people) || i + 1 < clauses.Length && Name(clauses[i + 1], 0, people) is not null);
                // "Minha irmã, Ana, chegou": o nome explica de quem se fala
                bool explained = from == 0 && i > 0 && clauses[i - 1].TakeLast(3).Any(Possessive.Contains);
                if (!alone && from == 0 || listed || explained) continue;
                if (named.Id == other.Id) return named;
                called ??= named;
            }
        }
        return called;
    }

    private static int Greeted(string[] clause, List<string[]> greetings)
    {
        int at = 0;
        while (greetings.Where(g => at + g.Length <= clause.Length && clause.AsSpan(at, g.Length).SequenceEqual(g)).Select(g => g.Length).DefaultIfEmpty(0).Max() is > 0 and var n) at += n;
        return at;
    }

    /// <summary>O nome (o mais comprido) que começa em <paramref name="from"/> e onde ele acaba.</summary>
    private static (Npc Who, int End)? Name(string[] clause, int from, Dictionary<string, Npc> people)
    {
        for (int end = Math.Min(clause.Length, from + 5); end > from; end--)
            if (people.TryGetValue(string.Join(' ', clause[from..end]), out var who)) return (who, end);
        return null;
    }

    private static bool Ends(string[][] clauses, int at, Dictionary<string, Npc> people) => at >= 0 && people.ContainsKey(clauses[at][^1]);

    private static string[] Words(string text) => PossessionMind.Fold(text)
        .Split([.. PossessionMind.Fold(text).Where(c => !char.IsLetterOrDigit(c)).Distinct()], StringSplitOptions.RemoveEmptyEntries);
}
