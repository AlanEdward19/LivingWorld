using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Objects;

/// <summary>Lê os blocos opcionais <c>objectsFormat</c> + <c>Objects</c> (+ <c>Furnishings</c>) do cenário (ADR-0034). Ausentes = <c>null</c>
/// (comportamento e hash de antes). Forma incoerente é recusada com o caminho do campo.</summary>
public static class ObjectCatalogScenarioLoader
{
    private static readonly string[] Shapes = ["box", "cylinder", "sphere", "capsule"];
    private static readonly string[] Symmetries = ["none", "x", "z", "xz"];
    private static readonly int[] ShapeDims = [3, 2, 1, 2];
    private static readonly Regex HexColor = new("^[0-9a-fA-F]{6}$", RegexOptions.Compiled);

    public static Result<ObjectCatalog?> Load(JsonObject root)
    {
        var extended = HomeLifeLoader.Extend(root, out var builtin); // #255: catálogos padrão embutidos que o cenário estende (o do cenário vence por id); #258: as quatro de sempre do bloco Needs
        if (!extended.IsSuccess) return Fail(extended.Error!);
        if (root["Objects"] is null)
            return root["objectsFormat"] is null && root["Furnishings"] is null
                ? Result<ObjectCatalog?>.Ok(null)
                : Fail("Objects: objectsFormat/Furnishings sem o bloco Objects");
        if (root["objectsFormat"] is not JsonValue fv || !fv.TryGetValue(out int format))
            return Fail("objectsFormat: obrigatório (inteiro) quando há Objects");
        if (format != ObjectCatalog.CurrentFormat)
            return Fail($"objectsFormat: versão {format} desconhecida (suportada: {ObjectCatalog.CurrentFormat})");
        if (root["Objects"] is not JsonArray array) return Fail("Objects: precisa ser uma lista");

        var needs = HomeLifeLoader.ParseNeeds(root["Needs"], root["NeedStartJitter"], root["NeedCritical"], root["AutoLight"], root["DayPlan"], root["NeedStartCurve"], root["Symptoms"], root["Clothes"]);
        if (!needs.IsSuccess) return Fail(builtin.Explain(needs.Error!));
        var objects = new List<ObjectDescriptor>();
        for (int i = 0; i < array.Count; i++)
        {
            var parsed = ParseObject(array[i], $"Objects[{i}]");
            if (!parsed.IsSuccess) return Fail(parsed.Error!);
            var uses = HomeLifeLoader.ParseUses((array[i] as JsonObject)?["uses"], $"Objects[{i}]", needs.Value);
            if (!uses.IsSuccess) return Fail(uses.Error!);
            if (uses.Value is not null) parsed = Result<ObjectDescriptor>.Ok(parsed.Value! with { Uses = uses.Value });
            var inRooms = HomeLifeLoader.ParseRooms((array[i] as JsonObject)?["rooms"], $"Objects[{i}]");
            if (!inRooms.IsSuccess) return Fail(inRooms.Error!);
            if (inRooms.Value is not null) parsed = Result<ObjectDescriptor>.Ok(parsed.Value! with { Rooms = inRooms.Value });
            var light = HomeLifeLoader.ParseLight((array[i] as JsonObject)?["light"], $"Objects[{i}]");
            if (!light.IsSuccess) return Fail(light.Error!);
            if (light.Value is not null) parsed = Result<ObjectDescriptor>.Ok(parsed.Value! with { Light = light.Value });
            var placed = ParsePlacement(array[i] as JsonObject, parsed.Value!, $"Objects[{i}]");
            if (!placed.IsSuccess) return Fail(placed.Error!);
            parsed = Result<ObjectDescriptor>.Ok(placed.Value!);
            if (objects.Any(o => o.Id == parsed.Value!.Id)) return Fail($"Objects[{i}].id: '{parsed.Value!.Id}' duplicado");
            if (parsed.Value!.ResourceId is int resourceId && objects.Any(o => o.ResourceId == resourceId))
                return Fail($"Objects[{i}].resourceId: o recurso {resourceId} já tem descritor");
            objects.Add(parsed.Value!);
        }

        var furnishings = new Dictionary<string, IReadOnlyList<string>>();
        if (root["Furnishings"] is not null)
        {
            if (root["Furnishings"] is not JsonObject table) return Fail("Furnishings: precisa ser um objeto");
            foreach (var (key, value) in table)
            {
                if (!IsTypeKey(RoomCatalog.TypeOf(key)))
                    return Fail($"Furnishings.{key}: a chave é 'default' ou o id do tipo de prédio (com '@up' para os andares de cima)");
                if (value is not JsonArray ids) return Fail($"Furnishings.{key}: precisa ser uma lista de ids");
                var list = new List<string>();
                foreach (var node in ids)
                {
                    if (node is not JsonValue v || !v.TryGetValue(out string? id) || objects.All(o => o.Id != id))
                        return Fail($"Furnishings.{key}: objeto '{node}' não existe em Objects");
                    list.Add(id);
                }
                furnishings[key] = list;
            }
        }
        Dictionary<string, IReadOnlyList<string>>? swaps = null; // #1505: os móveis que podem vir no lugar de outro
        if (root["FurnishingSwaps"] is not null)
        {
            if (root["FurnishingSwaps"] is not JsonObject table) return Fail("FurnishingSwaps: precisa ser um objeto {móvel: [outros]}");
            swaps = [];
            foreach (var (key, value) in table)
            {
                if (objects.All(o => o.Id != key)) return Fail($"FurnishingSwaps.{key}: não existe em Objects");
                if (value is not JsonArray { Count: > 0 and <= 12 } ids) return Fail($"FurnishingSwaps.{key}: lista de 1 a 12 ids");
                var list = new List<string>();
                foreach (var node in ids)
                {
                    if (node is not JsonValue v || !v.TryGetValue(out string? id) || objects.FirstOrDefault(o => o.Id == id) is not { } other) return Fail($"FurnishingSwaps.{key}: objeto '{node}' não existe em Objects");
                    var (fits, wants) = (ObjectFootprint.SizeOf(objects.First(o => o.Id == key)), ObjectFootprint.SizeOf(other));
                    if (wants.Item1 > fits.Item1 || wants.Item2 > fits.Item2) return Fail($"FurnishingSwaps.{key}: '{id}' é maior que o móvel que ele troca");
                    if (objects.First(o => o.Id == key).Uses?.FirstOrDefault(u => other.Uses?.Any(has => has.Id == u.Id) != true) is { } lost) return Fail($"FurnishingSwaps.{key}: '{id}' não tem o uso '{lost.Id}' do móvel que ele troca"); // a casa não perde o que se faz nela
                    list.Add(id);
                }
                swaps[key] = list;
            }
            if (swaps.Count == 0) swaps = null;
        }
        Dictionary<string, IReadOnlyDictionary<string, string>>? leftOut = null; // #300: o que a mobília de partida deixa de fora, e por quê
        if (root["FurnishingsLeftOut"] is not null)
        {
            if (root["FurnishingsLeftOut"] is not JsonObject lt) return Fail("FurnishingsLeftOut: precisa ser um objeto");
            leftOut = [];
            foreach (var (key, value) in lt)
            {
                if (!furnishings.TryGetValue(key, out var have)) return Fail($"FurnishingsLeftOut.{key}: a chave precisa existir em Furnishings");
                if (value is not JsonObject reasons) return Fail($"FurnishingsLeftOut.{key}: {{objeto: motivo}}");
                var map = new Dictionary<string, string>();
                foreach (var (id, why) in reasons)
                {
                    if (why is not JsonValue wv || !wv.TryGetValue(out string? text) || text.Length is 0 or > 200) return Fail($"FurnishingsLeftOut.{key}.{id}: o motivo, texto de 1 a 200 caracteres");
                    if (objects.All(o => o.Id != id) || have.Contains(id)) continue; // o catálogo sem o objeto (cenário de teste enxuto) ou a mobília que o traz: o motivo não se aplica
                    map[id] = text;
                }

                leftOut[key] = map;
            }
        }

        var familyBeds = ParseFamilyBeds(root["FamilyBeds"], objects); // #516
        if (!familyBeds.IsSuccess) return Fail(familyBeds.Error!);
        var rooms = ParseRooms(root["Rooms"]);
        if (!rooms.IsSuccess) return Fail(rooms.Error!);
        List<HomeGrowth>? growth = null; // #1505: o andar grande tem mais cômodos e mais móveis
        if (root["HomesBySize"] is not null)
        {
            if (root["HomesBySize"] is not JsonArray { Count: <= 40 } rules) return Fail("HomesBySize: lista de até 40 regras {id, has, fromCells, every, rooms, furniture}");
            growth = [];
            for (int i = 0; i < rules.Count; i++)
            {
                string at = $"HomesBySize[{i}]";
                if (rules[i] is not JsonObject rule) return Fail($"{at}: {{id, has, fromCells, every, rooms, furniture}}");
                if (rule.FirstOrDefault(f => f.Key is not ("id" or "has" or "fromCells" or "every" or "rooms" or "furniture")) is { Key: { } odd }) return Fail($"{at}.{odd}: campo desconhecido");
                if (Names(rule["has"]) is not { Count: > 0 } has) return Fail($"{at}.has: lista de cômodos");
                if (rule["fromCells"] is not JsonValue v || !v.TryGetValue(out int from) || from is < 1 or > 10_000) return Fail($"{at}.fromCells: de 1 a 10000 células");
                int every = 0;
                if (rule["every"] is { } gap && (gap is not JsonValue ev || !ev.TryGetValue(out every) || every is < 1 or > 10_000)) return Fail($"{at}.every: de 1 a 10000 células");
                if (Names(rule["rooms"]) is not { Count: <= 6 } more) return Fail($"{at}.rooms: lista de até 6 cômodos");
                if (Names(rule["furniture"]) is not { Count: <= 40 } pieces) return Fail($"{at}.furniture: lista de até 40 objetos");
                if (rooms.Value is not { } known || has.Any(r => known.Kinds.All(k => k.Id != r))) continue; // o mundo não tem esse tipo de cômodo: a regra não fala dele
                if (more.FirstOrDefault(r => known.Kinds.All(k => k.Id != r)) is { } noRoom) return Fail($"{at}.rooms: cômodo '{noRoom}' não existe em Rooms.kinds");
                if (pieces.FirstOrDefault(id => objects.All(o => o.Id != id)) is { } noPiece) return Fail($"{at}.furniture: objeto '{noPiece}' não existe em Objects");
                if (rule["id"] is not JsonValue named || !named.TryGetValue(out string? ruleId) || string.IsNullOrWhiteSpace(ruleId)) return Fail($"{at}.id: obrigatório");
                growth.Add(new HomeGrowth(ruleId, has, from, more, pieces, every));
            }
        }
        var social = SocialLoader.Parse(root["Social"], needs.Value, objects);
        if (!social.IsSuccess) return Fail(social.Error!);
        var moods = MoodLoader.Parse(root["Moods"]);
        if (!moods.IsSuccess) return Fail(moods.Error!);
        var careers = CareerLoader.Parse(root["Careers"], needs.Value, objects);
        if (!careers.IsSuccess) return Fail(careers.Error!);
        if (needs.Value?.DayPlan?.Pastimes?.SkillNames is { } pastimeSkills && careers.Value is { } careerCatalog) // #297: o id da habilidade de passatempo não pode ser o de um ofício (a culinária treinava os reparos de #427)
            foreach (var (skillId, skillName) in pastimeSkills)
                if (careerCatalog.Careers.FirstOrDefault(c => c.SkillId == skillId) is { } taken) return Fail($"DayPlan.pastimes.skills.{skillId}: '{skillName}' usa o id da habilidade do ofício '{taken.SkillName ?? taken.Id}'");
        var home = HomeLoader.Parse(root["Home"], objects, rooms.Value);
        if (!home.IsSuccess) return Fail(home.Error!);
        if (needs.Value?.DayPlan is { } dayPlan && home.Value is not null) // sem o catálogo de compra (Home) as metas ficam inertes: nada a conferir
        {
            var seen = HomePlanLoader.CheckItems(dayPlan, id => home.Value.Item(id) is not null, id => objects.Any(o => o.Id == id),
                id => social.Value is null || social.Value.Find(id) is not null, id => rooms.Value is null || rooms.Value.Kinds.Any(k => k.Id == id),
                useId => objects.Any(o => o.Uses?.Any(u => u.Id == useId) == true), id => moods.Value is null || moods.Value.Aspirations.Any(a => a.Id == id));
            if (!seen.IsSuccess) return Fail(seen.Error!);
        }

        var needCatalog = needs.Value;
        if (root["Spoilage"] is { } spoilageNode) // #322: a comida que estraga (depois dos objetos: a geladeira e o recurso precisam existir)
        {
            var spoilage = SpoilageLoader.Parse(spoilageNode, objects, id => needCatalog?.Symptoms?.Cause(id) is { Need: null });
            if (!spoilage.IsSuccess) return Fail(spoilage.Error!);
            if (needCatalog is null) return Fail("Spoilage: precisa do bloco Needs (a fome decide comer o passado)");
            needCatalog = needCatalog with { Spoilage = spoilage.Value };
        }

        if (root["Shopping"] is { } shoppingNode) // #298: as compras de comida da casa, o fornecedor das lojas e a torneira (depois da validade: a compra guarda na geladeira e no freezer)
        {
            if (needCatalog is null) return Fail("Shopping: precisa do bloco Needs (a lista é da casa do sandbox)");
            var shopping = ShoppingLoader.Parse(shoppingNode, objects, needCatalog.Spoilage, needCatalog.Needs.Select(n => n.Id).ToList());
            if (!shopping.IsSuccess) return Fail(shopping.Error!);
            needCatalog = needCatalog with { Shopping = shopping.Value };
        }

        if (root["Illness"] is { } illnessNode) // #321: as doenças do sandbox (depois dos objetos e dos sintomas: o remédio é um uso, cada perfil um episódio)
        {
            if (needCatalog is null) return Fail("Illness: precisa do bloco Needs (a doença vive no corpo do sandbox)");
            var illness = IllnessLoader.Parse(illnessNode, objects, needCatalog.Symptoms, needCatalog.Needs);
            if (!illness.IsSuccess) return Fail(illness.Error!);
            needCatalog = needCatalog with { Illness = illness.Value };
        }

        if (root["Faith"] is { } faithNode) // #305: a fé de cada um (depois dos usos, do plano e das interações: as práticas são deles)
        {
            if (needCatalog is null) return Fail("Faith: precisa do bloco Needs (a fé pesa no dia de quem vive no sandbox)");
            var plan = needCatalog.DayPlan?.Pastimes;
            var faith = FaithLoader.Parse(faithNode, id => objects.Any(o => o.Uses?.Any(u => u.Id == id) == true) || plan?.Items.Any(i => i.Id == id) == true || social.Value?.Find(id) is not null);
            if (!faith.IsSuccess) return Fail(faith.Error!);
            needCatalog = needCatalog with { Faith = faith.Value };
        }

        if (root["Pregnancy"] is { } pregnancyNode) // #323: a gravidez vivida no corpo (depois dos sintomas, dos objetos e do posto de saúde: o enjoo é sintoma, o cheiro é um uso, o pré-natal é no posto)
        {
            if (needCatalog is null) return Fail("Pregnancy: precisa do bloco Needs (a gravidez vive no corpo do sandbox)");
            var known = needCatalog;
            var pregnancy = PregnancyLoader.Parse(pregnancyNode, known.Symptoms, id => known.Find(id) is not null,
                use => objects.Any(o => o.Uses?.Any(u => u.Id == use) == true), known.Illness?.Doctor is not null,
                known.Spoilage?.Items.FirstOrDefault(i => i.Kinds is not null) is { } withKinds ? id => withKinds.Kind(id) is not null : null); // #420: o desejo é de um tipo de comida
            if (!pregnancy.IsSuccess) return Fail(pregnancy.Error!);
            needCatalog = needCatalog with { Pregnancy = pregnancy.Value };
        }

        if (root["Wear"] is { } wearNode) // #424: os móveis que gastam pelo uso (depois dos objetos, do humor e da validade: a peça quebrada e o conserto vivem na conta da casa, #298)
        {
            if (needCatalog?.Spoilage is null) return Fail("Wear: precisa do bloco Spoilage (a peça quebrada e o conserto vivem na conta da casa, como a geladeira)");
            var moodCatalog = moods.Value;
            var storage = needCatalog.Spoilage.Storage;
            var wear = WearLoader.Parse(wearNode, objects, id => moodCatalog is null || moodCatalog.Moments.Any(m => m.Id == id && m.Trigger is { Kind: "wear" }), // sem o bloco Moods não há humor: o momento fica sem efeito (`MoodMechanic.OnWear` não acha catálogo)
                id => storage.Any(s => s.Object == id)); // #428: a geladeira gasta pelas horas ligada
            if (!wear.IsSuccess) return Fail(wear.Error!);
            needCatalog = needCatalog with { Wear = wear.Value };
        }

        if (root["Repair"] is { } repairNode) // #427: quem conserta é uma pessoa (depois do desgaste e da validade: as peças que quebram são deles)
        {
            if (needCatalog?.Spoilage is null) return Fail("Repair: precisa do bloco Spoilage (a peça quebrada e o conserto vivem na conta da casa)");
            var repairable = new HashSet<string>(StringComparer.Ordinal); // #428: o que quebra é o que gasta (a geladeira também, pelas horas ligada)
            foreach (var item in needCatalog.Wear?.Items ?? []) if (item.BreakPerHour > 0) repairable.Add(item.Object);
            var repair = RepairLoader.Parse(repairNode, needCatalog, repairable, new HashSet<string>(objects.Select(d => d.Id), StringComparer.Ordinal));
            if (!repair.IsSuccess) return Fail(repair.Error!);
            needCatalog = needCatalog with { Repair = repair.Value };
        }

        var making = MakingLoader.Parse(root["Making"], home.Value, needCatalog, careers.Value, moods.Value); // #304: depois da loja, da oficina e das aspirações
        if (!making.IsSuccess) return Fail(making.Error!);
        var phone = SocialLoader.ParsePhone(root["Phone"], needCatalog, social.Value); // #1366
        if (!phone.IsSuccess) return Fail(phone.Error!);
        return Result<ObjectCatalog?>.Ok(new ObjectCatalog(format, objects, furnishings, growth is { Count: > 0 } ? rooms.Value! with { Growth = growth } : rooms.Value, needCatalog, social.Value, moods.Value, careers.Value, home.Value, leftOut, familyBeds.Value, making.Value) { Phone = phone.Value, Swaps = swaps });
    }

