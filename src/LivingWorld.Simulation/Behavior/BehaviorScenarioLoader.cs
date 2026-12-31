using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Behavior.Needs;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Population;

namespace LivingWorld.Simulation.Behavior;

/// <summary>Dado de comportamento resolvido de um cenário: parâmetros do utility AI
/// (<see cref="NeedsRules"/>) e o catálogo de ações/rotina (<see cref="ActionCatalog"/>).</summary>
public sealed record BehaviorScenarioData(NeedsRules NeedsRules, ActionCatalog ActionCatalog, RestPlaceCatalog RestPlaceCatalog);

/// <summary>Carrega <see cref="NeedsRules"/> e <see cref="ActionCatalog"/> de um cenário:
/// nenhum parâmetro do utility AI hardcoded em C# (R3). Mesmo padrão de
/// <see cref="PopulationScenarioLoader"/> — parse manual por <see cref="JsonNode"/>, validação
/// na borda, erro nomeia o campo ausente.</summary>
public static class BehaviorScenarioLoader
{
    public static Result<BehaviorScenarioData> Load(string json)
    {
        JsonObject root;
        try
        {
            root = JsonNode.Parse(json)?.AsObject() ?? throw new System.Text.Json.JsonException("corpo vazio");
        }
        catch (System.Text.Json.JsonException ex)
        {
            return Result<BehaviorScenarioData>.Fail($"json: {ex.Message}");
        }

        var builtin = LivingWorld.Simulation.Objects.BuiltinNeeds.Take(root); // #258: fome, sede, sono e social no bloco Needs
        if (!builtin.IsSuccess)
            return Result<BehaviorScenarioData>.Fail(builtin.Error!);

        var needsRulesResult = ParseNeedsRules(root);
        if (!needsRulesResult.IsSuccess)
            return Result<BehaviorScenarioData>.Fail(builtin.Value!.Explain(needsRulesResult.Error!));

        var actionCatalogResult = ParseActionCatalog(root);
        if (!actionCatalogResult.IsSuccess)
            return Result<BehaviorScenarioData>.Fail(actionCatalogResult.Error!);

        var restPlaceCatalogResult = ParseRestPlaceCatalog(root, needsRulesResult.Value!.HomelessSleepEfficiency);
        if (!restPlaceCatalogResult.IsSuccess)
            return Result<BehaviorScenarioData>.Fail(restPlaceCatalogResult.Error!);

        return Result<BehaviorScenarioData>.Ok(new BehaviorScenarioData(
            needsRulesResult.Value!, actionCatalogResult.Value!, restPlaceCatalogResult.Value!));
    }

