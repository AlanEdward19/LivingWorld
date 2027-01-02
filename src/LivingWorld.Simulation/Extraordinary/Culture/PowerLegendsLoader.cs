using System.Text.Json.Nodes;
using LivingWorld.Domain.Extraordinary;
using static LivingWorld.Simulation.Extraordinary.Culture.PowerRealtimeLoader;
using static LivingWorld.Simulation.Extraordinary.Culture.PowerStudyLoader;

namespace LivingWorld.Simulation.Extraordinary.Culture;

/// <summary>#1371: as partes <c>Robes</c>, <c>Relics</c> e <c>Figures</c> de <c>Extraordinary.Study.Society</c>. Estrito: o erro cita o campo.</summary>
internal static class PowerLegendsLoader
{
    private static readonly string[] Hats = ["", "pointed", "wide", "hood"];

    internal static StudyWardrobe? Robes((JsonNode Node, string At)? part)
    {
        if (part is not var (raw, at)) return null;
        var o = Object(raw, at, "Name", "Shop", "Price", "Days", "FromAgeYears", "Uniform", "Styles", "Palette");
        var styles = List(o, at, "Styles", Robe);
        if (styles.All(s => s.Trait is null)) throw new FieldError($"{at}.Styles: ao menos um modelo com Trait, para quem não tem outro");
        var palette = List(o, at, "Palette", static (entry, where) => entry is JsonValue v && v.TryGetValue(out string? text) ? Colors(text, where, 2) : throw new FieldError($"{where}: use rrggbb/rrggbb"));
        if (palette.Count == 0) throw new FieldError($"{at}.Palette: ao menos um par de cores");
        return new StudyWardrobe(Need(o, at, "Name"), Int(o, at, "Shop", 0, 0, short.MaxValue), Int(o, at, "Price", 0, 0, 10_000_000), Int(o, at, "Days", 1440, 1, 365_000), Int(o, at, "FromAgeYears", 11, 0, 120),
            Robe(o["Uniform"], $"{at}.Uniform"), styles, palette);
    }

    private static StudyRobe Robe(JsonNode? entry, string at)
    {
        var o = Object(entry, at, "Name", "Cloth", "Trim", "Hat", "Cape", "Places", "Who", "Trait");
        string hat = Text(o, at, "Hat") ?? "";
        if (!Hats.Contains(hat, StringComparer.Ordinal)) throw new FieldError($"{at}.Hat: use {string.Join(", ", Hats.Skip(1))}");
        string? who = Text(o, at, "Who");
        if (who is not (null or Who.Head or Who.Lord or Who.Circle)) throw new FieldError($"{at}.Who: use {Who.Head}, {Who.Lord} ou {Who.Circle}");
        var places = List(o, at, "Places", static (place, where) => place is JsonValue v && v.TryGetValue(out int id) && id is > 0 and <= short.MaxValue ? id : throw new FieldError($"{where}: use o id de um tipo de lugar"));
        return new StudyRobe(Need(o, at, "Name"), Colors(Need(o, at, "Cloth"), $"{at}.Cloth", 1), Colors(Need(o, at, "Trim"), $"{at}.Trim", 1), hat, Flag(o, at, "Cape"), places, who,
            o["Trait"] is null ? null : PowerSocietyLoader.Trait(o, at));
    }

    internal static class Who
    {
        internal const string Head = "head", Lord = "lord", Circle = "circle", Old = "old";
    }

    internal static string? Pair(JsonObject o, string at, string field) => Text(o, at, field) is { } text ? Colors(text, $"{at}.{field}", 2) : null;

    private static string Colors(string text, string at, int count)
    {
        var all = text.Split('/');
        return all.Length == count && all.All(c => c.Length == 6 && c.All(char.IsAsciiHexDigit)) ? text.ToLowerInvariant() : throw new FieldError($"{at}: use {(count == 1 ? "rrggbb" : "rrggbb/rrggbb")}");
    }

    internal static StudyRelics? Relics((JsonNode Node, string At)? part, PowerStudyRules study, PowerOriginRules? origins)
    {
        if (part is not var (raw, at)) return null;
        var o = Object(raw, at, "Name", "Story", "Items");
        var items = List(o, at, "Items", (entry, where) =>
        {
            var item = Object(entry, where, "Artifact", "Name", "Holder", "As", "HelpPm");
            string artifact = Need(item, where, "Artifact"), holder = Text(item, where, "Holder") ?? Who.Old;
            if (origins?.Artifacts.Any(a => a.Id == artifact) != true) throw new FieldError($"{where}.Artifact: objeto ausente '{artifact}' em Extraordinary.Origins.Artifacts");
            if (study.Kits.Any(k => k.Artifact == artifact)) throw new FieldError($"{where}.Artifact: '{artifact}' é peça de todos (Kits); a relíquia é uma só");
            if (holder is not (Who.Head or Who.Lord or Who.Old)) throw new FieldError($"{where}.Holder: use {Who.Head}, {Who.Lord} ou {Who.Old}");
            string? conduit = Text(item, where, "As");
            if (conduit is not null && study.Kits.All(k => k.Artifact != conduit)) throw new FieldError($"{where}.As: '{conduit}' não está em Kits");
            return new StudyRelic(artifact, Text(item, where, "Name") ?? artifact, holder, conduit, Int(item, where, "HelpPm", 0, 0, 1000));
        });
        Unique(items.Select(i => i.Artifact), "Society.Relics.Items", "Artifact");
        return new StudyRelics(Need(o, at, "Name"), Text(o, at, "Story") ?? "", items);
    }

    internal static StudyFigures? Figures((JsonNode Node, string At)? part)
    {
        if (part is not var (raw, at)) return null;
        var o = Object(raw, at, "Head", "Lord");
        return new StudyFigures(Figure(o["Head"], $"{at}.Head", 50), Figure(o["Lord"], $"{at}.Lord", 25));
    }

    private static StudyFigure? Figure(JsonNode? node, string at, int age)
    {
        if (node is null) return null;
        var o = Object(node, at, "Title", "Assumed", "Person", "FromAgeYears", "Skill");
        return new StudyFigure(Need(o, at, "Title"), Text(o, at, "Assumed") ?? "", Text(o, at, "Person"), Int(o, at, "FromAgeYears", age, 18, 120), Int(o, at, "Skill", 900, 0, 1000));
    }
}
