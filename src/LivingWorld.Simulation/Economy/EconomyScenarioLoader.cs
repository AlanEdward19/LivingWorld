using System.Text.Json.Nodes;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population;
using LivingWorld.Simulation.Serialization;

namespace LivingWorld.Simulation.Economy;

/// <summary>Dado de economia resolvido de um cenário: <see cref="EconomyRules"/>,
/// <see cref="EconomyCatalog"/> e os <see cref="Workplace"/> iniciais (sem id atribuído ainda —
/// quem consome chama <see cref="WorldState.NextWorkplaceIdAndAdvance"/> ao adicionar cada um,
/// mesmo padrão de <see cref="PopulationScenarioLoader"/> pra NPC).</summary>
public sealed record EconomyScenarioData(
    EconomyRules Rules, EconomyCatalog Catalog, IReadOnlyList<InitialWorkplace> Workplaces)
{
    /// <summary>Tipos de local que são oficina de ofício, do mestre na fundação (AD-144); vazio = ninguém é dono.</summary>
    public IReadOnlyList<int> CraftLocationTypeIds { get; init; } = [];
}

/// <summary>Um <see cref="Workplace"/> ainda sem <see cref="WorkplaceId"/> — o cenário declara o
/// conteúdo, o mundo atribui o id na hora de adicionar (mesma disciplina de
/// <see cref="WorldState.AddNpc"/>/<see cref="WorldState.AddHousehold"/>).</summary>
public sealed record InitialWorkplace(
    LocationType LocationType, CellCoord Location, int MaxVacancies,
    IReadOnlyDictionary<ResourceType, long> Stock, Money Treasury, IReadOnlyDictionary<ResourceType, long> Prices)
{
    /// <summary>Dono declarado (id de NPC do cenário, AD-144); <c>null</c> = a regra do mundo decide.</summary>
    public NpcId? Owner { get; init; }

    /// <summary>#258: para onde a porta do prédio olha quando o cenário o põe na célula pedida (0, 90, 180 ou 270 graus); sem isso, a planta de sempre (0). Vale só
    /// se a célula pedida está livre; senão o prédio vai para um lote de frente para a rua, como antes.</summary>
    public int Orientation { get; init; }

    /// <summary>#349: o lugar não tem prédio no mapa (a feira na rua, a loja fora do recorte do bairro); X e Y são o ponto do mapa por onde se vai a ele.</summary>
    public bool NoBuilding { get; init; }

    /// <summary>#1367: um lugar <see cref="NoBuilding"/> em que se trabalha mesmo assim, fora do mapa (a garagem do ônibus, o escritório do centro): só cargos que não são no posto (<c>onSite</c>).</summary>
    public bool OffMap { get; init; }

    /// <summary>#1534: o lugar que entrou num mapa já feito: erguido depois das casas, no terreno que sobrou. Antes delas, uma loja a mais mudava o lote e a planta (que sai do número do prédio) da casa de todo mundo.</summary>
    public bool Late { get; init; }

    /// <summary>O id que o lugar <see cref="Late"/> já tem antes de ser erguido: o da posição dele na lista, por onde o emprego o aponta.</summary>
    internal WorkplaceId? Id { get; init; }

    /// <summary>#46: o prédio que o autor desenhou, na célula pedida (ali ou recusado); nulo = o do tipo. Com ele, <see cref="MaxVacancies"/> 0 (o campo ausente)
    /// quer dizer "os postos de trabalho da planta".</summary>
    public LivingWorld.Domain.Cities.Buildings.DrawnPlan? Plan { get; init; }
}

