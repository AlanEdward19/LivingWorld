using System.Globalization;
using LivingWorld.Domain.Press;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Press;

/// <summary>Uma matéria pronta para ler, nas duas línguas.</summary>
public sealed record PressPiece(PressText Title, PressText Body);

/// <summary>#1566: a frase de cada matéria, montada na hora de ler com os modelos do dado. Só usa o que o jornal sabia.</summary>
public static partial class PressWriter
{
    /// <param name="place">O nome de cada tipo de estabelecimento neste mundo; sem ele, só os que o cenário declarou.</param>
    public static PressPiece Of(WorldState world, PressOutlet outlet, PressArticle a, Func<int, string?>? place = null)
    {
        var words = PressWords.Default;
        var topic = words.Topics[a.Topic];
        var style = words.Styles[outlet.Style];
        var open = style.Open;
        int way = a.Way % (topic.Also.Count + 1);
        var (title, body) = way == 0 ? (topic.Title, topic.Body) : (topic.Also[way - 1].Title, topic.Also[way - 1].Body);
        string Say(bool en, PressText text) => Fill(world, words, a, en ? text.En : text.Pt, en, place);
        string Body(bool en)
        {
            var lines = new List<string> { Say(en, body) };
            if (topic.Suspect is { } suspect && a.Actor >= 0 && a.Level != PressLevel.None) lines.Add(Say(en, suspect));
            foreach (string id in Lines(a)) lines.Add(Say(en, style.Lines.TryGetValue(id, out var own) ? own : words.Lines[id]));
            return string.Join(' ', lines);
        }
        return new PressPiece(new PressText(open.Pt + Say(false, title), open.En + Say(true, title)), new PressText(Body(false), Body(true)));
    }

    private static IEnumerable<string> Lines(PressArticle a)
    {
        if (a.Count > 0 && a.Topic is ("holdup" or "robbery")) yield return "taken";
        if (a.Whom is not null && a.Topic is ("holdup" or "theft" or "rescue-holdup")) yield return "victim-said";
        if (a.Dead > 0 && a.Topic is not ("murder" or "fall" or "obituary")) yield return a.Dead == 1 ? "dead-one" : "dead";
        if (a.First) yield return a.Earlier == 0 ? "first" : "another";
        if (a.BeforeMs > 0 && !(a.Level == PressLevel.Face && a.Age < 18)) // de um menor não se dá nem o rastro
            yield return a.BeforeLevel == PressLevel.Blur && a.Level == PressLevel.Suit ? "blur-suit" : a.BeforeLevel == PressLevel.Blur && a.Level == PressLevel.Face ? "blur-face"
                : a.Level == PressLevel.Name && a.BeforeLevel < PressLevel.Name ? "to-name" : "again";
        if (a.Seers > 0 && a.Actor >= 0 && a.Level != PressLevel.None) yield return a.Seers == 1 ? "seen-one" : "seen";
        if (a.Claimed) yield return "claimed";
        if (a.Wild) yield return "wild";
        if (a.Doubt) yield return "doubt";
        if (a.Hushed) yield return "hushed";
        if (a.Recent && PressEditor.Crime(a.Topic) && a.Topic is not ("verdict" or PressWaves.Holdups)) yield return "recent";
        if (a.There) yield return "there";
    }

