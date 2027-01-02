using System.Text.Json.Nodes;
using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Scenarios;

/// <summary>Blocos opcionais <c>Disease</c>, <c>Climate</c> e <c>Theft</c> do cenário (ADR-0043). Bloco ausente devolve o
/// <c>Disabled</c> da regra (o <c>Theft</c>, desde o AD-150, devolve o <c>Default</c>, ligado). Bloco presente exige
/// <c>Enabled</c>; os demais campos de <c>Climate</c> usam o de <c>Disabled</c> e os de <c>Theft</c>, o de <c>Default</c>. <c>Disease</c> exige as doenças
/// quando ligado (o motor não tem doença nomeada). Campo inválido falha apontando o caminho.</summary>
public static class WorldRulesScenarioLoader
{
    public static Result<DiseaseRules> LoadDisease(string json)
    {
        var block = Block(json, "Disease", out var error);
        if (error is not null) return Result<DiseaseRules>.Fail(error);
        if (block is null) return Result<DiseaseRules>.Ok(DiseaseRules.Disabled);
        if (!Bool(block, "Enabled", out bool enabled)) return Result<DiseaseRules>.Fail("Disease.Enabled: campo obrigatório ausente ou inválido");

        return DiseaseScenarioJson.Load(block, enabled); // #166: todos os campos da regra e do perfil
    }

    /// <summary>#1505: o bloco opcional <c>Railways</c>, as linhas de trem (ausente ou <c>Enabled: false</c> = nenhuma).</summary>
    public static Result<LivingWorld.Domain.Railways.RailRules?> LoadRailways(string json)
    {
        var block = Block(json, "Railways", out var error);
        if (error is not null) return Result<LivingWorld.Domain.Railways.RailRules?>.Fail(error);
        if (block is null) return Result<LivingWorld.Domain.Railways.RailRules?>.Ok(null);
        try
        {
            var rules = System.Text.Json.JsonSerializer.Deserialize<LivingWorld.Domain.Railways.RailRules>(block.ToJsonString(), FireJson);
            return rules is null ? Result<LivingWorld.Domain.Railways.RailRules?>.Fail("Railways: bloco inválido")
                : rules.Problem() is { } wrong ? Result<LivingWorld.Domain.Railways.RailRules?>.Fail(wrong)
                : Result<LivingWorld.Domain.Railways.RailRules?>.Ok(rules.Enabled ? rules : null);
        }
        catch (System.Text.Json.JsonException e)
        {
            return Result<LivingWorld.Domain.Railways.RailRules?>.Fail($"Railways: {e.Message}");
        }
    }

    /// <summary>#1566: o bloco opcional <c>Press</c> (ausente, sem jornal ou <c>Enabled: false</c> = desligado).</summary>
    public static Result<LivingWorld.Domain.Press.PressRules?> LoadPress(string json)
    {
        var block = Block(json, "Press", out var error);
        if (error is not null) return Result<LivingWorld.Domain.Press.PressRules?>.Fail(error);
        if (block is null) return Result<LivingWorld.Domain.Press.PressRules?>.Ok(null);
        try
        {
            var rules = System.Text.Json.JsonSerializer.Deserialize<LivingWorld.Domain.Press.PressRules>(block.ToJsonString(), FireJson);
            return rules is null ? Result<LivingWorld.Domain.Press.PressRules?>.Fail("Press: bloco inválido")
                : rules.Problem() is { } wrong ? Result<LivingWorld.Domain.Press.PressRules?>.Fail(wrong)
                : Result<LivingWorld.Domain.Press.PressRules?>.Ok(rules.Enabled ? rules : null);
        }
        catch (System.Text.Json.JsonException e)
        {
            return Result<LivingWorld.Domain.Press.PressRules?>.Fail($"Press: {e.Message}");
        }
    }