/// <summary>Carrega <see cref="EconomyRules"/>/<see cref="EconomyCatalog"/>/<see
/// cref="Workplace"/> iniciais de um cenário: nenhum parâmetro econômico
/// hardcoded em C#. Mesmo padrão manual-parse + <see cref="Result{T}"/> de <see
/// cref="BehaviorScenarioLoader"/> — campo obrigatório ausente nomeia o campo no erro.</summary>
public static class EconomyScenarioLoader
{
    public static Result<EconomyScenarioData> Load(string json)
    {
        JsonObject root;
        try
        {
            root = JsonNode.Parse(json)?.AsObject() ?? throw new System.Text.Json.JsonException("corpo vazio");
        }
        catch (System.Text.Json.JsonException ex)
        {
            return Result<EconomyScenarioData>.Fail($"json: {ex.Message}");
        }

        var rulesResult = ParseRules(root);
        if (!rulesResult.IsSuccess)
            return Result<EconomyScenarioData>.Fail(rulesResult.Error!);

        var catalogResult = ParseCatalog(root);
        if (!catalogResult.IsSuccess)
            return Result<EconomyScenarioData>.Fail(catalogResult.Error!);

        var workplacesResult = ParseWorkplaces(root);
        if (!workplacesResult.IsSuccess)
            return Result<EconomyScenarioData>.Fail(workplacesResult.Error!);

        var crafts = new List<int>();
        if (root["CraftLocationTypeIds"] is { } craftNode)
        {
            if (craftNode is not JsonArray craftArray) return Result<EconomyScenarioData>.Fail("CraftLocationTypeIds: deve ser uma lista de inteiros");
            foreach (var item in craftArray)
            {
                if (item is not JsonValue v || !v.TryGetValue<int>(out var id)) return Result<EconomyScenarioData>.Fail("CraftLocationTypeIds: valor inválido");
                crafts.Add(id);
            }
        }

        return Result<EconomyScenarioData>.Ok(new EconomyScenarioData(rulesResult.Value!, catalogResult.Value!, workplacesResult.Value!)
        {
            CraftLocationTypeIds = crafts,
        });
    }

