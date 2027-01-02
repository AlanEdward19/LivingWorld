using System.Globalization;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Objects;

/// <summary>#259: lê do cenário o bloco <c>Social</c> (interações sociais como dado; ver <see cref="SocialCatalog"/>) e o junta ao catálogo padrão
/// <c>scenarios/catalog/social.json</c> que o cenário estende (<c>CatalogExtends</c>). O código não conhece nenhuma interação: id, texto, números e regras são do dado.</summary>
public static partial class SocialLoader
{
    private static readonly string[] MoodKeys = ["grief", "fear", "anger", "joy", "shame"];
    private static readonly string[] Traits = ["extroversion", "agreeableness", "conscientiousness", "emotionalstability", "openness", "ambition", "loyalty", "altruism", "impulsivity", "riskaversion"];

    /// <summary>Junta o bloco do catálogo-base ao do cenário: categorias, estados e interações de mesmo id ficam como o cenário os tem; o resto entra no fim.</summary>
    public static void Merge(JsonObject root, JsonObject catalog)
    {
        if (catalog["Social"] is not JsonObject baseSocial) return;
        if (root["Social"] is not JsonObject own) { root["Social"] = baseSocial.DeepClone(); return; }
        foreach (var key in new[] { "rules", "mood", "dialogue" }) // #455: as falas da conversa vêm inteiras do catálogo-base se o cenário não as tem
            if (own[key] is null && baseSocial[key] is { } value) own[key] = value.DeepClone();
        foreach (var key in new[] { "categories", "states", "interactions" })
        {
            if (baseSocial[key] is not JsonArray baseList) continue;
            if (own[key] is not JsonArray list) { own[key] = baseList.DeepClone(); continue; }
            var have = list.Select(o => o?["id"]?.ToString()).ToHashSet();
            foreach (var item in baseList)
                if (item is JsonObject o && have.Add(o["id"]?.ToString())) list.Add(o.DeepClone());
        }
    }

    /// <summary>O bloco <c>Social</c>; ausente = nulo. <paramref name="needs"/> valida os ids de necessidade citados (as de sempre ou as do catálogo).</summary>
    public static Result<SocialCatalog?> Parse(JsonNode? node, NeedCatalog? needs, IReadOnlyList<ObjectDescriptor> objects)
    {
        if (node is null) return Result<SocialCatalog?>.Ok(null);
        if (node is not JsonObject block) return Fail("Social: precisa ser um objeto");
        bool KnownNeed(string id) => NeedIds.IsBuiltin(id) || needs?.Find(id) is not null;

        var rules = ParseRules(block["rules"], KnownNeed);
        if (!rules.IsSuccess) return Fail(rules.Error!);
        var categories = new List<SocialCategory>();
        if (block["categories"] is JsonArray cats)
            for (int i = 0; i < cats.Count; i++)
            {
                if (cats[i] is not JsonObject o || !Text(o["id"], out var id) || id.Length == 0 || !Text(o["name"], out var name) || name.Length is 0 or > 24)
                    return Fail($"Social.categories[{i}]: {{id, name (1 a 24 caracteres)}}");
                if (categories.Any(c => c.Id == id)) return Fail($"Social.categories[{i}].id: '{id}' duplicado");
                categories.Add(new SocialCategory(id, name));
            }

        var states = new List<RelationStateDef>();
        if (block["states"] is JsonArray st)
            for (int i = 0; i < st.Count; i++)
            {
                var at = $"Social.states[{i}]";
                if (st[i] is not JsonObject o || !Text(o["id"], out var id) || id.Length == 0 || !Text(o["label"], out var label) || label.Length is 0 or > 24)
                    return Fail($"{at}: {{id, label (1 a 24 caracteres)}}");
                if (states.Any(s => s.Id == id)) return Fail($"{at}.id: '{id}' duplicado");
                double aMin = Opt(o["affectionMin"], 0), tMin = Opt(o["trustMin"], 0);
                double? aMax = o["affectionMax"] is null ? null : Opt(o["affectionMax"], 100);
                if (!Female(o, "labelFemale", out var labelFemale)) return Fail($"{at}.labelFemale: texto de 1 a 24 caracteres");
                states.Add(new RelationStateDef(id, label, Flag(o["spouse"]), aMin, tMin, aMax, labelFemale));
            }

        var mood = ParseMood(block["mood"], KnownNeed);
        if (!mood.IsSuccess) return Fail(mood.Error!);
        if (block["rules"] is JsonObject ro && ro["call"] is not null) // #268: chamar quem está num móvel
        {
            var call = ParseAccept(ro["call"], "Social.rules.call", categories, KnownNeed);
            if (!call.IsSuccess) return Fail(call.Error!);
            rules = Result<SocialRules>.Ok(rules.Value! with { Call = call.Value });
        }
        var interactions = new List<SocialInteractionDef>();
        if (block["interactions"] is JsonArray list)
            for (int i = 0; i < list.Count; i++)
            {
                var parsed = ParseInteraction(list[i], $"Social.interactions[{i}]", categories, states, KnownNeed, objects);
                if (!parsed.IsSuccess) return Fail(parsed.Error!);
                if (interactions.Any(x => x.Id == parsed.Value!.Id)) return Fail($"Social.interactions[{i}].id: '{parsed.Value!.Id}' duplicado");
                interactions.Add(parsed.Value!);
            }

        var finalRules = rules.Value!;
        if (block["rules"] is JsonObject rv && rv["visits"] is { } visitNode) // #272: as visitas de vizinhos
        {
            var visits = ParseVisits(visitNode, categories, KnownNeed, interactions, id => objects.Any(o => o.Uses?.Any(u => u.Id == id) == true));
            if (!visits.IsSuccess) return Fail(visits.Error!);
            finalRules = finalRules with { Visits = visits.Value };
        }

        if (block["rules"] is JsonObject rw && rw["work"] is { } workNode) // #357: a conversa no posto de trabalho
        {
            var work = ParseWork(workNode, categories, KnownNeed, interactions);
            if (!work.IsSuccess) return Fail(work.Error!);
            finalRules = finalRules with { Work = work.Value };
        }

        if (block["rules"] is JsonObject rOut && rOut["outing"] is { } outingNode) // #378: a saída para ver gente
        {
            var outing = ParseOuting(outingNode);
            if (!outing.IsSuccess) return Fail(outing.Error!);
            finalRules = finalRules with { Outing = outing.Value };
        }

        if (block["rules"] is JsonObject rl && rl["leave"] is { } leaveNode) // #1450: quando afastar-se encerra a conversa
        {
            var leave = ParseLeave(leaveNode, categories, KnownNeed);
            if (!leave.IsSuccess) return Fail(leave.Error!);
            finalRules = finalRules with { Leave = leave.Value };
        }

        var dialogue = ParseDialogue(block["dialogue"], interactions, states); // #455: as falas da conversa do jogador
        if (!dialogue.IsSuccess) return Fail(dialogue.Error!);
        return Result<SocialCatalog?>.Ok(interactions.Count == 0 ? null : new SocialCatalog(finalRules, categories, interactions, states, mood.Value!, dialogue.Value));
    }

