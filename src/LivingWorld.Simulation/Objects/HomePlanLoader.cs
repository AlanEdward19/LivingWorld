using System.Text.Json.Nodes;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Objects;

/// <summary>#277: lê o <c>NeedCritical.plan</c> (hábitos, antecipação, metas de gasto) com o caminho do campo no erro. Referência a necessidade desconhecida recusa o cenário; móvel que a loja não tem fica inerte.</summary>
public static class HomePlanLoader
{
    private static readonly string[] ClauseKinds = ["need", "owns", "spouse", "mood", "trait"];

    public static Result<NeedPlan?> Parse(JsonNode node, Func<string, bool> knownNeed)
    {
        if (node is not JsonObject o) return Fail("NeedCritical.plan: precisa ser um objeto");
        var habits = new List<PlanHabit>();
        if (o["habits"] is JsonArray ha)
            for (int i = 0; i < ha.Count; i++)
            {
                string at = $"NeedCritical.plan.habits[{i}]";
                if (ha[i] is not JsonObject h || !Text(h["id"], out var id) || id.Length is 0 or > 32 || !Text(h["name"], out var name) || name.Length is 0 or > 40
                    || !Text(h["need"], out var need) || !knownNeed(need) || !Number(h["from"], out var from) || !Number(h["to"], out var to) || from is < 0 or > 24 || to is < 0 or > 24 || to <= from
                    || !Number(h["below"], out var below) || below is < 0 or > 100)
                    return Fail($"{at}: {{id, name (até 40), need (conhecida), from < to (horas 0 a 24), below 0-100}}");
                double shift = 0, off = 0;
                if (h["shiftMin"] is not null && (!Number(h["shiftMin"], out shift) || shift is < 0 or > 180)) return Fail($"{at}.shiftMin: minutos de 0 a 180");
                if (h["dayOffMin"] is not null && (!Number(h["dayOffMin"], out off) || off is < 0 or > 360)) return Fail($"{at}.dayOffMin: minutos de 0 a 360");
                var traits = Traits(h["traits"], $"{at}.traits", out var error);
                if (error is not null) return Fail(error);
                habits.Add(new PlanHabit(id, name, need, from, to, below, (int)shift, (int)off, traits));
            }

        double jitter = 0;
        if (o["jitterMin"] is not null && (!Number(o["jitterMin"], out jitter) || jitter is < 0 or > 120)) return Fail("NeedCritical.plan.jitterMin: minutos de 0 a 120");

        double retry = 0;
        if (o["retryMin"] is not null && (!Number(o["retryMin"], out retry) || retry is < 0 or > 60)) return Fail("NeedCritical.plan.retryMin: minutos de 0 a 60");

        PlanAnticipate? anticipate = null;
        if (o["anticipate"] is JsonObject an)
        {
            if (!Number(an["leadMin"], out var lead) || lead is < 5 or > 360 || an["needs"] is not JsonObject needs) return Fail("NeedCritical.plan.anticipate: {leadMin 5-360, needs:{necessidade: nível}}");
            var map = new Dictionary<string, double>();
            foreach (var (key, value) in needs)
                if (!knownNeed(key) || !Number(value, out var level) || level is < 0 or > 100) return Fail($"NeedCritical.plan.anticipate.needs.{key}: necessidade conhecida com nível de 0 a 100");
                else map[key] = level;
            anticipate = new PlanAnticipate((int)lead, map);
        }

        PlanGoals? goals = null;
        if (o["goals"] is JsonObject go)
        {
            if (!Number(go["checkHour"], out var hour) || hour is < 0 or > 23 || !Number(go["reserve"], out var reserve) || reserve < 0 || go["items"] is not JsonArray ia) return Fail("NeedCritical.plan.goals: {checkHour 0-23, reserve >= 0, maxPending, items[]}");
            double pending = 1;
            if (go["maxPending"] is not null && (!Number(go["maxPending"], out pending) || pending is < 1 or > 10)) return Fail("NeedCritical.plan.goals.maxPending: de 1 a 10");
            var items = new List<PlanGoal>();
            for (int i = 0; i < ia.Count; i++)
            {
                string at = $"NeedCritical.plan.goals.items[{i}]";
                if (ia[i] is not JsonObject g || !Text(g["id"], out var id) || id.Length is 0 or > 32 || !Text(g["buy"], out var buy) || buy.Length == 0 || !Text(g["reason"], out var reason) || reason.Length is 0 or > 160
                    || !Number(g["chance"], out var chance) || chance is < 0 or > 100 || g["when"] is not JsonArray wa)
                    return Fail($"{at}: {{id, buy (móvel da loja), reason (até 160), chance 0-100, when[]}}");
                var clauses = new List<PlanClause>();
                for (int c = 0; c < wa.Count; c++)
                {
                    string cat = $"{at}.when[{c}]";
                    if (wa[c] is not JsonObject co || !Text(co["kind"], out var kind) || !ClauseKinds.Contains(kind)) return Fail($"{cat}.kind: {string.Join("|", ClauseKinds)}");
                    string cid = co["id"] is null ? "" : Text(co["id"], out var t) ? t : "?";
                    double? cbelow = co["below"] is not null && Number(co["below"], out var b) ? b : null, cabove = co["above"] is not null && Number(co["above"], out var a) ? a : null;
                    int? cmax = co["max"] is not null && Number(co["max"], out var mx) ? (int)mx : null, cmin = co["min"] is not null && Number(co["min"], out var mn) ? (int)mn : null;
                    if (kind == "need" && (!knownNeed(cid) || cbelow is null && cabove is null)) return Fail($"{cat}: need pede id de necessidade conhecida e below ou above");
                    if (kind == "owns" && (cid.Length == 0 || cmax is null && cmin is null)) return Fail($"{cat}: owns pede id de móvel e max ou min");
                    if (kind == "mood" && cbelow is null && cabove is null) return Fail($"{cat}: mood pede below ou above");
                    if (kind == "trait" && (!HomeLifeLoader.Traits.Contains(cid) || cbelow is null && cabove is null)) return Fail($"{cat}: trait pede id de traço ({string.Join("|", HomeLifeLoader.Traits)}) e below ou above");
                    clauses.Add(new PlanClause(kind, cid, cbelow, cabove, cmax, cmin));
                }

                var traits = Traits(g["traits"], $"{at}.traits", out var error);
                if (error is not null) return Fail(error);
                items.Add(new PlanGoal(id, buy, reason, chance, clauses, traits, g["replaces"]?.GetValue<string>(), g["gift"]?.GetValue<string>(), g["room"]?.GetValue<string>()));
            }

            goals = new PlanGoals((int)hour, reserve, (int)pending, items);
        }

        return Result<NeedPlan?>.Ok(new NeedPlan(habits, (int)jitter, (int)retry, anticipate, goals));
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