    private static bool IsTypeKey(string key) =>
        key == "default" || int.TryParse(key, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int typeId)
        && typeId.ToString(System.Globalization.CultureInfo.InvariantCulture) == key;

    /// <summary>#516: o bloco opcional <c>FamilyBeds</c> ({"&lt;tipo&gt;": {object, max, floorRest?}}): a cama que cada morador sem lugar nas camas da mobília ganha, e quantas cabem por casa.</summary>
    private static Result<IReadOnlyDictionary<string, FamilyBedRule>?> ParseFamilyBeds(JsonNode? node, List<ObjectDescriptor> objects)
    {
        static Result<IReadOnlyDictionary<string, FamilyBedRule>?> No(string why) => Result<IReadOnlyDictionary<string, FamilyBedRule>?>.Fail(why);
        if (node is null) return Result<IReadOnlyDictionary<string, FamilyBedRule>?>.Ok(null);
        if (node is not JsonObject table) return No("FamilyBeds: precisa ser um objeto");
        var rules = new Dictionary<string, FamilyBedRule>();
        foreach (var (key, value) in table)
        {
            if (key == "default" || !IsTypeKey(key)) return No($"FamilyBeds.{key}: a chave é o id do tipo de prédio");
            if (value is not JsonObject rule) return No($"FamilyBeds.{key}: precisa ser {{object, max}}");
            if (!TryString(rule["object"], out var id) || objects.Find(o => o.Id == id) is not { } bed) return No($"FamilyBeds.{key}.object: objeto '{rule["object"]}' não existe em Objects");
            if (bed.Uses?.Any(u => u.Action == (int)LivingWorld.Domain.Behavior.ActionType.Sleep) != true) return No($"FamilyBeds.{key}.object: '{id}' precisa de um uso de dormir (uses com action 1)");
            if (rule["max"] is not JsonValue mv || !mv.TryGetValue(out int max) || max is < 1 or > 32) return No($"FamilyBeds.{key}.max: inteiro de 1 a 32");
            double? floorRest = null; // #182
            if (rule["floorRest"] is { } fr)
            {
                if (fr is not JsonValue fv || !fv.TryGetValue(out double floor) || floor is not (>= 0 and <= 1)) return No($"FamilyBeds.{key}.floorRest: número de 0 a 1");
                floorRest = floor;
            }

            rules[key] = new FamilyBedRule(id, max, floorRest);
        }

        return Result<IReadOnlyDictionary<string, FamilyBedRule>?>.Ok(rules);
    }

