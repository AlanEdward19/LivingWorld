using System.Globalization;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Objects;

/// <summary>#255: lê do cenário o que a vida da casa precisa, tudo em dado: o bloco <c>Needs</c> (necessidades do catálogo) e o <c>uses</c> de cada
/// objeto (o que se faz com ele, quanto leva, o que entrega). Também resolve <c>CatalogExtends</c>: catálogos padrão embutidos
/// (<c>scenarios/catalog/*.json</c>) que o cenário estende, sobrescrevendo por id (objetos, mobília por tipo, cômodos).</summary>
public static class HomeLifeLoader
{
    /// <summary>Lê o catálogo embutido (<c>scenarios/catalog/{name}.json</c>); nulo se não existe.</summary>
    public static JsonObject? Embedded(string name)
    {
        var assembly = typeof(HomeLifeLoader).Assembly;
        using var stream = assembly.GetManifestResourceStream($"catalog.{name}.json");
        return stream is null ? null : JsonNode.Parse(stream) as JsonObject;
    }

    /// <summary>Acrescenta ao <paramref name="root"/> os catálogos de <c>CatalogExtends</c> (lista de nomes): o que o cenário já declara vence por id.</summary>
    public static Result<Unit> Extend(JsonObject root) => Extend(root, out _);

    /// <param name="builtin">#258: fome, sede, sono e social que o cenário declarou no bloco <c>Needs</c> (lidas antes dos catálogos; o nível de partida delas vence o do catálogo). O JSON que sai pode ser carregado de novo.</param>
    public static Result<Unit> Extend(JsonObject root, out BuiltinNeeds builtin)
    {
        builtin = new BuiltinNeeds();
        var taken = BuiltinNeeds.Take(root);
        if (!taken.IsSuccess) return Result<Unit>.Fail(taken.Error!);
        builtin = taken.Value!;
        var extended = ExtendCatalogs(root);
        return extended.IsSuccess ? builtin.ApplyStart(root) : extended;
    }

    private static Result<Unit> ExtendCatalogs(JsonObject root)
    {
        if (root["CatalogExtends"] is null) return Result<Unit>.Ok(Unit.Value);
        if (root["CatalogExtends"] is not JsonArray names) return Result<Unit>.Fail("CatalogExtends: precisa ser uma lista de nomes");
        var pending = new List<JsonObject>();
        var fragments = new List<(string Block, JsonObject Piece)>();
        var extraUses = new List<JsonObject>();
        var wear = new List<JsonObject>();
        foreach (var node in names)
        {
            if (node is not JsonValue v || !v.TryGetValue(out string? name) || Embedded(name) is not { } catalog)
                return Result<Unit>.Fail($"CatalogExtends: catálogo '{node}' não existe");
            Merge(root, catalog);
            Extraordinary.Culture.ExtraordinaryScenarioLoader.AddCatalog(root, catalog); // #305: o dom vem com a fé
            if (catalog["ObjectUses"] is JsonObject objectUses) extraUses.Add(objectUses); // #305: rezar é um uso da cadeira que já existe
            if (catalog["BillUses"] is JsonObject billUses) pending.Add(billUses); // #316: a máquina de lavar entra na conta de água e de luz
            if (catalog["Clothes"] is JsonObject part && part["fragment"] is not null) wear.Add(part); // #1534: a moda completa o bloco da roupa
            foreach (var block in FragmentBlocks)
                if (catalog[block] is JsonObject piece && piece["fragment"] is not null) fragments.Add((block, piece)); // #428: o desgaste e o conserto da máquina de lavar vêm com ela
        }

        root.Remove("CatalogExtends");
        foreach (var billUses in pending) AddBillUses(root, billUses);
        foreach (var (block, piece) in fragments) AddItems(root, block, piece);
        foreach (var piece in wear) AddFashion(root, piece);
        foreach (var uses in extraUses) AddObjectUses(root, uses);
        return Result<Unit>.Ok(Unit.Value);
    }

    /// <summary>#1534: as entregas (<c>supply</c>) de outro catálogo entram nas do mundo, pelo lugar e pelo recurso; sem as compras no mundo, nada.</summary>
    private static void AddSupply(JsonObject root, JsonObject piece)
    {
        if (root["Shopping"]?["supply"] is not JsonArray have || piece["supply"] is not JsonArray extra) return;
        foreach (var item in extra)
            if (item is JsonObject o && have.All(h => h?["locationType"]?.ToString() != o["locationType"]?.ToString() || h?["resource"]?.ToString() != o["resource"]?.ToString())) have.Add(o.DeepClone());
    }

    /// <summary>#1534: o pedaço do bloco da roupa de outro catálogo entra no que o mundo tem: a moda (<c>fashion</c>: as chaves que faltam; as peças se juntam pelo id) e os ofícios com uniforme
    /// (<c>moments.careers</c>). O que o mundo declara vence; sem o bloco, nada.</summary>
    private static void AddFashion(JsonObject root, JsonObject piece)
    {
        if (root["Clothes"] is not JsonObject clothes) return;
        if (piece["fashion"] is JsonObject fashion)
        {
            if (clothes["fashion"] is not JsonObject own) clothes["fashion"] = fashion.DeepClone();
            else
            {
                MergeById(own, fashion, "pieces");
                foreach (var (key, value) in fashion) if (!own.ContainsKey(key)) own[key] = value?.DeepClone();
            }
        }

        if (piece["moments"]?["careers"] is JsonObject careers && clothes["moments"] is JsonObject moments)
        {
            var own = moments["careers"] as JsonObject ?? (JsonObject)(moments["careers"] = new JsonObject());
            foreach (var (key, value) in careers) if (!own.ContainsKey(key)) own[key] = value?.DeepClone();
        }
    }

    /// <summary>#428: os blocos que um catálogo pode só completar (<c>"fragment": true</c>): os itens dele entram no bloco do cenário, depois de todos os catálogos.</summary>
    private static readonly string[] FragmentBlocks = ["Wear", "Repair"];

    /// <summary>#428: os <c>items</c> do pedaço de bloco (<c>Wear</c>, <c>Repair</c>) de outro catálogo entram no bloco que o cenário tem, pelo objeto (o que o cenário já declara vence); sem o bloco,
    /// nada (o mundo sem desgaste não ganha desgaste por causa da máquina de lavar).</summary>
    private static void AddItems(JsonObject root, string block, JsonObject piece)
    {
        if (root[block] is not JsonObject own || own["items"] is not JsonArray items || piece["items"] is not JsonArray extra) return;
        foreach (var item in extra)
            if (item is JsonObject o && items.All(i => i?["object"]?.ToString() != o["object"]?.ToString())) items.Add(o.DeepClone());
    }