    internal static Result<EconomyRules> ParseRules(JsonObject root)
    {
        if (!TryGetBool(root, "EconomyEnabled", out var enabled))
            return Result<EconomyRules>.Fail("EconomyEnabled: campo obrigatório ausente ou inválido");
        if (!TryGetInt(root, "FoodResourceId", out var foodResourceId))
            return Result<EconomyRules>.Fail("FoodResourceId: campo obrigatório ausente ou inválido");
        if (!TryGetInt(root, "WaterResourceId", out var waterResourceId))
            return Result<EconomyRules>.Fail("WaterResourceId: campo obrigatório ausente ou inválido");
        if (!TryGetDouble(root, "PriceSensitivity", out var priceSensitivity))
            return Result<EconomyRules>.Fail("PriceSensitivity: campo obrigatório ausente ou inválido");

        if (!TryGetResourceLocationLongMap(root, "CapacityByResourceLocation", out var capacity))
            return Result<EconomyRules>.Fail("CapacityByResourceLocation: campo obrigatório ausente ou inválido");
        if (!TryGetIntDoubleMap(root, "SpoilagePerDayByResource", out var spoilage))
            return Result<EconomyRules>.Fail("SpoilagePerDayByResource: campo obrigatório ausente ou inválido");
        if (!TryGetIntLongMap(root, "WageByProfession", out var wage))
            return Result<EconomyRules>.Fail("WageByProfession: campo obrigatório ausente ou inválido");
        if (!TryGetIntLongMap(root, "PriceFloor", out var priceFloor))
            return Result<EconomyRules>.Fail("PriceFloor: campo obrigatório ausente ou inválido");
        if (!TryGetIntLongMap(root, "PriceCeiling", out var priceCeiling))
            return Result<EconomyRules>.Fail("PriceCeiling: campo obrigatório ausente ou inválido");
        if (!TryGetIntDoubleMap(root, "DemandBaselinePerNpc", out var demand))
            return Result<EconomyRules>.Fail("DemandBaselinePerNpc: campo obrigatório ausente ou inválido");

        double taxRate = 0.0;
        if (root["WageTaxRate"] is { } taxNode && !(taxNode is JsonValue taxValue && taxValue.TryGetValue<double>(out taxRate)))
            return Result<EconomyRules>.Fail("WageTaxRate: deve ser um número");

        // retirada do lucro acima da reserva (AD-144); "SurplusLevyShare" é o nome antigo (dízimo da AD-140); ausente = desligado
        double levy = 0.0;
        foreach (var field in new[] { "SurplusDrawShare", "SurplusLevyShare" })
        {
            if (root[field] is not { } levyNode) continue;
            if (!(levyNode is JsonValue levyValue && levyValue.TryGetValue<double>(out levy) && levy is >= 0 and <= 1))
                return Result<EconomyRules>.Fail($"{field}: deve ser um número entre 0 e 1");
            break;
        }

        var created = EconomyRules.Create(
            enabled, foodResourceId, waterResourceId, capacity, spoilage, wage, priceFloor, priceCeiling,
            priceSensitivity, demand, taxRate);
        if (!created.IsSuccess) return created;
        var rules = levy > 0 ? created.Value! with { SurplusDrawShare = levy } : created.Value!;
        // AD-179: o que o cenário de código já liga, agora também por dado (os períodos do menu são mundos completos). Ausente = como antes.
        if (root["PresenceNeedsWork"] is { } presenceNode)
        {
            if (!(presenceNode is JsonValue pv && pv.TryGetValue<bool>(out bool presence)))
                return Result<EconomyRules>.Fail("PresenceNeedsWork: deve ser booleano");
            rules = rules with { PresenceNeedsWork = presence };
        }
        if (root["InitialPantryPerMember"] is { } pantryNode)
        {
            if (!(pantryNode is JsonValue pantryValue && pantryValue.TryGetValue<long>(out long pantry) && pantry is >= 0 and <= 100_000))
                return Result<EconomyRules>.Fail("InitialPantryPerMember: deve ser um inteiro de 0 a 100000");
            rules = rules with { InitialPantryPerMember = pantry };
        }
        if (root["InitialWalletPerNpc"] is { } walletNode)
        {
            if (!(walletNode is JsonValue walletValue && walletValue.TryGetValue<long>(out long wallet) && wallet is >= 0 and <= 1_000_000))
                return Result<EconomyRules>.Fail("InitialWalletPerNpc: deve ser um inteiro de 0 a 1000000");
            rules = rules with { InitialWalletPerNpc = wallet };
        }
        if (root["Venture"] is { } ventureNode)
        {
            if (ventureNode is not JsonObject venture) return Result<EconomyRules>.Fail("Venture: objeto inválido");
            var types = new List<int>();
            if (venture["LocationTypeIds"] is JsonArray typesNode)
                foreach (var item in typesNode)
                {
                    if (item is not JsonValue v || !v.TryGetValue<int>(out int id)) return Result<EconomyRules>.Fail("Venture.LocationTypeIds: valor inválido");
                    types.Add(id);
                }
            int equipment = venture["EquipmentResourceId"] is JsonValue ev && ev.TryGetValue<int>(out int e) ? e : 0;
            long units = venture["EquipmentUnits"] is JsonValue uv && uv.TryGetValue<long>(out long u) ? u : 0;
            rules = rules with { Venture = VentureRules.Default with { LocationTypeIds = types, EquipmentResourceId = equipment, EquipmentUnits = units } };
        }
        if (root["Credit"] is { } creditNode)
        {
            if (creditNode is not JsonObject credit) return Result<EconomyRules>.Fail("Credit: objeto inválido");
            if (!(credit["Enabled"] is null || credit["Enabled"] is JsonValue cv && cv.TryGetValue<bool>(out _)))
                return Result<EconomyRules>.Fail("Credit.Enabled: deve ser booleano");
            // #733: juro, multa, prazo e o resto: um campo do bloco troca só esse número. #903: HiringPayrollMonths ausente = 0, sem olhar o caixa
            if (On(root, "Credit") is JsonObject terms)
            {
                if (LivingWorld.Simulation.Scenarios.RuleReader.Merge(typeof(CreditRules), CreditRules.Default, terms, "Credit", out var read, allowNull: false) is { } wrong)
                    return Result<EconomyRules>.Fail(wrong);
                rules = rules with { Credit = (CreditRules)read! };
            }
        }
        // #172: "DayLabour": {} liga o trabalho por dia; um campo dela troca só esse número
        if (On(root, "DayLabour") is { } dayNode)
        {
            var parsed = Overlay(dayNode, DayLabourRules.Default, "DayLabour");
            if (!parsed.IsSuccess) return Result<EconomyRules>.Fail(parsed.Error!);
            if (parsed.Value!.Invalid() is { } bad) return Result<EconomyRules>.Fail($"DayLabour.{bad}: valor fora do domínio");
            rules = rules with { DayLabour = parsed.Value };
        }
        // #168: "Circulation": {} liga tudo com o padrão; uma peça nula a desliga; um campo dela troca só esse número
        if (On(root, "Circulation") is { } circulationNode)
        {
            var parsed = Overlay(circulationNode, CirculationRules.Default, "Circulation");
            if (!parsed.IsSuccess) return Result<EconomyRules>.Fail(parsed.Error!);
            if (parsed.Value!.Invalid() is { } bad) return Result<EconomyRules>.Fail($"Circulation.{bad}: valor fora do domínio");
            rules = rules with { Circulation = parsed.Value };
        }
        if (On(root, "InitialCoin") is { } coinNode)
        {
            var parsed = Overlay(coinNode, new InitialCoinRules(), "InitialCoin");
            if (!parsed.IsSuccess) return Result<EconomyRules>.Fail(parsed.Error!);
            var c = parsed.Value!;
            if (!(c.WorkshopPayrollMonths >= 0 && c.CityShare is >= 0 and <= 1 && c.HomeSpread is >= 0 and <= 3)) return Result<EconomyRules>.Fail("InitialCoin: valor fora do domínio");
            rules = rules with { InitialCoin = c };
        }
        // #170: "Reactive": {} liga salário, preço e quadro que reagem; uma peça nula a desliga; um campo dela troca só esse número
        if (On(root, "Reactive") is { } reactiveNode)
        {
            var parsed = Overlay(reactiveNode, ReactiveRules.Default, "Reactive");
            if (!parsed.IsSuccess) return Result<EconomyRules>.Fail(parsed.Error!);
            if (parsed.Value!.Invalid() is { } bad) return Result<EconomyRules>.Fail($"Reactive.{bad}: valor fora do domínio");
            rules = rules with { Reactive = parsed.Value };
        }
        // #171: "Tenure": {} dá dono à casa e à terra; um campo dela troca só esse número
        if (On(root, "Tenure") is { } tenureNode)
        {
            var parsed = Overlay(tenureNode, TenureRules.Default, "Tenure");
            if (!parsed.IsSuccess) return Result<EconomyRules>.Fail(parsed.Error!);
            if (parsed.Value!.Invalid() is { } bad) return Result<EconomyRules>.Fail($"Tenure.{bad}: valor fora do domínio");
            rules = rules with { Tenure = parsed.Value };
        }
        return Result<EconomyRules>.Ok(rules);
    }

