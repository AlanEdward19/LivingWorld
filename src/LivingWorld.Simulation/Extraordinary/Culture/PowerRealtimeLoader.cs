using System.Text.Json.Nodes;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;

namespace LivingWorld.Simulation.Extraordinary.Culture;

/// <summary>ADR-0073: os blocos opcionais <c>Energy</c>, <c>Forms[]</c>, <c>Cast</c> e <c>Toll</c> (#1158) de um descritor. Estrito: campo desconhecido ou fora
/// da faixa recusa o cenário citando o descritor e o campo.</summary>
internal static class PowerRealtimeLoader
{
    private const double MaxNumber = 1_000_000;
    private const long MaxMs = 86_400_000;

    /// <summary>Efeitos que algum sistema lê enquanto a forma está ativa. O resto só age ao ser usado e numa forma não faria nada.</summary>
    private static readonly string[] Passive = ["attribute.", "gravity.self", "movement.", "skill.learn-rate", TimeScaleMechanic.Key, TimeFocusMechanic.Key, ResistMechanic.Key, CombatWeakMechanic.Key, DangerSenseMechanic.Key, SeeThroughMechanic.Key];

    /// <summary>O que só sai quando o poder é usado: nem poder que age sozinho nem forma os declara.</summary>
    private static readonly string[] Willed =
        [AscendMechanic.Key, LeapMechanic.Key, GlideMechanic.Key, TetherMechanic.Key, ClimbMechanic.Key, ProjectileMechanic.Key, BeamMechanic.Key, BurstMechanic.Key, GrabMechanic.Key, IllnessEaseMechanic.Key];

    internal static bool IsWilled(string token) => Willed.Any(key => token.StartsWith(key, StringComparison.Ordinal));

    internal static Result<Unit> CheckMode(string id, string mode, IReadOnlyList<string> effects) =>
        mode is not ("Active" or "Conditional") && effects.FirstOrDefault(IsWilled) is { } token
            ? Result<Unit>.Fail($"{At(id, "Mode")}: '{token}' só sai por vontade (use Active ou Conditional)")
            : Result<Unit>.Ok(Unit.Value);

    private static string At(string id, string field) => $"Extraordinary.Descriptors[{id}].{field}";

    internal static Result<(PowerEnergyDescriptor? Energy, IReadOnlyList<PowerFormDescriptor>? Forms, PowerCastDescriptor? Cast, string? Name, PowerTollDescriptor? Toll, PowerBreathDescriptor? Breath)> Load(JsonObject item, string id)
    {
        try
        {
            return Result<(PowerEnergyDescriptor?, IReadOnlyList<PowerFormDescriptor>?, PowerCastDescriptor?, string?, PowerTollDescriptor?, PowerBreathDescriptor?)>.Ok(
                (Energy(item["Energy"], At(id, "Energy")), Forms(item["Forms"], id), Cast(item["Cast"], At(id, "Cast")), Text(item, $"Extraordinary.Descriptors[{id}]", "Name"),
                    Toll(item["Toll"], At(id, "Toll")), Breath(item, At(id, "Breath"))));
        }
        catch (FieldError error)
        {
            return Result<(PowerEnergyDescriptor?, IReadOnlyList<PowerFormDescriptor>?, PowerCastDescriptor?, string?, PowerTollDescriptor?, PowerBreathDescriptor?)>.Fail(error.Message);
        }
    }

    /// <summary>Id de forma único no cenário e poder dado por forma que existe; <c>contact:</c> aponta para uma forma que existe.</summary>
    internal static Result<Unit> CheckLinks(IReadOnlyList<PowerDescriptor> descriptors)
    {
        var powers = descriptors.Select(d => d.Id).ToHashSet(StringComparer.Ordinal);
        var forms = new HashSet<string>(StringComparer.Ordinal);
        foreach (var power in descriptors)
            foreach (var form in power.Forms ?? [])
                if (!forms.Add(form.Id)) return Result<Unit>.Fail($"{At(power.Id, "Forms[].Id")}: duplicado '{form.Id}'");
        foreach (var power in descriptors)
            foreach (var form in power.Forms ?? [])
            {
                foreach (string granted in form.Powers)
                    if (!powers.Contains(granted)) return Result<Unit>.Fail($"{At(power.Id, $"Forms[{form.Id}].Powers")}: poder ausente '{granted}'");
                foreach (string token in form.Learn)
                    if (PowerFormTokens.Learn(token) is { IsSuccess: true, Value: { Kind: PowerLearnKind.Contact, Key: var taught } } && !forms.Contains(taught))
                        return Result<Unit>.Fail($"{At(power.Id, $"Forms[{form.Id}].Learn")}: forma ausente '{taught}'");
            }
        return Result<Unit>.Ok(Unit.Value);
    }

