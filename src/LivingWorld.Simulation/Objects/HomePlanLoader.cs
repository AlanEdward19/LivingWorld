using System.Text.Json.Nodes;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Objects;

/// <summary>#277/#278: lê o bloco <c>DayPlan</c> (hábitos, antecipação, metas de gasto, textos) com o caminho do campo em cada erro: campo de tipo errado, número fora da faixa, necessidade desconhecida e referência a móvel que a loja não tem
/// recusam o cenário com a mensagem (nada some em silêncio nem estoura). O móvel citado é conferido por <see cref="CheckItems"/> quando o catálogo de compra já está lido.</summary>
public static partial class HomePlanLoader
{
    private static readonly string[] ClauseKinds = ["need", "owns", "spouse", "mood", "trait", "unemployed", "employed", "moment", "workingAge", "mark", "laundry", "outerDue", "needed", "stock", "spared", "broken", "beauty", "aspiration", "worn", "faith", "weekday", "hour"]; // #305: faith/weekday/hour; #299: broken/beauty/aspiration são de FurnitureLack; #424: worn também; #297: stock
    private static readonly string[] TextKeys = ["anticipated", "bought", "placed", "oldSold", "oldBroken", "nowhere", "habit", "pastime", "saving", "helped", "noiseWoke", "noiseWokeAnon", "knocked", "idleLeave", "idleShift", "idleMeal", "idleRest", "idleOut"];
    private const string Root = "DayPlan";

