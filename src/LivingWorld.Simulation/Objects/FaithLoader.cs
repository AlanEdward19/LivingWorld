using System.Text.Json.Nodes;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Objects;

/// <summary>#305: lê o bloco <c>Faith</c> com o caminho do campo em cada erro. Ausente = nulo (ninguém tem fé no mundo, byte a byte como antes).</summary>
public static class FaithLoader
{
    private const string Root = "Faith";

    /// <param name="knownPractice">O id é de um uso, de um passatempo ou de uma interação do cenário?</param>
    public static Result<FaithRules?> Parse(JsonNode? node, Func<string, bool> knownPractice)
    {
        if (node is null) return Result<FaithRules?>.Ok(null);
        if (node is not JsonObject o) return Fail($"{Root}: precisa ser um objeto {{base, levels, ...}}");
        if (!Number(o["base"], out double start) || start is < 0 or > 100) return Fail($"{Root}.base: de 0 a 100 (a fé de quem tem o caráter no meio)");
        double jitter = 0, perYear = 0, fromAge = 0, drift = 1, shiftMax = 0;
        if (!Optional(o["jitter"], 0, 50, ref jitter)) return Fail($"{Root}.jitter: de 0 a 50 (o sorteio fixo de cada pessoa, para cada lado)");
        if (!Optional(o["perYear"], -5, 5, ref perYear)) return Fail($"{Root}.perYear: de -5 a 5 (pontos por ano de vida acima de fromAge)");
        if (!Optional(o["fromAge"], 0, 150, ref fromAge) || fromAge != Math.Floor(fromAge)) return Fail($"{Root}.fromAge: anos inteiros de 0 a 150");
        if (!Optional(o["driftPerDay"], 0, 100, ref drift)) return Fail($"{Root}.driftPerDay: de 0 a 100 (pontos por dia de volta ao que o caráter pede)");
        if (!Optional(o["shiftMax"], 1, 100, ref shiftMax)) return Fail($"{Root}.shiftMax: de 1 a 100 (até onde o que a pessoa vive a afasta do que o caráter pede)");

        var traits = new SortedDictionary<string, double>(StringComparer.Ordinal);
        if (o["traits"] is { } traitNode)
        {
            if (traitNode is not JsonObject list) return Fail($"{Root}.traits: {{traço: peso}}");
            foreach (var (trait, value) in list)
                if (!HomeLifeLoader.Traits.Contains(trait) || !Number(value, out double weight) || weight is < -100 or > 100) return Fail($"{Root}.traits.{trait}: traço de {string.Join("|", HomeLifeLoader.Traits)} com peso de -100 a 100");
                else traits[trait] = weight;
        }

        var practices = new SortedDictionary<string, double>(StringComparer.Ordinal);
        if (o["practices"] is { } practiceNode)
        {
            if (practiceNode is not JsonObject list) return Fail($"{Root}.practices: {{prática: pontos}}");
            foreach (var (id, value) in list)
                if (id is not (FaithRules.Witness or FaithRules.Relief) && !knownPractice(id)) return Fail($"{Root}.practices.{id}: não é uso, passatempo nem interação do cenário (nem {FaithRules.Witness}, {FaithRules.Relief})");
                else if (!Number(value, out double points) || points is < -100 or > 100) return Fail($"{Root}.practices.{id}: pontos de -100 a 100");
                else practices[id] = points;
        }

        if (o["levels"] is not JsonArray { Count: > 0 } bands) return Fail($"{Root}.levels: lista de {{from, label}} obrigatória");
        var levels = new List<FaithLevel>();
        for (int i = 0; i < bands.Count; i++)
        {
            string at = $"{Root}.levels[{i}]";
            if (bands[i] is not JsonObject b || !Number(b["from"], out double from) || from is < 0 or > 100 || levels.Count > 0 && from <= levels[^1].From) return Fail($"{at}.from: de 0 a 100, crescente");
            if (!Text(b["label"], out var label)) return Fail($"{at}.label: texto de 1 a 24 caracteres");
            string? female = null;
            if (b["labelFemale"] is not null && !Text(b["labelFemale"], out female)) return Fail($"{at}.labelFemale: texto de 1 a 24 caracteres");
            levels.Add(new FaithLevel(from, label!, female));
        }

        return levels[0].From > 0
            ? Fail($"{Root}.levels[0].from: a primeira faixa começa em 0")
            : Result<FaithRules?>.Ok(new FaithRules(start, jitter, traits, perYear, (int)fromAge, drift, practices, levels, shiftMax > 0 ? shiftMax : null));
    }

    private static Result<FaithRules?> Fail(string error) => Result<FaithRules?>.Fail(error);

    private static bool Optional(JsonNode? node, double min, double max, ref double value) =>
        node is null || Number(node, out value) && value >= min && value <= max;

    private static bool Number(JsonNode? node, out double value)
    {
        value = 0;
        return node is JsonValue v && v.TryGetValue(out value) && double.IsFinite(value);
    }

    private static bool Text(JsonNode? node, out string? value)
    {
        value = null;
        return node is JsonValue v && v.TryGetValue(out value) && value is { Length: > 0 and <= 24 };
    }
}
