using System.Text.Json.Nodes;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Extraordinary.Realtime;
using static LivingWorld.Simulation.Extraordinary.Culture.PowerRealtimeLoader;

namespace LivingWorld.Simulation.Extraordinary.Culture;

/// <summary>#1156: o bloco opcional <c>Energy.Sun</c>. Estrito como o resto de <c>Energy</c>: o erro cita o campo.</summary>
internal static class PowerSunLoader
{
    /// <summary>A superfície mais quente que se aceita (K): passa das anãs brancas e das estrelas de nêutrons jovens.</summary>
    internal const double MaxK = 10_000_000;

    internal static PowerSunDescriptor? Load(JsonNode? node, string at, IReadOnlyList<string> regen)
    {
        if (node is null) return null;
        var block = Object(node, at, "Stars", "Height", "Eclipse", "Weather", "PerKm", "Store");
        if (!regen.Any(token => PowerFormTokens.Regen(token) is { IsSuccess: true, Value.Source: PowerEnergySource.Sun }))
            throw new FieldError($"{at}: só vale com uma fonte 'sun:' em Regen");
        return new PowerSunDescriptor(
            Stars(block["Stars"], $"{at}.Stars"),
            Number(block, at, "Height", 0, 0, 100),
            Flag(block, at, "Eclipse"),
            Weather(block["Weather"], $"{at}.Weather"),
            Number(block, at, "PerKm", 0, 0, 1000),
            Store(block["Store"], $"{at}.Store"));
    }

    /// <summary>A luz que adoece aponta para uma fraqueza do cenário a que o próprio poder é vulnerável: sem isso não faria nada.</summary>
    internal static Result<Unit> CheckLinks(IReadOnlyList<PowerDescriptor> descriptors, PowerOriginRules? origins)
    {
        foreach (var power in descriptors)
            for (int i = 0; i < (power.Energy?.Sun?.Stars.Count ?? 0); i++)
            {
                if (power.Energy!.Sun!.Stars[i].Sickens is not { } type) continue;
                string at = $"Extraordinary.Descriptors[{power.Id}].Energy.Sun.Stars[{i}].Sickens";
                if (origins?.Weaknesses?.Any(rule => rule.Type == type) != true) return Result<Unit>.Fail($"{at}: '{type}' não está em Origins.Weaknesses");
                if (!power.IntrinsicVulnerabilities.Any(v => v == type || v.StartsWith(type + ":", StringComparison.Ordinal)))
                    return Result<Unit>.Fail($"{at}: '{type}' não está em IntrinsicVulnerabilities do poder");
            }
        return Result<Unit>.Ok(Unit.Value);
    }

    private static List<PowerStarBand> Stars(JsonNode? node, string list)
    {
        var bands = new List<PowerStarBand>();
        if (node is null) return bands;
        if (node is not JsonArray { Count: > 0 } array) throw new FieldError($"{list}: deve ser uma lista não vazia");
        foreach (var entry in array)
        {
            string at = $"{list}[{bands.Count}]";
            var block = Object(entry, at, "FromK", "ToK", "Percent", "Power", "Effects", "Sickens", "Name");
            var band = new PowerStarBand(
                Number(block, at, "FromK", 0, 0, MaxK),
                Number(block, at, "ToK", MaxK, 0, MaxK),
                Number(block, at, "Percent", 100, -1000, 1000),
                Number(block, at, "Power", 100, 0, 100),
                PassiveEffects(block, at, "Effects", "sob uma estrela"),
                Text(block, at, "Sickens"),
                Text(block, at, "Name"));
            if (band.ToK <= band.FromK) throw new FieldError($"{at}.ToK: deve ser maior que FromK");
            if (bands.Count > 0 && band.FromK < bands[^1].ToK) throw new FieldError($"{at}.FromK: a faixa começa antes do fim da anterior");
            bands.Add(band);
        }
        return bands;
    }

    private static PowerSkyCover? Weather(JsonNode? node, string at)
    {
        if (node is null) return null;
        var block = Object(node, at, "Rain", "Snow", "Storm", "Cloud");
        return new PowerSkyCover(Number(block, at, "Rain", 100, 0, 100), Number(block, at, "Snow", 100, 0, 100), Number(block, at, "Storm", 100, 0, 100),
            block["Cloud"] is null ? null : Number(block, at, "Cloud", 100, 0, 100));
    }

    private static PowerSunStore? Store(JsonNode? node, string at)
    {
        if (node is null) return null;
        var block = Object(node, at, "Max", "Keep", "PerHour", "Start");
        foreach (string field in (string[])["Max", "Keep", "PerHour"])
            if (block[field] is null) throw new FieldError($"{at}.{field}: campo obrigatório ausente");
        return new PowerSunStore(Number(block, at, "Max", 0, 1, 1_000_000_000), Number(block, at, "Keep", 0, 0, 1000), Number(block, at, "PerHour", 0, 0, 1_000_000),
            Number(block, at, "Start", 0, 0, 1));
    }

    private static bool Flag(JsonObject block, string at, string field)
    {
        if (block[field] is not { } node) return false;
        if (node is JsonValue value && value.TryGetValue(out bool flag)) return flag;
        throw new FieldError($"{at}.{field}: deve ser true ou false");
    }
}