    public static Result<NeedPlan?> Parse(JsonNode node, Func<string, bool> knownNeed)
    {
        if (node is not JsonObject o) return Fail($"{Root}: precisa ser um objeto");
        var habits = new List<PlanHabit>();
        if (o["habits"] is { } habitsNode && habitsNode is not JsonArray) return Fail($"{Root}.habits: precisa ser uma lista");
        if (o["habits"] is JsonArray ha)
            for (int i = 0; i < ha.Count; i++)
            {
                string at = $"{Root}.habits[{i}]";
                if (ha[i] is JsonObject old && (old["from"] is not null || old["to"] is not null)) return Fail($"{at}: from/to saíram (#281): a janela abre afterWakeMin depois do acordar da pessoa e dura spanMin");
                if (ha[i] is not JsonObject h || !Text(h["id"], out var id) || id.Length is 0 or > 32 || !Text(h["name"], out var name) || name.Length is 0 or > 40
                    || !Text(h["need"], out var need) || !knownNeed(need) || !Number(h["afterWakeMin"], out var afterWake) || afterWake is < 0 or > 1440 || !Number(h["spanMin"], out var span) || span is < 10 or > 720
                    || !Number(h["below"], out var below) || below is < 0 or > 100)
                    return Fail($"{at}: {{id (até 32), name (até 40), need (conhecida), afterWakeMin 0-1440 (depois do acordar), spanMin 10-720 (duração da janela), below 0-100}}");
                if (habits.Any(x => x.Id == id)) return Fail($"{at}.id: '{id}' repetido");
                double shift = 0, off = 0, together = 0, wait = 0, joinEarly = 0;
                if (h["shiftMin"] is not null && (!Number(h["shiftMin"], out shift) || shift is < 0 or > 180)) return Fail($"{at}.shiftMin: minutos de 0 a 180");
                if (h["dayOffMin"] is not null && (!Number(h["dayOffMin"], out off) || off is < 0 or > 360)) return Fail($"{at}.dayOffMin: minutos de 0 a 360");
                if (h["together"] is not null && (!Number(h["together"], out together) || together is < 0 or > 50)) return Fail($"{at}.together: pontos de 0 a 50");
                if (h["joinEarlyMin"] is not null && (!Number(h["joinEarlyMin"], out joinEarly) || joinEarly is < 0 or > 240)) return Fail($"{at}.joinEarlyMin: minutos de 0 a 240");
                if (h["waitMin"] is not null && (!Number(h["waitMin"], out wait) || wait is < 0 or > 180)) return Fail($"{at}.waitMin: minutos de 0 a 180");
                var traits = Traits(h["traits"], $"{at}.traits", out var error);
                if (error is not null) return Fail(error);
                HabitCustom? custom = null;
                if (h["custom"] is { } cuNode)
                {
                    if (cuNode is not JsonObject cu || !Number(cu["hour"], out var cuHour) || cuHour is < 0 or >= 24 || !Number(cu["pull"], out var cuPull) || cuPull is < 0 or > 1)
                        return Fail($"{at}.custom: {{hour 0-24 (a hora do costume), pull 0-1 (o quanto puxa a janela)}}");
                    custom = new HabitCustom(cuHour, cuPull);
                }

                habits.Add(new PlanHabit(id, name, need, afterWake, span, below, (int)shift, (int)off, traits, together, (int)wait, (int)joinEarly, custom));
            }

        double jitter = 0, habitRetry = 20, dayShare = 0.3333;
        if (o["jitterMin"] is not null && (!Number(o["jitterMin"], out jitter) || jitter is < 0 or > 120)) return Fail($"{Root}.jitterMin: minutos de 0 a 120");
        if (o["habitRetryMin"] is not null && (!Number(o["habitRetryMin"], out habitRetry) || habitRetry is < 1 or > 180)) return Fail($"{Root}.habitRetryMin: minutos de 1 a 180");
        double togetherWindow = 15;
        if (o["togetherWindowMin"] is not null && (!Number(o["togetherWindowMin"], out togetherWindow) || togetherWindow is < 1 or > 180)) return Fail($"{Root}.togetherWindowMin: minutos de 1 a 180 (quanto tempo depois de o cônjuge começar a refeição ainda se come junto)");
        if (o["dayJitterShare"] is not null && (!Number(o["dayJitterShare"], out dayShare) || dayShare is < 0 or > 1)) return Fail($"{Root}.dayJitterShare: fração de 0 a 1");

        IReadOnlyList<string>? careDuring = null;
        if (o["careDuring"] is { } cd)
        {
            if (cd is not JsonArray ca) return Fail($"{Root}.careDuring: lista de nomes de ação do motor (Work, Idle...)");
            var list = new List<string>();
            foreach (var a in ca)
                if (!Text(a, out var name) || !Enum.TryParse<LivingWorld.Domain.Behavior.ActionType>(name, out _)) return Fail($"{Root}.careDuring: '{a}' não é ação do motor");
                else list.Add(name);
            careDuring = list;
        }

        PlanAnticipate? anticipate = null;
        if (o["anticipate"] is { } anNode)
        {
            if (anNode is not JsonObject an || !Number(an["leadMin"], out var lead) || lead is < 5 or > 360 || an["margin"] is not JsonObject margins)
                return Fail($"{Root}.anticipate: {{leadMin 5-360, margin:{{necessidade: nível mínimo na volta}}}}");
            var map = new Dictionary<string, double>();
            foreach (var (key, value) in margins)
                if (!knownNeed(key) || !Number(value, out var level) || level is < 0 or > 100) return Fail($"{Root}.anticipate.margin.{key}: necessidade conhecida com nível de 0 a 100");
                else map[key] = level;
            anticipate = new PlanAnticipate((int)lead, map);
        }

        PlanWake? wake = null;
        if (o["wake"] is { } wkNode)
        {
            if (wkNode is not JsonObject wk || !Number(wk["reBedBelow"], out var reBed) || reBed is < 0 or > 100 || !Number(wk["dozeWithinMin"], out var doze) || doze is < 0 or > 480)
                return Fail($"{Root}.wake: {{reBedBelow 0-100 (o sono abaixo do qual volta à cama), dozeWithinMin 0-480 (quanto antes da hora de levantar ainda dormita deitado), dozeInDark?, shiftMin?, traits?}}");
            bool inDark = wk["dozeInDark"] is not JsonValue dv || !dv.TryGetValue(out bool dark) || dark;
            double wshift = 0;
            if (wk["shiftMin"] is not null && (!Number(wk["shiftMin"], out wshift) || wshift is < 0 or > 240)) return Fail($"{Root}.wake.shiftMin: minutos de 0 a 240");
            double prep = 0;
            if (wk["prepMin"] is not null && (!Number(wk["prepMin"], out prep) || prep is < 0 or > 240)) return Fail($"{Root}.wake.prepMin: minutos de 0 a 240");
            var wtraits = Traits(wk["traits"], $"{Root}.wake.traits", out var wakeError);
            if (wakeError is not null) return Fail(wakeError);
            double mateUp = 180;
            if (wk["mateUpWithinMin"] is not null && (!Number(wk["mateUpWithinMin"], out mateUp) || mateUp is < 0 or > 1440)) return Fail($"{Root}.wake.mateUpWithinMin: minutos de 0 a 1440 (o cônjuge de pé só levanta quem descansou se ele se levantou há menos que isto)");
            double backToBed = 120;
            if (wk["backToBedMin"] is not null && (!Number(wk["backToBedMin"], out backToBed) || backToBed is < 0 or > 1440)) return Fail($"{Root}.wake.backToBedMin: minutos de 0 a 1440 (quem o barulho acordou ainda cansado volta à cama dentro deste tempo)");
            PlanNight? night = null;
            if (wk["night"] is { } nNode)
            {
                if (nNode is not JsonObject nt || nt["lines"] is not JsonObject nLines || !Number(nt["maxMin"], out var nMax) || nMax is < 1 or > 60)
                    return Fail($"{Root}.wake.night: {{lines {{necessidade: nível 0-100}}, maxMin 1-60 (o uso mais longo que a madrugada aceita)}}");
                var lines = new Dictionary<string, double>(StringComparer.Ordinal);
                foreach (var (key, value) in nLines)
                {
                    if (!knownNeed(key) || !Number(value, out var level) || level is < 0 or > 100) return Fail($"{Root}.wake.night.lines.{key}: necessidade conhecida com nível de 0 a 100");
                    lines[key] = level;
                }

                night = new PlanNight(lines, (int)nMax);
            }

            wake = new PlanWake(reBed, (int)doze, inDark, (int)wshift, wtraits, (int)prep, (int)mateUp, (int)backToBed, night);
        }

        var marks = new List<PlanMark>();
        if (o["marks"] is { } mkNode)
        {
            if (mkNode is not JsonArray ma) return Fail($"{Root}.marks: precisa ser uma lista");
            for (int i = 0; i < ma.Count; i++)
            {
                string at = $"{Root}.marks[{i}]";
                if (ma[i] is not JsonObject m || !Text(m["id"], out var id) || id.Length is 0 or > 32 || !Uses(m["setOnUse"], out var set) || !Uses(m["clearOnUse"], out var clear) || set.Count + clear.Count == 0)
                    return Fail($"{at}: {{id (até 32), setOnUse[] e clearOnUse[] (ids de uso do catálogo, ao menos um)}}");
                if (marks.Any(x => x.Id == id)) return Fail($"{at}.id: '{id}' repetido");
                marks.Add(new PlanMark(id, set, clear));
            }
        }

        PlanRhythm? rhythm = null;
        if (o["rhythm"] is { } rhNode)
        {
            var parsed = Rhythm(rhNode);
            if (!parsed.IsSuccess) return Fail(parsed.Error!);
            rhythm = parsed.Value;
        }

        if (rhythm is null && (habits.Count > 0 || o["goals"] is not null))
            return Fail($"{Root}.rhythm: obrigatório com habits ou goals (#281): a janela do hábito e a hora das compras seguem o acordar da pessoa, não o relógio");

        PlanGoals? goals = null;
        if (o["goals"] is { } goNode)
        {
            if (goNode is not JsonObject go || !Number(go["reserve"], out var reserve) || reserve < 0 || go["items"] is not JsonArray ia)
                return Fail($"{Root}.goals: {{reserve >= 0 (a folga além das contas), items[]}} (a hora das compras vem de rhythm.reviewAfterAwakeMin)");
            double help = 0, small = 0, saveDays = 14, pending = 1, recheck = 30, shopRecheck = 60, place = 1, placeRetry = 20, minAge = 18, scale = 100, ahead = 7, wishGap = 0;
            if (!Opt(go, "maxPending", 1, 10, ref pending, $"{Root}.goals.maxPending: de 1 a 10", out var e1)) return Fail(e1!);
            if (go["checkHour"] is not null || go["windowHours"] is not null) return Fail($"{Root}.goals: checkHour/windowHours saíram (#281): a hora de rever vem de rhythm.reviewAfterAwakeMin");
            if (!Opt(go, "recheckMin", 1, 240, ref recheck, $"{Root}.goals.recheckMin: minutos de 1 a 240", out var e3)) return Fail(e3!);
            if (!Opt(go, "shopRecheckMin", 1, 720, ref shopRecheck, $"{Root}.goals.shopRecheckMin: minutos de 1 a 720", out var e4)) return Fail(e4!);
            if (!Opt(go, "placeMin", 1, 240, ref place, $"{Root}.goals.placeMin: minutos de 1 a 240", out var e5)) return Fail(e5!);
            if (!Opt(go, "placeRetryMin", 1, 720, ref placeRetry, $"{Root}.goals.placeRetryMin: minutos de 1 a 720", out var e6)) return Fail(e6!);
            if (!Opt(go, "minAgeYears", 0, 120, ref minAge, $"{Root}.goals.minAgeYears: anos de 0 a 120", out var e7)) return Fail(e7!);
            if (!Opt(go, "traitScale", 0, 1000, ref scale, $"{Root}.goals.traitScale: pontos de 0 a 1000", out var e8)) return Fail(e8!);
            if (!Opt(go, "billsAheadDays", 0, 60, ref ahead, $"{Root}.goals.billsAheadDays: dias de 0 a 60", out var e9)) return Fail(e9!);
            if (!Opt(go, "helpShare", 0, 1, ref help, $"{Root}.goals.helpShare: fração de 0 a 1", out var e10)) return Fail(e10!);
            if (!Opt(go, "saveDays", 1, 120, ref saveDays, $"{Root}.goals.saveDays: dias de 1 a 120", out var e11)) return Fail(e11!);
            if (!Opt(go, "smallShare", 0, 1, ref small, $"{Root}.goals.smallShare: fração de 0 a 1 do preço da meta guardada", out var e12)) return Fail(e12!);
            if (!Opt(go, "wishGapDays", 0, 60, ref wishGap, $"{Root}.goals.wishGapDays: dias de 0 a 60 sem compra antes de um desejo sem falta sentida", out var e13)) return Fail(e13!);
            GoalIncome? income = null;
            if (go["income"] is { } inNode) // #350 (AD-309): a comida até a próxima renda e a poupança de quem vive de renda fixa
            {
                const string ia2 = Root + ".goals.income";
                double food = 1, keep = 0, perYear = 0;
                if (inNode is not JsonObject io) return Fail($"{ia2}: {{foodShare?, fixedKeep?, fixedTraits?, fixedPerYear?}}");
                if (!Opt(io, "foodShare", 0, 2, ref food, $"{ia2}.foodShare: fração de 0 a 2 da comida prevista até a renda", out var ei1)) return Fail(ei1!);
                if (!Opt(io, "fixedKeep", 0, 2, ref keep, $"{ia2}.fixedKeep: fração de 0 a 2 da renda fixa de cada pagamento", out var ei2)) return Fail(ei2!);
                if (!Opt(io, "fixedPerYear", 0, 1, ref perYear, $"{ia2}.fixedPerYear: peso de 0 a 1 por ano acima da idade da aposentadoria", out var ei3)) return Fail(ei3!);
                var fixedTraits = Traits(io["fixedTraits"], $"{ia2}.fixedTraits", out var eit);
                if (eit is not null) return Fail(eit);
                income = new GoalIncome(food, keep, fixedTraits, perYear);
            }

            GoalBurnt? burnt = null;
            if (go["burnt"] is { } buNode) // #745: repor o que o fogo levou
            {
                if (buNode is not JsonObject bo || !Number(bo["chance"], out var often) || often is < 0 or > 100 || !Text(bo["reason"], out var because) || because.Length is 0 or > 160)
                    return Fail($"{Root}.goals.burnt: {{chance 0-100, reason (até 160)}}");
                burnt = new GoalBurnt(often, because);
            }

            var items = new List<PlanGoal>();
            for (int i = 0; i < ia.Count; i++)
            {
                string at = $"{Root}.goals.items[{i}]";
                if (ia[i] is not JsonObject g || !Text(g["id"], out var id) || id.Length is 0 or > 32 || !Text(g["buy"], out var buy) || buy.Length == 0 || !Text(g["reason"], out var reason) || reason.Length is 0 or > 160
                    || !Number(g["chance"], out var chance) || chance is < 0 or > 100 || g["when"] is not JsonArray wa)
                    return Fail($"{at}: {{id (até 32), buy (móvel da loja), reason (até 160), chance 0-100, when[]}}");
                if (items.Any(x => x.Id == id)) return Fail($"{at}.id: '{id}' repetido");
                var clauses = Clauses(wa, at, knownNeed, marks, out var clauseError);
                if (clauses is null) return Fail(clauseError!);
                var traits = Traits(g["traits"], $"{at}.traits", out var error);
                if (error is not null) return Fail(error);
                if (!OptText(g, "replaces", at, out var replaces, out var et) || !OptText(g, "gift", at, out var gift, out et) || !OptText(g, "room", at, out var room, out et)) return Fail(et!);
                bool save = false;
                if (g["save"] is not null)
                {
                    if (g["save"] is not JsonValue sv || !sv.TryGetValue(out save)) return Fail($"{at}.save: verdadeiro ou falso");
                }

                items.Add(new PlanGoal(id, buy, reason, chance, clauses, traits, replaces, gift, room, save));
            }

            goals = new PlanGoals(reserve, (int)pending, items, (int)recheck, (int)shopRecheck, (int)place, (int)placeRetry, (int)minAge, scale, (int)ahead, help, (int)saveDays, small, income, (int)wishGap, burnt);
        }

        PlanPastimes? pastimes = null;
        if (o["pastimes"] is { } paNode)
        {
            if (paNode is not JsonObject pa || !Number(pa["checkMin"], out var pcheck) || pcheck is < 1 or > 720 || pa["items"] is not JsonArray pia)
                return Fail($"{Root}.pastimes: {{checkMin 1-720, items[]}} (sem janela de horas: #281)");
            if (pa["from"] is not null || pa["to"] is not null) return Fail($"{Root}.pastimes: from/to saíram (#281): a tarde livre vale a quem está desperto, em casa e sem sono pedindo cama");
            double slack = 120, applyAfter = 1, pastimeAge = 16;
            if (!Opt(pa, "leaveSlackMin", 0, 720, ref slack, $"{Root}.pastimes.leaveSlackMin: minutos de 0 a 720", out var pe1)) return Fail(pe1!);
            if (!Opt(pa, "minAgeYears", 0, 120, ref pastimeAge, $"{Root}.pastimes.minAgeYears: anos de 0 a 120", out var pe2)) return Fail(pe2!);
            if (pa["applyAfterSearch"] is not null)
            {
                if (pa["applyAfterSearch"] is not JsonValue av || !av.TryGetValue(out bool flag)) return Fail($"{Root}.pastimes.applyAfterSearch: verdadeiro ou falso");
                applyAfter = flag ? 1 : 0;
            }
            var pitems = new List<PlanPastime>();
            for (int i = 0; i < pia.Count; i++)
            {
                string at = $"{Root}.pastimes.items[{i}]";
                if (pia[i] is not JsonObject g || !Text(g["id"], out var id) || id.Length is 0 or > 32 || !Number(g["weight"], out var weight) || weight is < 0 or > 1000 || g["when"] is not JsonArray wa)
                    return Fail($"{at}: {{id (até 32), use (uso do catálogo), weight 0-1000, when[]}}");
                string kind = "use";
                if (g["kind"] is not null && (!Text(g["kind"], out kind!) || kind is not ("use" or "talk" or "visit" or "laundry" or "outing"))) return Fail($"{at}.kind: use, talk, visit, laundry ou outing"); // #297: outing = a saída de casa (caminhar, a praça, olhar a loja) // #316: laundry = o uso de lavar do bloco Clothes que a casa tiver (a máquina, senão o tanque)
                string use = "";
                if (kind == "use" && (!Text(g["use"], out use!) || use.Length == 0)) return Fail($"{at}.use: uso do catálogo de objetos");
                string? pname = null;
                if (g["name"] is not null && (!Text(g["name"], out pname) || pname!.Length is 0 or > 40)) return Fail($"{at}.name: texto de até 40 caracteres");
                if (pitems.Any(x => x.Id == id)) return Fail($"{at}.id: '{id}' repetido");
                var clauses = Clauses(wa, at, knownNeed, marks, out var ce);
                if (clauses is null) return Fail(ce!);
                string? need = null;
                double perDeficit = 0;
                if (g["need"] is not null && (!Text(g["need"], out var pn) || !knownNeed(pn))) return Fail($"{at}.need: necessidade conhecida");
                else if (g["need"] is not null) need = ((JsonValue)g["need"]!).GetValue<string>();
                if (g["perDeficit"] is not null && (!Number(g["perDeficit"], out perDeficit) || perDeficit is < 0 or > 100)) return Fail($"{at}.perDeficit: de 0 a 100");
                bool once = false;
                if (g["oncePerDay"] is not null && (g["oncePerDay"] is not JsonValue ov || !ov.TryGetValue(out once))) return Fail($"{at}.oncePerDay: verdadeiro ou falso");
                int sessionMin = 0, sessionMax = 0;
                if (g["sessionMin"] is not null)
                {
                    if (kind != "use" || g["sessionMin"] is not JsonArray sa || sa.Count != 2 || !Number(sa[0], out var smin) || !Number(sa[1], out var smax) || smin < 1 || smax < smin || smax > 480 || smin != Math.Floor(smin) || smax != Math.Floor(smax))
                        return Fail($"{at}.sessionMin: [mínimo, máximo] em minutos inteiros de 1 a 480 (só no passatempo de uso)");
                    (sessionMin, sessionMax) = ((int)smin, (int)smax);
                }

                bool afterSession = false;
                if (g["afterSession"] is not null && (g["afterSession"] is not JsonValue asv || !asv.TryGetValue(out afterSession))) return Fail($"{at}.afterSession: verdadeiro ou falso");
                bool afterMeal = false;
                if (g["afterMeal"] is not null && (g["afterMeal"] is not JsonValue amv || !amv.TryGetValue(out afterMeal))) return Fail($"{at}.afterMeal: verdadeiro ou falso");
                double readyWithin = 0; // #397: a comida pronta há menos que isto segura o afazer depois da refeição
                if (g["readyWithinMin"] is not null && (!afterMeal || !Number(g["readyWithinMin"], out readyWithin) || readyWithin is < 0 or > 600)) return Fail($"{at}.readyWithinMin: de 0 a 600 minutos (só com afterMeal)");
                string? invite = null; // #300: a atividade a dois para a qual a pessoa chama o cônjuge antes de começar sozinha
                if (g["invite"] is not null && (kind != "use" || !Text(g["invite"], out invite) || invite!.Length == 0)) return Fail($"{at}.invite: id da interação conjunta do catálogo social (só no passatempo de uso)");
                PlanLonely? lonely = null; // #357: sem companhia em casa e com a necessidade abaixo da linha, a visita pesa mais e a escolha do plano decide
                if (g["lonely"] is not null)
                {
                    if (kind != "visit" || need is null || g["lonely"] is not JsonObject lo || !Number(lo["below"], out var lb) || lb is < 0 or > 100 || !Number(lo["perDeficit"], out var lp) || lp is < 0 or > 100)
                        return Fail($"{at}.lonely: {{below 0-100, perDeficit 0-100}} (só no passatempo visit, com need)");
                    lonely = new PlanLonely(lb, lp);
                }

                if (!ParseTaste(g["taste"], $"{at}.taste", out var taste, out var te)) return Fail(te!); // #297: o gosto pelo caráter, pela aspiração e pela prática
                PlanOuting? outing = null;
                if (kind == "outing" && !ParseOuting(g["outing"], $"{at}.outing", knownNeed, out outing, out var oe)) return Fail(oe!);
                if (kind != "outing" && g["outing"] is not null) return Fail($"{at}.outing: só no passatempo outing");
                pitems.Add(new PlanPastime(id, use, weight, clauses, need, perDeficit, kind, pname, once, sessionMin, sessionMax, afterSession, invite, lonely, afterMeal, (int)readyWithin, taste, outing));
            }

            double sessionWeight = 0;
            if (!Opt(pa, "sessionWeight", 0, 1000, ref sessionWeight, $"{Root}.pastimes.sessionWeight: peso de 0 a 1000", out var pe3)) return Fail(pe3!);
            double settleWeight = 0;
            if (!Opt(pa, "settleWeight", 0, 1000, ref settleWeight, $"{Root}.pastimes.settleWeight: peso de 0 a 1000", out var pe4)) return Fail(pe4!);
            if (!ParseSkillNames(pa["skills"], $"{Root}.pastimes.skills", out var skillNames, out var se)) return Fail(se!);
            bool settleDark = false;
            if (pa["settleDark"] is not null && (pa["settleDark"] is not JsonValue sd || !sd.TryGetValue(out settleDark))) return Fail($"{Root}.pastimes.settleDark: verdadeiro ou falso (a acomodação em mais um episódio só no escuro)");
            pastimes = new PlanPastimes((int)pcheck, pitems, (int)slack, applyAfter > 0, (int)pastimeAge, sessionWeight, settleWeight, skillNames, settleDark);
        }

        Dictionary<string, string>? texts = null;
        if (o["texts"] is { } tx)
        {
            if (tx is not JsonObject to) return Fail($"{Root}.texts: objeto {{chave: frase}}");
            texts = [];
            foreach (var (key, value) in to)
                if (!TextKeys.Contains(key) || !Text(value, out var phrase) || phrase.Length is 0 or > 200) return Fail($"{Root}.texts.{key}: chave de {string.Join("|", TextKeys)} com frase de até 200 caracteres");
                else texts[key] = phrase;
        }

        return Result<NeedPlan?>.Ok(new NeedPlan(habits, (int)jitter, anticipate, goals, careDuring, (int)habitRetry, dayShare, texts, pastimes, marks.Count == 0 ? null : marks, (int)togetherWindow, wake, rhythm));
    }