    /// <summary>#226: o bloco opcional <c>Rooms</c> ({kinds:[{id,uses:[ActionType],weight,minCells,minSide}], plans:{"default"|id[@up]:[ids]}}): os tipos de cômodo e o
    /// plano de cada tipo de prédio. Ausente = sem cômodos (um cômodo só por andar).</summary>
    private static Result<RoomCatalog?> ParseRooms(JsonNode? node)
    {
        if (node is null) return Result<RoomCatalog?>.Ok(null);
        if (node is not JsonObject block || block["kinds"] is not JsonArray kindArray) return Result<RoomCatalog?>.Fail("Rooms.kinds: precisa ser uma lista");
        var kinds = new List<RoomKind>();
        for (int i = 0; i < kindArray.Count; i++)
        {
            var at = $"Rooms.kinds[{i}]";
            if (kindArray[i] is not JsonObject o || !TryString(o["id"], out var id) || id.Length == 0) return Result<RoomCatalog?>.Fail($"{at}.id: texto obrigatório");
            if (kinds.Any(k => k.Id == id)) return Result<RoomCatalog?>.Fail($"{at}.id: '{id}' duplicado");
            var uses = new List<int>();
            if (o["uses"] is not null)
            {
                if (o["uses"] is not JsonArray useArray) return Result<RoomCatalog?>.Fail($"{at}.uses: precisa ser uma lista de ids de ActionType");
                foreach (var use in useArray)
                {
                    if (use is not JsonValue uv || !uv.TryGetValue(out int action) || !Enum.IsDefined((LivingWorld.Domain.Behavior.ActionType)action))
                        return Result<RoomCatalog?>.Fail($"{at}.uses: id de ActionType inválido");
                    uses.Add(action);
                }
            }

            double weight = 1;
            if (o["weight"] is not null && !(o["weight"] is JsonValue wv && wv.TryGetValue(out weight) && double.IsFinite(weight) && weight > 0))
                return Result<RoomCatalog?>.Fail($"{at}.weight: número maior que 0");
            int minCells = 1;
            if (o["minCells"] is not null && !(o["minCells"] is JsonValue mv && mv.TryGetValue(out minCells) && minCells >= 1))
                return Result<RoomCatalog?>.Fail($"{at}.minCells: inteiro maior ou igual a 1");
            int minSide = 0;
            if (o["minSide"] is not null && !(o["minSide"] is JsonValue sv && sv.TryGetValue(out minSide) && minSide >= 1))
                return Result<RoomCatalog?>.Fail($"{at}.minSide: inteiro maior ou igual a 1");
            RoomFloor? floor = null; // #1369
            if (o["floor"] is { } laid)
            {
                if (laid is not JsonObject f || !TryString(f["kind"], out var made) || !RoomFloor.Kinds.Contains(made)) return Result<RoomCatalog?>.Fail($"{at}.floor.kind: use {string.Join("|", RoomFloor.Kinds)}");
                if (!TryString(f["color"], out var tone) || !HexColor.IsMatch(tone)) return Result<RoomCatalog?>.Fail($"{at}.floor.color: use 6 dígitos hexadecimais (ex.: 8a6a43)");
                floor = new RoomFloor(made, tone.ToLowerInvariant());
            }

            bool ownOnly = false; // #1505
            if (o["ownOnly"] is not null && !(o["ownOnly"] is JsonValue ov && ov.TryGetValue(out ownOnly))) return Result<RoomCatalog?>.Fail($"{at}.ownOnly: true ou false");
            kinds.Add(new RoomKind(id, uses, weight, minCells, minSide, floor) { OwnOnly = ownOnly });
        }

        var plans = new Dictionary<string, IReadOnlyList<string>>();
        if (block["plans"] is not null)
        {
            if (block["plans"] is not JsonObject table) return Result<RoomCatalog?>.Fail("Rooms.plans: precisa ser um objeto");
            foreach (var (key, value) in table)
            {
                var bare = RoomCatalog.TypeOf(key);
                if (bare != "default" && !(int.TryParse(bare, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int typeId)
                        && typeId.ToString(System.Globalization.CultureInfo.InvariantCulture) == bare))
                    return Result<RoomCatalog?>.Fail($"Rooms.plans.{key}: a chave é 'default' ou o id do tipo de prédio (com '@up' para os andares de cima)");
                if (value is not JsonArray ids) return Result<RoomCatalog?>.Fail($"Rooms.plans.{key}: precisa ser uma lista de ids");
                var list = new List<string>();
                foreach (var entry in ids)
                {
                    if (entry is not JsonValue v || !v.TryGetValue(out string? kindId) || kinds.All(k => k.Id != kindId))
                        return Result<RoomCatalog?>.Fail($"Rooms.plans.{key}: cômodo '{entry}' não existe em Rooms.kinds");
                    list.Add(kindId);
                }

                plans[key] = list;
            }
        }

        var shapes = new Dictionary<string, BuildingShape>();
        if (block["shapes"] is not null)
        {
            if (block["shapes"] is not JsonObject shapeTable) return Result<RoomCatalog?>.Fail("Rooms.shapes: precisa ser um objeto");
            foreach (var (key, value) in shapeTable)
            {
                if (!(int.TryParse(key, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int typeId)
                        && typeId.ToString(System.Globalization.CultureInfo.InvariantCulture) == key))
                    return Result<RoomCatalog?>.Fail($"Rooms.shapes.{key}: a chave é o id do tipo de prédio");
                if (value is not JsonObject s) return Result<RoomCatalog?>.Fail($"Rooms.shapes.{key}: precisa ser um objeto {{width, depth, floors}}");
                int width = 0, depth = 0, floors = 1;
                if (!(s["width"] is JsonValue wv && wv.TryGetValue(out width)) || !(s["depth"] is JsonValue dv && dv.TryGetValue(out depth)))
                    return Result<RoomCatalog?>.Fail($"Rooms.shapes.{key}: width e depth são inteiros obrigatórios");
                if (s["floors"] is not null && !(s["floors"] is JsonValue fv && fv.TryGetValue(out floors)))
                    return Result<RoomCatalog?>.Fail($"Rooms.shapes.{key}.floors: inteiro inválido");
                var shape = new BuildingShape(width, depth, floors);
                if (!shape.IsDeclarable)
                    return Result<RoomCatalog?>.Fail($"Rooms.shapes.{key}: width e depth em [3,{BuildingShape.MaxDeclaredSide}] e floors em [1,{BuildingShape.MaxDeclaredFloors}]");
                shapes[key] = shape;
            }
        }

        int? elevatorFrom = null;
        if (block["elevatorFrom"] is { } lift)
        {
            if (lift is not JsonValue lv || !lv.TryGetValue(out int from) || from is < 2 or > BuildingShape.MaxDeclaredFloors)
                return Result<RoomCatalog?>.Fail($"Rooms.elevatorFrom: andares, de 2 a {BuildingShape.MaxDeclaredFloors}");
            elevatorFrom = from;
        }

        return Result<RoomCatalog?>.Ok(new RoomCatalog(kinds, plans, shapes.Count > 0 ? shapes : null, elevatorFrom));
    }