    /// <summary>#1369: o bloco opcional <c>Emergencies</c> (ausente ou <c>Enabled: false</c> = desligado).</summary>
    public static Result<LivingWorld.Domain.Emergencies.EmergencyRules?> LoadEmergencies(string json)
    {
        var block = Block(json, "Emergencies", out var error);
        if (error is not null) return Result<LivingWorld.Domain.Emergencies.EmergencyRules?>.Fail(error);
        if (block is null) return Result<LivingWorld.Domain.Emergencies.EmergencyRules?>.Ok(null);
        try
        {
            var rules = System.Text.Json.JsonSerializer.Deserialize<LivingWorld.Domain.Emergencies.EmergencyRules>(block.ToJsonString(), FireJson);
            return rules is null ? Result<LivingWorld.Domain.Emergencies.EmergencyRules?>.Fail("Emergencies: bloco inválido")
                : rules.Problem() is { } wrong ? Result<LivingWorld.Domain.Emergencies.EmergencyRules?>.Fail(wrong)
                : Result<LivingWorld.Domain.Emergencies.EmergencyRules?>.Ok(rules.Enabled ? rules : null);
        }
        catch (System.Text.Json.JsonException e)
        {
            return Result<LivingWorld.Domain.Emergencies.EmergencyRules?>.Fail($"Emergencies: {e.Message}");
        }
    }

    /// <summary>#210: o bloco opcional <c>Fire</c> (ausente ou <c>Enabled: false</c> = desligado). O que está fora do domínio falha apontando o campo.</summary>
    public static Result<LivingWorld.Domain.Fire.FireRules?> LoadFire(string json)
    {
        var block = Block(json, "Fire", out var error);
        if (error is not null) return Result<LivingWorld.Domain.Fire.FireRules?>.Fail(error);
        if (block is null) return Result<LivingWorld.Domain.Fire.FireRules?>.Ok(null);
        try
        {
            var rules = System.Text.Json.JsonSerializer.Deserialize<LivingWorld.Domain.Fire.FireRules>(block.ToJsonString(), FireJson);
            return rules is null ? Result<LivingWorld.Domain.Fire.FireRules?>.Fail("Fire: bloco inválido")
                : rules.Problem() is { } wrong ? Result<LivingWorld.Domain.Fire.FireRules?>.Fail(wrong)
                : Result<LivingWorld.Domain.Fire.FireRules?>.Ok(rules.Enabled ? rules : null);
        }
        catch (System.Text.Json.JsonException e)
        {
            return Result<LivingWorld.Domain.Fire.FireRules?>.Fail($"Fire: {e.Message}");
        }
    }

    /// <summary>O bloco do primeiro catálogo de <c>CatalogExtends</c> que o tem (#305: as regras do mundo se leem antes de os catálogos entrarem no cenário).</summary>
    private static JsonObject? CatalogBlock(string json, string name)
    {
        foreach (var id in JsonNode.Parse(json)?["CatalogExtends"] as JsonArray ?? [])
            if (id is JsonValue v && v.TryGetValue(out string? catalog) && LivingWorld.Simulation.Objects.HomeLifeLoader.Embedded(catalog)?[name] is JsonObject found) return found;
        return null;
    }

    /// <summary>#1367: o bloco opcional <c>Neighborhoods</c>, os bairros da cidade (ausente = nenhum).</summary>
    public static Result<LivingWorld.Domain.Cities.NeighborhoodRules?> LoadNeighborhoods(string json)
    {
        var block = Block(json, "Neighborhoods", out var error);
        if (error is not null) return Result<LivingWorld.Domain.Cities.NeighborhoodRules?>.Fail(error);
        if (block is null) return Result<LivingWorld.Domain.Cities.NeighborhoodRules?>.Ok(null);
        try
        {
            var rules = System.Text.Json.JsonSerializer.Deserialize<LivingWorld.Domain.Cities.NeighborhoodRules>(block.ToJsonString(), FireJson);
            return rules?.Problem() is { } wrong ? Result<LivingWorld.Domain.Cities.NeighborhoodRules?>.Fail(wrong) : Result<LivingWorld.Domain.Cities.NeighborhoodRules?>.Ok(rules);
        }
        catch (System.Text.Json.JsonException e)
        {
            return Result<LivingWorld.Domain.Cities.NeighborhoodRules?>.Fail($"Neighborhoods: {e.Message}");
        }
    }