    private static Result<PlanRhythm> RhythmFail(string error) => Result<PlanRhythm>.Fail(error);

    /// <summary>#281: o bloco <c>DayPlan.rhythm</c> (cronotipo, acordar, aprendizado, cama, cônjuge): cada número com o caminho e a faixa no erro.</summary>
    private static Result<PlanRhythm> Rhythm(JsonNode node)
    {
        string at = $"{Root}.rhythm";
        if (node is not JsonObject r) return RhythmFail($"{at}: precisa ser um objeto");
        double Get(JsonObject o, string key, double min, double max, double fallback, out string? fail)
        {
            fail = null;
            if (o[key] is null) return fallback;
            if (!Number(o[key], out var v) || v < min || v > max) { fail = $"{at}.{key}: de {min} a {max}"; return fallback; }
            return v;
        }

        var chrono = r["chrono"] as JsonObject ?? new JsonObject();
        var traits = Traits(chrono["traits"], $"{at}.chrono.traits", out var error) ?? [];
        if (error is not null) return RhythmFail(error);
        double spread = Get(chrono, "spreadMin", 0, 600, 0, out var f1), draw = Get(chrono, "drawMin", 0, 600, 0, out var f2);
        double afterSunrise = Get(r, "afterSunriseMin", 0, 600, 60, out var f3), fallback = Get(r, "fallbackSunriseHour", 0, 12, 6, out var f4);
        double share = Get(r, "learnShare", 0, 1, 0.2, out var f5), maxLearn = Get(r, "maxLearnMin", 0, 720, 180, out var f6), cycle = Get(r, "maxCycleHours", 6, 48, 30, out var f7);
        double review = Get(r, "reviewAfterAwakeMin", 0, 1440, 600, out var f8), minSleep = Get(r, "minSleepHours", 0, 24, 4, out var f9), tripReturn = Get(r, "tripReturnMin", 0, 720, 90, out var f10), startWake = Get(r, "startWakeHour", 0, 24, 7, out var f11);
        foreach (var f in new[] { f1, f2, f3, f4, f5, f6, f7, f8, f9, f10, f11 }) if (f is not null) return RhythmFail(f);
        if (r["bed"] is not JsonObject b) return RhythmFail($"{at}.bed: {{line, darkPts, chronoPts, spousePts, habitPts, habitRampMin, customPts, custom{{hour, spanMin}}, needMarginMin, prepMin, neverAbove}}");
        double line = Get(b, "line", 0, 100, 40, out var g1), dark = Get(b, "darkPts", 0, 100, 0, out var g2), chronoPts = Get(b, "chronoPts", -100, 100, 0, out var g3), spouse = Get(b, "spousePts", 0, 100, 0, out var g4);
        double habit = Get(b, "habitPts", 0, 100, 0, out var g5), ramp = Get(b, "habitRampMin", 1, 720, 90, out var g6), customPts = Get(b, "customPts", 0, 100, 0, out var g7), margin = Get(b, "needMarginMin", 0, 600, 30, out var g8);
        double prep = Get(b, "prepMin", 0, 600, 0, out var g9), never = Get(b, "neverAbove", 1, 100, 90, out var g10);
        double awakePts = Get(b, "awakePts", 0, 100, 0, out var g11), awakeFrom = Get(b, "awakeFromMin", 0, 2880, 900, out var g12), awakeRamp = Get(b, "awakeRampMin", 1, 1440, 240, out var g13);
        double missedPts = Get(b, "missedNightPts", 0, 100, 0, out var g14), missedBefore = Get(b, "missedNightBeforeWakeMin", 0, 720, 120, out var g15), missedAwake = Get(b, "missedNightAwakeMin", 0, 1440, 180, out var g16); // #387
        double napCycle = Get(b, "napCycleMin", 0, 600, 0, out var g17); // #399
        foreach (var f in new[] { g1, g2, g3, g4, g5, g6, g7, g8, g9, g10, g11, g12, g13, g14, g15, g16, g17 }) if (f is not null) return RhythmFail(f);
        var cb = b["custom"] as JsonObject ?? new JsonObject();
        double cHour = Get(cb, "hour", 0, 24, 22, out var h1), cSpan = Get(cb, "spanMin", 1, 720, 120, out var h2);
        if (h1 is not null || h2 is not null) return RhythmFail(h1 ?? h2!);
        if (r["spouse"] is not null) return RhythmFail($"{at}.spouse saiu (#281 17c): quem acorda o cônjuge é o barulho (rhythm.noise), não uma regra do casal");
        if (r["noise"] is not JsonObject nz || nz["uses"] is not JsonObject nu) return RhythmFail($"{at}.noise: {{uses{{id do uso: dB}}, perMeterDb, wallDb, thresholdDb, deepDb, deepHours, tiredDb, sensitivityDb, rangeDb}}");
        double perM = Get(nz, "perMeterDb", 0, 50, 1, out var n1), wall = Get(nz, "wallDb", 0, 100, 15, out var n2), thr = Get(nz, "thresholdDb", 0, 120, 30, out var n3), deepDb = Get(nz, "deepDb", 0, 100, 0, out var n4);
        double deepH = Get(nz, "deepHours", 0.1, 24, 3, out var n5), tiredDb = Get(nz, "tiredDb", 0, 100, 0, out var n6), sens = Get(nz, "sensitivityDb", 0, 50, 0, out var n7), rangeDb = Get(nz, "rangeDb", 1, 100, 20, out var n8);
        foreach (var f in new[] { n1, n2, n3, n4, n5, n6, n7, n8 }) if (f is not null) return RhythmFail(f);
        var uses = new Dictionary<string, double>();
        foreach (var (id, unode) in nu)
        {
            if (!Number(unode, out var db) || db is < 0 or > 140) return RhythmFail($"{at}.noise.uses.{id}: dB de 0 a 140");
            uses[id] = db;
        }

        // #283: a conversa (por id da interação), os barulhos de evento (com o nome dito ao jogador) e as fontes contínuas, que sorteiam de novo na troca de faixa do sono
        Dictionary<string, double>? social = null;
        if (nz["social"] is JsonObject ns)
            foreach (var (id, snode) in ns)
            {
                if (!Number(snode, out var db) || db is < 0 or > 140) return RhythmFail($"{at}.noise.social.{id}: dB de 0 a 140");
                (social ??= [])[id] = db;
            }
        else if (nz["social"] is not null) return RhythmFail($"{at}.noise.social: {{id da interação: dB}}");
        Dictionary<string, PlanNoiseEvent>? events = null;
        if (nz["events"] is JsonObject ne)
            foreach (var (id, enode) in ne)
            {
                if (id is not ("doorbell" or "alarm" or "door" or "car" or "knock" or "call")) return RhythmFail($"{at}.noise.events.{id}: evento desconhecido (doorbell, alarm, door, car, knock, call)");
                if (enode is not JsonObject eo || !Number(eo["db"], out var db) || db is < 0 or > 140 || !Text(eo["name"], out var name) || name.Length is 0 or > 40)
                    return RhythmFail($"{at}.noise.events.{id}: {{db de 0 a 140, name (texto de até 40)}}");
                (events ??= [])[id] = new PlanNoiseEvent(db, name);
            }
        else if (nz["events"] is not null) return RhythmFail($"{at}.noise.events: {{doorbell|alarm|door|car|knock|call: {{db, name}}}}");
        List<string>? continuous = null;
        if (nz["continuous"] is JsonArray nc)
            foreach (var item in nc)
            {
                // o id é o de um uso ou de uma conversa; um id sem barulho em `uses`/`social` só não soa (o mesmo do uso sem dB): quem edita o barulho não precisa editar a lista
                if (!Text(item, out var id) || string.IsNullOrWhiteSpace(id) || id.Length > 40) return RhythmFail($"{at}.noise.continuous: lista de ids (texto até 40) de uses ou de social ('{item}' não é)");
                (continuous ??= []).Add(id);
            }
        else if (nz["continuous"] is not null) return RhythmFail($"{at}.noise.continuous: lista de ids de uses ou de social");
        double bands = Get(nz, "bands", 0, 12, 0, out var n9);
        if (n9 is not null) return RhythmFail(n9);
        if (bands != Math.Floor(bands)) return RhythmFail($"{at}.noise.bands: inteiro de 0 a 12");
        PlanFootsteps? footsteps = null;
        if (nz["footsteps"] is JsonObject fs)
        {
            double fDb = Get(fs, "db", 0, 140, 0, out var p1), fNight = Get(fs, "nightDb", -60, 60, 0, out var p2), fHurry = Get(fs, "hurryDb", 0, 60, 0, out var p3), fWeight = Get(fs, "weightDb", 0, 30, 0, out var p4), fStair = Get(fs, "stairDb", 0, 60, 0, out var p5);
            foreach (var f in new[] { p1, p2, p3, p4, p5 }) if (f is not null) return RhythmFail(f.Replace($"{at}.", $"{at}.noise.footsteps.", StringComparison.Ordinal));
            Dictionary<string, double>? floors = null;
            if (fs["floors"] is JsonObject ff)
                foreach (var (id, fnode) in ff)
                {
                    if (id is not ("wood" or "stone") || !Number(fnode, out var db) || db is < -60 or > 60) return RhythmFail($"{at}.noise.footsteps.floors.{id}: piso wood ou stone, dB de -60 a 60");
                    (floors ??= [])[id] = db;
                }
            else if (fs["floors"] is not null) return RhythmFail($"{at}.noise.footsteps.floors: {{wood|stone: dB}}");
            if (!Text(fs["name"], out var fName) || fName.Length is 0 or > 40) return RhythmFail($"{at}.noise.footsteps.name: texto de 1 a 40 (o que se diz a quem os passos acordam)");
            footsteps = new PlanFootsteps(fDb, fNight, fHurry, fWeight, fStair, fName, floors);
        }
        else if (nz["footsteps"] is not null) return RhythmFail($"{at}.noise.footsteps: {{db, nightDb, hurryDb, weightDb, stairDb, name, floors{{wood|stone: dB}}}}");
        PlanDoors? doors = null;
        if (r["doors"] is JsonObject dr)
        {
            var parsed = Doors(dr, $"{at}.doors");
            if (!parsed.IsSuccess) return RhythmFail(parsed.Error!);
            doors = parsed.Value;
        }
        else if (r["doors"] is not null) return RhythmFail($"{at}.doors: precisa ser um objeto");

        return Result<PlanRhythm>.Ok(new PlanRhythm(traits, spread, draw, afterSunrise, fallback, share, maxLearn, cycle,
            new PlanBed(line, dark, chronoPts, spouse, habit, (int)ramp, customPts, new PlanCustom(cHour, (int)cSpan), (int)margin, (int)prep, never, awakePts, (int)awakeFrom, (int)awakeRamp, missedPts, (int)missedBefore, (int)missedAwake, (int)napCycle), new PlanNoise(uses, perM, wall, thr, deepDb, deepH, tiredDb, sens, rangeDb, social, events, continuous, (int)bands, footsteps), (int)review, minSleep, tripReturn, startWake, doors));
    }