    private static Result<LeaveRules> ParseLeave(JsonNode node, List<SocialCategory> categories, Func<string, bool> knownNeed)
    {
        const string at = "Social.rules.leave";
        if (node is not JsonObject o) return Result<LeaveRules>.Fail($"{at}: {{distanceM, seconds, minds, effects, reactions}}");
        if (!Number(o["distanceM"], out var distance) || distance is < 2 or > 30) return Result<LeaveRules>.Fail($"{at}.distanceM: de 2 a 30 (metros entre os dois a partir dos quais já não conversam)");
        if (!Number(o["seconds"], out var seconds) || seconds is < 0 or > 60) return Result<LeaveRules>.Fail($"{at}.seconds: de 0 a 60 (segundos longe até a conversa acabar)");
        double stay = LeaveRules.Default.StayMin;
        if (o["stayMin"] is { } stayNode && (!Number(stayNode, out stay) || stay is < 0 or > 240)) return Result<LeaveRules>.Fail($"{at}.stayMin: de 0 a 240 (minutos que quem aceitou conversar fica parado ali)");
        var minds = ParseAccept(o["minds"], $"{at}.minds", categories, knownNeed);
        if (!minds.IsSuccess) return Result<LeaveRules>.Fail(minds.Error!);
        var effects = ParseSide(o["effects"], $"{at}.effects", knownNeed);
        if (!effects.IsSuccess) return Result<LeaveRules>.Fail(effects.Error!);
        if (o["reactions"] is not JsonArray { Count: > 0 } list) return Result<LeaveRules>.Fail($"{at}.reactions: ao menos uma {{below, text, hurts}}");
        var reactions = new List<LeaveReaction>();
        foreach (var item in list)
        {
            if (item is not JsonObject r || !Number(r["below"], out var below) || !Text(r["text"], out var text) || text.Length == 0 || reactions.Count > 0 && below <= reactions[^1].Below)
                return Result<LeaveRules>.Fail($"{at}.reactions[{reactions.Count}]: {{below (crescente), text, hurts}}");
            reactions.Add(new LeaveReaction(below, text, Flag(r["hurts"])));
        }

        return Result<LeaveRules>.Ok(new LeaveRules(distance, (int)seconds, minds.Value, effects.Value, reactions, (int)stay));
    }

