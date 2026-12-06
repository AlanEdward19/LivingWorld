using System.Text.Json.Nodes;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Objects;

/// <summary>#277/#278: lê o bloco <c>DayPlan</c> (hábitos, antecipação, metas de gasto, textos) com o caminho do campo em cada erro: campo de tipo errado, número fora da faixa, necessidade desconhecida e referência a móvel que a loja não tem
/// recusam o cenário com a mensagem (nada some em silêncio nem estoura). O móvel citado é conferido por <see cref="CheckItems"/> quando o catálogo de compra já está lido.</summary>
public static class HomePlanLoader
{
    private static readonly string[] ClauseKinds = ["need", "owns", "spouse", "mood", "trait", "unemployed", "employed", "moment", "workingAge", "mark"];
    private static readonly string[] TextKeys = ["anticipated", "bought", "placed", "oldSold", "nowhere", "habit", "pastime", "saving", "helped"];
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
                if (ha[i] is not JsonObject h || !Text(h["id"], out var id) || id.Length is 0 or > 32 || !Text(h["name"], out var name) || name.Length is 0 or > 40
                    || !Text(h["need"], out var need) || !knownNeed(need) || !Number(h["from"], out var from) || !Number(h["to"], out var to) || from is < 0 or > 24 || to is < 0 or > 24 || to <= from
                    || !Number(h["below"], out var below) || below is < 0 or > 100)
                    return Fail($"{at}: {{id (até 32), name (até 40), need (conhecida), from < to (horas 0 a 24), below 0-100}}");
                if (habits.Any(x => x.Id == id)) return Fail($"{at}.id: '{id}' repetido");
                double shift = 0, off = 0, together = 0, wait = 0, joinEarly = 0;
                if (h["shiftMin"] is not null && (!Number(h["shiftMin"], out shift) || shift is < 0 or > 180)) return Fail($"{at}.shiftMin: minutos de 0 a 180");
                if (h["dayOffMin"] is not null && (!Number(h["dayOffMin"], out off) || off is < 0 or > 360)) return Fail($"{at}.dayOffMin: minutos de 0 a 360");
                if (h["together"] is not null && (!Number(h["together"], out together) || together is < 0 or > 50)) return Fail($"{at}.together: pontos de 0 a 50");
                if (h["joinEarlyMin"] is not null && (!Number(h["joinEarlyMin"], out joinEarly) || joinEarly is < 0 or > 240)) return Fail($"{at}.joinEarlyMin: minutos de 0 a 240");
                if (h["waitMin"] is not null && (!Number(h["waitMin"], out wait) || wait is < 0 or > 180)) return Fail($"{at}.waitMin: minutos de 0 a 180");
                var traits = Traits(h["traits"], $"{at}.traits", out var error);
                if (error is not null) return Fail(error);
                habits.Add(new PlanHabit(id, name, need, from, to, below, (int)shift, (int)off, traits, together, (int)wait, (int)joinEarly));
            }

        double jitter = 0, habitRetry = 20, dayShare = 0.3333;
        if (o["jitterMin"] is not null && (!Number(o["jitterMin"], out jitter) || jitter is < 0 or > 120)) return Fail($"{Root}.jitterMin: minutos de 0 a 120");
        if (o["habitRetryMin"] is not null && (!Number(o["habitRetryMin"], out habitRetry) || habitRetry is < 1 or > 180)) return Fail($"{Root}.habitRetryMin: minutos de 1 a 180");
        double togetherWindow = 15;
        if (o["togetherWindowMin"] is not null && (!Number(o["togetherWindowMin"], out togetherWindow) || togetherWindow is < 1 or > 180)) return Fail($"{Root}.togetherWindowMin: minutos de 1 a 180 (quanto tempo depois de o cônjuge começar a refeição ainda se come junto)");
        if (o["dayJitterShare"] is not null && (!Number(o["dayJitterShare"], out dayShare) || dayShare is < 0 or > 1)) return Fail($"{Root}.dayJitterShare: fração de 0 a 1");

        // #278 (virada do dia): a janela do hábito tem de caber no dia depois de todos os deslocamentos possíveis (traços, sorteio da pessoa e do dia, folga); assim "hoje" é sempre o dia certo e ninguém precisa olhar ontem ou amanhã
        double daily = jitter * (1 + dayShare);
        for (int i = 0; i < habits.Count; i++)
        {
            var hb = habits[i];
            double spread = (hb.Traits?.Values.Sum(Math.Abs) ?? 0) * hb.ShiftMin + daily; // minutos, para os dois lados
            if (hb.From - spread / 60.0 < 0 || hb.To + (spread + hb.DayOffMin) / 60.0 > 24)
                return Fail($"{Root}.habits[{i}]: a janela {hb.From}..{hb.To} sai do dia com os deslocamentos (até {spread:F0} min para os dois lados e {hb.DayOffMin} min na folga): encolha shiftMin, traits, jitterMin ou dayOffMin");
        }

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
            wake = new PlanWake(reBed, (int)doze, inDark, (int)wshift, wtraits, (int)prep);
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

        PlanGoals? goals = null;
        if (o["goals"] is { } goNode)
        {
            if (goNode is not JsonObject go || !Number(go["checkHour"], out var hour) || hour is < 0 or > 23 || !Number(go["reserve"], out var reserve) || reserve < 0 || go["items"] is not JsonArray ia)
                return Fail($"{Root}.goals: {{checkHour 0-23, reserve >= 0 (a folga além das contas), items[]}}");
            double help = 0, saveDays = 14, pending = 1, window = 2, recheck = 30, shopRecheck = 60, place = 1, placeRetry = 20, minAge = 18, scale = 100, ahead = 7;
            if (!Opt(go, "maxPending", 1, 10, ref pending, $"{Root}.goals.maxPending: de 1 a 10", out var e1)) return Fail(e1!);
            if (!Opt(go, "windowHours", 1, 12, ref window, $"{Root}.goals.windowHours: de 1 a 12", out var e2)) return Fail(e2!);
            if (!Opt(go, "recheckMin", 1, 240, ref recheck, $"{Root}.goals.recheckMin: minutos de 1 a 240", out var e3)) return Fail(e3!);
            if (!Opt(go, "shopRecheckMin", 1, 720, ref shopRecheck, $"{Root}.goals.shopRecheckMin: minutos de 1 a 720", out var e4)) return Fail(e4!);
            if (!Opt(go, "placeMin", 1, 240, ref place, $"{Root}.goals.placeMin: minutos de 1 a 240", out var e5)) return Fail(e5!);
            if (!Opt(go, "placeRetryMin", 1, 720, ref placeRetry, $"{Root}.goals.placeRetryMin: minutos de 1 a 720", out var e6)) return Fail(e6!);
            if (!Opt(go, "minAgeYears", 0, 120, ref minAge, $"{Root}.goals.minAgeYears: anos de 0 a 120", out var e7)) return Fail(e7!);
            if (!Opt(go, "traitScale", 0, 1000, ref scale, $"{Root}.goals.traitScale: pontos de 0 a 1000", out var e8)) return Fail(e8!);
            if (!Opt(go, "billsAheadDays", 0, 60, ref ahead, $"{Root}.goals.billsAheadDays: dias de 0 a 60", out var e9)) return Fail(e9!);
            if (!Opt(go, "helpShare", 0, 1, ref help, $"{Root}.goals.helpShare: fração de 0 a 1", out var e10)) return Fail(e10!);
            if (!Opt(go, "saveDays", 1, 120, ref saveDays, $"{Root}.goals.saveDays: dias de 1 a 120", out var e11)) return Fail(e11!);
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

            goals = new PlanGoals((int)hour, reserve, (int)pending, items, (int)window, (int)recheck, (int)shopRecheck, (int)place, (int)placeRetry, (int)minAge, scale, (int)ahead, help, (int)saveDays);
        }

        PlanPastimes? pastimes = null;
        if (o["pastimes"] is { } paNode)
        {
            if (paNode is not JsonObject pa || !Number(pa["checkMin"], out var pcheck) || pcheck is < 1 or > 720 || !Number(pa["from"], out var pfrom) || !Number(pa["to"], out var pto) || pfrom is < 0 or > 24 || pto is < 0 or > 24 || pto <= pfrom || pa["items"] is not JsonArray pia)
                return Fail($"{Root}.pastimes: {{checkMin 1-720, from < to (horas 0 a 24), items[]}}");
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
                if (g["kind"] is not null && (!Text(g["kind"], out kind!) || kind is not ("use" or "talk" or "visit"))) return Fail($"{at}.kind: use, talk ou visit");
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
                pitems.Add(new PlanPastime(id, use, weight, clauses, need, perDeficit, kind, pname, once));
            }

            pastimes = new PlanPastimes((int)pcheck, pfrom, pto, pitems, (int)slack, applyAfter > 0, (int)pastimeAge);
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

        return Result<NeedPlan?>.Ok(new NeedPlan(habits, (int)jitter, anticipate, goals, careDuring, (int)habitRetry, dayShare, texts, pastimes, marks.Count == 0 ? null : marks, (int)togetherWindow, wake));
    }

    /// <summary>Confere os móveis citados pelas metas contra o catálogo de compra e o de objetos: id desconhecido recusa o cenário com o caminho do campo.</summary>
    public static Result<Unit> CheckItems(NeedPlan plan, Func<string, bool> buyable, Func<string, bool> known, Func<string, bool> knownGift, Func<string, bool> knownRoom, Func<string, bool>? knownUse = null)
    {
        if (plan.Pastimes is { } pastimes && knownUse is not null)
            for (int i = 0; i < pastimes.Items.Count; i++)
                if (pastimes.Items[i].Kind == "use" && !knownUse(pastimes.Items[i].Use)) return Result<Unit>.Fail($"{Root}.pastimes.items[{i}].use: '{pastimes.Items[i].Use}' não é um uso do catálogo de objetos");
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