    /// <summary>#325: o bloco <c>DayPlan.rhythm.doors</c> (a porta como estado: de partida, quem fecha e por quê); cada campo com o caminho no erro.</summary>
    private static Result<PlanDoors> Doors(JsonObject d, string at)
    {
        static Result<PlanDoors> Fail(string error) => Result<PlanDoors>.Fail(error);
        double? Opt(JsonObject o, string key, string path, double min, double max, out string? fail)
        {
            fail = null;
            if (o[key] is null) return null;
            if (!Number(o[key], out var v) || v < min || v > max) { fail = $"{path}.{key}: de {min} a {max}"; return null; }
            return v;
        }

        bool Flag(JsonObject o, string key, string path, out string? fail)
        {
            fail = null;
            if (o[key] is null) return false;
            if (o[key] is JsonValue v && v.TryGetValue<bool>(out var b)) return b;
            fail = $"{path}.{key}: true ou false";
            return false;
        }

        double share = Opt(d, "openShare", at, 0, 1, out var e1) ?? 0.15;
        if (e1 is not null) return Fail(e1);
        var inner = d["inner"] as JsonObject ?? new JsonObject();
        var front = d["front"] as JsonObject ?? new JsonObject();
        var privacy = d["privacy"] as JsonObject ?? new JsonObject();
        var bedroom = d["bedroom"] as JsonObject ?? new JsonObject();
        foreach (var (key, node) in new[] { ("inner", d["inner"]), ("front", d["front"]), ("privacy", d["privacy"]), ("bedroom", d["bedroom"]) })
            if (node is not null and not JsonObject) return Fail($"{at}.{key}: precisa ser um objeto");
        string State(JsonObject o, string path, string fallback, out string? fail)
        {
            fail = null;
            if (o["start"] is null) return fallback;
            if (!Text(o["start"], out var s) || s is not ("open" or "closed" or "locked")) { fail = $"{path}.start: open, closed ou locked"; return fallback; }
            return s;
        }

        string innerStart = State(inner, $"{at}.inner", "open", out var e2), frontStart = State(front, $"{at}.front", "closed", out var e3);
        var uses = new List<string>();
        if (privacy["uses"] is JsonArray pu)
            foreach (var item in pu)
            {
                if (!Text(item, out var id) || string.IsNullOrWhiteSpace(id) || id.Length > 40) return Fail($"{at}.privacy.uses: lista de ids de uso (texto até 40)");
                uses.Add(id);
            }
        else if (privacy["uses"] is not null) return Fail($"{at}.privacy.uses: lista de ids de uso");
        bool privLock = Flag(privacy, "lock", $"{at}.privacy", out var e4), awake = Flag(bedroom, "closeIfAwake", $"{at}.bedroom", out var e5), mate = Flag(bedroom, "closeIfMate", $"{at}.bedroom", out var e6);
        bool shut = Flag(bedroom, "shutForNoise", $"{at}.bedroom", out var e13);
        if (e13 is not null) return Fail(e13);
        double? cold = Opt(bedroom, "coldBelowC", $"{at}.bedroom", -60, 60, out var e7), hot = Opt(bedroom, "hotAboveC", $"{at}.bedroom", -60, 60, out var e8);
        bool night = Flag(front, "lockAtNight", $"{at}.front", out var e9), empty = Flag(front, "lockWhenEmpty", $"{at}.front", out var e10);
        double? air = Opt(front, "airAboveC", $"{at}.front", -60, 60, out var e11);
        double check = Opt(front, "checkMin", $"{at}.front", 1, 1440, out var e12) ?? 30;
        foreach (var f in new[] { e2, e3, e4, e5, e6, e7, e8, e9, e10, e11, e12 }) if (f is not null) return Fail(f);
        if (check != Math.Floor(check)) return Fail($"{at}.front.checkMin: inteiro de 1 a 1440");
        return Result<PlanDoors>.Ok(new PlanDoors(share, innerStart, frontStart, uses, privLock, awake, mate, cold, hot, night, empty, air, (int)check, shut));
    }