    private static Result<OutingRules> ParseOuting(JsonNode node)
    {
        const string at = "Social.rules.outing";
        if (node is not JsonObject o) return Result<OutingRules>.Fail($"{at}: {{aloneGiveUpMin, emptyMemoryHours, emptyHourSpan, emptyFactor}}");
        if (!Number(o["aloneGiveUpMin"], out var giveUp) || giveUp is < 1 or > 240) return Result<OutingRules>.Fail($"{at}.aloneGiveUpMin: de 1 a 240 (minutos sem ninguém ao alcance até desistir e voltar para casa)");
        if (!Number(o["emptyMemoryHours"], out var memory) || memory is < 0 or > 24 * 60) return Result<OutingRules>.Fail($"{at}.emptyMemoryHours: de 0 a 1440 (horas que a pessoa lembra o lugar vazio)");
        if (!Number(o["emptyHourSpan"], out var span) || span is < 0 or > 12) return Result<OutingRules>.Fail($"{at}.emptyHourSpan: de 0 a 12 (horas para cada lado da hora em que achou o lugar vazio)");
        if (!Number(o["emptyFactor"], out var factor) || factor is < 0 or > 1) return Result<OutingRules>.Fail($"{at}.emptyFactor: de 0 a 1 (o quanto vale a vontade de ir ao lugar lembrado vazio)");
        double worth = 0;
        if (o["worthMin"] is { } worthNode && (!Number(worthNode, out worth) || worth is < 0 or > 240)) return Result<OutingRules>.Fail($"{at}.worthMin: de 0 a 240 (minutos que a saída precisa durar para valer a pena; 0 sem a regra)"); // #508
        return Result<OutingRules>.Ok(new OutingRules((int)giveUp, (int)memory, (int)span, factor, (int)worth));
    }

    private static Result<WorkTalkRules> ParseWork(JsonNode node, List<SocialCategory> categories, Func<string, bool> knownNeed, List<SocialInteractionDef> interactions)
    {
        const string at = "Social.rules.work";
        if (node is not JsonObject o || !Text(o["interaction"], out var interaction) || interactions.All(i => i.Id != interaction)) return Result<WorkTalkRules>.Fail($"{at}.interaction: id de Social.interactions (o que o par lembra da conversa)");
        if (!Number(o["cooldownMin"], out var cooldown) || cooldown is < 1 or > 1440) return Result<WorkTalkRules>.Fail($"{at}.cooldownMin: de 1 a 1440 (minutos entre duas conversas do mesmo par no trabalho)");
        if (!Number(o["pauseMin"], out var pause) || pause is < 0 or > 30) return Result<WorkTalkRules>.Fail($"{at}.pauseMin: de 0 a 30 (minutos que a conversa no balcão tira do tempo trabalhado de quem atende)");
        var want = ParseAccept(o["want"], $"{at}.want", categories, knownNeed);
        if (!want.IsSuccess) return Result<WorkTalkRules>.Fail(want.Error!);
        if (o["effects"] is null) return Result<WorkTalkRules>.Fail($"{at}.effects: {{actor, target}} (o que a conversa dá a cada um)");
        var effects = ParseEffects(o["effects"], $"{at}.effects", knownNeed);
        if (!effects.IsSuccess) return Result<WorkTalkRules>.Fail(effects.Error!);
        return Result<WorkTalkRules>.Ok(new WorkTalkRules(interaction, (int)cooldown, (int)pause, want.Value!, effects.Value!));
    }