    private static readonly System.Text.Json.JsonSerializerOptions MineJson = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
    };

    private static Result<EconomyCatalog> ParseCatalog(JsonObject root)
    {
        if (root["Recipes"] is not JsonObject recipesNode)
            return Result<EconomyCatalog>.Fail("Recipes: campo obrigatório ausente");

        var recipes = new Dictionary<int, ProductionRecipe>();
        foreach (var (key, node) in recipesNode)
        {
            if (!int.TryParse(key, out var locationTypeId))
                return Result<EconomyCatalog>.Fail($"Recipes[{key}]: chave de LocationType inválida");
            if (node is not JsonObject recipeNode)
                return Result<EconomyCatalog>.Fail($"Recipes[{key}]: item inválido");

            var recipe = LoadRecipe($"Recipes[{key}]", recipeNode);
            if (!recipe.IsSuccess) return Result<EconomyCatalog>.Fail(recipe.Error!);
            recipes[locationTypeId] = recipe.Value!;
        }

        if (root["MarketLocationTypeIds"] is not JsonArray marketNode)
            return Result<EconomyCatalog>.Fail("MarketLocationTypeIds: campo obrigatório ausente");

        var marketIds = new HashSet<int>();
        foreach (var node in marketNode)
        {
            if (node is not JsonValue v || !v.TryGetValue<int>(out var id))
                return Result<EconomyCatalog>.Fail("MarketLocationTypeIds: valor inválido");
            marketIds.Add(id);
        }

        if (!TryGetIntIntMap(root, "LocationTypeByProfession", out var locationByProfession))
            return Result<EconomyCatalog>.Fail("LocationTypeByProfession: campo obrigatório ausente ou inválido");

        return Result<EconomyCatalog>.Ok(new EconomyCatalog(recipes, marketIds, locationByProfession));
    }

    /// <summary>Uma receita de <c>Recipes</c>; é o que o cenário e o modelo de tipo de prédio (#46) validam. O erro começa por <paramref name="at"/>.</summary>
    public static Result<ProductionRecipe> LoadRecipe(string at, JsonObject recipeNode)
    {
        if (!TryGetIntLongMap(recipeNode, "Inputs", out var inputs))
            return Result<ProductionRecipe>.Fail($"{at}.Inputs: campo obrigatório ausente ou inválido");
        if (!TryGetIntLongMap(recipeNode, "Outputs", out var outputs))
            return Result<ProductionRecipe>.Fail($"{at}.Outputs: campo obrigatório ausente ou inválido");
        if (!TryGetInt(recipeNode, "MaxWorkersPerCycle", out var maxWorkers))
            return Result<ProductionRecipe>.Fail($"{at}.MaxWorkersPerCycle: campo obrigatório ausente ou inválido");

        int? requiresCellResource = null;
        if (recipeNode["RequiresCellResource"] is JsonValue reqNode && reqNode.TryGetValue<int>(out var reqValue))
            requiresCellResource = reqValue;

        var recipeResult = ProductionRecipe.Create(inputs, outputs, requiresCellResource, maxWorkers);
        if (!recipeResult.IsSuccess)
            return Result<ProductionRecipe>.Fail($"{at}: {recipeResult.Error}");

        var recipe = recipeResult.Value!;
        if (recipeNode["Tool"] is { } toolNode) // ferramenta de ofício (AD-144), opcional
        {
            if (toolNode is not JsonObject tool || !TryGetInt(tool, "ResourceId", out var toolResource)
                || !TryGetDouble(tool, "KitPerWorker", out var kit) || !TryGetDouble(tool, "WearPerWorkerYear", out var wear)
                || !TryGetDouble(tool, "UntooledOutput", out var untooled))
                return Result<ProductionRecipe>.Fail($"{at}.Tool: ResourceId, KitPerWorker, WearPerWorkerYear e UntooledOutput são obrigatórios");
            var toolResult = ToolUse.Create(toolResource, kit, wear, untooled);
            if (!toolResult.IsSuccess) return Result<ProductionRecipe>.Fail($"{at}.{toolResult.Error}");
            recipe = recipe with { Tool = toolResult.Value };
        }

        if (recipeNode["Mine"] is { } mineNode) // #308: o ofício que cava o subsolo, opcional
        {
            MiningRules? mine;
            try { mine = System.Text.Json.JsonSerializer.Deserialize<MiningRules>(mineNode, MineJson); }
            catch (System.Text.Json.JsonException e) { return Result<ProductionRecipe>.Fail($"{at}.Mine{e.Path?.TrimStart('$')}: {e.Message}"); }
            if (mine is null) return Result<ProductionRecipe>.Fail($"{at}.Mine: bloco inválido");
            if (MiningRules.Validate(mine) is { } mineError) return Result<ProductionRecipe>.Fail($"{at}.Mine.{mineError}");
            recipe = recipe with { Mine = mine };
        }

        return Result<ProductionRecipe>.Ok(recipe);
    }

    /// <summary>Um item de <c>Workplaces[]</c>; é o que o cenário e a rota ao vivo (#46 fatia 4) validam.</summary>
    public static Result<InitialWorkplace> LoadWorkplace(JsonNode? node)
    {
        if (node is not JsonObject wp)
            return Result<InitialWorkplace>.Fail("Workplaces: item inválido");

        if (!TryGetInt(wp, "LocationTypeId", out var locationTypeId))
            return Result<InitialWorkplace>.Fail("Workplaces[].LocationTypeId: campo obrigatório ausente ou inválido");
        if (!TryGetInt(wp, "X", out var x))
            return Result<InitialWorkplace>.Fail("Workplaces[].X: campo obrigatório ausente ou inválido");
        if (!TryGetInt(wp, "Y", out var y))
            return Result<InitialWorkplace>.Fail("Workplaces[].Y: campo obrigatório ausente ou inválido");
        var plan = LivingWorld.Simulation.Cities.DrawnPlanRules.Read(wp["Plan"], "Workplaces[].Plan");
        if (!plan.IsSuccess) return Result<InitialWorkplace>.Fail(plan.Error!);
        if (!TryGetInt(wp, "MaxVacancies", out var maxVacancies) && (plan.Value is null || wp["MaxVacancies"] is not null))
            return Result<InitialWorkplace>.Fail("Workplaces[].MaxVacancies: campo obrigatório ausente ou inválido");
        if (!TryGetLong(wp, "Treasury", out var treasury))
            return Result<InitialWorkplace>.Fail("Workplaces[].Treasury: campo obrigatório ausente ou inválido");
        if (treasury < 0)
            return Result<InitialWorkplace>.Fail("Workplaces[].Treasury: não pode ser negativo");
        if (!TryGetResourceLongMap(wp, "Stock", out var stock))
            return Result<InitialWorkplace>.Fail("Workplaces[].Stock: campo obrigatório ausente ou inválido");
        if (!TryGetResourceLongMap(wp, "Prices", out var prices))
            return Result<InitialWorkplace>.Fail("Workplaces[].Prices: campo obrigatório ausente ou inválido");

        NpcId? owner = null; // dono declarado (AD-144), opcional
        if (wp["Owner"] is { } ownerNode)
        {
            if (ownerNode is not JsonValue ownerValue || !ownerValue.TryGetValue<long>(out var ownerId) || ownerId <= 0)
                return Result<InitialWorkplace>.Fail("Workplaces[].Owner: deve ser o id (positivo) de um NPC");
            owner = new NpcId(ownerId);
        }

        int orientation = 0;
        if (wp["Orientation"] is not null && (!TryGetInt(wp, "Orientation", out orientation) || orientation is not (0 or 90 or 180 or 270)))
            return Result<InitialWorkplace>.Fail("Workplaces[].Orientation: 0, 90, 180 ou 270");

        bool noBuilding = false;
        if (wp["NoBuilding"] is not null && !TryGetBool(wp, "NoBuilding", out noBuilding))
            return Result<InitialWorkplace>.Fail("Workplaces[].NoBuilding: verdadeiro ou falso");
        bool offMap = false;
        if (wp["OffMap"] is not null && !TryGetBool(wp, "OffMap", out offMap)) return Result<InitialWorkplace>.Fail("Workplaces[].OffMap: verdadeiro ou falso");
        if (offMap && !noBuilding) return Result<InitialWorkplace>.Fail("Workplaces[].OffMap: exige NoBuilding (quem trabalha fora do mapa não tem prédio nele)");
        if (noBuilding && !offMap && maxVacancies != 0)
            return Result<InitialWorkplace>.Fail("Workplaces[].NoBuilding: exige MaxVacancies 0 (sem prédio não há posto onde trabalhar)");
        if (noBuilding && plan.Value is not null)
            return Result<InitialWorkplace>.Fail("Workplaces[].NoBuilding: um lugar com planta desenhada tem prédio");

        bool late = false;
        if (wp["Late"] is not null && !TryGetBool(wp, "Late", out late)) return Result<InitialWorkplace>.Fail("Workplaces[].Late: verdadeiro ou falso");
        if (late && (noBuilding || plan.Value is not null)) return Result<InitialWorkplace>.Fail("Workplaces[].Late: só para um lugar com prédio e sem planta desenhada");

        return Result<InitialWorkplace>.Ok(new InitialWorkplace(
            new LocationType(locationTypeId), new CellCoord(x, y), maxVacancies, stock, new Money(treasury), prices)
        { Owner = owner, Orientation = orientation, NoBuilding = noBuilding, OffMap = offMap, Late = late, Plan = plan.Value });
    }

    private static Result<IReadOnlyList<InitialWorkplace>> ParseWorkplaces(JsonObject root)
    {
        if (root["Workplaces"] is not JsonArray workplacesNode)
            return Result<IReadOnlyList<InitialWorkplace>>.Fail("Workplaces: campo obrigatório ausente");

        var workplaces = new List<InitialWorkplace>();
        foreach (var node in workplacesNode)
        {
            var parsed = LoadWorkplace(node);
            if (!parsed.IsSuccess) return Result<IReadOnlyList<InitialWorkplace>>.Fail(parsed.Error!);
            workplaces.Add(parsed.Value!);
        }

        return Result<IReadOnlyList<InitialWorkplace>>.Ok(workplaces);
    }

    private static bool TryGetInt(JsonObject root, string field, out int value)
    {
        value = 0;
        return root[field] is JsonValue v && v.TryGetValue(out value);
    }

    private static bool TryGetLong(JsonObject root, string field, out long value)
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

    private static bool TryGetIntLongMap(JsonObject root, string field, out Dictionary<int, long> value)
    {
        value = [];
        if (root[field] is not JsonObject obj) return false;
        foreach (var (key, node) in obj)
        {
            if (!int.TryParse(key, out var id) || node is not JsonValue v || !v.TryGetValue<long>(out var amount)) return false;
            value[id] = amount;
        }
        return true;
    }

    private static bool TryGetIntIntMap(JsonObject root, string field, out Dictionary<int, int> value)
    {
        value = [];
        if (root[field] is not JsonObject obj) return false;
        foreach (var (key, node) in obj)
        {
            if (!int.TryParse(key, out var id) || node is not JsonValue v || !v.TryGetValue<int>(out var mapped)) return false;
            value[id] = mapped;
        }
        return true;
    }

    private static bool TryGetIntDoubleMap(JsonObject root, string field, out Dictionary<int, double> value)
    {
        value = [];
        if (root[field] is not JsonObject obj) return false;
        foreach (var (key, node) in obj)
        {
            if (!int.TryParse(key, out var id) || node is not JsonValue v || !v.TryGetValue<double>(out var amount)) return false;
            value[id] = amount;
        }
        return true;
    }

    private static bool TryGetResourceLongMap(JsonObject root, string field, out Dictionary<ResourceType, long> value)
    {
        value = [];
        if (root[field] is not JsonObject obj) return false;
        foreach (var (key, node) in obj)
        {
            if (!int.TryParse(key, out var id) || node is not JsonValue v || !v.TryGetValue<long>(out var amount)) return false;
            value[new ResourceType(id)] = amount;
        }
        return true;
    }

    /// <summary>Chave composta "resourceId,locationTypeId" — mesmo formato de
    /// <see cref="ResourceLocationKeyConverter"/>, reaproveitado aqui só como convenção de texto
    /// (a economia serializada usa o conversor; o cenário JSON é escrito à mão).</summary>
    private static bool TryGetResourceLocationLongMap(
        JsonObject root, string field, out Dictionary<(int ResourceId, int LocationTypeId), long> value)
    {
        value = [];
        if (root[field] is not JsonObject obj) return false;
        foreach (var (key, node) in obj)
        {
            var parts = key.Split(',');
            if (parts.Length != 2 || !int.TryParse(parts[0], out var resourceId) || !int.TryParse(parts[1], out var locationTypeId))
                return false;
            if (node is not JsonValue v || !v.TryGetValue<long>(out var amount)) return false;
            value[(resourceId, locationTypeId)] = amount;
        }
        return true;
    }

    private static readonly System.Text.Json.JsonSerializerOptions OverlayOptions = new() { UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow };

    /// <summary>#183: o bloco, se o cenário o traz ligado. <c>{"Enabled": false}</c> é a época que diz que não tem isso (o mesmo que não o trazer);
    /// <c>Enabled</c> não chega às regras.</summary>
    private static JsonNode? On(JsonObject root, string name)
    {
        if (root[name] is not JsonObject block || block["Enabled"] is not JsonValue flag || !flag.TryGetValue(out bool enabled)) return root[name];
        if (!enabled) return null;
        var rest = block.DeepClone().AsObject();
        rest.Remove("Enabled");
        return rest;
    }

    /// <summary>Os números do padrão com os que o cenário troca por cima (objeto dentro de objeto também); campo desconhecido é erro.</summary>
    private static Result<T> Overlay<T>(JsonNode node, T defaults, string name) where T : class
    {
        if (node is not JsonObject given) return Result<T>.Fail($"{name}: objeto inválido");
        var merged = System.Text.Json.JsonSerializer.SerializeToNode(defaults)!.AsObject();
        Merge(merged, given);
        try { return Result<T>.Ok(System.Text.Json.JsonSerializer.Deserialize<T>(merged, OverlayOptions)!); }
        catch (System.Text.Json.JsonException e) { return Result<T>.Fail($"{name}: {e.Path ?? "campo"} inválido"); }
    }

    private static void Merge(JsonObject into, JsonObject given)
    {
        foreach (var (key, value) in given)
            if (value is JsonObject inner && into[key] is JsonObject target) Merge(target, inner);
            else into[key] = value?.DeepClone();
    }
}