    private static Result<NeedsRules> ParseNeedsRules(JsonObject root)
    {
        // #147: o catálogo de necessidades (opcional); as quatro do corpo vêm dele ou dos campos soltos de sempre
        NeedCatalog? needs = null;
        if (root.ContainsKey("NeedCatalog"))
        {
            var parsed = ParseNeedCatalog(root["NeedCatalog"]);
            if (!parsed.IsSuccess) return Result<NeedsRules>.Fail(parsed.Error!);
            needs = parsed.Value!;
        }
        if (BodyDecay(root, needs, "HungerDecayPerHour", "hunger", out var hungerDecay) is { } hungerError) return Result<NeedsRules>.Fail(hungerError);
        if (BodyDecay(root, needs, "ThirstDecayPerHour", "thirst", out var thirstDecay) is { } thirstError) return Result<NeedsRules>.Fail(thirstError);
        if (BodyDecay(root, needs, "SleepDecayPerHour", "sleep", out var sleepDecay) is { } sleepError) return Result<NeedsRules>.Fail(sleepError);
        if (BodyDecay(root, needs, "SocialDecayPerHour", "social", out var socialDecay) is { } socialError) return Result<NeedsRules>.Fail(socialError);
        if (!TryGetInt(root, "UrgencyThreshold", out var urgencyThreshold))
            return Result<NeedsRules>.Fail("UrgencyThreshold: campo obrigatório ausente ou inválido");
        if (!TryGetInt(root, "MaxActionSelectionSteps", out var maxActionSelectionSteps))
            return Result<NeedsRules>.Fail("MaxActionSelectionSteps: campo obrigatório ausente ou inválido");
        if (!TryGetBool(root, "HysteresisEnabled", out var hysteresisEnabled))
            return Result<NeedsRules>.Fail("HysteresisEnabled: campo obrigatório ausente ou inválido");
        if (!TryGetDouble(root, "ContinuityBonus", out var continuityBonus))
            return Result<NeedsRules>.Fail("ContinuityBonus: campo obrigatório ausente ou inválido");
        if (!TryGetDouble(root, "HomelessSleepEfficiency", out var homelessSleepEfficiency))
            return Result<NeedsRules>.Fail("HomelessSleepEfficiency: campo obrigatório ausente ou inválido");

        // Opcional: sem o campo, três semanas (o corpo humano não morre de fome em quatro dias).
        double starvationHours = root.ContainsKey("StarvationSurvivalHours") && TryGetDouble(root, "StarvationSurvivalHours", out var declared)
            ? declared
            : NeedsRules.DefaultStarvationSurvivalHours;

        int mealDeficit = 0; // #269: opcional (0 = o padrão do motor)
        if (root.ContainsKey("MealTimeDeficit") && (!TryGetInt(root, "MealTimeDeficit", out mealDeficit) || mealDeficit is < 1 or > 100))
            return Result<NeedsRules>.Fail("MealTimeDeficit: fora de [1,100]");

        int company = PsycheRules.Default.SeekCompanyMaxCells; // #468: opcional: até onde, da casa, a pessoa procura companhia; num bairro em metros reais o largo fica a mais de 12 células
        if (root.ContainsKey("SeekCompanyMaxCells") && (!TryGetInt(root, "SeekCompanyMaxCells", out company) || company is < 1 or > 1000))
            return Result<NeedsRules>.Fail("SeekCompanyMaxCells: fora de [1,1000]");

        double recover = 0; // #270: opcional (0 = o sono sobe de uma vez ao fim da ação)
        if (root.ContainsKey("SleepRecoverPerHour") && (!TryGetDouble(root, "SleepRecoverPerHour", out recover) || recover is < 0 or > 100))
            return Result<NeedsRules>.Fail("SleepRecoverPerHour: fora de [0,100]");

        double sleepHunger = 0, sleepThirst = 0; // #279: opcionais (0 = fome e sede caem como acordado)
        if (root.ContainsKey("SleepHungerFactor") && (!TryGetDouble(root, "SleepHungerFactor", out sleepHunger) || sleepHunger is < 0 or > 1))
            return Result<NeedsRules>.Fail("SleepHungerFactor: fora de [0,1]");
        if (root.ContainsKey("SleepThirstFactor") && (!TryGetDouble(root, "SleepThirstFactor", out sleepThirst) || sleepThirst is < 0 or > 1))
            return Result<NeedsRules>.Fail("SleepThirstFactor: fora de [0,1]");

        double[][]? night = null; // #288: opcional (sem a curva, a taxa linear)
        if (root.ContainsKey("SleepNightHours"))
        {
            if (recover <= 0) return Result<NeedsRules>.Fail("SleepNightHours: exige SleepRecoverPerHour > 0");
            if (ParseSleepNight(root["SleepNightHours"]) is not { } parsed) return Result<NeedsRules>.Fail("SleepNightHours: pares [pontos 0-100, horas 0-24] com pontos e horas crescentes, a começar em [0, 0]");
            night = parsed;
        }

        var created = NeedsRules.Create(
            hungerDecay, thirstDecay, sleepDecay, socialDecay,
            urgencyThreshold, maxActionSelectionSteps, hysteresisEnabled, continuityBonus, homelessSleepEfficiency,
            starvationHours);
        if (created.IsSuccess && company != created.Value!.Psyche.SeekCompanyMaxCells)
            created = Result<NeedsRules>.Ok(created.Value! with { Psyche = created.Value!.Psyche with { SeekCompanyMaxCells = company } });
        created = created.IsSuccess && (mealDeficit > 0 || recover > 0 || sleepHunger > 0 || sleepThirst > 0) ? Result<NeedsRules>.Ok(created.Value! with { MealDeficit = mealDeficit, SleepRecoverPerHour = recover, SleepHungerFactor = sleepHunger, SleepThirstFactor = sleepThirst, SleepNightHours = night }) : created;
        if (created.IsSuccess && needs is not null) created = Result<NeedsRules>.Ok(WithCatalog(created.Value!, needs));
        if (created.IsSuccess) created = SelfCareScenarioBlock.Apply(root, created.Value!);
        if (created.IsSuccess && root.ContainsKey(LivingWorld.Simulation.Cognition.Aspirations.DefaultAspirations.Block)) // #148: opcional
        {
            var aspirations = LivingWorld.Simulation.Cognition.Aspirations.DefaultAspirations.Parse(root[LivingWorld.Simulation.Cognition.Aspirations.DefaultAspirations.Block]);
            return aspirations.IsSuccess ? Result<NeedsRules>.Ok(created.Value! with { Aspirations = aspirations.Value!.Types.Count > 0 ? aspirations.Value : null }) : Result<NeedsRules>.Fail(aspirations.Error!);
        }
        return created;
    }