    /// <summary>#1367: o bloco opcional <c>Transit</c>, as linhas de ônibus (ausente ou <c>Enabled: false</c> = nenhuma). O modelo de cada linha vem do próprio bloco ou do catálogo de veículos.</summary>
    public static Result<LivingWorld.Domain.Transit.TransitRules?> LoadTransit(string json)
    {
        var block = Block(json, "Transit", out var error) ?? (error is null ? CatalogBlock(json, "Transit") : null);
        if (error is not null) return Result<LivingWorld.Domain.Transit.TransitRules?>.Fail(error);
        if (block is null) return Result<LivingWorld.Domain.Transit.TransitRules?>.Ok(null);
        try
        {
            var rules = System.Text.Json.JsonSerializer.Deserialize<LivingWorld.Domain.Transit.TransitRules>(block.ToJsonString(), FireJson);
            if (rules is null) return Result<LivingWorld.Domain.Transit.TransitRules?>.Fail("Transit: bloco inválido");
            if (rules.Problem() is { } wrong) return Result<LivingWorld.Domain.Transit.TransitRules?>.Fail(wrong);
            if (!rules.Enabled) return Result<LivingWorld.Domain.Transit.TransitRules?>.Ok(null);
            var models = new List<LivingWorld.Domain.Objects.HomeVehicle>();
            foreach (string id in rules.Lines.Select(l => l.Vehicle).Distinct(StringComparer.Ordinal))
            {
                if ((rules.Vehicles?.FirstOrDefault(v => v.Id == id) ?? LivingWorld.Simulation.Objects.VehicleLoader.Model(id)) is not { SizeM.Count: >= 2 } model)
                    return Result<LivingWorld.Domain.Transit.TransitRules?>.Fail($"Transit.Lines[].Vehicle: o modelo '{id}' não existe no catálogo de veículos");
                if (LivingWorld.Simulation.Objects.VehicleLoader.Error(model, "Transit.Vehicles[]") is { } bad) return Result<LivingWorld.Domain.Transit.TransitRules?>.Fail(bad);
                models.Add(model);
            }

            return Result<LivingWorld.Domain.Transit.TransitRules?>.Ok(rules with { Vehicles = models });
        }
        catch (System.Text.Json.JsonException e)
        {
            return Result<LivingWorld.Domain.Transit.TransitRules?>.Fail($"Transit: {e.Message}");
        }
    }

    private static readonly System.Text.Json.JsonSerializerOptions FireJson = new() { UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow };

    public static Result<ClimateRules> LoadClimate(string json)
    {
        var block = Block(json, "Climate", out var error);
        if (error is not null) return Result<ClimateRules>.Fail(error);
        if (block is null) return Result<ClimateRules>.Ok(ClimateRules.Disabled);
        if (!Bool(block, "Enabled", out bool enabled)) return Result<ClimateRules>.Fail("Climate.Enabled: campo obrigatório ausente ou inválido");

        var d = ClimateRules.Disabled;
        if (!Int(block, "MinMilli", d.MinMilli, out int min) || !Int(block, "MaxMilli", d.MaxMilli, out int max))
            return Result<ClimateRules>.Fail("Climate: campo numérico inválido");
        if (min < 0) return Result<ClimateRules>.Fail("Climate.MinMilli: não pode ser negativo");
        if (max < min) return Result<ClimateRules>.Fail("Climate.MaxMilli: menor que MinMilli");
        // AD-190: média, desvio, persistência e parte comum do ano de safra (AD-135) também são dado do cenário; ausentes = o
        // sorteio uniforme antigo entre MinMilli e MaxMilli (o JSON sem os campos não muda)
        if (!Int(block, "MeanMilli", d.MeanMilli, out int mean) || !Int(block, "StdDevMilli", d.StdDevMilli, out int sd)
            || !Dbl(block, "Persistence", d.Persistence, out double persistence) || !Dbl(block, "SharedShare", d.SharedShare, out double shared))
            return Result<ClimateRules>.Fail("Climate: campo numérico inválido");
        if (sd < 0) return Result<ClimateRules>.Fail("Climate.StdDevMilli: não pode ser negativo");
        if (persistence is < 0 or >= 1) return Result<ClimateRules>.Fail("Climate.Persistence: fora de [0,1)");
        if (shared is < 0 or > 1) return Result<ClimateRules>.Fail("Climate.SharedShare: fora de [0,1]");
        // AD-180: o tempo diário vem ligado com o clima; o sub-bloco Weather muda a climatologia do lugar ou o desliga
        var weather = LoadWeather(block, out var weatherError);
        if (weatherError is not null) return Result<ClimateRules>.Fail(weatherError);
        return Result<ClimateRules>.Ok(new ClimateRules(enabled, min, max, mean, sd, persistence, shared, Weather: enabled ? weather : null));
    }