    /// <summary>Uma lista de ids; vazia sem o campo, nula se não é lista de textos.</summary>
    private static List<string>? Names(JsonNode? node)
    {
        if (node is null) return [];
        if (node is not JsonArray list) return null;
        var names = new List<string>(list.Count);
        foreach (var entry in list)
        {
            if (!TryString(entry, out var id) || id.Length == 0) return null;
            names.Add(id);
        }
        return names;
    }

    private static Result<ObjectCatalog?> Fail(string error) => Result<ObjectCatalog?>.Fail(error);

    private static Result<ObjectDescriptor> ParseObject(JsonNode? node, string at)
    {
        if (node is not JsonObject o) return Result<ObjectDescriptor>.Fail($"{at}: objeto inválido");
        if (!TryString(o["id"], out var id) || id.Length == 0) return Result<ObjectDescriptor>.Fail($"{at}.id: texto obrigatório");
        if (!TryString(o["category"], out var category) || category.Length == 0) return Result<ObjectDescriptor>.Fail($"{at}.category: texto obrigatório");
        int seed = 0;
        if (o["variationSeed"] is not null && !(o["variationSeed"] is JsonValue sv && sv.TryGetValue(out seed)))
            return Result<ObjectDescriptor>.Fail($"{at}.variationSeed: inteiro inválido");
        if (o["shape"] is not JsonArray shape || shape.Count == 0) return Result<ObjectDescriptor>.Fail($"{at}.shape: lista com ao menos uma parte");

        var parts = new List<ObjectPart>();
        for (int p = 0; p < shape.Count; p++)
        {
            var part = ParsePart(shape[p], $"{at}.shape[{p}]");
            if (!part.IsSuccess) return Result<ObjectDescriptor>.Fail(part.Error!);
            parts.Add(part.Value!);
        }

        var points = new List<ObjectUsePoint>();
        if (o["usePoints"] is not null)
        {
            if (o["usePoints"] is not JsonArray pointArray) return Result<ObjectDescriptor>.Fail($"{at}.usePoints: precisa ser uma lista");
            for (int u = 0; u < pointArray.Count; u++)
            {
                var path = $"{at}.usePoints[{u}]";
                if (pointArray[u] is not JsonObject po || !TryString(po["name"], out var name) || name.Length == 0)
                    return Result<ObjectDescriptor>.Fail($"{path}.name: texto obrigatório");
                var offset = Numbers(po["offset"], 3, $"{path}.offset", requirePositive: false);
                if (!offset.IsSuccess) return Result<ObjectDescriptor>.Fail(offset.Error!);
                double facing = 0;
                if (po["facing"] is not null && !(po["facing"] is JsonValue fv && fv.TryGetValue(out facing) && double.IsFinite(facing)))
                    return Result<ObjectDescriptor>.Fail($"{path}.facing: número inválido");
                int? action = null;
                if (po["action"] is not null)
                {
                    if (po["action"] is not JsonValue av || !av.TryGetValue(out int actionId) || !Enum.IsDefined((LivingWorld.Domain.Behavior.ActionType)actionId))
                        return Result<ObjectDescriptor>.Fail($"{path}.action: id de ActionType inválido");
                    action = actionId;
                }
                string? pose = null;
                if (po["pose"] is not null)
                {
                    if (!TryString(po["pose"], out var poseName) || !ObjectPoses.Known.Contains(poseName))
                        return Result<ObjectDescriptor>.Fail($"{path}.pose: use {string.Join("|", ObjectPoses.Known)}");
                    pose = poseName;
                }
                points.Add(new ObjectUsePoint(name, offset.Value!, facing, action, pose));
            }
        }
        var interactions = ParseInteractions(o["interactions"], at);
        if (!interactions.IsSuccess) return Result<ObjectDescriptor>.Fail(interactions.Error!);
        int? resourceId = null;
        if (o["resourceId"] is not null)
        {
            if (o["resourceId"] is not JsonValue rv || !rv.TryGetValue(out int resource) || resource <= 0)
                return Result<ObjectDescriptor>.Fail($"{at}.resourceId: id de recurso inteiro maior que 0");
            resourceId = resource;
        }

        var effects = ParseEffects(o["effects"], at, isResource: resourceId is not null);
        if (!effects.IsSuccess) return Result<ObjectDescriptor>.Fail(effects.Error!);
        string? display = null;
        if (o["name"] is not null)
        {
            if (!TryString(o["name"], out var named) || named.Trim().Length == 0 || named.Length > 40) return Result<ObjectDescriptor>.Fail($"{at}.name: texto de 1 a 40 caracteres");
            display = named.Trim();
        }
        return Result<ObjectDescriptor>.Ok(new ObjectDescriptor(id, category, parts, seed, points, interactions.Value, effects.Value, resourceId, display));
    }