    private static PowerEnergyDescriptor? Energy(JsonNode? node, string at)
    {
        if (node is null) return null;
        var block = Object(node, at, "Max", "Start", "Regen", "ChargePerSecond", "MasteryPerUse", "MasteryPerChargeSecond", "MasteryScale", "WeakBelow", "Sun");
        if (block["Max"] is null) throw new FieldError($"{at}.Max: campo obrigatório ausente");
        var regen = Tokens(block, at, "Regen", static token => PowerFormTokens.Regen(token).Error);
        return new PowerEnergyDescriptor(
            Number(block, at, "Max", 0, 1, MaxNumber),
            regen,
            Number(block, at, "Start", 1, 0, 1),
            Number(block, at, "ChargePerSecond", 0, 0, MaxNumber),
            Number(block, at, "MasteryPerUse", 0, 0, 100),
            Number(block, at, "MasteryPerChargeSecond", 0, 0, 100),
            Number(block, at, "MasteryScale", 0, 0, 1000),
            Number(block, at, "WeakBelow", 0, 0, 100),
            PowerSunLoader.Load(block["Sun"], $"{at}.Sun", regen));
    }

    /// <summary>#1361: o fôlego só serve a quem corre pelo próprio poder ou por uma forma dele.</summary>
    private static PowerBreathDescriptor? Breath(JsonObject item, string at)
    {
        if (item["Breath"] is not { } node) return null;
        var block = Object(node, at, "Max", "SpendPerSecond", "StillPerSecond", "WalkPerSecond");
        if (!item.ToJsonString().Contains(SprintMechanic.Key, StringComparison.Ordinal)) throw new FieldError($"{at}: só vale num poder com {SprintMechanic.Key}");
        double still = Number(block, at, "StillPerSecond", 10, 0.001, MaxNumber);
        return new PowerBreathDescriptor(Number(block, at, "Max", 100, 1, MaxNumber), Number(block, at, "SpendPerSecond", 20, 0.001, MaxNumber), still,
            Number(block, at, "WalkPerSecond", 0, 0, still));
    }

    /// <summary>Efeitos que algum sistema lê o tempo todo, sem uso: os únicos que valem numa forma ou sob uma estrela.</summary>
    internal static List<string> PassiveEffects(JsonObject block, string at, string field, string where) =>
        Tokens(block, at, field, token => !IsWilled(token) && Array.Exists(Passive, head => token.StartsWith(head, StringComparison.Ordinal))
            ? Known(token, ExtraordinaryMechanicKind.Effect)
            : $"token '{token}' não vale {where} (só efeito contínuo: {string.Join(", ", Passive)}); use Powers");

    private static IReadOnlyList<PowerFormDescriptor>? Forms(JsonNode? node, string id)
    {
        if (node is null) return null;
        if (node is not JsonArray { Count: > 0 } array) throw new FieldError($"{At(id, "Forms")}: deve ser uma lista não vazia");
        var forms = new List<PowerFormDescriptor>();
        foreach (var entry in array)
        {
            string any = At(id, "Forms[]");
            var block = Object(entry, any, "Id", "Effects", "Powers", "Costs", "Learn", "Loss", "DrainPerSecond", "DurationMs", "CooldownMs", "Scale", "EnergyFactor", "EffectId", "Name", "Persona");
            string formId = Text(block, any, "Id") ?? throw new FieldError($"{any}.Id: campo obrigatório ausente");
            string at = At(id, $"Forms[{formId}]");
            forms.Add(new PowerFormDescriptor(
                formId,
                PassiveEffects(block, at, "Effects", "numa forma"),
                Tokens(block, at, "Powers", static _ => null),
                Tokens(block, at, "Costs", static token => Known(token, ExtraordinaryMechanicKind.Cost)),
                Tokens(block, at, "Learn", static token => PowerFormTokens.Learn(token).Error),
                Tokens(block, at, "Loss", static token => PowerFormTokens.Loss(token).Error),
                Number(block, at, "DrainPerSecond", 0, 0, MaxNumber),
                Whole(block, at, "DurationMs"),
                Whole(block, at, "CooldownMs"),
                Number(block, at, "Scale", 1, 0.1, 20),
                Number(block, at, "EnergyFactor", 1, 0.01, 1000),
                Text(block, at, "EffectId"),
                Text(block, at, "Name"),
                Text(block, at, "Persona")));
        }
        return forms;
    }

    private static PowerCastDescriptor? Cast(JsonNode? node, string at)
    {
        if (node is null) return null;
        var block = Object(node, at, "EffectId", "WindupMs", "DurationMs", "CooldownMs", "Manner");
        var cast = new PowerCastDescriptor(Text(block, at, "EffectId"), Whole(block, at, "WindupMs"), Whole(block, at, "DurationMs"), Whole(block, at, "CooldownMs"), Text(block, at, "Manner"));
        if (cast.Manner is { } manner && !PowerHolds.IsManner(manner)) throw new FieldError($"{at}.Manner: use {PowerHolds.Tap}, {PowerHolds.Hold} ou {PowerHolds.Charge}");
        if (cast is { Manner: PowerHolds.Hold, DurationMs: 0 }) throw new FieldError($"{at}.Manner: {PowerHolds.Hold} pede DurationMs, o tempo que o custo e o dano de um uso pagam");
        return cast;
    }

