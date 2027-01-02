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
        var people = new People(NamesOf(world), body, other,
            body.GivenName != other.GivenName ? string.Join(' ', Words(body.GivenName)) : null); // "sou eu, Bruno": disse quem é, não chamou ninguém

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

    private sealed class Names
    {
        public (long Alive, long Renamed) At = (-1, -1);
        public Dictionary<string, List<Npc>> ByName = [];
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<WorldState, Names> Known = new();

    /// <summary>#1000 (custo): os vivos por nome (inteiro e só o primeiro), por id. Montar é passar por todos e tirar os acentos de cada nome, o que se fazia a cada mensagem;
    /// refeito só quando alguém nasce, morre ou troca de nome. Derivado, fora do estado canônico.</summary>
    private static Dictionary<string, List<Npc>> NamesOf(WorldState world)
    {
        var names = Known.GetOrCreateValue(world);
        var now = (world.AliveNpcIndex.Version, world.Stamps.Names);
        if (names.At == now) return names.ByName;
        var byName = new Dictionary<string, List<Npc>>(StringComparer.Ordinal);
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            string whole = string.Join(' ', Words(npc.Name)), given = string.Join(' ', Words(npc.GivenName));
            Add(whole, npc);
            if (given != whole) Add(given, npc);
        }
        (names.At, names.ByName) = (now, byName);
        return byName;

        void Add(string name, Npc npc)
        {
            if (name.Length == 0) return;
            if (!byName.TryGetValue(name, out var list)) byName[name] = list = [];
            list.Add(npc);
        }
    }

    /// <summary>Quem atende por um nome nesta conversa: primeiro a pessoa com quem se fala, depois quem é da cidade do corpo, depois o de menor id; nunca o próprio corpo.</summary>
    private readonly struct People(Dictionary<string, List<Npc>> names, Npc body, Npc other, string? own)
    {
        public bool Has(string name) => Find(name) is not null;

        public Npc? Find(string name)
        {
            if (name == own || !names.TryGetValue(name, out var called)) return null;
            Npc? best = null;
            foreach (var npc in called)
            {
                if (npc.Id == other.Id) return npc;
                if (npc.Id == body.Id) continue;
                if (best is null || best.City != body.City && npc.City == body.City) best = npc; // a lista já vem por id
            }
            return best;
        }
    }

    private static int Greeted(string[] clause, List<string[]> greetings)
    {
        int at = 0;
        while (greetings.Where(g => at + g.Length <= clause.Length && clause.AsSpan(at, g.Length).SequenceEqual(g)).Select(g => g.Length).DefaultIfEmpty(0).Max() is > 0 and var n) at += n;
        return at;
    }

    /// <summary>O nome (o mais comprido) que começa em <paramref name="from"/> e onde ele acaba.</summary>
    private static (Npc Who, int End)? Name(string[] clause, int from, in People people)
    {
        for (int end = Math.Min(clause.Length, from + 5); end > from; end--)
            if (people.Find(string.Join(' ', clause[from..end])) is { } who) return (who, end);
        return null;
    }

    private static bool Ends(string[][] clauses, int at, in People people) => at >= 0 && people.Has(clauses[at][^1]);

    private static string[] Words(string text) => PossessionMind.Fold(text)
        .Split([.. PossessionMind.Fold(text).Where(c => !char.IsLetterOrDigit(c)).Distinct()], StringSplitOptions.RemoveEmptyEntries);
}