    private static Result<VisitRules> ParseVisits(JsonNode? node, List<SocialCategory> categories, Func<string, bool> knownNeed, List<SocialInteractionDef> interactions, Func<string, bool> knownUse)
    {
        const string at = "Social.rules.visits";
        if (node is not JsonObject o) return Result<VisitRules>.Fail($"{at}: precisa ser um objeto");
        string need = o["need"]?.ToString() ?? "social";
        if (!knownNeed(need)) return Result<VisitRules>.Fail($"{at}.need: necessidade desconhecida");
        string stay = o["stayInteraction"]?.ToString() ?? "";
        if (stay.Length > 0 && interactions.All(i => i.Id != stay)) return Result<VisitRules>.Fail($"{at}.stayInteraction: '{stay}' não está em Social.interactions");
        var want = ParseAccept(o["want"], $"{at}.want", categories, knownNeed);
        if (!want.IsSuccess) return Result<VisitRules>.Fail(want.Error!);
        var welcome = ParseAccept(o["welcome"], $"{at}.welcome", categories, knownNeed);
        if (!welcome.IsSuccess) return Result<VisitRules>.Fail(welcome.Error!);
        var effects = new SocialEffects[4];
        string[] names = ["welcomed", "firstImpression", "turnedAway", "ignored"];
        for (int i = 0; i < names.Length; i++)
        {
            var parsed = ParseEffects(o[names[i]], $"{at}.{names[i]}", knownNeed);
            if (!parsed.IsSuccess) return Result<VisitRules>.Fail(parsed.Error!);
            effects[i] = parsed.Value!;
        }

        var texts = new Dictionary<string, string>();
        if (o["texts"] is JsonObject t)
            foreach (var (key, value) in t)
                if (value is JsonValue v && v.TryGetValue(out string? text) && text is not null) texts[key] = text;
        if (o["fromHour"] is not null || o["toHour"] is not null) return Result<VisitRules>.Fail($"{at}: fromHour/toHour saíram (#281): não há janela de horas; o costume de não visitar à noite é `custom.darkFactor`");
        VisitCustom? visitCustom = null;
        if (o["custom"] is JsonObject vc)
        {
            double dark = Opt(vc["darkFactor"], -1);
            if (dark is < 0 or > 1) return Result<VisitRules>.Fail($"{at}.custom.darkFactor: de 0 a 1 (a chance de visita no escuro, multiplicada)");
            double awake = Opt(vc["awakeMin"], 0);
            if (awake is < 0 or > 720) return Result<VisitRules>.Fail($"{at}.custom.awakeMin: de 0 a 720 (minutos de pé antes de visitar ou receber visita)");
            double dusk = Opt(vc["duskHours"], 0), near = Opt(vc["nearM"], 0);
            if (dusk is < 0 or > 12 || near is < 0 or > 1000) return Result<VisitRules>.Fail($"{at}.custom.duskHours/nearM: de 0 a 12 horas depois do pôr do sol e de 0 a 1000 metros (o começo da noite perto, para quem está só)");
            bool afterMeal = false;
            if (vc["afterMeal"] is not null && (vc["afterMeal"] is not JsonValue am || !am.TryGetValue(out afterMeal))) return Result<VisitRules>.Fail($"{at}.custom.afterMeal: verdadeiro ou falso (a visita espera a refeição da casa que está para começar)");
            visitCustom = new VisitCustom(dark, (int)awake, dusk, near, afterMeal);
        }
        SocialEffects? dismissed = null;
        if (o["dismissed"] is not null)
        {
            var parsedDismiss = ParseEffects(o["dismissed"], $"{at}.dismissed", knownNeed);
            if (!parsedDismiss.IsSuccess) return Result<VisitRules>.Fail(parsedDismiss.Error!);
            dismissed = parsedDismiss.Value;
        }

        VisitRetry? retry = null;
        if (o["retry"] is JsonObject ro)
        {
            if (ro["untilHour"] is not null) return Result<VisitRules>.Fail($"{at}.retry.untilHour saiu (#281): a visita insiste por maxTries e maxAgeHours, e quem tem sono pedindo cama não atende; não há hora do relógio");
            int after = (int)Opt(ro["afterMin"], 90), tries = (int)Opt(ro["maxTries"], 3), memory = (int)Opt(ro["memoryHours"], 24), maxAge = (int)Opt(ro["maxAgeHours"], 24);
            if (after is < 5 or > 720 || tries is < 1 or > 10 || memory is < 1 or > 240 || maxAge is < 1 or > 240) return Result<VisitRules>.Fail($"{at}.retry: afterMin 5-720, maxTries 1-10, memoryHours 1-240, maxAgeHours 1-240");
            retry = new VisitRetry(after, tries, memory, maxAge);
        }

        List<string>? cannot = null;
        if (o["cannotAnswer"] is JsonArray ca)
        {
            cannot = [];
            foreach (var item in ca)
            {
                if (item is not JsonValue cv || !cv.TryGetValue(out string? useId) || string.IsNullOrWhiteSpace(useId) || useId.Length > 40) return Result<VisitRules>.Fail($"{at}.cannotAnswer: lista de ids de uso (texto de até 40 caracteres)");
                if (!knownUse(useId)) return Result<VisitRules>.Fail($"{at}.cannotAnswer: o uso '{useId}' não existe em nenhum objeto do catálogo");
                cannot.Add(useId);
            }
        }

        int hostCheck = (int)Opt(o["hostCheckMin"], 0);
        if (hostCheck is < 0 or > 60) return Result<VisitRules>.Fail($"{at}.hostCheckMin: de 0 a 60 (a cada quantos minutos da estada a visita vê se quem a recebeu ainda está em casa e acordado; 0 desliga)");
        int slack = (int)Opt(o["slackMin"], 0);
        if (slack is < 0 or > 240) return Result<VisitRules>.Fail($"{at}.slackMin: de 0 a 240 (a folga, em minutos, que a visita inteira deixa antes do turno de quem vai e de quem recebe)");
        return Result<VisitRules>.Ok(new VisitRules(need, Opt(o["needBelow"], 75), Opt(o["minMood"], 0), Math.Max(0, (int)Opt(o["cooldownHours"], 20)),
            Math.Clamp(Opt(o["maxDistanceM"], 45), 1, 500), Math.Clamp(Opt(o["answerReachM"], 12), 1, 100), Math.Clamp((int)Opt(o["ringWaitMin"], 4), 1, 60), Math.Clamp((int)Opt(o["answerSec"], 12), 1, 600),
            Math.Clamp((int)Opt(o["stayMin"], 40), 1, 600), stay, want.Value!, welcome.Value!, effects[0], effects[1], effects[2], effects[3], texts, dismissed, retry, o["partnerAnswers"] is JsonValue pa && pa.TryGetValue(out bool partner) && partner, cannot, visitCustom, hostCheck, slack));
    }