    /// <summary>Confere os móveis citados pelas metas contra o catálogo de compra e o de objetos: id desconhecido recusa o cenário com o caminho do campo.</summary>
    public static Result<Unit> CheckItems(NeedPlan plan, Func<string, bool> buyable, Func<string, bool> known, Func<string, bool> knownGift, Func<string, bool> knownRoom, Func<string, bool>? knownUse = null,
        Func<string, bool>? knownAspiration = null)
    {
        if (plan.Pastimes is { } pastimes && knownUse is not null)
            for (int i = 0; i < pastimes.Items.Count; i++)
            {
                if (knownAspiration is not null && pastimes.Items[i].Taste?.Aspirations is { } asp && asp.Keys.FirstOrDefault(a => !knownAspiration(a)) is { } unknown)
                    return Result<Unit>.Fail($"{Root}.pastimes.items[{i}].taste.aspirations: '{unknown}' não é uma aspiração do catálogo de humor"); // #297
                if (pastimes.Items[i].Kind == "use" && !knownUse(pastimes.Items[i].Use)) return Result<Unit>.Fail($"{Root}.pastimes.items[{i}].use: '{pastimes.Items[i].Use}' não é um uso do catálogo de objetos");
                if (pastimes.Items[i].Invite is { } invite && !knownGift(invite)) return Result<Unit>.Fail($"{Root}.pastimes.items[{i}].invite: '{invite}' não é uma interação social do catálogo"); // #300
            }
        if (plan.Goals is not { } goals) return Result<Unit>.Ok(Unit.Value);
        for (int i = 0; i < goals.Items.Count; i++)
        {
            var g = goals.Items[i];
            string at = $"{Root}.goals.items[{i}]";
            if (!buyable(g.Buy)) return Result<Unit>.Fail($"{at}.buy: '{g.Buy}' não está no catálogo de compra (Home.items)");
            if (g.Replaces is not null && !known(g.Replaces)) return Result<Unit>.Fail($"{at}.replaces: '{g.Replaces}' não é um objeto do catálogo");
            if (g.Gift is not null && !knownGift(g.Gift)) return Result<Unit>.Fail($"{at}.gift: '{g.Gift}' não é uma interação social do catálogo");
            if (g.Room is not null && !knownRoom(g.Room)) return Result<Unit>.Fail($"{at}.room: '{g.Room}' não é um cômodo do catálogo");
        }

        return Result<Unit>.Ok(Unit.Value);
    }