    /// <summary>#305: <c>ObjectUses</c> de um catálogo (objeto → usos) acrescenta os usos dele ao objeto que o mundo já tem, pelo id do uso (o que o objeto já declara vence), depois de todos os catálogos; sem o objeto, nada.</summary>
    private static void AddObjectUses(JsonObject root, JsonObject objectUses)
    {
        if (root["Objects"] is not JsonArray objects) return;
        foreach (var (id, extra) in objectUses)
        {
            if (extra is not JsonArray list || objects.FirstOrDefault(o => o?["id"]?.ToString() == id) is not JsonObject target) continue;
            var uses = target["uses"] as JsonArray ?? (JsonArray)(target["uses"] = new JsonArray());
            foreach (var use in list)
                if (use is JsonObject u && uses.All(h => h?["id"]?.ToString() != u["id"]?.ToString())) uses.Add(u.DeepClone());
        }
    }

    /// <summary>#316: <c>BillUses</c> de um catálogo (conta → usos) acrescenta os usos dele à medição e ao corte da conta de mesmo id, depois de todos os catálogos
    /// (a ordem em <c>CatalogExtends</c> não importa); sem a conta (o mundo sem carreiras e contas) nada acontece.</summary>
    private static void AddBillUses(JsonObject root, JsonObject billUses)
    {
        if (root["Careers"]?["bills"] is not JsonArray bills) return;
        foreach (var (id, uses) in billUses)
        {
            if (uses is not JsonArray list || bills.FirstOrDefault(b => b?["id"]?.ToString() == id) is not JsonObject bill) continue;
            foreach (var key in new[] { "meterUses", "blocks" })
            {
                var have = bill[key] as JsonArray ?? (JsonArray)(bill[key] = new JsonArray());
                foreach (var use in list)
                    if (use is not null && have.All(h => h?.ToString() != use.ToString())) have.Add(use.DeepClone());
            }
        }
    }

    /// <summary>Junta o catálogo-base ao cenário: o que o cenário tem vence (objeto de mesmo id, mobília e plano de mesma chave, cômodo de mesmo id,
    /// necessidade de mesmo id); o que só o catálogo tem entra no fim.</summary>
    /// <summary>#316: o pedaço de plano de outro catálogo (<c>"fragment": true</c>) acrescenta as metas de compra (<c>goals.items</c>) que o plano ainda não tem, pelo id; nunca vira o plano sozinho.</summary>
    private static void MergePlanFragment(JsonObject plan, JsonObject piece)
    {
        AddPlanItems(plan, piece, "goals");
        AddPlanItems(plan, piece, "pastimes"); // #305: rezar e a roda de domingo
    }

    private static void AddPlanItems(JsonObject plan, JsonObject piece, string part)
    {
        if (piece[part]?["items"] is not JsonArray extra || plan[part] is not JsonObject own || own["items"] is not JsonArray items) return;
        foreach (var item in extra)
            if (item is JsonObject o && items.All(i => i?["id"]?.ToString() != o["id"]?.ToString())) items.Add(o.DeepClone());
    }

    public static void Merge(JsonObject root, JsonObject catalog)
    {
        if (catalog["objectsFormat"] is { } format && root["objectsFormat"] is null) root["objectsFormat"] = format.DeepClone();
        MergeById(root, catalog, "Objects");
        MergeKeys(root, catalog, "Furnishings");
        MergeKeys(root, catalog, "FurnishingsLeftOut"); // #300
        MergeKeys(root, catalog, "FurnishingSwaps"); // #1505
        MergeById(root, catalog, "HomesBySize"); // #1505
        MergeKeys(root, catalog, "FamilyBeds"); // #516
        if (catalog["Rooms"] is JsonObject baseRooms)
        {
            if (root["Rooms"] is not JsonObject rooms) root["Rooms"] = baseRooms.DeepClone();
            else
            {
                MergeById(rooms, baseRooms, "kinds");
                MergeKeys(rooms, baseRooms, "plans");
                MergeKeys(rooms, baseRooms, "shapes");
            }
        }

        SocialLoader.Merge(root, catalog); // #259
        CareerLoader.Merge(root, catalog); // #263
        if (catalog["NeedStartJitter"] is { } jitter && root["NeedStartJitter"] is null) root["NeedStartJitter"] = jitter.DeepClone(); // #261
        if (catalog["NeedStartCurve"] is { } curve && root["NeedStartCurve"] is null) root["NeedStartCurve"] = curve.DeepClone(); // #279
        if (catalog["NeedCritical"] is { } critical && root["NeedCritical"] is null) root["NeedCritical"] = critical.DeepClone(); // #268
        if (catalog["AutoLight"] is { } autoLight && root["AutoLight"] is null) root["AutoLight"] = autoLight.DeepClone(); // #274
        if (catalog["DayPlan"] is JsonObject dayPlan && dayPlan["fragment"] is null && root["DayPlan"] is null) root["DayPlan"] = dayPlan.DeepClone(); // #278: o plano do dia, fora de NeedCritical
        if (catalog["DayPlan"] is JsonObject piece && piece["fragment"] is not null && root["DayPlan"] is JsonObject plan) MergePlanFragment(plan, piece); // #316: o catálogo que só acrescenta metas ao plano (a máquina de lavar)
        if (catalog["Symptoms"] is { } symptoms && root["Symptoms"] is null) root["Symptoms"] = symptoms.DeepClone(); // #320: sintomas e desmaio
        if (catalog["Clothes"] is { } clothes && clothes["fragment"] is null && root["Clothes"] is null) root["Clothes"] = clothes.DeepClone(); // #316: a roupa como estado
        if (catalog["Spoilage"] is { } spoilage && root["Spoilage"] is null) root["Spoilage"] = spoilage.DeepClone(); // #322: a comida que estraga
        if (catalog["Illness"] is { } illness && root["Illness"] is null) root["Illness"] = illness.DeepClone(); // #321: as doenças do sandbox
        if (catalog["Shopping"]?["fragment"] is not null) AddSupply(root, catalog["Shopping"]!.AsObject()); // #1534: quem abastece as lojas de outro catálogo
        else if (catalog["Shopping"] is { } shopping && root["Shopping"] is null) root["Shopping"] = shopping.DeepClone(); // #298: as compras de comida da casa
        else if (catalog["Shopping"]?["groceries"] is JsonObject baseGroceries && root["Shopping"] is JsonObject part && part["fragment"] is not null) // #694: o período muda uma regra da compra e herda as outras
        {
            var changed = part["groceries"] as JsonObject;
            root["Shopping"] = catalog["Shopping"]!.DeepClone();
            foreach (var (key, value) in part) if (key is not ("fragment" or "groceries")) root["Shopping"]![key] = value?.DeepClone();
            foreach (var (key, value) in changed ?? []) root["Shopping"]!["groceries"]![key] = value?.DeepClone();
        }
        if (catalog["Faith"] is { } faith && root["Faith"] is null) root["Faith"] = faith.DeepClone(); // #305: a fé
        if (catalog["Pregnancy"] is { } pregnancy && root["Pregnancy"] is null) root["Pregnancy"] = pregnancy.DeepClone(); // #323: a gravidez vivida no corpo
        if (catalog["Wear"] is { } wear && wear["fragment"] is null && root["Wear"] is null) root["Wear"] = wear.DeepClone(); // #424: os móveis que gastam pelo uso (#428: o pedaço de outro catálogo só completa, em Extend)
        if (catalog["Repair"] is { } repair && repair["fragment"] is null && root["Repair"] is null) root["Repair"] = repair.DeepClone(); // #427: quem conserta é uma pessoa
        if (catalog["Making"] is { } making && root["Making"] is null) root["Making"] = making.DeepClone(); // #304: a invenção no sandbox
        if (catalog["Phone"] is { } phone && root["Phone"] is null) root["Phone"] = phone.DeepClone(); // #1366: o celular
        if (catalog["Transit"] is { } transit && root["Transit"] is null) root["Transit"] = transit.DeepClone(); // #1367: o ônibus
        MoodLoader.Merge(root, catalog); // #262
        HomeLoader.Merge(root, catalog); // #264
        if (catalog["Needs"] is JsonArray baseNeeds)
        {
            if (root["Needs"] is not JsonArray own) root["Needs"] = baseNeeds.DeepClone();
            else
                foreach (var need in baseNeeds)
                    if (need is JsonObject n && own.All(o => o?["id"]?.ToString() != n["id"]?.ToString())) own.Add(n.DeepClone());
        }
    }