    private static readonly System.Text.Json.JsonSerializerOptions WeatherJson = new() { PropertyNameCaseInsensitive = true };

    private static WeatherRules LoadWeather(JsonObject climate, out string? error)
    {
        error = null;
        if (climate["Weather"] is null) return WeatherRules.Default;
        if (climate["Weather"] is not JsonObject block) { error = "Climate.Weather: bloco inválido"; return WeatherRules.Default; }
        WeatherRules? rules;
        try { rules = System.Text.Json.JsonSerializer.Deserialize<WeatherRules>(block.ToJsonString(), WeatherJson); }
        catch (System.Text.Json.JsonException e) { error = $"Climate.Weather: {e.Message}"; return WeatherRules.Default; }
        if (rules is null) { error = "Climate.Weather: bloco inválido"; return WeatherRules.Default; }
        if (Validate(rules) is { } wrong) { error = $"Climate.Weather.{wrong}"; return WeatherRules.Default; }
        return rules;
    }

    /// <summary>O tempo do lugar tem doze meses, latitude no planeta e chuva que não é negativa; o planeta (#309) e a tectônica (#310) têm os
    /// próprios limites físicos. Devolve o campo e o motivo, ou nulo.</summary>
    public static string? Validate(WeatherRules rules)
    {
        foreach (var (name, list) in new[] { ("MeanTempC", rules.MeanTempC), ("DiurnalRangeC", rules.DiurnalRangeC),
            ("WetDaysPerMonth", rules.WetDaysPerMonth), ("RainMmPerMonth", rules.RainMmPerMonth), ("AnomalySdC", rules.AnomalySdC), ("WindMs", rules.WindMs) })
            if (list.Count != 12 || list.Any(v => !double.IsFinite(v))) return $"{name}: precisa de 12 valores";
        if (rules.LatitudeDeg is < -90 or > 90) return "LatitudeDeg: fora de [-90,90]";
        foreach (var (name, list) in new[] { ("WetDaysPerMonth", rules.WetDaysPerMonth), ("RainMmPerMonth", rules.RainMmPerMonth) })
            if (list.Any(v => v < 0)) return $"{name}: chuva negativa";
        if (rules.RoughSleepContagion is { } rough && !(rough is >= 1 and <= 20)) return "RoughSleepContagion: fora de [1,20]";
        if (rules.IndoorContagionPerC is { } indoors && !(indoors is >= 0 and <= 0.5)) return "IndoorContagionPerC: fora de [0,0.5]";
        if (rules.SeasonDeathPerC is { } season && !(season is >= 0 and <= 0.1)) return "SeasonDeathPerC: fora de [0,0.1]";
        for (int i = 0; i < (rules.Places?.Count ?? 0); i++)
            if (rules.Places![i].Validate() is { } placeError) return $"Places[{i}].{placeError}";
        if (rules.Planet is not { } planet) return null;
        if (LivingWorld.Domain.Astronomy.PlanetAstronomy.Validate(planet) is { } planetError) return $"Planet.{planetError}";
        if (planet.Tectonics is { } tectonics && LivingWorld.Domain.Tectonics.PlanetTectonics.Validate(tectonics) is { } tectonicsError)
            return $"Planet.Tectonics.{tectonicsError}";
        return LivingWorld.Domain.Atmosphere.PlanetClimate.Validate(planet) is { } climateError ? $"Planet.{climateError}" : null; // #311 e #312: ar e mar
    }