    private static Result<SocialRules> ParseRules(JsonNode? node, Func<string, bool> knownNeed)
    {
        var o = node as JsonObject ?? new JsonObject();
        string need = o["initiateNeed"]?.ToString() ?? "social";
        if (!knownNeed(need)) return Result<SocialRules>.Fail("Social.rules.initiateNeed: necessidade desconhecida");
        var texts = new Dictionary<string, string>();
        if (o["texts"] is JsonObject t)
            foreach (var (key, value) in t)
                if (value is JsonValue v && v.TryGetValue(out string? text) && text is not null) texts[key] = text;
        return Result<SocialRules>.Ok(new SocialRules((int)Opt(o["adultYears"], 18), Opt(o["reachM"], 1.4), (int)Opt(o["cooldownMin"], 20), need,
            Opt(o["initiateBelow"], 45), Math.Max(5, (int)Opt(o["checkEveryMin"], 30)), Math.Max(1, (int)Opt(o["historyHours"], 6)), texts, Opt(o["spouseAffection"], 0), Opt(o["spouseTrust"], 0), Math.Clamp(Opt(o["approachM"], 8), 1, 30)));
    }

    private static Result<MoodDef> ParseMood(JsonNode? node, Func<string, bool> knownNeed)
    {
        if (node is null) return Result<MoodDef>.Ok(new MoodDef(40, [], [new MoodLabel(101, "Normal")]));
        if (node is not JsonObject o) return Result<MoodDef>.Fail("Social.mood: precisa ser um objeto");
        var needs = new List<MoodNeedTerm>();
        if (o["needs"] is JsonArray list)
            foreach (var item in list)
            {
                if (item is not JsonObject n || !Text(n["need"], out var id) || !knownNeed(id) || !Number(n["weight"], out var w))
                    return Result<MoodDef>.Fail("Social.mood.needs: {need (conhecida), weight}");
                needs.Add(new MoodNeedTerm(id, w));
            }

        var labels = new List<MoodLabel>();
        if (o["labels"] is JsonArray ls)
            foreach (var item in ls)
            {
                if (item is not JsonObject l || !Number(l["below"], out var below) || !Text(l["label"], out var label) || label.Length is 0 or > 24)
                    return Result<MoodDef>.Fail("Social.mood.labels: {below, label (1 a 24 caracteres)}");
                if (!Female(l, "labelFemale", out var labelFemale)) return Result<MoodDef>.Fail("Social.mood.labels.labelFemale: texto de 1 a 24 caracteres");
                labels.Add(new MoodLabel(below, label, labelFemale));
            }

        if (labels.Count == 0) labels.Add(new MoodLabel(101, "Normal"));
        MoodLabel? struck = null;
        MoodLook? look = null;
        if (o["struck"] is { } hit) // #1426
        {
            if (hit is not JsonObject h || !Text(h["label"], out var label) || label.Length is 0 or > 24 || !Female(h, "labelFemale", out var female) || !Number(h["minutes"], out var minutes) || minutes is not (> 0 and <= 1440))
                return Result<MoodDef>.Fail("Social.mood.struck: {minutes (até 1440), label (1 a 24 caracteres), labelFemale?}");
            struck = new MoodLabel(101, label, female);
            if (h["icon"] is not null || h["face"] is not null || h["color"] is not null)
            {
                if (!Text(h["icon"], out var icon) || !Text(h["face"], out var face) || !Text(h["color"], out var color)) return Result<MoodDef>.Fail("Social.mood.struck: icon, face e color vêm juntos");
                if (icon.Length is 0 or > 24) return Result<MoodDef>.Fail("Social.mood.struck.icon: de 1 a 24 caracteres");
                if (!MoodLoader.Faces.Contains(face)) return Result<MoodDef>.Fail($"Social.mood.struck.face: use {string.Join("|", MoodLoader.Faces)}");
                if (color.Length != 6 || !color.All(char.IsAsciiHexDigit)) return Result<MoodDef>.Fail("Social.mood.struck.color: seis dígitos de 0 a f");
                look = new MoodLook(icon, face, color);
            }
        }

        return Result<MoodDef>.Ok(new MoodDef(Opt(o["valenceWeight"], 40), needs, labels.OrderBy(l => l.Below).ToList()) { Struck = struck, StruckLook = look, StruckMinutes = struck is null ? 0 : Opt(o["struck"]!["minutes"], 0) });
    }

