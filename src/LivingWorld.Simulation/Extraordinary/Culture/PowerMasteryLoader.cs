using System.Text.Json.Nodes;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Objects;
using static LivingWorld.Simulation.Extraordinary.Culture.PowerRealtimeLoader;

namespace LivingWorld.Simulation.Extraordinary.Culture;

/// <summary>#1444: o bloco opcional <c>Extraordinary.Mastery</c> e o padrão dele, <c>scenarios/catalog/power-mastery.json</c>. Estrito como o resto: o erro cita o campo.</summary>
public static class PowerMasteryLoader
{
    private const string Root = "Extraordinary.Mastery";
    private const string Catalog = "power-mastery", Block = "PowerMastery";

    private static readonly Lazy<PowerMasteryRules> Read = new(() => Parse(Node()));

    /// <summary>Os níveis de todo mundo novo com poderes: o único lugar que os define (a criação do personagem e a tela leem daqui).</summary>
    public static PowerMasteryRules Default => Read.Value;

    internal static JsonNode Node() => HomeLifeLoader.Embedded(Catalog)?[Block]?.DeepClone() ?? throw new InvalidOperationException($"catálogo {Catalog} ausente");

    /// <summary>O mundo novo com poderes que não diz como se treina usa o padrão. Mundo salvo não passa por aqui.</summary>
    public static ExtraordinaryScenarioData ForNewWorld(ExtraordinaryScenarioData data) => data.Enabled && data.Mastery is null ? data with { Mastery = Default } : data;

    internal static Result<PowerMasteryRules?> Load(JsonObject extraordinary)
    {
        if (extraordinary["Mastery"] is not { } node) return Result<PowerMasteryRules?>.Ok(null);
        try
        {
            return Result<PowerMasteryRules?>.Ok(Parse(node));
        }
        catch (FieldError error)
        {
            return Result<PowerMasteryRules?>.Fail(error.Message);
        }
    }

    private static PowerMasteryRules Parse(JsonNode node)
    {
        var block = Object(node, Root, "Levels", "Marks", "Lesson", "Seasoned", "PerUse", "RealFactor", "SlipFactor", "SlipFear");
        var levels = new List<PowerMasteryLevel>();
        foreach (var (item, at) in Items(block, "Levels"))
        {
            var one = Object(item, at, "Id", "Name", "Text", "From", "Marks", "CostPercent", "CooldownPercent", "SlipPercent");
            levels.Add(new PowerMasteryLevel(Need(one, at, "Id"), Need(one, at, "Name"), Need(one, at, "Text"), Number(one, at, "From", 0, 0, 100),
                (int)Number(one, at, "Marks", 0, 0, PowerMarks.All.Count), Number(one, at, "CostPercent", 100, 1, 100), Number(one, at, "CooldownPercent", 100, 0, 100), Number(one, at, "SlipPercent", 0, 0, 100)));
            if (levels.Count == 1 ? levels[0].From != 0 || levels[0].Marks != 0 : levels[^1].From <= levels[^2].From || levels[^1].Marks < levels[^2].Marks)
                throw new FieldError($"{at}.From: o primeiro nível começa em 0 sem marcos, e cada um pede mais que o anterior");
        }
        if (levels.Count < 2) throw new FieldError($"{Root}.Levels: diga ao menos dois níveis");
        if (levels.Select(l => l.Id).Distinct(StringComparer.Ordinal).Count() != levels.Count) throw new FieldError($"{Root}.Levels[].Id: repetido");
        var marks = new List<PowerMarkRule>();
        foreach (var (item, at) in Items(block, "Marks"))
        {
            var one = Object(item, at, "Id", "Name", "How", "Times");
            string id = Need(one, at, "Id");
            if (!PowerMarks.All.Contains(id, StringComparer.Ordinal) || marks.Exists(m => m.Id == id)) throw new FieldError($"{at}.Id: use uma vez cada um de {string.Join(", ", PowerMarks.All)}");
            marks.Add(new PowerMarkRule(id, Need(one, at, "Name"), Need(one, at, "How"), (int)Number(one, at, "Times", 1, 1, 10_000)));
        }
        // ninguém pode ficar parado: a lição pede quem ensine, e o susto não vem a quem já chegou sabendo nem a quem teve sorte; ajudam, mas nenhum nível depende deles
        if (levels[^1].Marks > marks.Count(m => m.Id is PowerMarks.Real or PowerMarks.Train)) throw new FieldError($"{Root}.Levels[].Marks: pede mais marcos do que se vive sem quem ensine e sem susto");
        string seasoned = Need(block, Root, "Seasoned");
        if (!levels.Exists(l => l.Id == seasoned)) throw new FieldError($"{Root}.Seasoned: nível desconhecido '{seasoned}'");
        var lesson = Object(block["Lesson"], $"{Root}.Lesson", "Points", "RestHours", "MinCare");
        return new PowerMasteryRules(levels, marks,
            new PowerLessonRule(Number(lesson, $"{Root}.Lesson", "Points", 0, 0, 100), (int)Number(lesson, $"{Root}.Lesson", "RestHours", 24, 1, 100_000), Number(lesson, $"{Root}.Lesson", "MinCare", 0, 0, 100)),
            seasoned, Number(block, Root, "PerUse", 0, 0, 100), Number(block, Root, "RealFactor", 1, 1, 100), Number(block, Root, "SlipFactor", 0, 0, 1), Number(block, Root, "SlipFear", 0, 0, 1));
    }

    private static string Need(JsonObject block, string at, string field) => Text(block, at, field) ?? throw new FieldError($"{at}.{field}: campo obrigatório ausente");

    private static IEnumerable<(JsonNode? Item, string At)> Items(JsonObject block, string field) =>
        block[field] is JsonArray { Count: > 0 } array ? array.Select((item, i) => (item, $"{Root}.{field}[{i}]")) : throw new FieldError($"{Root}.{field}: deve ser uma lista não vazia");
}
