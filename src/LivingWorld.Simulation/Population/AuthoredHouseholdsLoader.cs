using System.Text.Json.Nodes;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Population;

/// <summary>Lê o bloco opcional <c>AuthoredHouseholds</c> do cenário e valida tudo na borda: o erro
/// nomeia o campo. Profissão e assentamento vêm do catálogo/mapa do próprio cenário, nunca de enum em C#.</summary>
public static class AuthoredHouseholdsLoader
{
    private static readonly string[] TraitNames =
        ["Extroversion", "Agreeableness", "Conscientiousness", "EmotionalStability", "Openness", "Ambition", "Loyalty", "Altruism", "Impulsivity", "RiskAversion"];

    private static readonly string[] GeneNames = ["SkinTone", "HairTone", "HairCurl", "Build"];

    public static Result<IReadOnlyList<AuthoredHousehold>> Load(
        JsonObject root, PopulationCatalog catalog, int maxLongevityYears, IReadOnlyCollection<string> settlementNames,
        bool appearanceEnabled = false, int tradeMinAgeYears = PopulationRules.DefaultTradeMinAgeYears,
        IReadOnlyCollection<string>? powerIds = null)
    {
        if (root["AuthoredHouseholds"] is null) return Result<IReadOnlyList<AuthoredHousehold>>.Ok([]);
        if (root["AuthoredHouseholds"] is not JsonArray familiesNode)
            return Fail("AuthoredHouseholds: precisa ser uma lista");

        var families = new List<AuthoredHousehold>();
        for (int f = 0; f < familiesNode.Count; f++)
        {
            string at = $"AuthoredHouseholds[{f}]";
            if (familiesNode[f] is not JsonObject family) return Fail($"{at}: precisa ser um objeto");
            string? settlement = family["Settlement"]?.GetValue<string>();
            if (settlement is not null && !settlementNames.Contains(settlement))
                return Fail($"{at}.Settlement: '{settlement}' não existe no mapa");
            if (family["Members"] is not JsonArray membersNode || membersNode.Count == 0)
                return Fail($"{at}.Members: precisa de ao menos um membro");

            var members = new List<AuthoredPerson>();
            for (int m = 0; m < membersNode.Count; m++)
            {
                var person = ReadPerson(membersNode[m], $"{at}.Members[{m}]", membersNode.Count, catalog, maxLongevityYears, appearanceEnabled, tradeMinAgeYears, powerIds ?? []);
                if (!person.IsSuccess) return Fail(person.Error!);
                members.Add(person.Value!);
            }
            var link = ValidateLinks(members, at);
            if (link is not null) return Fail(link);
            if (!members.Any(p => p.AgeYears >= 18)) return Fail($"{at}.Members: a família precisa de ao menos um adulto");
            var plan = Cities.DrawnPlanRules.Read(family["Plan"], $"{at}.Plan"); // #46
            if (!plan.IsSuccess) return Fail(plan.Error!);
            AuthoredHome? home = null;
            if (family["Home"] is { } homeNode)
            {
                if (plan.Value is not null) return Fail($"{at}.Home: a casa desenhada (Plan) já escolhe o lote; use um dos dois");
                if (homeNode is not JsonObject h || Whole(h, "X") is not { } x || Whole(h, "Y") is not { } y) return Fail($"{at}.Home: precisa de X e Y (células)");
                int turn = h["Orientation"] is null ? 0 : Whole(h, "Orientation") ?? -1;
                if (turn is not (0 or 90 or 180 or 270)) return Fail($"{at}.Home.Orientation: 0, 90, 180 ou 270");
                Domain.Cities.Buildings.BuildingShape? shape = null;
                if (h["Width"] is not null || h["Depth"] is not null || h["Floors"] is not null)
                {
                    shape = new(Whole(h, "Width") ?? 0, Whole(h, "Depth") ?? 0, h["Floors"] is null ? 1 : Whole(h, "Floors") ?? 0);
                    if (!shape.Value.IsValid || shape.Value.Floors > Domain.Cities.Buildings.BuildingShape.MaxFloors)
                        return Fail($"{at}.Home: Width e Depth de 3 a {Domain.Cities.Buildings.BuildingShape.MaxSide} e Floors de 1 a {Domain.Cities.Buildings.BuildingShape.MaxFloors}");
                }
                if (h["Plan"] is { } inside) // #1371: a casa desenhada num lugar certo
                {
                    if (shape is not null) return Fail($"{at}.Home.Plan: a planta já diz o tamanho; tire Width, Depth e Floors");
                    var drawn = Cities.DrawnPlanRules.Read(inside, $"{at}.Home.Plan");
                    if (!drawn.IsSuccess) return Fail(drawn.Error!);
                    shape = drawn.Value!.Shape;
                }
                bool any = false;
                if (h["OrAnyLot"] is { } loose && !(loose is JsonValue yes && yes.TryGetValue(out any))) return Fail($"{at}.Home.OrAnyLot: verdadeiro ou falso");
                home = new AuthoredHome(new Domain.Geography.CellCoord(x, y), turn, shape, any);
            }
            string? rental = null;
            if (family["Rental"] is { } lived && (lived is not JsonValue text || !text.TryGetValue(out rental) || string.IsNullOrWhiteSpace(rental) || plan.Value is not null || home is not null))
                return Fail($"{at}.Rental: o nome de uma moradia de Rentals[], numa família sem Plan nem Home"); // #1367
            families.Add(new AuthoredHousehold(settlement, members, plan.Value, rental, home, family["Vehicle"]?.GetValue<string>()));
        }
        return Result<IReadOnlyList<AuthoredHousehold>>.Ok(families);
    }