    /// <summary>#147: a queda de uma necessidade do corpo, do campo solto ou do catálogo (os dois só valem se disserem o mesmo).</summary>
    private static string? BodyDecay(JsonObject root, NeedCatalog? needs, string field, string id, out double decay)
    {
        decay = 0;
        var declared = needs?.Body(id);
        if (declared is not null && !root.ContainsKey(field))
        {
            decay = declared.DecayPerHour;
            return null;
        }
        if (!TryGetDouble(root, field, out decay)) return $"{field}: campo obrigatório ausente ou inválido";
        return declared is not null && declared.DecayPerHour != decay ? $"NeedCatalog.Needs[{id}].DecayPerHour: difere de {field}" : null;
    }

    /// <summary>#147: do catálogo, o motor guarda as necessidades de dentro e os pesos do corpo que não são 1: declarar só as quatro de sempre dá o mundo de sempre.</summary>
    internal static NeedsRules WithCatalog(NeedsRules rules, NeedCatalog needs)
    {
        var inner = needs.Needs.Where(n => !NeedCatalog.IsBody(n.Id)).ToArray();
        var weights = new BodyNeedWeights(
            needs.Body("hunger")?.Weight ?? 1, needs.Body("thirst")?.Weight ?? 1, needs.Body("sleep")?.Weight ?? 1, needs.Body("social")?.Weight ?? 1);
        return rules with
        {
            Catalog = inner.Length == 0 ? null : needs with { Needs = inner },
            BodyWeights = weights == new BodyNeedWeights() ? null : weights,
        };
    }

    internal static Result<NeedCatalog> ParseNeedCatalog(JsonNode? node)
    {
        if (node is not JsonObject block) return Result<NeedCatalog>.Fail("NeedCatalog: precisa ser um bloco");
        try
        {
            return block.Deserialize<NeedCatalog>(RhythmJson) is { } catalog ? catalog.Validate() : Result<NeedCatalog>.Fail("NeedCatalog: bloco inválido");
        }
        catch (JsonException e)
        {
            return Result<NeedCatalog>.Fail($"NeedCatalog: {e.Message}");
        }
    }

