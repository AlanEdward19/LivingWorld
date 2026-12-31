using System.Globalization;
using System.Text.Json.Serialization;
using LivingWorld.Domain.History;

namespace LivingWorld.Domain.Population;

/// <summary>#1435: a vida de um personagem em capítulos (<c>Players.Campaign</c>, no período ou no pacote do herói). Tudo é dado: o motor só confere o
/// que já aconteceu no mundo. Nenhum capítulo prende ninguém: o que se faz fora da ordem também conta, e largar tudo não custa nada.</summary>
public sealed record CampaignRules
{
    public const int MaxChapters = 24, MaxGoals = 8;

    /// <summary>Em ordem: o capítulo de agora é o primeiro que ainda não fechou.</summary>
    public IReadOnlyList<CampaignChapter> Chapters { get; init; } = [];

    /// <summary>O poder de quem também vive esta história: um personagem criado com ele tem os mesmos capítulos. Nulo = só a primeira pessoa do mundo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Bearer { get; init; }

    public string? Validate()
    {
        const string at = "Players.Campaign.Chapters";
        if (Chapters is not { Count: > 0 and <= MaxChapters }) return $"{at}: de 1 a {MaxChapters} capítulos";
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < Chapters.Count; i++)
        {
            var chapter = Chapters[i];
            string here = string.Create(CultureInfo.InvariantCulture, $"{at}[{i}]");
            if (string.IsNullOrWhiteSpace(chapter?.Id) || !seen.Add(chapter.Id)) return $"{here}.Id: texto que não se repete";
            if (string.IsNullOrWhiteSpace(chapter.Name) || string.IsNullOrWhiteSpace(chapter.Text)) return $"{here}: precisa de Name e Text";
            if (chapter.Goals is not { Count: > 0 and <= MaxGoals }) return $"{here}.Goals: de 1 a {MaxGoals} objetivos";
            if (chapter.Needed is < 1 || chapter.Needed > chapter.Goals.Count) return $"{here}.Needed: de 1 a quantos objetivos o capítulo tem";
            var goals = new HashSet<string>(StringComparer.Ordinal);
            for (int g = 0; g < chapter.Goals.Count; g++)
            {
                var goal = chapter.Goals[g];
                string spot = string.Create(CultureInfo.InvariantCulture, $"{here}.Goals[{g}]");
                if (string.IsNullOrWhiteSpace(goal?.Id) || !goals.Add(goal.Id)) return $"{spot}.Id: texto que não se repete no capítulo";
                if (string.IsNullOrWhiteSpace(goal.Text)) return $"{spot}.Text: diga o objetivo";
                if (goal.Times is not (> 0 and <= 1_000_000)) return $"{spot}.Times: número maior que zero";
                if (CampaignCount.Parse(goal.Counts) is null) return $"{spot}.Counts: {CampaignCount.Help}";
                if (goal.Where is { } where && CampaignPlace.Parse(where) is null) return $"{spot}.Where: {CampaignPlace.Help}";
            }
        }

        return null;
    }
}

/// <param name="Needed">Quantos objetivos fecham o capítulo; nulo = todos os que este mundo permite.</param>
public sealed record CampaignChapter(string Id, string Name, string Text, IReadOnlyList<CampaignGoal> Goals,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Needed = null);

/// <param name="Text">O que o jogador lê; <c>{who}</c> vira o nome de quem <paramref name="Where"/> achou.</param>
/// <param name="Counts">O que se conta (<see cref="CampaignCount"/>), sempre algo que só cresce.</param>
/// <param name="Where">Onde isso está agora (<see cref="CampaignPlace"/>). Num mundo que não tem ninguém assim, o objetivo sai do capítulo.</param>
public sealed record CampaignGoal(string Id, string Text, string Counts, double Times = 1,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Where = null);

public enum CampaignCountKind { Mastery, Forms, Form, Power, Knows, Age, Event, Did, Tried }

/// <summary>O que um objetivo conta, escrito como texto no dado: domínio do poder, formas que sabe, um poder ou uma forma, conhecer quem tem um poder, anos de vida,
/// acontecimentos da biografia (<c>event</c>, só os que pesam o bastante para entrar nela), ordens do jogador a este corpo (<c>did</c>: o comando, a ação ou o verbo)
/// e quantas coisas diferentes ele pediu assim (<c>tried</c>).</summary>
public sealed record CampaignCount(CampaignCountKind Kind, string Id, IReadOnlyList<WorldEventKind> Events)
{
    public const string Help = "use mastery, forms, form:<id>, power:<id>, knows:<id do poder>, age, event:<acontecimento>[|<outro>], did:<comando, ação ou verbo>[|<outro>] ou tried:<comando>";

    public static CampaignCount? Parse(string? text)
    {
        var (head, rest) = Cut(text);
        return (head, rest) switch
        {
            ("mastery", "") => new(CampaignCountKind.Mastery, "", []),
            ("forms", "") => new(CampaignCountKind.Forms, "", []),
            ("age", "") => new(CampaignCountKind.Age, "", []),
            ("form", { Length: > 0 }) => new(CampaignCountKind.Form, rest, []),
            ("power", { Length: > 0 }) => new(CampaignCountKind.Power, rest, []),
            ("knows", { Length: > 0 }) => new(CampaignCountKind.Knows, rest, []),
            ("did", { Length: > 0 }) => new(CampaignCountKind.Did, rest, []),
            ("tried", { Length: > 0 }) => new(CampaignCountKind.Tried, rest, []),
            ("event", { Length: > 0 }) => Kinds(rest) is { } kinds ? new(CampaignCountKind.Event, rest, kinds) : null,
            _ => null,
        };
    }

    internal static (string Head, string Tail) Cut(string? text) =>
        text is null ? ("", "") : text.IndexOf(':') is > 0 and var at ? (text[..at], text[(at + 1)..]) : (text, "");

    private static List<WorldEventKind>? Kinds(string text)
    {
        var kinds = new List<WorldEventKind>();
        foreach (string name in text.Split('|'))
        {
            if (!Enum.TryParse<WorldEventKind>(name, out var kind) || !Enum.IsDefined(kind) || kind.ToString() != name) return null;
            kinds.Add(kind);
        }

        return kinds;
    }
}

/// <summary>Onde o objetivo está: <c>carrier:&lt;poder&gt;</c> (a pessoa viva mais perto que o porta) ou <c>source:&lt;emissor&gt;</c> (o lugar de um emissor com célula).</summary>
public sealed record CampaignPlace(bool Person, string Id)
{
    public const string Help = "use carrier:<id do poder> ou source:<id do emissor>";

    public static CampaignPlace? Parse(string? text) => CampaignCount.Cut(text) switch
    {
        ("carrier", { Length: > 0 } id) => new(true, id),
        ("source", { Length: > 0 } id) => new(false, id),
        _ => null,
    };
}