    private static Result<AuthoredPerson> ReadPerson(
        JsonNode? node, string at, int memberCount, PopulationCatalog catalog, int maxLongevityYears, bool appearanceEnabled, int tradeMinAgeYears,
        IReadOnlyCollection<string> powerIds)
    {
        if (node is not JsonObject o) return Result<AuthoredPerson>.Fail($"{at}: precisa ser um objeto");
        string name = o["Name"]?.GetValue<string>() ?? "";
        if (string.IsNullOrWhiteSpace(name)) return Result<AuthoredPerson>.Fail($"{at}.Name: obrigatório");
        if (!Enum.TryParse<Sex>(o["Sex"]?.GetValue<string>(), ignoreCase: true, out var sex))
            return Result<AuthoredPerson>.Fail($"{at}.Sex: use Female ou Male");
        if (o["AgeYears"]?.GetValue<int>() is not { } age || age < 0 || age >= maxLongevityYears)
            return Result<AuthoredPerson>.Fail($"{at}.AgeYears: fora de [0,{maxLongevityYears - 1}]");
        // #532 (AD-375): abaixo da idade de ofício o campo é opcional e não vale (a criança não tem ofício, como a nascida no mundo)
        int profession = ProfessionType.None.Id;
        if (o["ProfessionId"] is not null || age >= tradeMinAgeYears)
        {
            if (o["ProfessionId"]?.GetValue<int>() is not { } declared || !catalog.ProfessionIds.Contains(declared))
                return Result<AuthoredPerson>.Fail($"{at}.ProfessionId: fora do catálogo do período");
            if (age >= tradeMinAgeYears) profession = declared;
        }

        Personality? personality = null;
        if (o["Personality"] is JsonObject traits)
        {
            var v = new int[10];
            for (int i = 0; i < 10; i++)
                if (traits[TraitNames[i]]?.GetValue<int>() is { } value) v[i] = value;
                else return Result<AuthoredPerson>.Fail($"{at}.Personality.{TraitNames[i]}: obrigatório");
            var created = Personality.Create(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9]);
            if (!created.IsSuccess) return Result<AuthoredPerson>.Fail($"{at}.Personality.{created.Error}");
            personality = created.Value;
        }

        Appearance? appearance = null;
        if (o["Appearance"] is not null)
        {
            if (!appearanceEnabled)
                return Result<AuthoredPerson>.Fail($"{at}.Appearance: o período não declara o bloco Appearance");
            if (o["Appearance"] is not JsonObject genes) return Result<AuthoredPerson>.Fail($"{at}.Appearance: precisa ser um objeto");
            var g = new int[4];
            for (int i = 0; i < 4; i++)
                if (genes[GeneNames[i]]?.GetValue<int>() is { } value) g[i] = value;
                else return Result<AuthoredPerson>.Fail($"{at}.Appearance.{GeneNames[i]}: obrigatório");
            var made = Appearance.Create(g[0], g[1], g[2], g[3]);
            if (!made.IsSuccess) return Result<AuthoredPerson>.Fail($"{at}.Appearance.{made.Error}");
            appearance = made.Value;
            // #267: o cenário também declara o que o criador de personagem monta (olhos, rosto, traje, arcabouço): cada pessoa autorada tem a cara e a roupa dela
            int? Optional(string key, int max, out string? error)
            {
                error = null;
                if (genes[key] is null) return null;
                if (genes[key]!.GetValue<int>() is { } v && v >= 0 && v <= max) return v;
                error = $"{at}.Appearance.{key}: de 0 a {max}";
                return null;
            }

            int? eye = Optional("EyeTone", 100, out var e1), face = Optional("FaceShape", 100, out var e2), outfit = Optional("Outfit", Appearance.OutfitCount - 1, out var e3), frame = Optional("BodyFrame", 100, out var e4);
            if (new[] { e1, e2, e3, e4 }.FirstOrDefault(e => e is not null) is { } bad) return Result<AuthoredPerson>.Fail(bad);
            appearance = made.Value! with { EyeTone = eye, FaceShape = face, Outfit = outfit, BodyFrame = frame };
        }

