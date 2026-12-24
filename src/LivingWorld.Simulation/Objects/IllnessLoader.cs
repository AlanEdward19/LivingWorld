using System.Globalization;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Objects;

/// <summary>#321: lê o bloco <c>Illness</c> (perfis de doença do sandbox, remédio, médico, comportamento do doente) com o caminho do campo em cada erro. Ausente = nulo (ninguém adoece no
/// sandbox, byte a byte como antes). Precisa do bloco <c>Symptoms</c>: cada perfil e o alívio do remédio são causas de episódio de lá.</summary>
public static class IllnessLoader
{
    private const string Root = "Illness";
    private static readonly string[] Vias = ["home", "talk", "visit", "work", "shop"];
    private static readonly string[] TextKeys = ["onset", "bought", "noMedicine", "doctor", "noDoctor", "recovered", "sickNote", "checkup"];

    public static Result<IllnessRules?> Parse(JsonNode? node, IReadOnlyList<ObjectDescriptor> objects, SymptomRules? symptoms, IReadOnlyList<NeedDef>? needs = null)
    {
        if (node is null) return Result<IllnessRules?>.Ok(null);
        if (node is not JsonObject o) return Fail($"{Root}: precisa ser um objeto {{profiles, remedy?, doctor?, ...}}");
        if (symptoms is null) return Fail($"{Root}: precisa do bloco Symptoms (a doença se sente pelos sintomas)");
        bool Episode(string id) => symptoms.Cause(id) is { Need: null };
        if (o["profiles"] is not JsonArray list || list.Count == 0) return Fail($"{Root}.profiles: lista de perfis obrigatória");
        var profiles = new List<IllnessProfile>();
        for (int i = 0; i < list.Count; i++)
        {
            string at = $"{Root}.profiles[{i}]";
            if (list[i] is not JsonObject p || !Text(p["id"], out var id) || id.Length is 0 or > 24 || !Text(p["name"], out var name) || name.Length is 0 or > 40)
                return Fail($"{at}: {{id (até 24), name (até 40)}}");
            if (profiles.Any(x => x.Id == id)) return Fail($"{at}.id: '{id}' repetido");
            if (!Text(p["cause"], out var cause) || !Episode(cause)) return Fail($"{at}.cause: causa de episódio (sem need) de Symptoms.causes");
            if (!Pair(p["incubationH"], 0, 720, out var incMin, out var incMax)) return Fail($"{at}.incubationH: [mínimo, máximo] em horas, de 0 a 720");
            double before = 0, after = 0;
            if (p["contagiousBeforeH"] is { } bn && (!Number(bn, out before) || before is < 0 or > 720)) return Fail($"{at}.contagiousBeforeH: horas de 0 a 720");
            if (p["contagiousAfterH"] is { } an && (!Number(an, out after) || after is < 0 or > 720)) return Fail($"{at}.contagiousAfterH: horas de 0 a 720");
            var contact = new SortedDictionary<string, double>(StringComparer.Ordinal);
            if (p["contact"] is { } cn)
            {
                if (cn is not JsonObject co) return Fail($"{at}.contact: {{via: chance 0-1}} com via em {string.Join("|", Vias)}");
                foreach (var (via, v) in co)
                    if (!Vias.Contains(via) || !Number(v, out var chance) || chance is < 0 or > 1) return Fail($"{at}.contact.{via}: via {string.Join("|", Vias)} com chance de 0 a 1");
                    else contact[via] = chance;
            }

            if (p["ambient"] is not JsonArray amb) return Fail($"{at}.ambient: [[idade, casos por ano], ...]");
            var ambient = new List<IllnessAgeRate>();
            for (int a = 0; a < amb.Count; a++)
            {
                if (amb[a] is not JsonArray pair || pair.Count != 2 || !Number(pair[0], out var age) || age is < 0 or > 150 || !Number(pair[1], out var perYear) || perYear is < 0 or > 50
                    || ambient.Count > 0 && age <= ambient[^1].FromAge)
                    return Fail($"{at}.ambient[{a}]: [idade 0-150 crescente, casos por ano 0-50]");
                ambient.Add(new IllnessAgeRate((int)age, perYear));
            }

            List<double>? season = null;
            if (p["season"] is { } sn)
            {
                if (sn is not JsonArray sa || sa.Count != 12) return Fail($"{at}.season: 12 pesos, um por mês");
                season = [];
                foreach (var w in sa)
                    if (!Number(w, out var weight) || weight is < 0 or > 10) return Fail($"{at}.season: pesos de 0 a 10");
                    else season.Add(weight);
            }

            double immunity = 0;
            if (p["immunityDays"] is { } imn && (!Number(imn, out immunity) || immunity is < 0 or > 36500)) return Fail($"{at}.immunityDays: dias de 0 a 36500");
            double sevMin = 1, sevMax = 1;
            if (p["severity"] is { } sev && !PairD(sev, 0.1, 3, out sevMin, out sevMax)) return Fail($"{at}.severity: [mínimo, máximo] de 0,1 a 3");
            double shorten = 0;
            if (p["doctorShorten"] is { } dsn && (!Number(dsn, out shorten) || shorten is < 0 or > 0.9)) return Fail($"{at}.doctorShorten: fração de 0 a 0,9");
            SortedDictionary<string, double>? neglect = null;
            if (p["neglect"] is { } ng)
            {
                if (ng is not JsonObject no) return Fail($"{at}.neglect: {{necessidade: casos a mais por ano}}");
                neglect = new SortedDictionary<string, double>(StringComparer.Ordinal);
                foreach (var (need, v) in no)
                    if (needs?.Any(d => d.Id == need && d.Effects?.Any(e => e.Target == NeedEffectTargets.Sickness) == true) != true) return Fail($"{at}.neglect.{need}: necessidade de Needs com um efeito de alvo {NeedEffectTargets.Sickness}");
                    else if (!Number(v, out var extra) || extra is < 0 or > 50) return Fail($"{at}.neglect.{need}: casos a mais por ano, de 0 a 50");
                    else neglect[need] = extra;
            }

            bool seeDoctor = p["seeDoctor"] is JsonValue sd && sd.TryGetValue(out bool see) && see;
            profiles.Add(new IllnessProfile(id, name, cause, incMin, incMax, (int)before, (int)after, contact, ambient, season, (int)immunity, sevMin, sevMax, shorten, seeDoctor, neglect));
        }

        IllnessMedicine? medicine = null;
        if (o["remedy"] is { } mn)
        {
            string at = $"{Root}.remedy";
            if (mn is not JsonObject m || !Number(m["resource"], out var resource) || resource < 1) return Fail($"{at}.resource: id do recurso (o remédio que a loja vende)");
            if (!Text(m["use"], out var use) || !objects.Any(x => x.Uses?.Any(u => u.Id == use && u.Remedy && u.Consumes?.Any(c => c.Resource == (int)resource) == true) == true))
                return Fail($"{at}.use: uso de um objeto com remedy e consumes do recurso");
            if (!Text(m["relief"], out var relief) || !Episode(relief)) return Fail($"{at}.relief: causa de episódio de Symptoms.causes (o alívio)");
            if (m["treats"] is not JsonArray tr || tr.Count == 0) return Fail($"{at}.treats: sintomas que o remédio trata");
            var treats = new List<string>();
            foreach (var t in tr)
                if (!Text(t, out var symptom) || symptoms.Find(symptom) is null) return Fail($"{at}.treats: sintomas de Symptoms.defs");
                else treats.Add(symptom);
            if (!Number(m["takeAbove"], out var take) || take is < 0 or > 100) return Fail($"{at}.takeAbove: intensidade de 0 a 100");
            if (!Number(m["everyH"], out var every) || every is < 1 or > 48) return Fail($"{at}.everyH: horas de 1 a 48");
            if (!Number(m["buyUnits"], out var units) || units is < 1 or > 50) return Fail($"{at}.buyUnits: doses de 1 a 50");
            if (!Number(m["shopMin"], out var shop) || shop is < 1 or > 120) return Fail($"{at}.shopMin: minutos de 1 a 120");
            medicine = new IllnessMedicine((int)resource, use, relief, treats, take, (int)every, (int)units, (int)shop);
        }

        IllnessDoctor? doctor = null;
        if (o["doctor"] is { } dn)
        {
            string at = $"{Root}.doctor";
            if (dn is not JsonObject d || !Text(d["name"], out var name) || name.Length is 0 or > 40) return Fail($"{at}.name: texto de 1 a 40");
            if (!Number(d["fee"], out var fee) || fee is < 0 or > 100000) return Fail($"{at}.fee: moedas de 0 a 100000");
            if (!Number(d["travelMin"], out var travel) || travel is < 1 or > 240) return Fail($"{at}.travelMin: minutos de 1 a 240");
            if (!Number(d["consultMin"], out var consult) || consult is < 1 or > 480) return Fail($"{at}.consultMin: minutos de 1 a 480");
            if (!Pair(d["hours"], 0, 24, out var open, out var close) || open >= close) return Fail($"{at}.hours: [abre, fecha] de 0 a 24");
            List<int>? days = null;
            if (d["days"] is { } dd)
            {
                if (dd is not JsonArray da) return Fail($"{at}.days: dias da semana (0 a 6)");
                days = [];
                foreach (var x in da)
                    if (!Number(x, out var day) || day is < 0 or > 6) return Fail($"{at}.days: dias da semana (0 a 6)");
                    else days.Add((int)day);
            }

            if (!Number(d["afterH"], out var afterH) || afterH is < 1 or > 720) return Fail($"{at}.afterH: horas de 1 a 720");
            if (!Number(d["above"], out var above) || above is < 0 or > 100) return Fail($"{at}.above: intensidade de 0 a 100");
            string? dRelief = null;
            if (d["relief"] is { } rn && (!Text(rn, out dRelief) || !Episode(dRelief))) return Fail($"{at}.relief: causa de episódio de Symptoms.causes");
            double note = 0;
            if (d["noteDays"] is { } nd && (!Number(nd, out note) || note is < 0 or > 30)) return Fail($"{at}.noteDays: dias de 0 a 30");
            doctor = new IllnessDoctor(name, (long)fee, (int)travel, (int)consult, open, close, days, (int)afterH, above, dRelief, (int)note);
        }

        double avoid = 100, carer = 1;
        if (o["avoidVisitAbove"] is { } av && (!Number(av, out avoid) || avoid is < 0 or > 100)) return Fail($"{Root}.avoidVisitAbove: intensidade de 0 a 100");
        if (o["carerFactor"] is { } cf && (!Number(cf, out carer) || carer is < 1 or > 5)) return Fail($"{Root}.carerFactor: de 1 a 5");
        int dayFrom = 7, dayTo = 21;
        if (o["dayHours"] is { } dh && (!Pair(dh, 0, 24, out dayFrom, out dayTo) || dayFrom >= dayTo)) return Fail($"{Root}.dayHours: [de, até] de 0 a 24");
        double withNote = 0, without = 0;
        if (o["sickPay"] is { } sp)
        {
            if (sp is not JsonObject spo || !Number(spo["withNote"], out withNote) || withNote is < 0 or > 1 || !Number(spo["without"], out without) || without is < 0 or > 1)
                return Fail($"{Root}.sickPay: {{withNote, without}} frações de 0 a 1 do turno");
        }

        var texts = Words(o["texts"], out var error);
        if (error is not null) return Fail(error);
        return Result<IllnessRules?>.Ok(new IllnessRules(profiles, medicine, doctor, avoid, carer, dayFrom, dayTo, withNote, without, texts));
    }

    private static IReadOnlyDictionary<string, string>? Words(JsonNode? node, out string? error)
    {
        error = null;
        if (node is null) return null;
        if (node is not JsonObject o) { error = $"{Root}.texts: {{{string.Join(", ", TextKeys)}}}"; return null; }
        var words = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, v) in o)
        {
            if (!TextKeys.Contains(key) || !Text(v, out var text) || text.Length is 0 or > 160) { error = $"{Root}.texts.{key}: use {string.Join("|", TextKeys)} com texto de 1 a 160"; return null; }
            words[key] = text;
        }

        return words;
    }

    private static bool Pair(JsonNode? node, int min, int max, out int a, out int b)
    {
        a = b = 0;
        if (!PairD(node, min, max, out var x, out var y) || x != Math.Floor(x) || y != Math.Floor(y)) return false;
        (a, b) = ((int)x, (int)y);
        return true;
    }

    private static bool PairD(JsonNode? node, double min, double max, out double a, out double b)
    {
        a = b = 0;
        return node is JsonArray arr && arr.Count == 2 && Number(arr[0], out a) && Number(arr[1], out b) && a >= min && b <= max && a <= b;
    }

    private static Result<IllnessRules?> Fail(string error) => Result<IllnessRules?>.Fail(error);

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
