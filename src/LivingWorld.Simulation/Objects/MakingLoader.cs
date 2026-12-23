using System.Globalization;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Objects;

/// <summary>#304: lê o bloco <c>Making</c> (a invenção no sandbox) com o caminho do campo em cada erro. Ausente = nulo (ninguém inventa, como antes).</summary>
public static class MakingLoader
{
    private const string Root = "Making";
    private static readonly string[] TextKeys = ["name", "ride", "wish", "wishRide", "lack", "walking", "started", "invented", "failed", "copied", "encaixe", "quebrou", "lento"];

    public static Result<MakingRules?> Parse(JsonNode? node, HomeCatalog? home, NeedCatalog? needs, CareerCatalog? careers, MoodCatalog? moods)
    {
        if (node is null) return Result<MakingRules?>.Ok(null);
        if (node is not JsonObject o) return Fail($"{Root}: objeto com as regras da invenção");
        if (home is null) return Fail($"{Root}: precisa do bloco Home (a peça nova se vende e se põe em casa)");
        if (needs?.DayPlan?.Goals is null) return Fail($"{Root}: precisa de DayPlan.goals (a casa compra a peça nova pela vontade)");
        if (careers is null || careers.Careers.All(c => c.Workshop is null)) return Fail($"{Root}: precisa de uma carreira com workshop (a bancada)");

        var skills = new List<int>();
        if (o["skills"] is not JsonArray list || list.Count is 0 or > 8) return Fail($"{Root}.skills: de 1 a 8 habilidades de ofício");
        foreach (var s in list)
            if (!Number(s, out var id) || id != Math.Floor(id) || id < 0 || skills.Contains((int)id)) return Fail($"{Root}.skills: '{s}' não é uma habilidade (inteiro, sem repetir)");
            else skills.Add((int)id);

        string? aspiration = null;
        if (o["aspiration"] is { } an && (!Text(an, out aspiration!) || moods?.Aspirations.Any(a => a.Id == aspiration) != true)) return Fail($"{Root}.aspiration: aspiração de Moods.aspirations");
        string? error = null;
        double Read(JsonObject from, string at, string key, double min, double max, bool whole = false)
        {
            if (Number(from[key], out var v) && v >= min && v <= max && (!whole || v == Math.Floor(v))) return v;
            error ??= string.Create(CultureInfo.InvariantCulture, $"{at}.{key}: número{(whole ? " inteiro" : "")} de {min} a {max}");
            return min;
        }

        double N(string key, double min, double max, bool whole = false) => Read(o, Root, key, min, max, whole);
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in TextKeys)
            if (!Text((o["texts"] as JsonObject)?[key], out var text) || text.Length is 0 or > 160) return Fail($"{Root}.texts.{key}: texto de 1 a 160");
            else texts[key] = text;

        if (o["wish"] is not JsonObject w) return Fail($"{Root}.wish: {{chance, traits?}}");
        var traits = new Dictionary<string, double>(StringComparer.Ordinal);
        if (w["traits"] is { } tn)
        {
            if (tn is not JsonObject to) return Fail($"{Root}.wish.traits: traço → peso");
            foreach (var (key, v) in to.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                if (!HomeLifeLoader.Traits.Contains(key) || !Number(v, out var weight) || weight is < -5 or > 5) return Fail($"{Root}.wish.traits.{key}: traço da personalidade com peso de -5 a 5");
                else traits[key] = weight;
        }

        var wish = new MakingWish(Read(w, $"{Root}.wish", "chance", 0, 100), traits);
        MakingRide? ride = null;
        if (o["ride"] is { } rn)
        {
            if (rn is not JsonObject r) return Fail($"{Root}.ride: as medidas do corpo e da madeira para o veículo");
            double R(string key, double min, double max, bool whole = false) => Read(r, $"{Root}.ride", key, min, max, whole);
            if (!Text(r["color"], out var color) || color.Length != 6 || !color.All(Uri.IsHexDigit)) return Fail($"{Root}.ride.color: cor em hexadecimal (6 dígitos)");
            ride = new MakingRide(R("powerW", 1, 2000), R("riderKg", 20, 300), R("rolling", 0.0005, 1), R("dragAreaM2", 0.01, 5), R("densityKgM3", 50, 20000), R("bendMpa", 0.1, 5000), R("safetyFactor", 1, 20),
                R("kgPerUnit", 0.1, 1000), R("minGain", 1, 20), R("walkedHours", 0.05, 168), R("judgmentNoise", 0, 1), (int)R("tries", 1, 200, whole: true), R("hoursPerKg", 0, 100), color);
        }

        var rules = new MakingRules(skills, N("minSkill", 0, 100), N("dailyChance", 0, 1), N("tradeShare", 0, 1), (int)N("rememberDays", 1, 3650, whole: true), aspiration, N("aspirationFactor", 0, 10),
            (int)N("material", 0, 999, whole: true), (long)N("materialPrice", 0, 100000, whole: true), (int)N("jointHours", 0, 1000, whole: true), N("successBase", 0, 1), N("successPerSkill", 0, 1),
            N("copyHoursFactor", 1, 10), (int)N("maxKinds", 1, 500, whole: true), (int)N("gapDays", 1, 3650, whole: true), (int)N("hour", 0, 23, whole: true),
            (long)N("pricePerHour", 0, 100000, whole: true), (long)N("pricePerUnit", 0, 100000, whole: true), N("practicePerHour", 0, 10), wish, texts, ride);
        return error is null ? Result<MakingRules?>.Ok(rules) : Fail(error);
    }

    private static Result<MakingRules?> Fail(string error) => Result<MakingRules?>.Fail(error);

    private static bool Text(JsonNode? node, out string value)
    {
        value = "";
        if (node is not JsonValue v || !v.TryGetValue(out string? s) || s is null) return false;
        value = s;
        return true;
    }

    private static bool Number(JsonNode? node, out double value)
    {
        value = 0;
        if (node is not JsonValue v) return false;
        if (v.TryGetValue(out double d)) value = d;
        else if (v.TryGetValue(out int n)) value = n;
        else return false;
        return double.IsFinite(value);
    }
}