        Dictionary<int, int>? skills = null;
        if (o["Skills"] is not null)
        {
            if (o["Skills"] is not JsonObject skillsNode) return Result<AuthoredPerson>.Fail($"{at}.Skills: precisa ser um objeto id → nível");
            skills = [];
            foreach (var (key, levelNode) in skillsNode)
            {
                if (!int.TryParse(key, out int skillId) || skillId < 0)
                    return Result<AuthoredPerson>.Fail($"{at}.Skills: id '{key}' inválido");
                if (levelNode is not JsonValue lv || !lv.TryGetValue(out int level) || level is < 0 or > 100)
                    return Result<AuthoredPerson>.Fail($"{at}.Skills.{key}: nível fora de [0,100]");
                skills[skillId] = level;
            }
        }

        int? spouse = o["Spouse"]?.GetValue<int>(), mother = o["Mother"]?.GetValue<int>(), father = o["Father"]?.GetValue<int>();
        foreach (var (label, index) in new[] { ("Spouse", spouse), ("Mother", mother), ("Father", father) })
            if (index is { } i && (i < 0 || i >= memberCount))
                return Result<AuthoredPerson>.Fail($"{at}.{label}: índice {i} não existe na família");
        int? workplace = null;
        if (o["Workplace"] is not null)
        {
            if (o["Workplace"] is not JsonValue wv || !wv.TryGetValue(out int w) || w < 0) return Result<AuthoredPerson>.Fail($"{at}.Workplace: índice (0 ou mais) em Workplaces[]");
            workplace = w;
        }
        List<string>? powers = null;
        if (o["Powers"] is not null)
        {
            if (o["Powers"] is not JsonArray list) return Result<AuthoredPerson>.Fail($"{at}.Powers: precisa ser uma lista de ids de poder");
            powers = [];
            foreach (var entry in list)
            {
                if (Optional(entry) is { } maybe && !powerIds.Contains(maybe)) continue;
                if (entry is not JsonValue pv || !pv.TryGetValue(out string? written) || (Optional(entry) ?? written) is not { } power || !powerIds.Contains(power))
                    return Result<AuthoredPerson>.Fail($"{at}.Powers: poder ausente em Extraordinary.Descriptors[]: {entry?.ToJsonString() ?? "null"}");
                if (!powers.Contains(power)) powers.Add(power);
            }
        }

        List<string>? holds = null;
        if (o["Holds"] is { } held)
        {
            if (held is not JsonArray things || things.Any(t => t is not JsonValue tv || !tv.TryGetValue(out string? _))) return Result<AuthoredPerson>.Fail($"{at}.Holds: precisa ser uma lista de ids de objeto");
            holds = [.. things.Select(t => t!.GetValue<string>()).Distinct()]; // se o objeto existe, quem confere é PowerArtifacts.Opening
        }
        AuthoredPersona? persona = null;
        if (o["Persona"] is { } hidden)
        {
            if (hidden is not JsonObject h || h["Side"] is not JsonValue sv || !sv.TryGetValue(out string? side) || h["Name"] is not null && (h["Name"] is not JsonValue hv || !hv.TryGetValue(out string? _)) || h["Spares"] is not null && (h["Spares"] is not JsonValue yv || !yv.TryGetValue(out bool _)))
                return Result<AuthoredPerson>.Fail($"{at}.Persona: um objeto com Side e, se quiser, Name e Spares (true: prometeu não matar)");
            persona = new AuthoredPersona(side, h["Name"]?.GetValue<string>(), h["Spares"]?.GetValue<bool>() ?? false);
            if (new LivingWorld.Simulation.Players.CharacterPersona(side, persona.Name).Problem() is { } wrong) return Result<AuthoredPerson>.Fail($"{at}.{wrong}");
        }

        return Result<AuthoredPerson>.Ok(new AuthoredPerson(name, sex, age, profession, personality, spouse, mother, father, appearance, skills, workplace, powers, persona, holds));
    }

    /// <summary>#1505: o id com <c>?</c> no fim só vale se algum pacote do mundo o traz: o mesmo mapa abre com e sem o pacote. Nulo = não é desses.</summary>
    internal static string? Optional(JsonNode? entry) => entry is JsonValue v && v.TryGetValue(out string? id) && id.EndsWith('?') ? id[..^1] : null;

    private static string? ValidateLinks(List<AuthoredPerson> members, string at)
    {
        for (int i = 0; i < members.Count; i++)
        {
            var p = members[i];
            if (p.Spouse is { } s && (s == i || members[s].Spouse != i))
                return $"{at}.Members[{i}].Spouse: o vínculo precisa ser recíproco e com outra pessoa";
            if (p.Mother is { } m && (m == i || members[m].Sex != Sex.Female || members[m].AgeYears <= p.AgeYears))
                return $"{at}.Members[{i}].Mother: precisa ser uma mulher mais velha";
            if (p.Father is { } fa && (fa == i || members[fa].Sex != Sex.Male || members[fa].AgeYears <= p.AgeYears))
                return $"{at}.Members[{i}].Father: precisa ser um homem mais velho";
        }
        return null;
    }

    private static int? Whole(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue(out int n) ? n : null;

    private static Result<IReadOnlyList<AuthoredHousehold>> Fail(string error) => Result<IReadOnlyList<AuthoredHousehold>>.Fail(error);
}