    /// <summary>#266: <c>footprint</c> [largura, profundidade] em células (1 a 4) e <c>model</c> {kind, sizeM:[l,p,a] em metros, style:{papel:cor}}, ambos opcionais.</summary>
    private static Result<ObjectDescriptor> ParsePlacement(JsonObject? o, ObjectDescriptor descriptor, string at)
    {
        if (o is null) return Result<ObjectDescriptor>.Ok(descriptor);
        if (o["footprint"] is { } fp)
        {
            if (fp is not JsonArray { Count: 2 } cells || cells[0] is not JsonValue wv || cells[1] is not JsonValue dv || !wv.TryGetValue(out int w) || !dv.TryGetValue(out int d) || w is < 1 or > 4 || d is < 1 or > 4)
                return Result<ObjectDescriptor>.Fail($"{at}.footprint: [largura, profundidade] em células, de 1 a 4");
            descriptor = descriptor with { Footprint = [w, d] };
        }

        if (o["near"] is { } nearNode) // #266: a peça prefere ficar junto destes objetos (a cadeira junto da mesa) e de frente para eles
        {
            if (nearNode is not JsonArray list || list.Any(n => !TryString(n, out var id) || id.Length == 0)) return Result<ObjectDescriptor>.Fail($"{at}.near: lista de ids de objetos");
            descriptor = descriptor with { Near = [.. list.Select(n => n!.GetValue<string>())] };
        }

        if (o["place"] is { } placeNode) // #1369: como a peça se arruma no cômodo
        {
            if (!TryString(placeNode, out var place) || !ObjectPlaces.Known.Contains(place)) return Result<ObjectDescriptor>.Fail($"{at}.place: use {string.Join("|", ObjectPlaces.Known)}");
            descriptor = descriptor with { Place = place };
        }

        if (o["post"] is { } postNode) // #1369: onde trabalha quem é do lugar
        {
            var (across, deep) = ObjectFootprint.SizeOf(descriptor);
            if (postNode is not JsonObject post || post["cell"] is not JsonArray { Count: 2 } spot || spot[0] is not JsonValue iv || spot[1] is not JsonValue jv
                || !iv.TryGetValue(out int i) || !jv.TryGetValue(out int j) || i < 0 || i >= across || j < 0 || j >= deep)
                return Result<ObjectDescriptor>.Fail($"{at}.post.cell: [à direita, à frente], uma célula da pegada");
            if (!TryString(post["use"], out var use) || descriptor.Uses?.Any(u => u.Id == use) != true) return Result<ObjectDescriptor>.Fail($"{at}.post.use: um uso desta peça (uses)");
            descriptor = descriptor with { Post = new ObjectPost(i, j, use) };
        }

        if (o["model"] is { } m)
        {
            if (m is not JsonObject model || !TryString(model["kind"], out var kind) || kind.Length == 0) return Result<ObjectDescriptor>.Fail($"{at}.model.kind: texto obrigatório");
            var size = Numbers(model["sizeM"], 3, $"{at}.model.sizeM", requirePositive: true);
            if (!size.IsSuccess) return Result<ObjectDescriptor>.Fail(size.Error!);
            Dictionary<string, string>? style = null;
            if (model["style"] is not null)
            {
                if (model["style"] is not JsonObject colors) return Result<ObjectDescriptor>.Fail($"{at}.model.style: objeto papel→cor");
                style = [];
                foreach (var (role, value) in colors)
                    if (!TryString(value, out var color) || color.Length is not (6 or 7)) return Result<ObjectDescriptor>.Fail($"{at}.model.style.{role}: cor em hexadecimal");
                    else style[role] = color;
            }

            string align = "back";
            if (model["align"] is not null && (!TryString(model["align"], out align!) || align is not ("back" or "center"))) return Result<ObjectDescriptor>.Fail($"{at}.model.align: back ou center");
            descriptor = descriptor with { Model = new ObjectModel(kind, size.Value!, style, align) };
        }

        return Result<ObjectDescriptor>.Ok(descriptor);
    }