    private static Result<SocialInteractionDef> ParseInteraction(JsonNode? node, string at, List<SocialCategory> categories, List<RelationStateDef> states,
        Func<string, bool> knownNeed, IReadOnlyList<ObjectDescriptor> objects)
    {
        if (node is not JsonObject o || !Text(o["id"], out var id) || id.Length == 0 || id.Contains(':') || id.Contains('|')) return Result<SocialInteractionDef>.Fail($"{at}.id: texto obrigatório (sem ':' nem '|')");
        if (!Text(o["name"], out var name) || name.Length is 0 or > 40) return Result<SocialInteractionDef>.Fail($"{at}.name: texto de 1 a 40 caracteres");
        if (!Text(o["category"], out var category) || categories.All(c => c.Id != category)) return Result<SocialInteractionDef>.Fail($"{at}.category: use uma de Social.categories");
        SocialJoint? joint = null;
        if (o["joint"] is JsonObject j)
        {
            if (!Text(j["use"], out var use) || !Text(j["partnerUse"], out var partnerUse)) return Result<SocialInteractionDef>.Fail($"{at}.joint: {{use, partnerUse}}");
            foreach (var u in new[] { use, partnerUse })
                if (!objects.Any(d => d.Uses?.Any(x => x.Id == u) == true)) return Result<SocialInteractionDef>.Fail($"{at}.joint: nenhum objeto tem o uso '{u}'");
            List<string>? joins = null; // #300: os passatempos de que o convidado levanta para a atividade
            if (j["joins"] is not null)
            {
                if (j["joins"] is not JsonArray ja || ja.Count == 0) return Result<SocialInteractionDef>.Fail($"{at}.joint.joins: lista de usos");
                joins = [];
                foreach (var n in ja)
                {
                    if (!Text(n, out var u) || u.Length == 0) return Result<SocialInteractionDef>.Fail($"{at}.joint.joins: lista de ids de uso");
                    if (objects.Any(d => d.Uses?.Any(x => x.Id == u) == true)) joins.Add(u); // o uso de um móvel que o catálogo não tem (cenário enxuto, sem a estante) não alcança ninguém
                }
            }

            joint = new SocialJoint(use, partnerUse, joins);
        }
        else if (o["joint"] is not null) return Result<SocialInteractionDef>.Fail($"{at}.joint: precisa ser um objeto");

        double dur = Opt(o["durationSec"], 10);
        if (joint is null && dur is < 1 or > 3600) return Result<SocialInteractionDef>.Fail($"{at}.durationSec: de 1 a 3600 segundos de mundo");
        var requires = ParseRequire(o["requires"], at, states);
        if (!requires.IsSuccess) return Result<SocialInteractionDef>.Fail(requires.Error!);
        var accept = ParseAccept(o["accept"], at, categories, knownNeed);
        if (!accept.IsSuccess) return Result<SocialInteractionDef>.Fail(accept.Error!);
        var effects = ParseEffects(o["effects"], $"{at}.effects", knownNeed);
        if (!effects.IsSuccess) return Result<SocialInteractionDef>.Fail(effects.Error!);
        SocialEffects? refuse = null;
        if (o["onRefuse"] is not null)
        {
            var parsed = ParseEffects(o["onRefuse"], $"{at}.onRefuse", knownNeed);
            if (!parsed.IsSuccess) return Result<SocialInteractionDef>.Fail(parsed.Error!);
            refuse = parsed.Value;
        }

        SocialInitiative? initiative = null;
        if (o["initiative"] is JsonObject init)
        {
            string? need = init["need"]?.ToString();
            if (need is not null && !knownNeed(need)) return Result<SocialInteractionDef>.Fail($"{at}.initiative.need: necessidade desconhecida");
            SocialBedtime? bedtime = null; // #369: a vontade de propor na hora de deitar (base + termos, como a aceitação) e a espera pelo outro
            if (init["bedtime"] is not null)
            {
                if (joint is null) return Result<SocialInteractionDef>.Fail($"{at}.initiative.bedtime: só para atividade a dois (joint)");
                var parsed = ParseAccept(init["bedtime"], $"{at}.initiative.bedtime", categories, knownNeed);
                if (!parsed.IsSuccess) return Result<SocialInteractionDef>.Fail(parsed.Error!);
                double waitMin = Opt(init["bedtime"]!["waitMin"], 0);
                if (waitMin is < 0 or > 240) return Result<SocialInteractionDef>.Fail($"{at}.initiative.bedtime.waitMin: de 0 a 240 minutos");
                double bedBelow = Opt(init["bedtime"]!["below"], 100);
                if (bedBelow is <= 0 or > 100) return Result<SocialInteractionDef>.Fail($"{at}.initiative.bedtime.below: de 0 a 100");
                double bedMin = Opt(init["bedtime"]!["durationMin"], 0);
                if (bedMin is < 0 or > 240) return Result<SocialInteractionDef>.Fail($"{at}.initiative.bedtime.durationMin: de 0 a 240 minutos");
                double shortMin = Opt(init["bedtime"]!["shortMin"], bedMin);
                if (shortMin < 0 || shortMin > bedMin) return Result<SocialInteractionDef>.Fail($"{at}.initiative.bedtime.shortMin: de 0 a durationMin");
                bedtime = new SocialBedtime(parsed.Value!, waitMin, bedBelow, bedMin, shortMin);
            }

            initiative = new SocialInitiative(Opt(init["weight"], 1), init["toPlayer"] is null || Flag(init["toPlayer"]), need,
                init["below"] is null ? null : Opt(init["below"], 45), Opt(init["affectionMin"], 0), bedtime, Opt(init["faithMin"], 0), Flag(init["oncePerDay"]));
            if (initiative.FaithMin is < 0 or > 100) return Result<SocialInteractionDef>.Fail($"{at}.initiative.faithMin: de 0 a 100"); // #305
        }

        SocialGift? gift = null; // #305: a interação que usa um dom em quem está doente
        if (o["gift"] is { } giftNode)
        {
            if (joint is not null || Flag(o["compatibleWithUse"])) return Result<SocialInteractionDef>.Fail($"{at}.gift: não vale com joint nem com compatibleWithUse (as mãos pedem os dois de frente)");
            var parsed = ParseGift(giftNode, $"{at}.gift", categories, knownNeed);
            if (!parsed.IsSuccess) return Result<SocialInteractionDef>.Fail(parsed.Error!);
            gift = parsed.Value;
        }

        string? pose = o["pose"]?.ToString(), targetPose = o["targetPose"]?.ToString();
        if (pose is { Length: > 24 } || targetPose is { Length: > 24 }) return Result<SocialInteractionDef>.Fail($"{at}.pose: nome de até 24 caracteres");
        return Result<SocialInteractionDef>.Ok(new SocialInteractionDef(id, name, category, (int)dur, pose, targetPose ?? pose, requires.Value!, accept.Value!, effects.Value!,
            refuse, joint, initiative, o["accepted"]?.ToString(), o["refused"]?.ToString(), o["compatibleWithUse"] is not null && Flag(o["compatibleWithUse"]), gift));
    }