    private static List<PlanClause>? Clauses(JsonArray wa, string at, Func<string, bool> knownNeed, List<PlanMark> marks, out string? error)
    {
        error = null;
        var clauses = new List<PlanClause>();
        for (int c = 0; c < wa.Count; c++)
        {
            string cat = $"{at}.when[{c}]";
            if (wa[c] is not JsonObject co || !Text(co["kind"], out var kind) || !ClauseKinds.Contains(kind)) { error = $"{cat}.kind: {string.Join("|", ClauseKinds)}"; return null; }
            string cid = "";
            if (co["id"] is not null && !Text(co["id"], out cid)) { error = $"{cat}.id: texto"; return null; }
            if (!Bound(co, "below", cat, out var cbelow, out var eb) || !Bound(co, "above", cat, out var cabove, out eb)) { error = eb; return null; }
            if (!Bound(co, "max", cat, out var mx, out eb) || !Bound(co, "min", cat, out var mn, out eb)) { error = eb; return null; }
            int? cmax = mx is null ? null : (int)mx, cmin = mn is null ? null : (int)mn;
            if (kind == "need" && (!knownNeed(cid) || cbelow is null && cabove is null)) error = $"{cat}: need pede id de necessidade conhecida e below ou above";
            else if (kind == "owns" && (cid.Length == 0 || cmax is null && cmin is null)) error = $"{cat}: owns pede id de móvel e max ou min";
            else if (kind == "moment" && (cid.Length == 0 || cmax is null && cmin is null)) error = $"{cat}: moment pede id de momento do humor e max ou min (0 ou 1)";
            else if (kind == "mark" && (!marks.Any(x => x.Id == cid) || cmax is null && cmin is null)) error = $"{cat}: mark pede id de uma marca de DayPlan.marks e max ou min (0 ou 1)";
            else if (kind == "mood" && cbelow is null && cabove is null) error = $"{cat}: mood pede below ou above";
            else if (kind == "laundry" && cmax is null && cmin is null) error = $"{cat}: laundry pede max ou min (peças de roupa suja da casa)";
            else if (kind == "outerDue" && cmax is null && cmin is null) error = $"{cat}: outerDue pede max ou min (agasalhos sujos para lavar, com a lavagem cabendo)";
            else if (kind == "stock" && (!int.TryParse(cid, out var stockId) || stockId <= 0 || cmax is null && cmin is null)) error = $"{cat}: stock pede id de recurso (número) e max ou min (unidades boas na casa)";
            else if (kind == "needed" && cmax is null && cmin is null) error = $"{cat}: needed pede max ou min (peças de que alguém da casa precisa na roupa suja, com a lavagem cabendo)"; // #389
            else if (kind == "spared" && cmax is null && cmin is null) error = $"{cat}: spared pede max ou min (0 ou 1: a gestante poupada dos afazeres)"; // #323
            else if (kind is "broken" or "aspiration" && cid.Length == 0) error = $"{cat}: {kind} pede id ({(kind == "broken" ? "objeto que quebra, do bloco Spoilage ou Wear" : "aspiração do catálogo de humor")})"; // #299
            else if (kind == "worn" && (cid.Length == 0 || cbelow is null && cabove is null)) error = $"{cat}: worn pede id (objeto que gasta, do bloco Wear) e below ou above (a fração da vida já usada)"; // #424
            else if (kind == "beauty" && cbelow is null && cabove is null) error = $"{cat}: beauty pede below ou above (a beleza do cômodo menos a esperada; id = tipo de cômodo, vazio = a casa)"; // #299
            else if (kind == "faith" && cbelow is null && cabove is null) error = $"{cat}: faith pede below ou above (0 a 100)"; // #305
            else if (kind == "weekday" && (cmax is null && cmin is null || cmax < 0 || cmin < 0)) error = $"{cat}: weekday pede max ou min (o dia da semana do mundo, 0 = o primeiro)";
            else if (kind == "hour" && (cbelow is null && cabove is null || cbelow is < 0 or > 24 || cabove is < 0 or > 24)) error = $"{cat}: hour pede below ou above (0 a 24: a hora do dia, de above até antes de below)";
            else if (kind == "trait" && (!HomeLifeLoader.Traits.Contains(cid) || cbelow is null && cabove is null)) error = $"{cat}: trait pede id de traço ({string.Join("|", HomeLifeLoader.Traits)}) e below ou above";
            if (error is not null) return null;
            clauses.Add(new PlanClause(kind, cid, cbelow, cabove, cmax, cmin));
        }

        return clauses;
    }

