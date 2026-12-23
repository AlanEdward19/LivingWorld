using System.Text.Json.Nodes;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Extraordinary.Realtime;
using static LivingWorld.Simulation.Extraordinary.Culture.PowerRealtimeLoader;

namespace LivingWorld.Simulation.Extraordinary.Culture;

/// <summary>ADR-0073: o bloco opcional <c>Extraordinary.Origins</c>. Estrito como o resto: o erro cita o campo.</summary>
internal static class PowerOriginLoader
{
    private const string Root = "Extraordinary.Origins";

    internal static Result<PowerOriginRules?> Load(JsonObject extraordinary, IReadOnlyList<PowerDescriptor> descriptors)
    {
        if (extraordinary["Origins"] is not { } node) return Result<PowerOriginRules?>.Ok(null);
        try
        {
            var powers = descriptors.Select(d => d.Id).ToHashSet(StringComparer.Ordinal);
            var block = Object(node, Root, "Environment", "Emitters", "Exposures", "Artifacts");
            var artifacts = Items(block, "Artifacts", (item, at) => Artifact(item, at, powers));
            Unique("Artifacts", artifacts.Select(a => a.Id));
            var emitters = Items(block, "Emitters", (item, at) => Emitter(item, at, artifacts));
            Unique("Emitters", emitters.Select(e => e.Id));
            var exposures = Items(block, "Exposures", (item, at) => Exposure(item, at, powers, emitters));
            return Result<PowerOriginRules?>.Ok(new PowerOriginRules(Environment(block["Environment"]), emitters, exposures, artifacts));
        }
        catch (FieldError error)
        {
            return Result<PowerOriginRules?>.Fail(error.Message);
        }
    }

    private static List<T> Items<T>(JsonObject block, string field, Func<JsonNode?, string, T> read)
    {
        if (block[field] is not { } node) return [];
        if (node is not JsonArray array) throw new FieldError($"{Root}.{field}: deve ser uma lista");
        return array.Select((item, i) => read(item, $"{Root}.{field}[{i}]")).ToList();
    }