    private static Result<SocialGift> ParseGift(JsonNode node, string at, List<SocialCategory> categories, Func<string, bool> knownNeed)
    {
        if (node is not JsonObject o || !Text(o["power"], out var power) || power.Length == 0) return Result<SocialGift>.Fail($"{at}.power: id de Extraordinary.Descriptors obrigatório");
        if (!Text(o["by"], out var by) || by is not (SocialGift.Actor or SocialGift.Target)) return Result<SocialGift>.Fail($"{at}.by: {SocialGift.Actor} (quem tem o dom oferece) ou {SocialGift.Target} (o doente pede)");
        if (o["will"] is null) return Result<SocialGift>.Fail($"{at}.will: {{base, terms}} obrigatório (a vontade de quem começa)");
        var will = ParseAccept(o["will"], $"{at}.will", categories, knownNeed);
        if (!will.IsSuccess) return Result<SocialGift>.Fail(will.Error!);
        if (!Number(o["feltAbove"], out var felt) || felt is < 0 or > 100) return Result<SocialGift>.Fail($"{at}.feltAbove: de 0 a 100 (o peso da doença a partir do qual alguém oferece ou pede)");
        double visit = 0;
        if (o["visitM"] is { } visitNode && (by != SocialGift.Target || !Number(visitNode, out visit) || visit is < 0 or > 2000)) return Result<SocialGift>.Fail($"{at}.visitM: de 0 a 2000 metros (só com by {SocialGift.Target})");
        var texts = new Dictionary<string, string>();
        foreach (var key in SocialGift.TextKeys)
            if (o["texts"] is not JsonObject t || !Text(t[key], out var text) || text.Length is 0 or > 120) return Result<SocialGift>.Fail($"{at}.texts.{key}: frase de 1 a 120 caracteres");
            else texts[key] = text;
        return Result<SocialGift>.Ok(new SocialGift(power, by, will.Value!, felt, visit, texts));
    }

    private static Result<SocialRequire> ParseRequire(JsonNode? node, string at, List<RelationStateDef> states)
    {
        if (node is null) return Result<SocialRequire>.Ok(new SocialRequire());
        if (node is not JsonObject o) return Result<SocialRequire>.Fail($"{at}.requires: precisa ser um objeto");
        List<string>? list = null;
        if (o["states"] is JsonArray arr)
        {
            list = [];
            foreach (var item in arr)
            {
                string s = item?.ToString() ?? "";
                if (states.All(x => x.Id != s)) return Result<SocialRequire>.Fail($"{at}.requires.states: '{s}' não está em Social.states");
                list.Add(s);
            }
        }

        return Result<SocialRequire>.Ok(new SocialRequire(Opt(o["affectionMin"], 0), Opt(o["trustMin"], 0), list, Flag(o["adultsOnly"]), o["reason"]?.ToString()));
    }

