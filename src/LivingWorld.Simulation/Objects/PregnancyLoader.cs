using System.Globalization;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Objects;

/// <summary>#323: lê o bloco <c>Pregnancy</c> (a gravidez vivida no corpo do sandbox) com o caminho do campo em cada erro. Ausente = nulo (a gravidez do motor segue sem mudar o corpo, byte a byte).</summary>
public static class PregnancyLoader
{
    private const string Root = "Pregnancy";
    private static readonly string[] TextKeys = ["leave", "prenatal", "cooked", "chores", "craving", "craved", "cravingGo", "cravingSelf", "cravingNone", "cookedCraving"];
    private static readonly string[] Targets = ["hunger", "sleep", "walk", "rest"];

    /// <param name="symptoms">Os sintomas do bloco <c>Symptoms</c> (o mal da gravidez é sentido por eles).</param>
    /// <param name="catalogNeed">Uma necessidade do catálogo é um alvo válido (a bexiga: o fator vale onde ela enche com a água do corpo, <c>HomeLife.Kidney</c>).</param>
    /// <param name="knownUse">O uso do cheiro existe em algum objeto.</param>
    /// <param name="hasDoctor">O bloco <c>Illness</c> tem o posto de saúde (o pré-natal é lá; sem posto no dado, o pré-natal é validado e fica de fora, o resto da gravidez vale).</param>
    /// <param name="knownKind">#420: o tipo de comida existe em <c>Spoilage.items[].kinds</c> (o desejo e a aversão são deles); nulo: o bloco <c>cravings</c> é recusado.</param>
    public static Result<PregnancyRules?> Parse(JsonNode? node, SymptomRules? symptoms, Func<string, bool> catalogNeed, Func<string, bool> knownUse, bool hasDoctor, Func<string, bool>? knownKind = null)
    {
        if (node is null) return Result<PregnancyRules?>.Ok(null);
        if (node is not JsonObject o) return Fail($"{Root}: precisa ser um objeto {{effects, factors, leave?, prenatal?, partner?, texts?}}");
        if (symptoms is null) return Fail($"{Root}: precisa do bloco Symptoms (o enjoo e a dor são sintomas)");
        var effects = new List<PregnancyEffect>();
        if (o["effects"] is { } en)
        {
            if (en is not JsonArray ea) return Fail($"{Root}.effects: lista");
            for (int i = 0; i < ea.Count; i++)
            {
                string at = $"{Root}.effects[{i}]";
                if (ea[i] is not JsonObject e || !Text(e["id"], out var id) || id.Length is 0 or > 32) return Fail($"{at}.id: texto de 1 a 32");
                if (e["peak"] is not JsonObject po || po.Count == 0) return Fail($"{at}.peak: {{sintoma: pico 0-100}}");
                var peaks = new List<SymptomPeak>();
                foreach (var (symptom, v) in po.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                    if (symptoms.Find(symptom) is null || !Number(v, out var peak) || peak is <= 0 or > 100) return Fail($"{at}.peak.{symptom}: sintoma de Symptoms.defs com pico de 0 a 100");
                    else peaks.Add(new SymptomPeak(symptom, peak));
                if (Weeks(e["weeks"]) is not { } weeks) return Fail($"{at}.weeks: [começa, pico, fica até, acaba] em semanas crescentes de 0 a 45");
                List<StartPoint>? hours = null;
                if (e["hours"] is { } hn)
                {
                    if (hn is not JsonArray ha || ha.Count < 2) return Fail($"{at}.hours: pontos [hora 0-24, fração 0-1] em ordem");
                    hours = [];
                    foreach (var p in ha)
                        if (p is not JsonArray pa || pa.Count != 2 || !Number(pa[0], out var h) || !Number(pa[1], out var share) || h is < 0 or > 24 || share is < 0 or > 1 || hours.Count > 0 && h <= hours[^1].Hour)
                            return Fail($"{at}.hours: pontos [hora 0-24, fração 0-1] em ordem");
                        else hours.Add(new StartPoint(h, share));
                }

                double dayMin = 1, dayMax = 1;
                if (e["day"] is { } dn && (dn is not JsonArray da || da.Count != 2 || !Number(da[0], out dayMin) || !Number(da[1], out dayMax) || dayMin < 0 || dayMax > 2 || dayMin > dayMax))
                    return Fail($"{at}.day: [mínimo, máximo] da força do dia, de 0 a 2");
                PregnancySmell? smell = null;
                if (e["smell"] is { } sn)
                {
                    if (sn is not JsonObject so || so["uses"] is not JsonArray ua || ua.Count == 0 || !Number(so["add"], out var add) || add is <= 0 or > 100) return Fail($"{at}.smell: {{uses: [usos], add: 1-100}}");
                    var uses = new List<string>();
                    foreach (var u in ua)
                        if (!Text(u, out var use) || !knownUse(use)) return Fail($"{at}.smell.uses: uso de algum objeto");
                        else uses.Add(use);
                    smell = new PregnancySmell(uses, add);
                }

                effects.Add(new PregnancyEffect(id, peaks, weeks, hours, dayMin, dayMax, smell));
            }
        }

        var factors = new List<PregnancyFactor>();
        if (o["factors"] is { } fn)
        {
            if (fn is not JsonArray fa) return Fail($"{Root}.factors: lista");
            for (int i = 0; i < fa.Count; i++)
            {
                string at = $"{Root}.factors[{i}]";
                if (fa[i] is not JsonObject f || !Text(f["target"], out var target) || !Targets.Contains(target) && !catalogNeed(target)) return Fail($"{at}.target: {string.Join("|", Targets)} ou uma necessidade do catálogo (a bexiga)");
                if (!Number(f["factor"], out var factor) || factor is < 0.3 or > 3) return Fail($"{at}.factor: de 0,3 a 3");
                if (Weeks(f["weeks"]) is not { } weeks) return Fail($"{at}.weeks: [começa, pico, fica até, acaba] em semanas crescentes de 0 a 45");
                factors.Add(new PregnancyFactor(target, factor, weeks));
            }
        }

        PregnancyLeave? leave = null;
        if (o["leave"] is { } ln)
            if (ln is not JsonObject lo || !Number(lo["fromWeek"], out var from) || from is < 20 or > 42 || !Number(lo["pay"], out var pay) || pay is < 0 or > 1) return Fail($"{Root}.leave: {{fromWeek 20-42, pay: fração 0-1 do turno}}");
            else leave = new PregnancyLeave(from, pay);
        PregnancyPrenatal? prenatal = null;
        if (o["prenatal"] is { } pn)
        {
            string at = $"{Root}.prenatal";
            if (pn is not JsonObject pobj || pobj["weeks"] is not JsonArray wa || wa.Count == 0) return Fail($"{at}.weeks: semanas crescentes de 4 a 42");
            var weeks = new List<int>();
            foreach (var w in wa)
                if (!Number(w, out var week) || week != Math.Floor(week) || week is < 4 or > 42 || weeks.Count > 0 && week <= weeks[^1]) return Fail($"{at}.weeks: semanas crescentes de 4 a 42");
                else weeks.Add((int)week);
            if (!Number(pobj["fee"], out var fee) || fee is < 0 or > 100000) return Fail($"{at}.fee: moedas de 0 a 100000");
            if (!Number(pobj["consultMin"], out var consult) || consult is < 5 or > 240) return Fail($"{at}.consultMin: minutos de 5 a 240");
            prenatal = hasDoctor ? new PregnancyPrenatal(weeks, (long)fee, (int)consult) : null; // sem o posto de saúde no dado, ninguém vai ao pré-natal
        }

        PregnancyPartner? partner = null;
        if (o["partner"] is { } prn)
            if (prn is not JsonObject pro || !Number(pro["cookBelow"], out var cook) || cook is < 0 or > 100 || !Number(pro["choresFromWeek"], out var chores) || chores is < 0 or > 45)
                return Fail($"{Root}.partner: {{cookBelow: fome 0-100, choresFromWeek: 0-45}}");
            else partner = new PregnancyPartner(cook, chores);
        double offset = 2;
        if (o["weekOffset"] is { } wo && (!Number(wo, out offset) || offset is < 0 or > 4)) return Fail($"{Root}.weekOffset: semanas de 0 a 4");
        PregnancyPose? pose = null;
        if (o["pose"] is { } psn)
            if (psn is not JsonObject ps || !Text(ps["id"], out var poseId) || poseId.Length is 0 or > 24 || !Text(ps["symptom"], out var poseSymptom) || symptoms.Find(poseSymptom) is null
                || !Number(ps["above"], out var poseAbove) || poseAbove is < 0 or > 100 || !Text(ps["label"], out var poseLabel) || poseLabel.Length is 0 or > 40)
                return Fail($"{Root}.pose: {{id (até 24), symptom de Symptoms.defs, above 0-100, label (até 40)}}");
            else pose = new PregnancyPose(poseId, poseSymptom, poseAbove, poseLabel);
        SortedDictionary<string, string>? texts = null;
        if (o["texts"] is { } tn)
        {
            if (tn is not JsonObject to) return Fail($"{Root}.texts: {{{string.Join(", ", TextKeys)}}}");
            texts = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, v) in to)
                if (!TextKeys.Contains(key) || !Text(v, out var text) || text.Length is 0 or > 160) return Fail($"{Root}.texts.{key}: use {string.Join("|", TextKeys)} com texto de 1 a 160");
                else texts[key] = text;
        }