    private static void Unique(string field, IEnumerable<string> ids)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string id in ids)
            if (!seen.Add(id)) throw new FieldError($"{Root}.{field}[].Id: duplicado '{id}'");
    }

    private static PowerEnvironment Environment(JsonNode? node)
    {
        if (node is null) return PowerEnvironment.Usual;
        const string at = Root + ".Environment";
        var block = Object(node, at, "GravityG", "Star");
        return new PowerEnvironment(Number(block, at, "GravityG", 1, 0.01, 100), Number(block, at, "Star", 1, 0.01, 100));
    }

    private static string Required(JsonObject block, string at, string field) =>
        Text(block, at, field) ?? throw new FieldError($"{at}.{field}: campo obrigatório ausente");

    private static PowerEmitter Emitter(JsonNode? node, string at, IReadOnlyList<PowerArtifact> artifacts)
    {
        var block = Object(node, at, "Id", "Type", "Source", "RadiusM", "DosePerHour");
        string source = Required(block, at, "Source");
        if (PowerFormTokens.Emission(source) is { IsSuccess: false, Error: var why }) throw new FieldError($"{at}.Source: {why}");
        if (PowerFormTokens.Emission(source).Value is { Kind: PowerEmissionKind.Artifact, Key: var id } && artifacts.All(a => a.Id != id))
            throw new FieldError($"{at}.Source: objeto ausente '{id}'");
        if (block["RadiusM"] is null) throw new FieldError($"{at}.RadiusM: campo obrigatório ausente");
        return new PowerEmitter(Required(block, at, "Id"), Required(block, at, "Type"), source,
            Number(block, at, "RadiusM", 0, 0.1, 10_000), Number(block, at, "DosePerHour", 0, 0, 1_000_000));
    }

    private static PowerExposure Exposure(JsonNode? node, string at, HashSet<string> powers, IReadOnlyList<PowerEmitter> emitters)
    {
        var block = Object(node, at, "Type", "Threshold", "Powers", "HealthPerDose", "DecayPerDay");
        string type = Required(block, at, "Type");
        if (!emitters.Any(e => e.Type == type && e.DosePerHour > 0)) throw new FieldError($"{at}.Type: nada emana '{type}' com dose");
        if (block["Threshold"] is null) throw new FieldError($"{at}.Threshold: campo obrigatório ausente");
        return new PowerExposure(type, Number(block, at, "Threshold", 0, 0.001, 1_000_000), Granted(block, at, powers),
            Number(block, at, "HealthPerDose", 0, 0, 100), Number(block, at, "DecayPerDay", 0, 0, 1_000_000));
    }

    private static List<string> Granted(JsonObject block, string at, HashSet<string> powers) =>
        Tokens(block, at, "Powers", id => powers.Contains(id) ? null : $"poder ausente '{id}'");

    private static PowerArtifact Artifact(JsonNode? node, string at, HashSet<string> powers)
    {
        var block = Object(node, at, "Id", "Parts", "Powers", "Bond", "Keeps", "LifeHours", "WearHoursPerUse", "Value", "At");
        var granted = Granted(block, at, powers);
        if (granted.Count == 0) throw new FieldError($"{at}.Powers: deve dar ao menos um poder");
        string bond = Text(block, at, "Bond") ?? "touch";
        if (PowerFormTokens.Bond(bond) is { IsSuccess: false, Error: var why }) throw new FieldError($"{at}.Bond: {why}");
        bool keeps = false;
        if (block["Keeps"] is { } flag && (flag is not JsonValue value || !value.TryGetValue(out keeps))) throw new FieldError($"{at}.Keeps: deve ser true ou false");
        long life = Whole(block, at, "LifeHours");
        if (life == 0) throw new FieldError($"{at}.LifeHours: deve ser maior que zero");
        string? near = block["At"] is JsonValue ? Text(block, at, "At") : null;
        if (near is not null && PowerFormTokens.Near(near) is { IsSuccess: false, Error: var where }) throw new FieldError($"{at}.At: {where}");
        return new PowerArtifact(Required(block, at, "Id"), Parts(block["Parts"], $"{at}.Parts"), granted, bond, keeps, life,
            Whole(block, at, "WearHoursPerUse"), Whole(block, at, "Value"), near is null ? Cell(block["At"], $"{at}.At") : null, near);
    }

    private static CellCoord? Cell(JsonNode? node, string at)
    {
        if (node is null) return null;
        var block = Object(node, at, "X", "Y");
        return new CellCoord((int)Whole(block, at, "X"), (int)Whole(block, at, "Y"));
    }

    /// <summary>A peça em partes, como todo design: a primeira é a raiz e as outras se prendem a ela.</summary>
    private static List<DesignPart> Parts(JsonNode? node, string at)
    {
        if (node is not JsonArray { Count: > 0 and <= Design.MaxParts } array) throw new FieldError($"{at}: lista de 1 a {Design.MaxParts} partes");
        return array.Select((item, i) =>
        {
            string here = $"{at}[{i}]";
            var block = Object(item, here, "Shape", "LengthMm", "WidthMm", "HeightMm", "WallMm", "Material", "Coating", "XMm", "YMm", "ZMm");
            if (!Enum.TryParse<PartShape>(Required(block, here, "Shape"), ignoreCase: true, out var shape) || !Enum.IsDefined(shape))
                throw new FieldError($"{here}.Shape: use {string.Join(", ", Enum.GetNames<PartShape>())}");
            short Mm(string field, double least) => (short)Number(block, here, field, least, least, 5000);
            short Offset(string field) => (short)Number(block, here, field, 0, -5000, 5000);
            return new DesignPart(shape, Mm("LengthMm", 1), Mm("WidthMm", 1), Mm("HeightMm", 1), Mm("WallMm", 0), Mm("Material", 1), Mm("Coating", 0),
                JointKind.Fixed, (sbyte)(i == 0 ? -1 : 0), Offset("XMm"), Offset("YMm"), Offset("ZMm"));
        }).ToList();
    }
}