    private static Result<SocialAccept> ParseAccept(JsonNode? node, string at, List<SocialCategory> categories, Func<string, bool> knownNeed)
    {
        if (node is null) return Result<SocialAccept>.Ok(new SocialAccept(100, []));
        if (node is not JsonObject o) return Result<SocialAccept>.Fail($"{at}.accept: precisa ser um objeto");
        var terms = new List<SocialTerm>();
        if (o["terms"] is JsonArray arr)
            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i] is not JsonObject t || !Text(t["of"], out var of) || !Number(t["weight"], out var weight))
                    return Result<SocialAccept>.Fail($"{at}.accept.terms[{i}]: {{of, weight, from?, reason?}}");
                if (!ValidSource(of, categories, knownNeed)) return Result<SocialAccept>.Fail($"{at}.accept.terms[{i}].of: '{of}' desconhecido");
                terms.Add(new SocialTerm(of, weight, Opt(t["from"], 50), t["reason"]?.ToString()));
            }

        return Result<SocialAccept>.Ok(new SocialAccept(Opt(o["base"], 50), terms, o["refuseReason"]?.ToString()));
    }

    private static bool ValidSource(string of, List<SocialCategory> categories, Func<string, bool> knownNeed)
    {
        var parts = of.Split('.');
        if (parts.Length == 2 && parts[0] == "relation") return parts[1] is "affection" or "trust" or "respect";
        if (parts.Length == 2 && parts[1] == "mood") return parts[0] is "actor" or "target";
        if (parts.Length == 2 && parts[1] == "faith") return parts[0] is "actor" or "target"; // #305
        if (parts.Length == 2 && parts[1] == "slack") return parts[0] is "actor" or "target"; // #393: a folga (horas) até o compromisso depois da noite inteira
        if (parts.Length == 3 && parts[0] is "actor" or "target" && parts[1] == "need") return knownNeed(parts[2]);
        if (parts.Length == 3 && parts[0] is "actor" or "target" && parts[1] == "trait") return Traits.Contains(parts[2]); // #272: a personalidade de quem visita também pesa
        if (parts.Length == 2 && parts[0] == "mine") return parts[1] is "affection" or "trust"; // #272: o que quem começa sente pelo alvo
        if (parts.Length == 2 && parts[0] == "recent") return categories.Any(c => c.Id == parts[1]);
        if (parts.Length == 3 && parts[0] == "recent") return categories.Any(c => c.Id == parts[1]) && int.TryParse(parts[2], out int w) && w > 0; // #268: recent.{categoria}.{minutos}
        if (parts.Length == 2 && parts[0] == "again") return int.TryParse(parts[1], out int m) && m > 0; // #268: de novo a mesma interação, dentro de {minutos}
        if (parts.Length == 3 && parts[0] is "actor" or "target" && parts[1] == "moment") return parts[2].Length > 0; // #268: vive o momento (a briga que dura)
        return false;
    }

    private static Result<SocialEffects> ParseEffects(JsonNode? node, string at, Func<string, bool> knownNeed)
    {
        if (node is null) return Result<SocialEffects>.Ok(new SocialEffects(new SocialSide(), new SocialSide()));
        if (node is not JsonObject o) return Result<SocialEffects>.Fail($"{at}: precisa ser um objeto");
        var actor = ParseSide(o["actor"], $"{at}.actor", knownNeed);
        if (!actor.IsSuccess) return Result<SocialEffects>.Fail(actor.Error!);
        var target = ParseSide(o["target"], $"{at}.target", knownNeed);
        if (!target.IsSuccess) return Result<SocialEffects>.Fail(target.Error!);
        return Result<SocialEffects>.Ok(new SocialEffects(actor.Value!, target.Value!));
    }

    private static Result<SocialSide> ParseSide(JsonNode? node, string at, Func<string, bool> knownNeed)
    {
        if (node is null) return Result<SocialSide>.Ok(new SocialSide());
        if (node is not JsonObject o) return Result<SocialSide>.Fail($"{at}: precisa ser um objeto");
        var needs = new List<SocialNeedShift>();
        if (o["needs"] is JsonObject shifts)
            foreach (var (need, amount) in shifts)
            {
                if (!knownNeed(need) || !Number(amount, out var value)) return Result<SocialSide>.Fail($"{at}.needs.{need}: necessidade desconhecida ou valor inválido");
                needs.Add(new SocialNeedShift(need, value));
            }

        Dictionary<string, double>? mood = null;
        if (o["mood"] is JsonObject m)
        {
            mood = [];
            foreach (var (key, value) in m)
            {
                if (!MoodKeys.Contains(key) || !Number(value, out var v) || v is < 0 or > 1) return Result<SocialSide>.Fail($"{at}.mood.{key}: use {string.Join("|", MoodKeys)} de 0 a 1");
                mood[key] = v;
            }
        }

        return Result<SocialSide>.Ok(new SocialSide(Opt(o["affection"], 0), Opt(o["trust"], 0), Opt(o["respect"], 0), needs.Count > 0 ? needs : null, mood, (int)Opt(o["salience"], 0)));
    }

    private static Result<SocialCatalog?> Fail(string error) => Result<SocialCatalog?>.Fail(error);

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

    private static double Opt(JsonNode? node, double fallback) => node is not null && Number(node, out var v) ? v : fallback;

    private static bool Flag(JsonNode? node) => node is JsonValue v && v.TryGetValue(out bool b) && b;

    /// <summary>#534: a forma feminina opcional de um rótulo ("Tranquila", "Amigas"); ausente vale nulo, presente tem de ter 1 a 24 caracteres.</summary>
    private static bool Female(JsonObject o, string key, out string? value)
    {
        value = null;
        if (o[key] is null) return true;
        if (!Text(o[key], out var text) || text.Length is 0 or > 24) return false;
        value = text;
        return true;
    }
}