    private static Result<IReadOnlyList<ObjectInteraction>?> ParseInteractions(JsonNode? node, string at)
    {
        if (node is null) return Result<IReadOnlyList<ObjectInteraction>?>.Ok(null);
        if (node is not JsonArray array) return Result<IReadOnlyList<ObjectInteraction>?>.Fail($"{at}.interactions: precisa ser uma lista");
        var list = new List<ObjectInteraction>();
        for (int i = 0; i < array.Count; i++)
        {
            var path = $"{at}.interactions[{i}]";
            if (array[i] is not JsonObject o) return Result<IReadOnlyList<ObjectInteraction>?>.Fail($"{path}: objeto inválido");
            if (o["action"] is not JsonValue av || !av.TryGetValue(out int action) || !Enum.IsDefined((LivingWorld.Domain.Behavior.ActionType)action))
                return Result<IReadOnlyList<ObjectInteraction>?>.Fail($"{path}.action: id de ActionType inválido");
            if (list.Any(x => x.Action == action)) return Result<IReadOnlyList<ObjectInteraction>?>.Fail($"{path}.action: ação {action} repetida");
            int? profession = null;
            if (o["profession"] is not null)
            {
                if (o["profession"] is not JsonValue pv || !pv.TryGetValue(out int professionId) || professionId < 0)
                    return Result<IReadOnlyList<ObjectInteraction>?>.Fail($"{path}.profession: id inteiro inválido");
                profession = professionId;
            }
            int? skillId = null;
            double? skillMin = null;
            if (o["skill"] is not null)
            {
                if (o["skill"] is not JsonObject skill || skill["id"] is not JsonValue sv || !sv.TryGetValue(out int id) || id < 0)
                    return Result<IReadOnlyList<ObjectInteraction>?>.Fail($"{path}.skill.id: id inteiro obrigatório");
                if (skill["min"] is not JsonValue mv || !mv.TryGetValue(out double min) || !double.IsFinite(min) || min < 0)
                    return Result<IReadOnlyList<ObjectInteraction>?>.Fail($"{path}.skill.min: número maior ou igual a 0 obrigatório");
                skillId = id;
                skillMin = min;
            }
            list.Add(new ObjectInteraction(action, profession, skillId, skillMin));
        }
        return Result<IReadOnlyList<ObjectInteraction>?>.Ok(list);
    }