    private static string Fill(WorldState world, PressWords words, PressArticle a, string text, bool en, Func<int, string?>? place)
    {
        string Pick(string key) => words.Who[key] is var w && en ? w.En : words.Who[key].Pt;
        string who = a.Level switch
        {
            PressLevel.Blur => Pick("blur"),
            PressLevel.Suit => Persona(a.Persona, en) ?? Pick("suit"),
            PressLevel.Face => a.Age < 18 ? Pick("boy") : Pick(a.Woman ? "woman" : "man").Replace("{idade}", (Math.Max(2, (a.Age + 5) / 10) * 10).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal),
            PressLevel.Name => a.Who ?? Pick("someone"),
            _ => Pick("someone"),
        };
        string thing = a.Thing is null ? words.Words["crowd"] is var c && en ? c.En : words.Words["crowd"].Pt : words.Words.TryGetValue(a.Thing, out var known) ? en ? known.En : known.Pt : a.Thing;
        bool seen = text == (en ? words.Lines["seen"].En : words.Lines["seen"].Pt), dead = text == (en ? words.Lines["dead"].En : words.Lines["dead"].Pt);
        var date = WorldDate.FromMilliseconds(world.Calendar, a.BeforeMs);
        string day = string.Create(CultureInfo.InvariantCulture, $"{date.Day + 1}/{date.Month + 1}");
        long count = seen ? a.Seers : dead ? a.Dead : a.Count;
        bool she = a.Level switch { PressLevel.Name or PressLevel.Face => a.Woman, PressLevel.Suit => a.Persona is null || a.Woman, _ => false }, they = a.Whom is null || a.WhomWoman; // «uma pessoa», «uma criança»
        string said = Put(text, "{quem}", who, en);
        said = Put(said, "{vitima}", a.Whom ?? Pick(a.Child ? "child" : "victim"), en);
        said = Put(said, "{persona}", Persona(a.Persona, en) ?? Pick("suit"), en);
        said = Put(said, "{coisa}", thing, en).Replace("{oa}", she ? "a" : "o", StringComparison.Ordinal).Replace("{voa}", they ? "a" : "o", StringComparison.Ordinal)
            .Replace("{cidade}", world.FindCity(new CityId(a.City))?.Name ?? "", StringComparison.Ordinal).Replace("{data}", day, StringComparison.Ordinal);
        if (count == 1) said = One().Replace(said, "{n} $1");
        said = said.Replace("{n}", count.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        if (said.Contains("{lugar}", StringComparison.Ordinal)) said = said.Replace("{lugar}", PressPlaces.Say(world, words, a, en, place), StringComparison.Ordinal);
        if (said.Contains("{hora}", StringComparison.Ordinal)) said = said.Replace("{hora}", PressPlaces.Hour(world, words, a.Ms, en), StringComparison.Ordinal);
        return Capital(said);
    }

    /// <summary>«1 ano», e não «1 anos».</summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"\{n\} (\w+)s\b")] private static partial System.Text.RegularExpressions.Regex One();

    /// <summary>Põe o nome no lugar e junta a preposição ao artigo dele: «do Capitão», «pelo Capitão».</summary>
    private static string Put(string text, string key, string value, bool en)
    {
        if (!en && value is ['o' or 'a', ' ', ..])
        {
            text = text.Replace($" a {key}", $" {(value[0] == 'a' ? "à" : "ao")}{value[1..]}", StringComparison.Ordinal);
            foreach (var (apart, joined) in Joined) text = text.Replace($"{apart} {key}", $"{joined}{value}", StringComparison.Ordinal);
        }
        return text.Replace(key, value, StringComparison.Ordinal);
    }

    private static readonly (string, string)[] Joined = [(" de", " d"), (" em", " n"), (" por", " pel")];

    /// <summary>O nome do mascarado vem com o artigo do português, que o inglês não usa.</summary>
    private static string? Persona(string? name, bool en) => en && name is { Length: > 2 } && name[1] == ' ' && name[0] is 'o' or 'O' or 'a' or 'A' ? name![2..] : name;

    /// <summary>Maiúscula no começo de cada frase: «um vulto» pode abrir uma.</summary>
    private static string Capital(string text)
    {
        var chars = text.ToCharArray();
        bool start = true;
        for (int i = 0; i < chars.Length; i++)
        {
            if (start && char.IsLetter(chars[i])) (chars[i], start) = (char.ToUpperInvariant(chars[i]), false);
            else if (chars[i] is '.' or '?' or '!' && i + 1 < chars.Length && chars[i + 1] == ' ') start = true;
            else if (!char.IsWhiteSpace(chars[i])) start = false;
        }
        return new string(chars);
    }
}
