using System.Text.Json.Nodes;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using static LivingWorld.Simulation.Extraordinary.Culture.PowerRealtimeLoader;

namespace LivingWorld.Simulation.Extraordinary.Culture;

/// <summary>#1371: o bloco opcional <c>Extraordinary.Study</c>. Estrito como o resto: o erro cita o campo.</summary>
internal static class PowerStudyLoader
{
    internal const string Root = "Extraordinary.Study";

    internal static Result<PowerStudyRules?> Load(JsonObject extraordinary, IReadOnlyList<PowerDescriptor> powers, PowerOriginRules? origins)
    {
        if (extraordinary["Study"] is not { } node) return Result<PowerStudyRules?>.Ok(null);
        try
        {
            var block = Object(node, Root, "Folk", "Spells", "Kits", "Classes", "Hidden", "Secrecy", "Brews", "Society", "Desks");
            var folk = Object(block["Folk"] ?? throw new FieldError($"{Root}.Folk: campo obrigatório ausente"), $"{Root}.Folk", "Power", "Share", "StartPerYear", "Born");
            var brews = List(block, Root, "Brews", Brew);
            var spells = List(block, Root, "Spells", Spell);
            var rules = new PowerStudyRules(
                new StudyFolk(Power(folk, $"{Root}.Folk", "Power"), Int(folk, $"{Root}.Folk", "Share", 0, 0, 1000), Int(folk, $"{Root}.Folk", "StartPerYear", 60, 0, 1000),
                    folk["Born"] is null ? null : List(folk, $"{Root}.Folk", "Born", Born)),
                spells, List(block, Root, "Kits", Kit), List(block, Root, "Classes", Class), List(block, Root, "Hidden", Hidden), brews, Secrecy(block["Secrecy"]));
            rules = rules with { Society = PowerSocietyLoader.Load(block["Society"], rules, powers, origins), Desks = block["Desks"] is null ? null : List(block, Root, "Desks", Desk) };
            Unique(rules.Spells.Select(s => s.Power), "Spells", "Power");
            Unique(rules.Kits.Select(k => k.Artifact), "Kits", "Artifact");
            Unique(rules.Classes.Select(c => c.Id), "Classes", "Id");
            Unique(rules.Brews.Select(b => b.Id), "Brews", "Id");
            // sem manifestação ninguém vê o poder ser usado: com segredo no mundo, isso seria um furo calado
            if (rules.Secrecy is not null && rules.Spells.Select(s => s.Power).Concat(rules.Kits.SelectMany(k => origins!.Artifacts.First(a => a.Id == k.Artifact).Powers))
                .FirstOrDefault(id => powers.First(p => p.Id == id) is { Mode: "Active", Manifestations.Count: 0 }) is { } silent)
                throw new FieldError($"{Root}.Secrecy: o poder '{silent}' precisa de Manifestations, ou ninguém o vê ser usado");
            return Result<PowerStudyRules?>.Ok(rules);

            StudyClass Class(JsonNode? entry, string at)
            {
                var o = Object(entry, at, "Id", "Name", "Days", "Hour", "Hours", "Place", "Teaches", "FromAgeYears", "ToAgeYears", "Size", "PerHour");
                string id = Need(o, at, "Id");
                var teaches = Texts(o, at, "Teaches");
                if (teaches.Count == 0) throw new FieldError($"{at}.Teaches: diga o que a turma ensina");
                if (teaches.FirstOrDefault(t => spells.All(s => s.Power != t) && brews.All(b => b.Id != t)) is { } unknown)
                    throw new FieldError($"{at}.Teaches: '{unknown}' não é feitiço nem poção deste bloco");
                int from = Int(o, at, "FromAgeYears", 11, 5, 120), to = Int(o, at, "ToAgeYears", 17, 5, 120);
                if (to < from) throw new FieldError($"{at}.ToAgeYears: menor que FromAgeYears");
                int hour = Int(o, at, "Hour", 14, 0, 23), hours = Int(o, at, "Hours", 1, 1, 8);
                if (hour + hours > 24) throw new FieldError($"{at}.Hours: a aula passa da meia-noite");
                return new StudyClass(id, Text(o, at, "Name") ?? id, Days(o, at), hour, hours, Int(o, at, "Place", 0, 0, short.MaxValue), teaches, from, to,
                    Int(o, at, "Size", 12, 1, 200), Int(o, at, "PerHour", 30, 1, 1000));
            }
        }
        catch (FieldError error)
        {
            return Result<PowerStudyRules?>.Fail(error.Message);
        }

        string Power(JsonObject o, string at, string field)
        {
            string id = Need(o, at, field);
            return powers.Any(p => p.Id == id) ? id : throw new FieldError($"{at}.{field}: poder ausente '{id}'");
        }

        StudyBorn Born(JsonNode? entry, string at)
        {
            var o = Object(entry, at, "Power", "People");
            return new StudyBorn(Power(o, at, "Power"), Texts(o, at, "People"));
        }

        string Artifact(JsonObject o, string at, string field, bool required)
        {
            string id = required ? Need(o, at, field) : Text(o, at, field) ?? "";
            return id.Length == 0 || origins?.Artifacts.Any(a => a.Id == id) == true ? id : throw new FieldError($"{at}.{field}: objeto ausente '{id}' em Extraordinary.Origins.Artifacts");
        }

        StudySpell Spell(JsonNode? entry, string at)
        {
            var o = Object(entry, at, "Power", "Conduit", "Word", "Gesture", "Difficulty", "Floor", "PerCast", "FromAgeYears", "Backfire");
            string power = Power(o, at, "Power");
            if (powers.First(p => p.Id == power).Mode != "Active") throw new FieldError($"{at}.Power: '{power}' precisa de Mode Active (feitiço se lança por vontade)");
            return new StudySpell(power, Artifact(o, at, "Conduit", required: false), Text(o, at, "Word") ?? "", Text(o, at, "Gesture") ?? "",
                Int(o, at, "Difficulty", 500, 0, 1000), Int(o, at, "Floor", 10, 0, 1000), Int(o, at, "PerCast", 12, 0, 1000), Int(o, at, "FromAgeYears", 11, 5, 120), List(o, at, "Backfire", Backfire));
        }

        StudyBackfire Backfire(JsonNode? entry, string at)
        {
            var o = Object(entry, at, "Harm", "Chance", "CareDays");
            string harm = Need(o, at, "Harm");
            if (PowerFormTokens.Harm(harm) is not { IsSuccess: true, Value.Kind: not PowerFormTokens.Age }) throw new FieldError($"{at}.Harm: token '{harm}' inválido (use wound|health|sight|hearing:<1-100>)");
            return new StudyBackfire(harm, Int(o, at, "Chance", 200, 1, 1000), Number(o, at, "CareDays", 3, 0, 3650));
        }

        StudyKit Kit(JsonNode? entry, string at)
        {
            var o = Object(entry, at, "Artifact", "FromAgeYears", "PerHome", "Shop", "Price", "Look", "Ride", "SharePm");
            return new StudyKit(Artifact(o, at, "Artifact", required: true), Int(o, at, "FromAgeYears", 11, 0, 120), Flag(o, at, "PerHome"), Int(o, at, "Shop", 0, 0, short.MaxValue),
                Int(o, at, "Price", 0, 0, 10_000_000), Text(o, at, "Look") ?? "", Flag(o, at, "Ride"), Int(o, at, "SharePm", 1000, 0, 1000));
        }

        StudyHidden Hidden(JsonNode? entry, string at)
        {
            var o = Object(entry, at, "Name", "X", "Y", "Width", "Height", "Meet");
            var area = new StudyHidden(Need(o, at, "Name"), Int(o, at, "X", 0, 0, 100_000), Int(o, at, "Y", 0, 0, 100_000), Int(o, at, "Width", 1, 1, 100_000), Int(o, at, "Height", 1, 1, 100_000));
            if (o["Meet"] is not JsonArray meet) return o["Meet"] is null ? area : throw new FieldError($"{at}.Meet: use [x, y]");
            if (meet.Count != 2 || meet[0] is not JsonValue mx || meet[1] is not JsonValue my || !mx.TryGetValue(out int x) || !my.TryGetValue(out int y) || !area.Has(new(x, y))) throw new FieldError($"{at}.Meet: [x, y] dentro da própria área");
            return area with { Meet = new(x, y) };
        }

        StudyDesk Desk(JsonNode? entry, string at)
        {
            var o = Object(entry, at, "Use", "Of", "PerHour", "UpTo");
            string of = Need(o, at, "Of");
            if (of is not ("spell" or "brew")) throw new FieldError($"{at}.Of: use spell ou brew");
            return new StudyDesk(Need(o, at, "Use"), of, Int(o, at, "PerHour", 20, 1, 1000), Int(o, at, "UpTo", 500, 1, 1000));
        }

        StudyBrew Brew(JsonNode? entry, string at)
        {
            var o = Object(entry, at, "Id", "Name", "Axis", "Substances", "Minutes", "Difficulty", "PerBrew", "FromAgeYears", "Effects");
            string id = Need(o, at, "Id");
            var doses = List(o, at, "Substances", static (d, where) =>
            {
                var dose = Object(d, where, "Substance", "Doses");
                return new StudyDose(Int(dose, where, "Substance", 0, 1, short.MaxValue), Int(dose, where, "Doses", 1, 1, 20));
            });
            if (doses.Count == 0) throw new FieldError($"{at}.Substances: ao menos uma substância");
            var effects = Tokens(o, at, "Effects", static token =>
                ExtraordinaryPrimitiveCatalog.Validate(ExtraordinaryMechanicRegistry.Default, token, ExtraordinaryMechanicKind.Effect) is { IsSuccess: false } bad ? bad.Error
                : !token.StartsWith("npc.", StringComparison.Ordinal) && !token.StartsWith("energy.restore:", StringComparison.Ordinal) && !token.StartsWith("spell.veil:", StringComparison.Ordinal) || !ExtraordinaryMechanicSupport.ParseAmount(token, "Effects", allowSigned: true).IsSuccess
                    ? $"token '{token}' não vale numa poção (use npc.<atributo>:±n, energy.restore:±n ou spell.veil:<segundos>)" : null);
            if (effects.Count == 0) throw new FieldError($"{at}.Effects: ao menos um efeito");
            return new StudyBrew(id, Text(o, at, "Name") ?? id, Need(o, at, "Axis"), doses, Int(o, at, "Minutes", 60, 1, 60 * 24 * 60), Int(o, at, "Difficulty", 400, 0, 1000),
                Int(o, at, "PerBrew", 60, 0, 1000), Int(o, at, "FromAgeYears", 11, 5, 120), effects);
        }
    }