    /// <summary>As faixas de cada doença, inteiras (#162): chance e parte em [0,1], dias que não voltam no tempo, estação de doze meses, id único.</summary>
    public static string? Validate(DiseaseRules rules)
    {
        if (rules.OutbreakPopulationThreshold < 1) return "OutbreakPopulationThreshold: deve ser >= 1";
        if (rules.OutbreakDailyChance is < 0 or > 1) return "OutbreakDailyChance: fora de [0,1]";
        if (rules.Enabled && rules.Diseases.Count == 0) return "Diseases: ligado exige ao menos uma doença";
        var ids = new HashSet<int>();
        foreach (var d in rules.Diseases)
        {
            string at = $"Diseases[{d.Id}]";
            if (!ids.Add(d.Id)) return $"Diseases: id {d.Id} duplicado";
            foreach (var (name, value) in new (string, double?)[]
            {
                (nameof(d.ContagionPerContactDay), d.ContagionPerContactDay), (nameof(d.Lethality), d.Lethality), (nameof(d.HouseholdContagionPerDay), d.HouseholdContagionPerDay),
                (nameof(d.CrewContagionPerDay), d.CrewContagionPerDay), (nameof(d.CommunityContagionPerContact), d.CommunityContagionPerContact),
                (nameof(d.ImportAnnualChance), d.ImportAnnualChance), (nameof(d.BedriddenShare), d.BedriddenShare), (nameof(d.MildSeverity), d.MildSeverity),
                (nameof(d.LethalityReductionAtFullCare), d.LethalityReductionAtFullCare), (nameof(d.DurationReductionAtFullCare), d.DurationReductionAtFullCare),
                (nameof(d.SequelaChance), d.SequelaChance), (nameof(d.Avoidance), d.Avoidance),
            })
                if (value is < 0 or > 1) return $"{at}.{name}: fora de [0,1]";
            if (d.DurationDays < 1) return $"{at}.DurationDays: deve ser >= 1";
            foreach (var (name, value) in new (string, double)[]
            {
                (nameof(d.ImmunityDays), d.ImmunityDays), (nameof(d.IncubationDays), d.IncubationDays), (nameof(d.IncubationJitterDays), d.IncubationJitterDays),
                (nameof(d.ContagiousBeforeOnsetDays), d.ContagiousBeforeOnsetDays), (nameof(d.ContagiousDays), d.ContagiousDays ?? 0), (nameof(d.HealthPenalty), d.HealthPenalty),
                (nameof(d.MalnutritionLethalityFactor), d.MalnutritionLethalityFactor), (nameof(d.SequelaFrailtyYears), d.SequelaFrailtyYears),
            })
                if (value < 0) return $"{at}.{name}: não pode ser negativo";
            if (d.SeasonByMonth is { } season && (season.Count != 12 || season.Any(v => v < 0))) return $"{at}.SeasonByMonth: precisa de 12 pesos, nenhum negativo";
        }

        return null;
    }