    private static PowerTollDescriptor? Toll(JsonNode? node, string at)
    {
        if (node is null) return null;
        var block = Object(node, at, "StrainPerUse", "RestPerHour", "CostPercentPerStrain", "HealthPerMissing", "WearPerDay", "Harms");
        if (block.Count == 0) throw new FieldError($"{at}: diga ao menos um campo");
        double perMissing = Number(block, at, "HealthPerMissing", 0, 0, 100);
        if (block["Harms"] is not (null or JsonArray)) throw new FieldError($"{at}.Harms: deve ser uma lista");
        if (block["Harms"] is JsonArray { Count: > PowerTollDescriptor.MaxHarms }) throw new FieldError($"{at}.Harms: no máximo {PowerTollDescriptor.MaxHarms}");
        var harms = new List<PowerHarmRule>();
        foreach (var entry in block["Harms"] as JsonArray ?? [])
        {
            string any = $"{at}.Harms[]";
            var rule = Object(entry, any, "Harm", "Chance", "AboveStrain", "Overdrawn", "CareDays");
            string harm = Text(rule, any, "Harm") ?? throw new FieldError($"{any}.Harm: campo obrigatório ausente");
            if (PowerFormTokens.Harm(harm) is { IsSuccess: false, Error: var error }) throw new FieldError($"{any}.Harm: {error}");
            string of = $"{at}.Harms[{harm}]";
            bool overdrawn = false;
            if (rule["Overdrawn"] is { } flag && !(flag is JsonValue value && value.TryGetValue(out overdrawn))) throw new FieldError($"{of}.Overdrawn: use true ou false");
            if (overdrawn && perMissing == 0) throw new FieldError($"{of}.Overdrawn: pede HealthPerMissing no poder, senão nunca falta");
            double care = Number(rule, of, "CareDays", 0, 0, 36_500);
            if (care > 0 && PowerFormTokens.Harm(harm).Value.Kind is PowerFormTokens.Wound or PowerFormTokens.Age)
                throw new FieldError($"{of}.CareDays: só vale para health, sight e hearing");
            harms.Add(new PowerHarmRule(harm, Number(rule, of, "Chance", 1, 0, 1), Number(rule, of, "AboveStrain", 0, 0, MaxNumber), overdrawn, care));
        }
        return new PowerTollDescriptor(
            Number(block, at, "StrainPerUse", 1, 0, MaxNumber),
            Number(block, at, "RestPerHour", 0, 0, MaxNumber),
            Number(block, at, "CostPercentPerStrain", 0, 0, 1000),
            perMissing,
            Number(block, at, "WearPerDay", 0, 0, 100),
            harms);
    }

    private static string? Known(string token, ExtraordinaryMechanicKind kind) =>
        ExtraordinaryPrimitiveCatalog.Validate(ExtraordinaryMechanicRegistry.Default, token, kind).Error;

    internal static JsonObject Object(JsonNode? node, string at, params string[] fields)
    {
        if (node is not JsonObject block) throw new FieldError($"{at}: objeto inválido");
        foreach (var (name, _) in block)
            if (!fields.Contains(name, StringComparer.Ordinal)) throw new FieldError($"{at}.{name}: campo desconhecido");
        return block;
    }

    internal static double Number(JsonObject block, string at, string field, double missing, double min, double max)
    {
        if (block[field] is not { } node) return missing;
        if (node is JsonValue value && value.TryGetValue(out double number) && number >= min && number <= max) return number;
        throw new FieldError(FormattableString.Invariant($"{at}.{field}: deve estar em [{min}, {max}]"));
    }

    internal static long Whole(JsonObject block, string at, string field)
    {
        if (block[field] is not { } node) return 0;
        if (node is JsonValue value && value.TryGetValue(out long number) && number is >= 0 and <= MaxMs) return number;
        throw new FieldError($"{at}.{field}: inteiro em [0, {MaxMs}] ms");
    }

    internal static string? Text(JsonObject block, string at, string field)
    {
        if (block[field] is not { } node) return null;
        if (node is JsonValue value && value.TryGetValue(out string? text) && !string.IsNullOrWhiteSpace(text)) return text;
        throw new FieldError($"{at}.{field}: texto vazio ou inválido");
    }

    internal static List<string> Tokens(JsonObject block, string at, string field, Func<string, string?> refuse)
    {
        if (block[field] is not { } node) return [];
        if (node is not JsonArray array) throw new FieldError($"{at}.{field}: deve ser uma lista");
        var tokens = new List<string>();
        foreach (var entry in array)
        {
            if (entry is not JsonValue value || !value.TryGetValue(out string? token) || string.IsNullOrWhiteSpace(token))
                throw new FieldError($"{at}.{field}: item vazio ou inválido");
            if (refuse(token) is { } why) throw new FieldError($"{at}.{field}: {why}");
            tokens.Add(token);
        }
        return tokens;
    }

    /// <summary>Só dentro dos leitores deste bloco: sai como <c>Result</c> na carga.</summary>
    internal sealed class FieldError(string message) : Exception(message);
}