    private static StudySecrecy? Secrecy(JsonNode? node)
    {
        if (node is null) return null;
        const string at = $"{Root}.Secrecy";
        var o = Object(node, at, "FinePerWitness", "SuspendAfter", "SuspendHours", "EraseAfterHours", "EraseCells");
        return new StudySecrecy(Int(o, at, "FinePerWitness", 0, 0, 1_000_000), Int(o, at, "SuspendAfter", 3, 1, 1000), Int(o, at, "SuspendHours", 24, 1, 8760),
            Int(o, at, "EraseAfterHours", 6, 0, 8760), Int(o, at, "EraseCells", 10, 1, 1000));
    }

    internal static List<T> List<T>(JsonObject block, string at, string field, Func<JsonNode?, string, T> read)
    {
        if (block[field] is not { } node) return [];
        if (node is not JsonArray array) throw new FieldError($"{at}.{field}: deve ser uma lista");
        return array.Select((entry, i) => read(entry, $"{at}.{field}[{i}]")).ToList();
    }

    internal static string Need(JsonObject block, string at, string field) => Text(block, at, field) ?? throw new FieldError($"{at}.{field}: campo obrigatório ausente");

    internal static int Int(JsonObject block, string at, string field, int missing, int min, int max)
    {
        double value = Number(block, at, field, missing, min, max);
        return value == Math.Floor(value) ? (int)value : throw new FieldError($"{at}.{field}: use um número inteiro");
    }

    internal static bool Flag(JsonObject block, string at, string field)
    {
        bool on = false;
        return block[field] is not { } flag ? false : flag is JsonValue value && value.TryGetValue(out on) ? on : throw new FieldError($"{at}.{field}: use true ou false");
    }

    internal static List<string> Texts(JsonObject block, string at, string field) => List(block, at, field, static (entry, where) =>
        entry is JsonValue value && value.TryGetValue(out string? text) && !string.IsNullOrWhiteSpace(text) ? text : throw new FieldError($"{where}: texto inválido"));

    internal static List<int> Days(JsonObject block, string at)
    {
        var days = List(block, at, "Days", static (entry, where) => entry is JsonValue value && value.TryGetValue(out int day) && day is >= 0 and <= 6 ? day : throw new FieldError($"{where}: use de 0 a 6"));
        return days.Count == 0 ? throw new FieldError($"{at}.Days: ao menos um dia") : days;
    }

    internal static void Unique(IEnumerable<string> ids, string list, string field)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string id in ids) if (!seen.Add(id)) throw new FieldError($"{Root}.{list}[].{field}: repetido '{id}'");
    }
}