    /// <summary>#288: a curva da noite: ao menos dois pares, o primeiro [0, 0], pontos crescentes até 100 e horas crescentes até 24.</summary>
    private static double[][]? ParseSleepNight(JsonNode? node)
    {
        if (node is not JsonArray array || array.Count < 2) return null;
        var points = new double[array.Count][];
        for (int i = 0; i < array.Count; i++)
        {
            if (array[i] is not JsonArray { Count: 2 } pair || pair[0] is not JsonValue a || !a.TryGetValue(out double x) || pair[1] is not JsonValue b || !b.TryGetValue(out double y)) return null;
            if (x is < 0 or > 100 || y is < 0 or > 24 || i == 0 && (x != 0 || y != 0) || i > 0 && (x <= points[i - 1][0] || y <= points[i - 1][1])) return null;
            points[i] = [x, y];
        }

        return points;
    }

    private static Result<RestPlaceCatalog> ParseRestPlaceCatalog(JsonObject root, double groundEfficiency)
    {
        if (root["RestPlaces"] is not JsonObject restPlaces)
            return Result<RestPlaceCatalog>.Ok(RestPlaceCatalog.FromGround(groundEfficiency));

        double dwelling = 1.0;
        double bed = 1.0;
        if (restPlaces.ContainsKey("Ground"))
        {
            if (!TryGetDouble(restPlaces, "Ground", out groundEfficiency))
                return Result<RestPlaceCatalog>.Fail("RestPlaces.Ground: campo obrigatório ausente ou inválido");
        }

        if (restPlaces.ContainsKey("Dwelling") && !TryGetDouble(restPlaces, "Dwelling", out dwelling))
            return Result<RestPlaceCatalog>.Fail("RestPlaces.Dwelling: campo obrigatório ausente ou inválido");
        if (restPlaces.ContainsKey("Bed") && !TryGetDouble(restPlaces, "Bed", out bed))
            return Result<RestPlaceCatalog>.Fail("RestPlaces.Bed: campo obrigatório ausente ou inválido");

        return RestPlaceCatalog.Create(groundEfficiency, dwelling, bed);
    }