    private static Result<IReadOnlyList<ObjectEffect>?> ParseEffects(JsonNode? node, string at, bool isResource)
    {
        if (node is null) return Result<IReadOnlyList<ObjectEffect>?>.Ok(null);
        if (node is not JsonArray array) return Result<IReadOnlyList<ObjectEffect>?>.Fail($"{at}.effects: precisa ser uma lista");
        var list = new List<ObjectEffect>();
        for (int i = 0; i < array.Count; i++)
        {
            var path = $"{at}.effects[{i}]";
            string token = "";
            int cut = -1;
            if (TryString(array[i], out token)) cut = token.IndexOf(':');
            if (cut <= 0)
                return Result<IReadOnlyList<ObjectEffect>?>.Fail($"{path}: use 'alvo:magnitude'");
            var target = token[..cut];
            var allowed = isResource ? ObjectEffectTargets.ResourceTargets : ObjectEffectTargets.Known;
            if (!allowed.Contains(target))
                return Result<IReadOnlyList<ObjectEffect>?>.Fail($"{path}: alvo '{target}' inválido para {(isResource ? "um objeto de recurso" : "um objeto sem resourceId")} (use {string.Join("|", allowed)})");
            bool parsed = double.TryParse(token[(cut + 1)..], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var magnitude)
                && double.IsFinite(magnitude);
            if (isResource)
            {
                if (!parsed || magnitude < 0 || magnitude > 100)
                    return Result<IReadOnlyList<ObjectEffect>?>.Fail($"{path}: o nível de '{target}' deve ser um número de 0 a 100");
                if (list.Any(e => e.Target == target))
                    return Result<IReadOnlyList<ObjectEffect>?>.Fail($"{path}: alvo '{target}' repetido no mesmo objeto");
                list.Add(new ObjectEffect(target, magnitude));
                continue;
            }

            if (!parsed || magnitude <= -1.0)
                return Result<IReadOnlyList<ObjectEffect>?>.Fail($"{path}: magnitude deve ser um número maior que -1");
            list.Add(new ObjectEffect(target, magnitude));
            if (list.Where(e => e.Target == target).Sum(e => e.Magnitude) <= -1.0)
                return Result<IReadOnlyList<ObjectEffect>?>.Fail($"{path}: a soma dos efeitos '{target}' do objeto deve ser maior que -1 (a duração deixaria de ter fim)");
        }
        return Result<IReadOnlyList<ObjectEffect>?>.Ok(list);
    }