        PregnancyCravings? cravings = null;
        if (o["cravings"] is { } cn)
        {
            string at = $"{Root}.cravings";
            if (knownKind is null) return Fail($"{at}: precisa dos tipos de comida (Spoilage.items[].kinds)");
            if (cn is not JsonObject co || Weeks(co["weeks"]) is not { } cw) return Fail($"{at}.weeks: [começa, pico, fica até, acaba] em semanas crescentes de 0 a 45");
            if (!Number(co["chance"], out var chance) || chance is < 0 or > 1) return Fail($"{at}.chance: chance de 0 a 1 de um desejo no dia, no pico");
            if (KindWeights(co["kinds"], knownKind) is not { } ck) return Fail($"{at}.kinds: {{tipo de Spoilage.items[].kinds: peso > 0}}");
            if (!Number(co["buy"], out var buy) || buy != Math.Floor(buy) || buy is < 0 or > 20) return Fail($"{at}.buy: unidades de 0 a 20 que o parceiro compra");
            double fun = 0, weight = 1;
            if (co["fun"] is { } fn2 && (!Number(fn2, out fun) || fun is < 0 or > 100)) return Fail($"{at}.fun: diversão de 0 a 100 do desejo atendido");
            if (co["weight"] is { } wn && (!Number(wn, out weight) || weight is < 1 or > 10)) return Fail($"{at}.weight: peso de 1 a 10 do uso que serve o desejado");
            double eatBelow = 0;
            if (co["eatBelow"] is { } eb && (!Number(eb, out eatBelow) || eatBelow is < 0 or > 100)) return Fail($"{at}.eatBelow: fome de 0 a 100 abaixo da qual ela come o desejado que está em casa");
            PregnancyAversions? aversions = null;
            if (co["aversions"] is { } an)
            {
                if (an is not JsonObject ao || Weeks(ao["weeks"]) is not { } aw) return Fail($"{at}.aversions.weeks: [começa, pico, fica até, acaba] em semanas crescentes de 0 a 45");
                if (KindWeights(ao["kinds"], knownKind) is not { } ak) return Fail($"{at}.aversions.kinds: {{tipo de Spoilage.items[].kinds: peso > 0}}");
                if (!Number(ao["count"], out var count) || count != Math.Floor(count) || count < 1 || count > ak.Count) return Fail($"{at}.aversions.count: de 1 ao número de tipos");
                aversions = new PregnancyAversions(aw, (int)count, ak);
            }

            cravings = new PregnancyCravings(cw, chance, ck, (int)buy, fun, weight, aversions, eatBelow);
        }

        return Result<PregnancyRules?>.Ok(new PregnancyRules(effects, factors, leave, prenatal, partner, offset, pose, texts, cravings));
    }

    private static SortedDictionary<string, double>? KindWeights(JsonNode? node, Func<string, bool> knownKind)
    {
        if (node is not JsonObject o || o.Count == 0) return null;
        var weights = new SortedDictionary<string, double>(StringComparer.Ordinal);
        foreach (var (id, v) in o)
            if (!knownKind(id) || !Number(v, out var w) || w is <= 0 or > 100) return null;
            else weights[id] = w;
        return weights;
    }

    private static PregnancyWeeks? Weeks(JsonNode? node)
    {
        if (node is not JsonArray a || a.Count != 4) return null;
        var w = new double[4];
        for (int i = 0; i < 4; i++)
            if (!Number(a[i], out w[i]) || w[i] is < 0 or > 45 || i > 0 && w[i] < w[i - 1]) return null;
        return w[0] < w[1] && w[2] < w[3] ? new PregnancyWeeks(w[0], w[1], w[2], w[3]) : null;
    }

    private static Result<PregnancyRules?> Fail(string error) => Result<PregnancyRules?>.Fail(error);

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