    public static Result<TheftRules> LoadTheft(string json)
    {
        var block = Block(json, "Theft", out var error);
        if (error is not null) return Result<TheftRules>.Fail(error);
        if (block is null) return Result<TheftRules>.Ok(TheftRules.Default); // AD-150: sem bloco, o padrão (ligado)
        if (!Bool(block, "Enabled", out bool enabled)) return Result<TheftRules>.Fail("Theft.Enabled: campo obrigatório ausente ou inválido");

        var d = TheftRules.Default;
        if (!Int(block, "DesperateBelow", d.DesperateBelow, out int desperate)
            || !Dbl(block, "PersonalityThreshold", d.PersonalityThreshold, out double personality)
            || !Dbl(block, "BaseSuccess", d.BaseSuccess, out double success)
            || !Dbl(block, "DiscoveryChance", d.DiscoveryChance, out double discovery)
            || !Dbl(block, "MaxLootFraction", d.MaxLootFraction, out double loot)
            || !Int(block, "GuardProfessionId", d.GuardProfessionId, out int guard)
            || !Dbl(block, "GuardEffect", d.GuardEffect, out double guardEffect))
            return Result<TheftRules>.Fail("Theft: campo numérico inválido");
        if (desperate is < 0 or > 100) return Result<TheftRules>.Fail("Theft.DesperateBelow: fora de [0,100]");
        foreach (var (name, value) in new[] { ("BaseSuccess", success), ("DiscoveryChance", discovery), ("MaxLootFraction", loot), ("GuardEffect", guardEffect) })
            if (value is < 0 or > 1) return Result<TheftRules>.Fail($"Theft.{name}: fora de [0,1]");
        return Result<TheftRules>.Ok(d with { Enabled = enabled, DesperateBelow = desperate, PersonalityThreshold = personality, BaseSuccess = success, DiscoveryChance = discovery, MaxLootFraction = loot, GuardProfessionId = guard, GuardEffect = guardEffect });
    }

    /// <summary>AD-150, #165 e #677: o bloco <c>Crime</c> inteiro. Ausente = as regras padrão; <c>Enabled: false</c> = sem crime (nulo). Cada
    /// sub-bloco (<c>Justice</c>, <c>Violence</c>, <c>Court</c>…) muda só os campos que traz; os outros ficam no padrão. Campo desconhecido, de
    /// tipo errado ou fora da faixa falha pelo caminho dele.</summary>
    public static Result<CrimeRules?> LoadCrime(string json)
    {
        var block = Block(json, "Crime", out var error);
        if (error is not null) return Result<CrimeRules?>.Fail(error);
        var rules = CrimeRules.Default;
        if (block is null) return Result<CrimeRules?>.Ok(rules);
        if (block.ContainsKey("Enabled") && !Bool(block, "Enabled", out _)) return Result<CrimeRules?>.Fail("Crime.Enabled: campo inválido");
        if (Bool(block, "Enabled", out bool enabled) && !enabled) return Result<CrimeRules?>.Ok(null);
        if (RuleReader.Merge(typeof(CrimeRules), rules, block, "Crime", out var merged, allowNull: false) is { } wrong) return Result<CrimeRules?>.Fail(wrong);
        return Result<CrimeRules?>.Ok((CrimeRules)merged!);
    }

    private static JsonObject? Block(string json, string name, out string? error)
    {
        error = null;
        JsonObject root;
        try
        {
            root = JsonNode.Parse(json)?.AsObject() ?? throw new System.Text.Json.JsonException("corpo vazio");
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException)
        {
            error = $"json: {ex.Message}";
            return null;
        }

        if (root[name] is null) return null;
        if (root[name] is JsonObject block) return block;
        error = $"{name}: objeto inválido";
        return null;
    }

    private static bool Bool(JsonObject o, string key, out bool value)
    {
        value = false;
        return o[key] is JsonValue v && v.TryGetValue(out value);
    }

    private static bool Int(JsonObject o, string key, int fallback, out int value)
    {
        value = fallback;
        return o[key] is null || (o[key] is JsonValue v && v.TryGetValue(out value));
    }

    private static bool Dbl(JsonObject o, string key, double fallback, out double value)
    {
        value = fallback;
        return o[key] is null || (o[key] is JsonValue v && v.TryGetValue(out value));
    }
}
