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
            var block = Object(node, Root, "Environment", "Emitters", "Exposures", "Artifacts", "Biology", "Training", "Weaknesses", "WeaknessSum");
            var artifacts = Items(block, "Artifacts", (item, at) => Artifact(item, at, powers));
            Unique("Artifacts", artifacts.Select(a => a.Id));
            CheckMade(artifacts);
            var emitters = Items(block, "Emitters", (item, at) => Emitter(item, at, artifacts));
            Unique("Emitters", emitters.Select(e => e.Id));
            var exposures = Items(block, "Exposures", (item, at) => Exposure(item, at, powers, emitters));
            var weaknesses = block["Weaknesses"] is null ? null : Items(block, "Weaknesses", (item, at) => Weakness(item, at, descriptors, emitters));
            Unique("Weaknesses", (weaknesses ?? []).Select(w => w.Type), "Type");
            return Result<PowerOriginRules?>.Ok(new PowerOriginRules(Environment(block["Environment"]), emitters, exposures, artifacts)
            {
                Biology = block["Biology"] is null ? null : Items(block, "Biology", (item, at) => Biology(item, at, powers)),
                Training = block["Training"] is null ? null : Items(block, "Training", (item, at) => Training(item, at, powers)),
                Weaknesses = weaknesses,
                WeaknessSum = Sum(block),
            });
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

    private static void Unique(string field, IEnumerable<string> ids, string key = "Id")
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string id in ids)
            if (!seen.Add(id)) throw new FieldError($"{Root}.{field}[].{key}: duplicado '{id}'");
    }

    /// <summary>A cadeia de "feito de" acaba num objeto que chega de outro jeito.</summary>
    private static void CheckMade(IReadOnlyList<PowerArtifact> artifacts)
    {
        for (int i = 0; i < artifacts.Count; i++)
        {
            var next = artifacts[i];
            for (int step = 0; next.Arrival is { } arrival && PowerFormTokens.Arrival(arrival.From).Value is { Kind: PowerArrivalKind.Made, Of: var of }; step++)
                next = step > artifacts.Count ? throw new FieldError($"{Root}.Artifacts[{i}].Arrival.From: '{artifacts[i].Id}' acaba sendo feito dele mesmo")
                    : artifacts.FirstOrDefault(a => a.Id == of) ?? throw new FieldError($"{Root}.Artifacts[{i}].Arrival.From: objeto ausente '{of}'");
        }
    }

    private static PowerBiology Biology(JsonNode? node, string at, HashSet<string> powers)
    {
        var block = Object(node, at, "Powers", "GravityRatio", "LightRatio", "FromAgeYears");
        var rule = new PowerBiology(Granted(block, at, powers), Number(block, at, "GravityRatio", 0, 0, 100), Number(block, at, "LightRatio", 0, 0, 100),
            Number(block, at, "FromAgeYears", 0, 0, 200));
        if (rule.Powers.Count == 0) throw new FieldError($"{at}.Powers: deve dar ao menos um poder");
        // razão de 1 para baixo pegaria todo mundo daqui
        if (rule.GravityRatio is > 0 and <= 1) throw new FieldError($"{at}.GravityRatio: deve ser maior que 1");
        if (rule.LightRatio is > 0 and <= 1) throw new FieldError($"{at}.LightRatio: deve ser maior que 1");
        if (rule.GravityRatio == 0 && rule.LightRatio == 0) throw new FieldError($"{at}.GravityRatio: declare GravityRatio ou LightRatio");
        return rule;
    }

    private static string? Sum(JsonObject block) => Text(block, Root, "WeaknessSum") switch
    {
        null => null,
        PowerWeaknessRule.Strongest or PowerWeaknessRule.Add or PowerWeaknessRule.Multiply => (string?)block["WeaknessSum"],
        var other => throw new FieldError($"{Root}.WeaknessSum: '{other}' inválido (use {PowerWeaknessRule.Strongest}, {PowerWeaknessRule.Add} ou {PowerWeaknessRule.Multiply})"),
    };

    private static PowerWeaknessRule Weakness(JsonNode? node, string at, IReadOnlyList<PowerDescriptor> descriptors, IReadOnlyList<PowerEmitter> emitters)
    {
        var block = Object(node, at, "Type", "CutPercent", "Powers", "AfterSeconds", "FullWithinM", "FullDoseSeconds", "HealthPerHour", "Trait", "Emotion", "Form",
            "ActsOn", "Damage", "Sources", "BlockedBy");
        string? Token<T>(string field, Func<string, Result<T>> parse) =>
            Text(block, at, field) is not { } token ? null : parse(token).IsSuccess ? token : throw new FieldError($"{at}.{field}: {parse(token).Error}");
        var rule = new PowerWeaknessRule(Required(block, at, "Type"), Number(block, at, "CutPercent", 100, 0, 100),
            Granted(block, at, descriptors.Select(d => d.Id).ToHashSet(StringComparer.Ordinal)),
            Number(block, at, "AfterSeconds", 0, 0, 1e9), block["FullWithinM"] is null ? null : Number(block, at, "FullWithinM", 0, 0, 10_000),
            Number(block, at, "FullDoseSeconds", 0, 0, 1e9), Number(block, at, "HealthPerHour", 0, 0, 1_000_000),
            Token("Trait", PowerFormTokens.Trait), Token("Emotion", PowerFormTokens.Emotion), Text(block, at, "Form"),
            Tokens(block, at, "ActsOn", t => PowerFormTokens.Subject(t).Error), Tokens(block, at, "Damage", _ => null), Tokens(block, at, "Sources", _ => null),
            Tokens(block, at, "BlockedBy", t => PowerFormTokens.Barrier(t).Error));
        bool struck = rule.Damage.Count > 0 || rule.Sources.Count > 0;
        var sources = emitters.Where(e => e.Type == rule.Type).ToList();
        if (sources.Count == 0 && !struck && !descriptors.Any(d => d.Energy?.Sun?.Stars.Any(star => star.Sickens == rule.Type) == true)) throw new FieldError($"{at}.Type: nada emana '{rule.Type}' nem há Damage, Sources ou luz de estrela que o cause");
        if (struck && rule.AfterSeconds <= 0) throw new FieldError($"{at}.AfterSeconds: o golpe é um instante; diga por quanto tempo o efeito segue");
        if (rule.FullWithinM is { } full && sources.FirstOrDefault(e => e.RadiusM > 0 && e.RadiusM <= full) is { } near)
            throw new FieldError($"{at}.FullWithinM: deve ser menor que o RadiusM de '{near.Id}'");
        if (rule.Form is { } form && !descriptors.Any(d => d.Forms?.Any(f => f.Id == form) == true)) throw new FieldError($"{at}.Form: forma ausente '{form}'");
        return rule;
    }

    private static PowerTraining Training(JsonNode? node, string at, HashSet<string> powers)
    {
        var block = Object(node, at, "Power", "Skill", "Level");
        string power = Required(block, at, "Power");
        if (!powers.Contains(power)) throw new FieldError($"{at}.Power: poder ausente '{power}'");
        foreach (string field in new[] { "Skill", "Level" })
            if (block[field] is null) throw new FieldError($"{at}.{field}: campo obrigatório ausente");
        return new PowerTraining(power, (int)Whole(block, at, "Skill"), Number(block, at, "Level", 0, 1, 100));
    }

    private static PowerArrival? Arrival(JsonNode? node, string at)
    {
        if (node is null) return null;
        var block = Object(node, at, "From", "Share", "PerKm2Year", "SeenKm", "Skill", "Level", "Hours");
        string from = Required(block, at, "From");
        if (PowerFormTokens.Arrival(from) is { IsSuccess: false, Error: var why }) throw new FieldError($"{at}.From: {why}");
        return new PowerArrival(from, Number(block, at, "Share", 1, 0, 1), Number(block, at, "PerKm2Year", 0, 0, 1000), Number(block, at, "SeenKm", 15, 0, 1000),
            (int)Whole(block, at, "Skill"), Number(block, at, "Level", 0, 0, 100), Whole(block, at, "Hours"));
    }

    private static PowerEnvironment? Environment(JsonNode? node)
    {
        if (node is null) return null;
        const string at = Root + ".Environment";
        var block = Object(node, at, "GravityG", "Star", "StarK");
        return new PowerEnvironment(Number(block, at, "GravityG", 1, 0.01, 100), Number(block, at, "Star", 1, 0.01, 100),
            block["StarK"] is null ? null : Number(block, at, "StarK", 0, 1, PowerSunLoader.MaxK));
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
        bool sky = PowerFormTokens.Emission(source).Value.Kind == PowerEmissionKind.Sky;
        if (sky && block["RadiusM"] is not null) throw new FieldError($"{at}.RadiusM: o que vem do céu não tem raio");
        if (!sky && block["RadiusM"] is null) throw new FieldError($"{at}.RadiusM: campo obrigatório ausente");
        return new PowerEmitter(Required(block, at, "Id"), Required(block, at, "Type"), source,
            sky ? 0 : Number(block, at, "RadiusM", 0, 0.1, 10_000), Number(block, at, "DosePerHour", 0, 0, 1_000_000));
    }

    private static PowerExposure Exposure(JsonNode? node, string at, HashSet<string> powers, IReadOnlyList<PowerEmitter> emitters)
    {
        var block = Object(node, at, "Type", "Threshold", "Powers", "HealthPerDose", "DecayPerDay", "Sickness");
        string type = Required(block, at, "Type");
        if (!emitters.Any(e => e.Type == type && e.DosePerHour > 0)) throw new FieldError($"{at}.Type: nada emana '{type}' com dose");
        if (block["Threshold"] is null) throw new FieldError($"{at}.Threshold: campo obrigatório ausente");
        return new PowerExposure(type, Number(block, at, "Threshold", 0, 0.001, 1_000_000), Granted(block, at, powers),
            Number(block, at, "HealthPerDose", 0, 0, 100), Number(block, at, "DecayPerDay", 0, 0, 1_000_000))
        { Sickness = Sickness(block["Sickness"], $"{at}.Sickness") };
    }

    private static PowerSicknessRule? Sickness(JsonNode? node, string at)
    {
        if (node is null) return null;
        var block = Object(node, at, "From", "HealthPerDay", "NoticePercent", "MistakePercent", "AvoidDays", "Care");
        foreach (string field in (string[])["From", "HealthPerDay"])
            if (block[field] is null) throw new FieldError($"{at}.{field}: campo obrigatório ausente");
        return new PowerSicknessRule(Number(block, at, "From", 0, 0.001, 1_000_000), Number(block, at, "HealthPerDay", 0, 0, 100), Number(block, at, "NoticePercent", 25, 0, 100),
            Number(block, at, "MistakePercent", 30, 0, 100), Number(block, at, "AvoidDays", 365, 0, 100_000), Care(block["Care"], $"{at}.Care"));
    }

    private static PowerCareRule? Care(JsonNode? node, string at)
    {
        if (node is null) return null;
        var block = Object(node, at, "Skill", "Level", "Fee", "CutsPercent");
        if (block["Skill"] is null) throw new FieldError($"{at}.Skill: campo obrigatório ausente");
        return new PowerCareRule((int)Whole(block, at, "Skill"), Number(block, at, "Level", 10, 0, 100), Whole(block, at, "Fee"), Number(block, at, "CutsPercent", 50, 0, 100));
    }

    private static List<string> Granted(JsonObject block, string at, HashSet<string> powers) =>
        Tokens(block, at, "Powers", id => powers.Contains(id) ? null : $"poder ausente '{id}'");

    private static PowerArtifact Artifact(JsonNode? node, string at, HashSet<string> powers)
    {
        var block = Object(node, at, "Id", "Parts", "Powers", "Bond", "Keeps", "LifeHours", "WearHoursPerUse", "Value", "At", "Arrival");
        var granted = Granted(block, at, powers);
        var arrival = Arrival(block["Arrival"], $"{at}.Arrival");
        if (arrival is not null && block["At"] is not null) throw new FieldError($"{at}.At: quem tem Arrival não começa no mapa");
        if (granted.Count == 0 && arrival is null) // a pedra que cai pode só emanar ou servir de matéria
            throw new FieldError($"{at}.Powers: deve dar ao menos um poder");
        string bond = Text(block, at, "Bond") ?? "touch";
        if (PowerFormTokens.Bond(bond) is { IsSuccess: false, Error: var why }) throw new FieldError($"{at}.Bond: {why}");
        bool keeps = false;
        if (block["Keeps"] is { } flag && (flag is not JsonValue value || !value.TryGetValue(out keeps))) throw new FieldError($"{at}.Keeps: deve ser true ou false");
        long life = Whole(block, at, "LifeHours");
        if (life == 0) throw new FieldError($"{at}.LifeHours: deve ser maior que zero");
        string? near = block["At"] is JsonValue ? Text(block, at, "At") : null;
        if (near is not null && PowerFormTokens.Near(near) is { IsSuccess: false, Error: var where }) throw new FieldError($"{at}.At: {where}");
        return new PowerArtifact(Required(block, at, "Id"), Parts(block["Parts"], $"{at}.Parts"), granted, bond, keeps, life,
            Whole(block, at, "WearHoursPerUse"), Whole(block, at, "Value"), near is null ? Cell(block["At"], $"{at}.At") : null, near)
        { Arrival = arrival };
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