    private static Result<ActionCatalog> ParseActionCatalog(JsonObject root)
    {
        if (root["MaxDurationHours"] is not JsonObject durationsNode)
            return Result<ActionCatalog>.Fail("MaxDurationHours: campo obrigatório ausente");

        var maxDurationHours = new Dictionary<ActionType, int>();
        foreach (var (key, node) in durationsNode)
        {
            if (!Enum.TryParse<ActionType>(key, out var action))
                return Result<ActionCatalog>.Fail($"MaxDurationHours: ação desconhecida \"{key}\"");
            if (node is not JsonValue v || !v.TryGetValue<int>(out var hours))
                return Result<ActionCatalog>.Fail($"MaxDurationHours[{key}]: valor inválido");
            maxDurationHours[action] = hours;
        }

        // #282 (ADR-0065): o ritmo pessoal substitui a tabela global; as duas juntas seriam duas fontes do mesmo dia
        if (root["Rhythm"] is JsonObject rhythmNode)
        {
            if (root.ContainsKey("RoutineSlots"))
                return Result<ActionCatalog>.Fail("RoutineSlots: não vale com Rhythm (a rotina de cada pessoa sai do estado dela; o turno é do lugar, em Rhythm.Shifts)");
            var rhythm = ParseRhythm(rhythmNode);
            if (!rhythm.IsSuccess) return Result<ActionCatalog>.Fail(rhythm.Error!);
            if (root["DefaultAction"] is not JsonValue rhythmDefault || !rhythmDefault.TryGetValue<string>(out var rhythmDefaultText)
                || !Enum.TryParse<ActionType>(rhythmDefaultText, out var rhythmDefaultAction))
                return Result<ActionCatalog>.Fail("DefaultAction: campo obrigatório ausente ou inválido");
            var made = ActionCatalog.Create(maxDurationHours, [], rhythmDefaultAction);
            return made.IsSuccess ? Result<ActionCatalog>.Ok(made.Value! with { Rhythm = rhythm.Value }) : made;
        }

        if (root["RoutineSlots"] is not JsonArray slotsNode)
            return Result<ActionCatalog>.Fail("RoutineSlots: campo obrigatório ausente");

        var routineSlots = new List<RoutineSlot>();
        foreach (var node in slotsNode)
        {
            if (node is not JsonObject slot)
                return Result<ActionCatalog>.Fail("RoutineSlots: item inválido");

            int? professionId = null;
            if (slot.ContainsKey("ProfessionId") && slot["ProfessionId"] is JsonValue profNode)
            {
                if (!profNode.TryGetValue<int>(out var profId))
                    return Result<ActionCatalog>.Fail("RoutineSlots[].ProfessionId: valor inválido");
                professionId = profId;
            }

            if (slot["Stage"] is not JsonValue stageNode || !stageNode.TryGetValue<string>(out var stageText)
                || !Enum.TryParse<LifeStage>(stageText, out var stage))
                return Result<ActionCatalog>.Fail("RoutineSlots[].Stage: campo obrigatório ausente ou inválido");
            if (slot["HourStart"] is not JsonValue hourStartNode || !hourStartNode.TryGetValue<int>(out var hourStart))
                return Result<ActionCatalog>.Fail("RoutineSlots[].HourStart: campo obrigatório ausente ou inválido");
            if (slot["HourEnd"] is not JsonValue hourEndNode || !hourEndNode.TryGetValue<int>(out var hourEnd))
                return Result<ActionCatalog>.Fail("RoutineSlots[].HourEnd: campo obrigatório ausente ou inválido");
            if (slot["Action"] is not JsonValue actionNode || !actionNode.TryGetValue<string>(out var actionText)
                || !Enum.TryParse<ActionType>(actionText, out var slotAction))
                return Result<ActionCatalog>.Fail("RoutineSlots[].Action: campo obrigatório ausente ou inválido");

            routineSlots.Add(new RoutineSlot(professionId, stage, hourStart, hourEnd, slotAction));
        }

        if (root["DefaultAction"] is not JsonValue defaultActionNode || !defaultActionNode.TryGetValue<string>(out var defaultActionText)
            || !Enum.TryParse<ActionType>(defaultActionText, out var defaultAction))
            return Result<ActionCatalog>.Fail("DefaultAction: campo obrigatório ausente ou inválido");

        return ActionCatalog.Create(maxDurationHours, routineSlots, defaultAction);
    }

    /// <summary>#282: o bloco <c>Rhythm</c> (<see cref="LivingRhythmRules"/>), validado com o caminho do campo.</summary>
    private static Result<LivingRhythmRules> ParseRhythm(JsonObject node)
    {
        // AD-293: o dia da semana vem do calendário (um quarto do mês, que sai do planeta), não de um número no ritmo
        if (node.ContainsKey("WeekDays")) return Result<LivingRhythmRules>.Fail("Rhythm.WeekDays: a semana é do calendário (um quarto do mês), não do ritmo");
        LivingRhythmRules? rules;
        try
        {
            rules = node.Deserialize<LivingRhythmRules>(RhythmJson);
        }
        catch (JsonException e)
        {
            return Result<LivingRhythmRules>.Fail($"Rhythm: {e.Message}");
        }
        return rules is null ? Result<LivingRhythmRules>.Fail("Rhythm: bloco inválido") : rules.Validate();
    }

    private static readonly JsonSerializerOptions RhythmJson = new()
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
    };

    private static bool TryGetInt(JsonObject root, string field, out int value)
    {
        value = 0;
        return root[field] is JsonValue v && v.TryGetValue(out value);
    }

    private static bool TryGetDouble(JsonObject root, string field, out double value)
    {
        value = 0;
        return root[field] is JsonValue v && v.TryGetValue(out value);
    }

    private static bool TryGetBool(JsonObject root, string field, out bool value)
    {
        value = false;
        return root[field] is JsonValue v && v.TryGetValue(out value);
    }
}