    private static void MergeById(JsonObject root, JsonObject catalog, string key)
    {
        if (catalog[key] is not JsonArray baseList) return;
        if (root[key] is not JsonArray list) { root[key] = baseList.DeepClone(); return; }
        var have = list.Select(o => o?["id"]?.ToString()).ToHashSet();
        foreach (var item in baseList)
            if (item is JsonObject o && have.Add(o["id"]?.ToString())) list.Add(o.DeepClone());
    }

    private static void MergeKeys(JsonObject root, JsonObject catalog, string key)
    {
        if (catalog[key] is not JsonObject baseTable) return;
        if (root[key] is not JsonObject table) { root[key] = baseTable.DeepClone(); return; }
        foreach (var (k, v) in baseTable)
            if (!table.ContainsKey(k)) table[k] = v?.DeepClone();
    }

    /// <summary>Os traços de personalidade que a variação por pessoa aceita (os mesmos nomes do catálogo social).</summary>
    public static readonly string[] Traits = ["extroversion", "agreeableness", "conscientiousness", "emotionalstability", "openness", "ambition", "loyalty", "altruism", "impulsivity", "riskaversion"];

    /// <summary>O bloco <c>Needs</c>: <c>[{id, name, start, decayPerHour, urgentBelow, color?, effects?:[{below, target, perHour}]}]</c>. Ausente = nulo.</summary>
    public static Result<NeedCatalog?> ParseNeeds(JsonNode? node, JsonNode? jitterNode = null, JsonNode? criticalNode = null, JsonNode? lightNode = null, JsonNode? planNode = null, JsonNode? curveNode = null, JsonNode? symptomsNode = null, JsonNode? clothesNode = null)
    {
        if (node is null) return Result<NeedCatalog?>.Ok(null);
        if (node is not JsonArray array) return Result<NeedCatalog?>.Fail("Needs: precisa ser uma lista");
        var needs = new List<NeedDef>();
        for (int i = 0; i < array.Count; i++)
        {
            if (BuiltinNeeds.IsTaken(array[i])) continue; // #258: fome, sede, sono e social já foram às regras do corpo
            var at = $"Needs[{i}]";
            if (array[i] is not JsonObject o || !Text(o["id"], out var id) || id.Length == 0) return Result<NeedCatalog?>.Fail($"{at}.id: texto obrigatório");
            if (NeedIds.IsBuiltin(id) || needs.Any(n => n.Id == id)) return Result<NeedCatalog?>.Fail($"{at}.id: '{id}' já existe (hunger, thirst, sleep e social só o próprio cenário declara, não o catálogo)");
            if (!Text(o["name"], out var name) || name.Length == 0 || name.Length > 24) return Result<NeedCatalog?>.Fail($"{at}.name: texto de 1 a 24 caracteres");
            if (!Number(o["start"], out var start) || start is < 0 or > 100) return Result<NeedCatalog?>.Fail($"{at}.start: número de 0 a 100");
            if (!Number(o["decayPerHour"], out var decay) || decay < 0) return Result<NeedCatalog?>.Fail($"{at}.decayPerHour: número maior ou igual a 0");
            if (!Number(o["urgentBelow"], out var urgent) || urgent is < 0 or > 100) return Result<NeedCatalog?>.Fail($"{at}.urgentBelow: número de 0 a 100");
            string? color = null;
            if (o["color"] is not null && (!Text(o["color"], out var c) || !System.Text.RegularExpressions.Regex.IsMatch(c, "^[0-9a-fA-F]{6}$")))
                return Result<NeedCatalog?>.Fail($"{at}.color: 6 dígitos hexadecimais");
            else if (o["color"] is not null) color = o["color"]!.ToString().ToLowerInvariant();
            var effects = new List<NeedEffect>();
            if (o["effects"] is not null)
            {
                if (o["effects"] is not JsonArray list) return Result<NeedCatalog?>.Fail($"{at}.effects: precisa ser uma lista");
                for (int e = 0; e < list.Count; e++)
                {
                    var path = $"{at}.effects[{e}]";
                    if (list[e] is not JsonObject eo || !Number(eo["below"], out var below) || below is < 0 or > 100) return Result<NeedCatalog?>.Fail($"{path}.below: número de 0 a 100");
                    if (!Text(eo["target"], out var target) || !NeedEffectTargets.Known.Contains(target)) return Result<NeedCatalog?>.Fail($"{path}.target: use {string.Join("|", NeedEffectTargets.Known)}");
                    double per = -1;
                    if (target == NeedEffectTargets.Sickness) { if (eo["perHour"] is not null) return Result<NeedCatalog?>.Fail($"{path}.perHour: não vale para {target} (o risco é de Illness.profiles[].neglect)"); }
                    else if (!Number(eo["perHour"], out per)) return Result<NeedCatalog?>.Fail($"{path}.perHour: número");
                    effects.Add(new NeedEffect(below, target, per));
                }
            }

            string? alert = null;
            if (o["alert"] is not null && (!Text(o["alert"], out alert) || alert.Length > 60)) return Result<NeedCatalog?>.Fail($"{at}.alert: texto de até 60 caracteres");
            string? icon = null;
            if (o["icon"] is not null && (!Text(o["icon"], out icon) || icon.Length > 24)) return Result<NeedCatalog?>.Fail($"{at}.icon: nome de até 24 caracteres");
            NeedVariation? variation = null;
            if (o["variation"] is JsonObject vo)
            {
                if (!Number(vo["jitter"] ?? 0, out var jitter) || jitter is < 0 or > 50) return Result<NeedCatalog?>.Fail($"{at}.variation.jitter: número de 0 a 50");
                Dictionary<string, double>? traits = null;
                if (vo["traits"] is JsonObject to)
                {
                    traits = [];
                    foreach (var (name2, value) in to)
                    {
                        if (!Number(value, out var weight) || weight is < -2 or > 2) return Result<NeedCatalog?>.Fail($"{at}.variation.traits.{name2}: número de -2 a 2");
                        if (!Traits.Contains(name2)) return Result<NeedCatalog?>.Fail($"{at}.variation.traits.{name2}: traço desconhecido ({string.Join("|", Traits)})");
                        traits[name2] = weight;
                    }
                }

                variation = new NeedVariation(jitter, traits);
            }

            double? seek = null;
            if (o["seekBelow"] is not null)
            {
                if (!Number(o["seekBelow"], out var sb) || sb < urgent || sb > 100) return Result<NeedCatalog?>.Fail($"{at}.seekBelow: número de urgentBelow a 100");
                seek = sb;
            }

            NeedWater? water = null; // #301: a bexiga enche com a água que entra
            if (o["water"] is not null)
            {
                if (o["water"] is not JsonObject wo) return Result<NeedCatalog?>.Fail($"{at}.water: precisa ser um objeto {{from, dryShare, sleepFactor}}");
                if (!Text(wo["from"], out var from) || !NeedIds.IsBuiltin(from)) return Result<NeedCatalog?>.Fail($"{at}.water.from: {string.Join("|", NeedIds.Builtin)}");
                if (!Number(wo["dryShare"], out var dry) || dry is < 0 or > 1) return Result<NeedCatalog?>.Fail($"{at}.water.dryShare: número de 0 a 1");
                if (!Number(wo["sleepFactor"] ?? 1, out var sleepFactor) || sleepFactor is < 0 or > 1) return Result<NeedCatalog?>.Fail($"{at}.water.sleepFactor: número de 0 a 1");
                water = new NeedWater(from, dry, sleepFactor);
            }

            needs.Add(new NeedDef(id, name, start, decay, urgent, color, effects.Count > 0 ? effects : null, alert, icon, variation, seek, water));
        }

        Dictionary<string, double>? startJitter = null;
        if (jitterNode is JsonObject jo)
        {
            startJitter = [];
            foreach (var (key, value) in jo)
            {
                if (!NeedIds.IsBuiltin(key) || !Number(value, out var points) || points is < 0 or > 50)
                    return Result<NeedCatalog?>.Fail($"NeedStartJitter.{key}: hunger|thirst|sleep|social com 0 a 50 pontos");
                startJitter[key] = points;
            }
        }

        Dictionary<string, IReadOnlyList<StartPoint>>? startCurve = null; // #279: o nível de partida pela hora do dia
        if (curveNode is JsonObject curveObject)
        {
            startCurve = [];
            foreach (var (key, value) in curveObject.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                if (!NeedIds.IsBuiltin(key) && !needs.Any(n => n.Id == key) || value is not JsonArray points || points.Count == 0)
                    return Result<NeedCatalog?>.Fail($"NeedStartCurve.{key}: necessidade conhecida com lista de [hora, nível]");
                var curve = new List<StartPoint>();
                for (int i = 0; i < points.Count; i++)
                {
                    if (points[i] is not JsonArray pair || pair.Count != 2 || !Number(pair[0], out var hour) || !Number(pair[1], out var level) || hour is < 0 or >= 24 || level is < 0 or > 100 || curve.Count > 0 && hour <= curve[^1].Hour)
                        return Result<NeedCatalog?>.Fail($"NeedStartCurve.{key}[{i}]: [hora 0-24 crescente, nível 0-100]");
                    curve.Add(new StartPoint(hour, level));
                }

                startCurve[key] = curve;
            }
        }

        NeedCritical? critical = null; // #268: o limiar crítico de cada necessidade
        if (criticalNode is JsonObject co)
        {
            var below = new Dictionary<string, double>();
            if (co["below"] is not JsonObject bo) return Result<NeedCatalog?>.Fail("NeedCritical.below: objeto {necessidade: limiar}");
            foreach (var (key, value) in bo)
            {
                if (!(NeedIds.IsBuiltin(key) || needs.Any(n => n.Id == key)) || !Number(value, out var line) || line is < 0 or > 100)
                    return Result<NeedCatalog?>.Fail($"NeedCritical.below.{key}: necessidade conhecida com limiar de 0 a 100");
                below[key] = line;
            }

            double repeat = 3;
            if (co["repeatHours"] is not null && (!Number(co["repeatHours"], out repeat) || repeat is < 1 or > 48)) return Result<NeedCatalog?>.Fail("NeedCritical.repeatHours: horas de 1 a 48");
            bool freeWill = co["freeWillDefault"] is not JsonValue fw || !fw.TryGetValue(out bool on) || on;
            Dictionary<string, string>? texts = null;
            if (co["texts"] is JsonObject to2)
            {
                texts = [];
                foreach (var (key, value) in to2)
                {
                    if (!below.ContainsKey(key) || !Text(value, out var line) || line.Length is 0 or > 60) return Result<NeedCatalog?>.Fail($"NeedCritical.texts.{key}: texto de até 60 caracteres de uma necessidade de below");
                    texts[key] = line;
                }
            }

            double queueMax = 3;
            if (co["queueMax"] is not null && (!Number(co["queueMax"], out queueMax) || queueMax is < 1 or > LivingWorld.Domain.Population.Npc.MaxUseQueue + 1)) return Result<NeedCatalog?>.Fail($"NeedCritical.queueMax: de 1 a {LivingWorld.Domain.Population.Npc.MaxUseQueue + 1}");
            bool quiet = co["quietWithFreeWill"] is not JsonValue qv || !qv.TryGetValue(out bool q) || q;
            NeedBedtime? bedtime = null;
            if (co["bedtime"] is JsonObject bt)
            {
                if (bt["fromHour"] is not null || bt["toHour"] is not null || bt["sleepBelow"] is not null)
                    return Result<NeedCatalog?>.Fail("NeedCritical.bedtime: fromHour/toHour/sleepBelow saíram (#281): a hora de deitar vem do estado da pessoa (DayPlan.rhythm.bed); só `before` fica");
                Dictionary<string, double>? before = null;
                if (bt["before"] is JsonObject bf)
                {
                    before = [];
                    foreach (var (key, value) in bf.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                    {
                        if (key == "sleep" || !(NeedIds.IsBuiltin(key) || needs.Any(n => n.Id == key)) || !Number(value, out var level) || level is < 0 or > 100)
                            return Result<NeedCatalog?>.Fail($"NeedCritical.bedtime.before.{key}: necessidade conhecida (menos o sono) com nível de 0 a 100");
                        before[key] = level;
                    }
                }

                double routineMin = 0; // #396: quanto a rotina de antes de deitar dura depois da hora da pessoa
                if (bt["routineMin"] is not null && (!Number(bt["routineMin"], out routineMin) || routineMin is < 0 or > 600)) return Result<NeedCatalog?>.Fail("NeedCritical.bedtime.routineMin: de 0 a 600 minutos");
                bool topUp = false;
                if (bt["topUp"] is not null && (bt["topUp"] is not JsonValue tv || !tv.TryGetValue(out topUp))) return Result<NeedCatalog?>.Fail("NeedCritical.bedtime.topUp: verdadeiro ou falso");
                bool chain = false; // #412
                if (bt["chain"] is not null && (bt["chain"] is not JsonValue cv || !cv.TryGetValue(out chain))) return Result<NeedCatalog?>.Fail("NeedCritical.bedtime.chain: verdadeiro ou falso");
                bedtime = new NeedBedtime(before, (int)routineMin, topUp, chain);
            }

            Dictionary<string, double>? seek = null;
            if (co["seek"] is JsonObject so)
            {
                seek = [];
                foreach (var (key, value) in so)
                {
                    if (!below.TryGetValue(key, out var crit) || key == "sleep" || !Number(value, out var line) || line < crit || line > 100)
                        return Result<NeedCatalog?>.Fail($"NeedCritical.seek.{key}: necessidade de below (menos o sono) com nível entre o crítico e 100");
                    seek[key] = line;
                }
            }

            Dictionary<string, double>? leisure = null; // playtest 11: diversão e companhia que o corpo conduzido procura antes do fundo do poço
            if (co["leisure"] is JsonObject leo)
            {
                leisure = [];
                foreach (var (key, value) in leo)
                {
                    if (!below.TryGetValue(key, out var crit) || key == "sleep" || !Number(value, out var line) || line < crit || line > 100)
                        return Result<NeedCatalog?>.Fail($"NeedCritical.leisure.{key}: necessidade de below (menos o sono) com nível entre o crítico e 100");
                    leisure[key] = line;
                }
            }

            bool wake = co["wakeForCritical"] is JsonValue wv && wv.TryGetValue(out bool wk) && wk;
            List<string>? sleepFirst = null; // #396: exausto, as críticas que ainda vêm antes da cama
            if (co["sleepFirst"] is JsonArray sfa)
            {
                sleepFirst = [];
                foreach (var item in sfa)
                {
                    if (item is not JsonValue iv || !iv.TryGetValue(out string? key) || key == "sleep" || !below.ContainsKey(key) || sleepFirst.Contains(key))
                        return Result<NeedCatalog?>.Fail("NeedCritical.sleepFirst: lista de necessidades de below (menos o sono), sem repetir");
                    sleepFirst.Add(key);
                }
            }
            else if (co["sleepFirst"] is not null) return Result<NeedCatalog?>.Fail("NeedCritical.sleepFirst: lista de necessidades de below (menos o sono)");
            List<string>? vitalFirst = null; // #443: a fome e a sede abaixo da procura vêm antes do cuidado que pode esperar
            if (co["vitalFirst"] is JsonArray vfa)
            {
                vitalFirst = [];
                foreach (var item in vfa)
                {
                    if (item is not JsonValue iv || !iv.TryGetValue(out string? key) || seek is null || !seek.ContainsKey(key) || vitalFirst.Contains(key))
                        return Result<NeedCatalog?>.Fail("NeedCritical.vitalFirst: lista de necessidades de seek, sem repetir");
                    vitalFirst.Add(key);
                }
            }
            else if (co["vitalFirst"] is not null) return Result<NeedCatalog?>.Fail("NeedCritical.vitalFirst: lista de necessidades de seek");
            NeedInterrupt? interrupt = null;
            if (co["interrupt"] is JsonObject io)
            {
                var ibelow = new Dictionary<string, double>();
                if (io["below"] is not JsonObject ib) return Result<NeedCatalog?>.Fail("NeedCritical.interrupt.below: objeto {necessidade: nível}");
                foreach (var (key, value) in ib)
                {
                    if (!(NeedIds.IsBuiltin(key) || needs.Any(n => n.Id == key)) || !Number(value, out var line) || line is < 0 or > 100)
                        return Result<NeedCatalog?>.Fail($"NeedCritical.interrupt.below.{key}: necessidade conhecida com nível de 0 a 100");
                    ibelow[key] = line;
                }

                List<string>? actions = null, tasks = null;
                if (io["actions"] is JsonArray ia)
                {
                    actions = [];
                    foreach (var a in ia)
                    {
                        if (a?.GetValue<string>() is not { } name || !Enum.TryParse<ActionType>(name, out _)) return Result<NeedCatalog?>.Fail($"NeedCritical.interrupt.actions: nome de ação do motor (Eat, Travel, Socialize...), não '{a}'");
                        actions.Add(name);
                    }
                }

                if (io["tasks"] is JsonArray it)
                {
                    tasks = [];
                    foreach (var t in it)
                    {
                        if (t?.GetValue<string>() is not ("use" or "social" or "go") and var bad) return Result<NeedCatalog?>.Fail($"NeedCritical.interrupt.tasks: use, social ou go, não '{bad}'");
                        tasks.Add(t!.GetValue<string>());
                    }
                }

                Dictionary<string, IReadOnlyList<string>>? serves = null;
                if (io["serves"] is JsonObject sv)
                {
                    serves = [];
                    foreach (var (key, list) in sv)
                    {
                        if (list is not JsonArray arr) return Result<NeedCatalog?>.Fail($"NeedCritical.interrupt.serves.{key}: lista de necessidades");
                        serves[key] = arr.Select(x => x?.GetValue<string>() ?? "").ToList();
                    }
                }

                Dictionary<string, string>? labels = null;
                if (io["labels"] is JsonObject lb) labels = lb.ToDictionary(kv => kv.Key, kv => kv.Value?.GetValue<string>() ?? kv.Key);
                Dictionary<string, string>? away = null; // #368: fora de casa, o uso do lugar onde a pessoa está
                if (io["away"] is JsonObject aw)
                {
                    away = [];
                    foreach (var (key, value) in aw)
                    {
                        if (!ibelow.ContainsKey(key) || value is not JsonValue av || !av.TryGetValue(out string? useId) || string.IsNullOrWhiteSpace(useId))
                            return Result<NeedCatalog?>.Fail($"NeedCritical.interrupt.away.{key}: necessidade de interrupt.below com o id de um uso do catálogo");
                        away[key] = useId;
                    }
                }

                bool midHour = false; // #1150
                if (io["midHour"] is not null && (io["midHour"] is not JsonValue mv || !mv.TryGetValue(out midHour))) return Result<NeedCatalog?>.Fail("NeedCritical.interrupt.midHour: verdadeiro ou falso");
                interrupt = new NeedInterrupt(ibelow, actions, tasks, serves,
                    io["resume"] is not JsonValue rv || !rv.TryGetValue(out bool rs) || rs, io["backToSleep"] is not JsonValue bv || !bv.TryGetValue(out bool bs) || bs, labels, away, midHour);
            }

            Dictionary<string, NeedGoalWords>? goalTexts = null; // #274: o texto da meta, brando ou crítico
            if (co["goalTexts"] is JsonObject gt)
            {
                goalTexts = [];
                foreach (var (key, value) in gt)
                {
                    if (!below.ContainsKey(key) || value is not JsonObject words || !Text(words["mild"], out var mild) || !Text(words["critical"], out var crit) || mild.Length is 0 or > 60 || crit.Length is 0 or > 60)
                        return Result<NeedCatalog?>.Fail($"NeedCritical.goalTexts.{key}: {{mild, critical}} com textos de até 60 caracteres, de uma necessidade de below");
                    string? mildFemale = null, critFemale = null; // #534: a forma da mulher, opcional
                    if ((words["mildFemale"] is not null && (!Text(words["mildFemale"], out var mf) || (mildFemale = mf).Length is 0 or > 60))
                        || (words["criticalFemale"] is not null && (!Text(words["criticalFemale"], out var cf) || (critFemale = cf).Length is 0 or > 60)))
                        return Result<NeedCatalog?>.Fail($"NeedCritical.goalTexts.{key}: mildFemale/criticalFemale com textos de 1 a 60 caracteres");
                    goalTexts[key] = new NeedGoalWords(mild, crit, mildFemale, critFemale);
                }
            }

            double retryMin = 0; // #278: de quanto em quanto tempo quem cruzou uma linha e não achou como se atender tenta de novo
            WashWorkRule? washWork = null; // #1223: o serviço na banca em troca da água do banho
            if (co["washWork"] is { } wwn)
            {
                if (wwn is not JsonObject ww || !Number(ww["minutes"], out double wwMin) || wwMin is < 5 or > 480 || wwMin != Math.Floor(wwMin))
                    return Result<NeedCatalog?>.Fail("NeedCritical.washWork.minutes: minutos inteiros de 5 a 480");
                if (!Number(ww["minAgeYears"], out double wwAge) || wwAge is < 0 or > 100 || wwAge != Math.Floor(wwAge))
                    return Result<NeedCatalog?>.Fail("NeedCritical.washWork.minAgeYears: anos inteiros de 0 a 100");
                if (!Number(ww["sleepAbove"], out double wwSleep) || wwSleep is < 0 or > 100)
                    return Result<NeedCatalog?>.Fail("NeedCritical.washWork.sleepAbove: nível de 0 a 100");
                if (ww["label"] is not JsonValue wwl || !wwl.TryGetValue(out string? wwLabel) || string.IsNullOrWhiteSpace(wwLabel))
                    return Result<NeedCatalog?>.Fail("NeedCritical.washWork.label: texto obrigatório");
                washWork = new WashWorkRule((int)wwMin, (int)wwAge, wwSleep, wwLabel);
            }

            if (co["retryMin"] is not null && (!Number(co["retryMin"], out retryMin) || retryMin is < 0 or > 60)) return Result<NeedCatalog?>.Fail("NeedCritical.retryMin: minutos de 0 a 60");
            Dictionary<string, string>? said = null; // #278: as frases do diário do cuidado
            if (co["said"] is JsonObject sd)
            {
                said = [];
                foreach (var (key, value) in sd)
                    if (key is not ("care" or "careBeforeBed") || !Text(value, out var phrase) || phrase.Length is 0 or > 200) return Result<NeedCatalog?>.Fail($"NeedCritical.said.{key}: chave care ou careBeforeBed com frase de até 200 caracteres");
                    else said[key] = phrase;
            }

            critical = new NeedCritical(below, (int)repeat, freeWill, texts, (int)queueMax, quiet, bedtime, seek, wake, interrupt, goalTexts, co["payBills"] is JsonValue pbv && pbv.TryGetValue(out bool pay) && pay, leisure, (int)retryMin, said,
                sleepFirst, // #396
                co["eatByUse"] is JsonValue ebu && ebu.TryGetValue(out bool byUse) && byUse, // #410
                vitalFirst, // #443
                washWork);
        }

        AutoLightRules? autoLight = null; // #274: a luz que acende sozinha
        if (lightNode is JsonObject lo)
        {
            if (!Number(lo["darkMarginMin"] ?? 30, out var margin) || margin is < 0 or > 180) return Result<NeedCatalog?>.Fail("AutoLight.darkMarginMin: minutos de 0 a 180");
            if (!Number(lo["checkEveryMin"] ?? 5, out var every) || every is < 1 or > 60) return Result<NeedCatalog?>.Fail("AutoLight.checkEveryMin: minutos de 1 a 60");
            if (!Number(lo["holdMin"] ?? 120, out var hold) || hold is < 0 or > 1440) return Result<NeedCatalog?>.Fail("AutoLight.holdMin: minutos de 0 a 1440");
            bool goOn = false;
            if (lo["goOnAfterSwitch"] is { } goNode && (goNode is not JsonValue gv || !gv.TryGetValue(out goOn))) return Result<NeedCatalog?>.Fail("AutoLight.goOnAfterSwitch: verdadeiro ou falso"); // AD-322
            DarkRoomRules? darkRoom = null; // #428: o cômodo escuro pela luz queimada
            if (lo["dark"] is { } dn)
            {
                if (dn is not JsonObject dobj || dobj["uses"] is not JsonArray du || du.Count == 0 || !Number(dobj["weight"], out var dw) || dw is < 0 or > 1)
                    return Result<NeedCatalog?>.Fail("AutoLight.dark: {uses: [usos que pedem luz], weight: o peso deles no cômodo escuro, de 0 a 1}");
                var darkUses = new List<string>();
                foreach (var u in du)
                    if (u is JsonValue uv && uv.TryGetValue(out string? us) && !string.IsNullOrEmpty(us)) darkUses.Add(us);
                    else return Result<NeedCatalog?>.Fail("AutoLight.dark.uses: ids de uso");
                darkRoom = new DarkRoomRules(darkUses, dw);
            }

            autoLight = new AutoLightRules((int)margin, (int)every, (int)hold, goOn, darkRoom);
        }
        else if (lightNode is not null) return Result<NeedCatalog?>.Fail("AutoLight: precisa ser um objeto {darkMarginMin, checkEveryMin, holdMin, goOnAfterSwitch, dark?}");

        NeedPlan? dayPlan = null; // #277/#278: o plano do dia (hábitos, antecipação, metas de gasto), bloco próprio do catálogo
        if (planNode is not null)
        {
            var parsed = HomePlanLoader.Parse(planNode, id => NeedIds.IsBuiltin(id) || needs.Any(n => n.Id == id));
            if (!parsed.IsSuccess) return Result<NeedCatalog?>.Fail(parsed.Error!);
            dayPlan = parsed.Value;
        }

        var symptoms = SymptomLoader.Parse(symptomsNode, id => NeedIds.IsBuiltin(id) || needs.Any(n => n.Id == id)); // #320
        if (!symptoms.IsSuccess) return Result<NeedCatalog?>.Fail(symptoms.Error!);
        var clothes = ClothesLoader.Parse(clothesNode, id => NeedIds.IsBuiltin(id) || needs.Any(n => n.Id == id)); // #316
        if (!clothes.IsSuccess) return Result<NeedCatalog?>.Fail(clothes.Error!);
        return Result<NeedCatalog?>.Ok(needs.Count > 0 ? new NeedCatalog(needs, startJitter, critical, autoLight, dayPlan, startCurve, symptoms.Value, Clothes: clothes.Value) : null);
    }

    /// <summary>#258: os <c>toggle</c> que o motor entende (liga e desliga a luz do objeto).</summary>
    public static readonly IReadOnlyList<string> ToggleKinds = [ObjectToggles.LightOn, ObjectToggles.LightOff, ObjectToggles.JobSearch];

    /// <summary>O <c>uses</c> de um objeto: <c>[{id, name, durationMin, effects:[{need, perHour}], consumes?:[{resource, quantity}], pose?, poseFallback?,
    /// slot?:[x,z], facing?, action?, untilFull?, occupies?, hidden?}]</c>. <paramref name="needs"/> valida os ids das necessidades citadas.</summary>
    public static Result<IReadOnlyList<ObjectUseDef>?> ParseUses(JsonNode? node, string at, NeedCatalog? needs)
    {
        if (node is null) return Result<IReadOnlyList<ObjectUseDef>?>.Ok(null);
        if (node is not JsonArray array) return Result<IReadOnlyList<ObjectUseDef>?>.Fail($"{at}.uses: precisa ser uma lista");
        var uses = new List<ObjectUseDef>();
        for (int i = 0; i < array.Count; i++)
        {
            var path = $"{at}.uses[{i}]";
            if (array[i] is not JsonObject o || !Text(o["id"], out var id) || id.Length == 0) return Fail($"{path}.id: texto obrigatório");
            if (uses.Any(u => u.Id == id)) return Fail($"{path}.id: '{id}' duplicado");
            if (!Text(o["name"], out var name) || name.Length == 0 || name.Length > 40) return Fail($"{path}.name: texto de 1 a 40 caracteres");
            if (!Number(o["durationMin"], out var minutes) || minutes is < 1 or > 1440) return Fail($"{path}.durationMin: minutos de mundo, de 1 a 1440");
            var effects = new List<UseEffect>();
            if (o["effects"] is not null)
            {
                if (o["effects"] is not JsonArray list) return Fail($"{path}.effects: precisa ser uma lista");
                for (int e = 0; e < list.Count; e++)
                {
                    if (list[e] is not JsonObject eo || !Text(eo["need"], out var need) || !(NeedIds.IsBuiltin(need) || needs?.Find(need) is not null))
                        return Fail($"{path}.effects[{e}].need: necessidade desconhecida (as de sempre ou as de Needs)");
                    if (!Number(eo["perHour"], out var per)) return Fail($"{path}.effects[{e}].perHour: número");
                    effects.Add(new UseEffect(need, per));
                }
            }

            List<UseConsume>? consumes = null;
            if (o["consumes"] is not null)
            {
                if (o["consumes"] is not JsonArray list) return Fail($"{path}.consumes: precisa ser uma lista");
                consumes = [];
                for (int c = 0; c < list.Count; c++)
                {
                    if (list[c] is not JsonObject co || !Number(co["resource"], out var resource) || resource < 1 || !Number(co["quantity"], out var quantity) || quantity < 1)
                        return Fail($"{path}.consumes[{c}]: {{resource, quantity}} inteiros maiores que 0");
                    consumes.Add(new UseConsume((int)resource, (long)quantity));
                }
            }

            string? pose = null, fallback = null, untilFull = null;
            if (o["pose"] is not null && !Text(o["pose"], out pose)) return Fail($"{path}.pose: texto");
            if (o["poseFallback"] is not null && (!Text(o["poseFallback"], out fallback) || !ObjectPoses.Known.Contains(fallback))) return Fail($"{path}.poseFallback: use {string.Join("|", ObjectPoses.Known)}");
            if (pose is not null && !ObjectPoses.Known.Contains(pose) && fallback is null) return Fail($"{path}.pose: '{pose}' não é uma pose conhecida; declare poseFallback");
            if (o["untilFull"] is not null && (!Text(o["untilFull"], out untilFull) || !(NeedIds.IsBuiltin(untilFull) || needs?.Find(untilFull) is not null))) return Fail($"{path}.untilFull: necessidade desconhecida");
            List<double>? slot = null;
            if (o["slot"] is not null)
            {
                if (o["slot"] is not JsonArray s || s.Count != 2 || !Number(s[0], out var sx) || !Number(s[1], out var sz)) return Fail($"{path}.slot: [x, z] em metros");
                slot = [sx, sz];
            }

            double facing = 0;
            if (o["facing"] is not null && !Number(o["facing"], out facing)) return Fail($"{path}.facing: graus");
            int? action = null;
            if (o["action"] is not null)
            {
                if (!Number(o["action"], out var a) || !Enum.IsDefined((LivingWorld.Domain.Behavior.ActionType)(int)a)) return Fail($"{path}.action: id de ActionType inválido");
                action = (int)a;
            }

            bool occupies = true;
            if (o["occupies"] is not null && !(o["occupies"] is JsonValue ov && ov.TryGetValue(out occupies))) return Fail($"{path}.occupies: verdadeiro ou falso");
            List<UseConsume>? produces = null;
            if (o["produces"] is not null)
            {
                if (o["produces"] is not JsonArray plist) return Fail($"{path}.produces: precisa ser uma lista");
                produces = [];
                for (int c = 0; c < plist.Count; c++)
                {
                    if (plist[c] is not JsonObject po || !Number(po["resource"], out var presource) || presource < 1 || !Number(po["quantity"], out var pquantity) || pquantity < 1)
                        return Fail($"{path}.produces[{c}]: {{resource, quantity}} inteiros maiores que 0");
                    produces.Add(new UseConsume((int)presource, (long)pquantity));
                }
            }

            List<UsePractice>? practice = null; // #271: o uso exercita uma habilidade
            if (o["practice"] is not null)
            {
                if (o["practice"] is not JsonArray pr) return Fail($"{path}.practice: precisa ser uma lista");
                practice = [];
                for (int c = 0; c < pr.Count; c++)
                {
                    if (pr[c] is not JsonObject po || !Number(po["skill"], out var skill) || skill < 0 || !Number(po["perHour"], out var pph) || pph is <= 0 or > 100)
                        return Fail($"{path}.practice[{c}]: {{skill, perHour}} com a habilidade do cenário e pontos por hora de 0 a 100");
                    practice.Add(new UsePractice((int)skill, pph));
                }
            }

            string? toggle = null;
            if (o["toggle"] is not null && (!Text(o["toggle"], out toggle) || !ToggleKinds.Contains(toggle))) return Fail($"{path}.toggle: use {string.Join("|", ToggleKinds)}");
            bool clothes = needs?.Clothes is { } wear && (wear.DressUse == id || wear.Laundry.Loads.ContainsKey(id) || wear.OverUse == id); // #316: trocar de roupa e lavar agem no guarda-roupa (o bloco Clothes); #361: pôr ou tirar o agasalho
            if (effects.Count == 0 && action is null && consumes is null && produces is null && toggle is null && practice is null && !clothes) return Fail($"{path}: sem effects, consumes, produces, toggle nem action, o uso não faz nada");
            bool remedy = false; // #321: o uso toma uma dose do remédio (precisa gastar a dose)
            if (o["remedy"] is not null && (!(o["remedy"] is JsonValue rv && rv.TryGetValue(out remedy)) || remedy && consumes is null)) return Fail($"{path}.remedy: verdadeiro ou falso (e o uso precisa de consumes: a dose)");
            bool hidden = o["hidden"] is JsonValue hv && hv.TryGetValue(out bool h) && h;
            double sleeps = 0; // #314: quantos dormem na peça por este uso (a cama de casal, 2; o sofá onde se cochila, 1)
            if (o["sleeps"] is not null && (!Number(o["sleeps"], out sleeps) || sleeps != Math.Floor(sleeps) || sleeps is < 0 or > 8)) return Fail($"{path}.sleeps: inteiro de 0 a 8 (quantas pessoas dormem na peça por este uso)");
            string? rare = null; // #300: o motivo, no dado, de o uso poder passar semanas sem acontecer
            if (o["rare"] is not null && (!Text(o["rare"], out rare) || rare!.Length is 0 or > 200)) return Fail($"{path}.rare: texto de 1 a 200 caracteres (por que o uso é raro)");
            bool resumes = false; // #407: o prato servido não se perde na interrupção (precisa do que gastar e de tempo próprio: o preparo que produz perde-se, #258)
            if (o["resumes"] is not null && (!(o["resumes"] is JsonValue rsv && rsv.TryGetValue(out resumes)) || resumes && (consumes is null || produces is not null || action is not null)))
                return Fail($"{path}.resumes: verdadeiro ou falso (e o uso precisa de consumes, sem produces nem action: o que já está na mão)");
            var place = PlacePantry.Parse(o["place"], path, consumes is not null, produces is not null || action is not null || remedy); // #1371
            if (!place.IsSuccess) return Fail(place.Error!);
            uses.Add(new ObjectUseDef(id, name, (int)minutes, effects, consumes, pose, slot, facing, action, untilFull, occupies, fallback, hidden, produces, toggle, practice, (int)sleeps, remedy, rare, resumes, place.Value));
        }

        return Result<IReadOnlyList<ObjectUseDef>?>.Ok(uses.Count > 0 ? uses : null);
    }

    /// <summary>O <c>rooms</c> de um objeto: os tipos de cômodo onde a peça fica (o chuveiro no banheiro). Ausente = pelos usos de sempre (<c>usePoints</c>).</summary>
    public static Result<IReadOnlyList<string>?> ParseRooms(JsonNode? node, string at)
    {
        if (node is null) return Result<IReadOnlyList<string>?>.Ok(null);
        if (node is not JsonArray array) return Result<IReadOnlyList<string>?>.Fail($"{at}.rooms: precisa ser uma lista de tipos de cômodo");
        var list = new List<string>();
        foreach (var item in array)
        {
            if (!Text(item, out var kind) || kind.Length == 0) return Result<IReadOnlyList<string>?>.Fail($"{at}.rooms: tipo de cômodo inválido");
            list.Add(kind);
        }

        return Result<IReadOnlyList<string>?>.Ok(list.Count > 0 ? list : null);
    }

    /// <summary>#260: o <c>light</c> de um objeto: <c>{color, rangeM, energy, heightM}</c>; ausente = o objeto não ilumina.</summary>
    public static Result<ObjectLight?> ParseLight(JsonNode? node, string at)
    {
        if (node is null) return Result<ObjectLight?>.Ok(null);
        if (node is not JsonObject o) return Result<ObjectLight?>.Fail($"{at}.light: precisa ser um objeto");
        if (!Text(o["color"], out var color) || color.Length != 6 || !color.All(Uri.IsHexDigit)) return Result<ObjectLight?>.Fail($"{at}.light.color: seis dígitos hexadecimais");
        if (!Number(o["rangeM"], out var range) || range is <= 0 or > 20) return Result<ObjectLight?>.Fail($"{at}.light.rangeM: metros de 0 a 20");
        if (!Number(o["energy"], out var energy) || energy is <= 0 or > 10) return Result<ObjectLight?>.Fail($"{at}.light.energy: de 0 a 10");
        if (!Number(o["heightM"], out var height) || height is < 0 or > 4) return Result<ObjectLight?>.Fail($"{at}.light.heightM: metros de 0 a 4");
        return Result<ObjectLight?>.Ok(new ObjectLight(color, range, energy, height));
    }

    private static Result<IReadOnlyList<ObjectUseDef>?> Fail(string error) => Result<IReadOnlyList<ObjectUseDef>?>.Fail(error);

    private static bool Text(JsonNode? node, out string value)
    {
        value = "";
        if (node is JsonValue v && v.TryGetValue(out string? s) && s is not null) { value = s; return true; }
        return false;
    }

    private static bool Number(JsonNode? node, out double value)
    {
        value = 0;
        if (node is not JsonValue v) return false;
        if (v.TryGetValue(out double d)) value = d;
        else if (v.TryGetValue(out int n)) value = n;
        else if (v.TryGetValue(out string? s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)) value = parsed;
        else return false;
        return double.IsFinite(value);
    }
}