    private static bool Uses(JsonNode? node, out List<string> uses)
    {
        uses = [];
        if (node is null) return true;
        if (node is not JsonArray a) return false;
        foreach (var u in a)
            if (!Text(u, out var id) || id.Length is 0 or > 40) return false;
            else uses.Add(id);
        return true;
    }

    private static bool Opt(JsonObject o, string key, double min, double max, ref double value, string error, out string? fail)
    {
        fail = null;
        if (o[key] is null) return true;
        if (!Number(o[key], out var v) || v < min || v > max) { fail = error; return false; }
        value = v;
        return true;
    }

    private static bool Bound(JsonObject o, string key, string at, out double? value, out string? error)
    {
        value = null;
        error = null;
        if (o[key] is null) return true;
        if (!Number(o[key], out var v)) { error = $"{at}.{key}: número"; return false; }
        value = v;
        return true;
    }

    private static bool OptText(JsonObject o, string key, string at, out string? value, out string? error)
    {
        value = null;
        error = null;
        if (o[key] is null) return true;
        if (!Text(o[key], out var t) || t.Length == 0) { error = $"{at}.{key}: texto"; return false; }
        value = t;
        return true;
    }

    private static Dictionary<string, double>? Traits(JsonNode? node, string at, out string? error)
    {
        error = null;
        if (node is null) return null;
        if (node is not JsonObject to) { error = $"{at}: objeto {{traço: peso}}"; return null; }
        var map = new Dictionary<string, double>();
        foreach (var (key, value) in to)
        {
            if (!HomeLifeLoader.Traits.Contains(key) || !Number(value, out var weight) || weight is < -3 or > 3) { error = $"{at}.{key}: traço conhecido com peso de -3 a 3"; return null; }
            map[key] = weight;
        }

        return map;
    }

    private static Result<NeedPlan?> Fail(string error) => Result<NeedPlan?>.Fail(error);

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
        if (v.TryGetValue(out double d)) { value = d; return true; }
        if (v.TryGetValue(out int n)) { value = n; return true; }
        return false;
    }
}