    private static Result<ObjectPart> ParsePart(JsonNode? node, string at)
    {
        if (node is not JsonObject o) return Result<ObjectPart>.Fail($"{at}: objeto inválido");
        if (!TryString(o["shape"], out var kind) || Array.IndexOf(Shapes, kind) < 0)
            return Result<ObjectPart>.Fail($"{at}.shape: parte desconhecida (use {string.Join("|", Shapes)})");
        var size = Numbers(o["size"], ShapeDims[Array.IndexOf(Shapes, kind)], $"{at}.size", requirePositive: true);
        if (!size.IsSuccess) return Result<ObjectPart>.Fail(size.Error!);
        IReadOnlyList<double> offset = [0, 0, 0];
        if (o["offset"] is not null)
        {
            var parsed = Numbers(o["offset"], 3, $"{at}.offset", requirePositive: false);
            if (!parsed.IsSuccess) return Result<ObjectPart>.Fail(parsed.Error!);
            offset = parsed.Value!;
        }
        if (!TryString(o["color"], out var color) || !HexColor.IsMatch(color))
            return Result<ObjectPart>.Fail($"{at}.color: use 6 dígitos hexadecimais (ex.: 8a6a43)");
        var symmetry = "none";
        if (o["symmetry"] is not null && (!TryString(o["symmetry"], out symmetry) || Array.IndexOf(Symmetries, symmetry) < 0))
            return Result<ObjectPart>.Fail($"{at}.symmetry: use {string.Join("|", Symmetries)}");
        string? material = null; // #1369: a matéria e o giro da parte, para o móvel feito só de dado
        if (o["material"] is not null && (!TryString(o["material"], out material) || !ObjectPart.Materials.Contains(material)))
            return Result<ObjectPart>.Fail($"{at}.material: use {string.Join("|", ObjectPart.Materials)}");
        IReadOnlyList<double>? turn = null;
        if (o["turn"] is not null)
        {
            var parsed = Numbers(o["turn"], 3, $"{at}.turn", requirePositive: false);
            if (!parsed.IsSuccess) return Result<ObjectPart>.Fail(parsed.Error!);
            turn = parsed.Value;
        }

        return Result<ObjectPart>.Ok(new ObjectPart(kind, size.Value!, offset, color.ToLowerInvariant(), symmetry, material, turn));
    }

    private static Result<IReadOnlyList<double>> Numbers(JsonNode? node, int count, string at, bool requirePositive)
    {
        if (node is not JsonArray array || array.Count != count)
            return Result<IReadOnlyList<double>>.Fail($"{at}: lista de {count} números");
        var values = new List<double>(count);
        for (int i = 0; i < count; i++)
        {
            if (array[i] is not JsonValue v || !v.TryGetValue(out double d) || !double.IsFinite(d))
                return Result<IReadOnlyList<double>>.Fail($"{at}[{i}]: número inválido");
            if (requirePositive && d <= 0)
                return Result<IReadOnlyList<double>>.Fail($"{at}[{i}]: deve ser maior que 0 (veio {d})");
            values.Add(d + 0.0); // -0 e 0 são o mesmo número: o mundo salvo só guarda um
        }
        return Result<IReadOnlyList<double>>.Ok(values);
    }

    private static bool TryString(JsonNode? node, out string value)
    {
        value = "";
        if (node is JsonValue v && v.TryGetValue(out string? s) && s is not null) { value = s; return true; }
        return false;
    }
}
