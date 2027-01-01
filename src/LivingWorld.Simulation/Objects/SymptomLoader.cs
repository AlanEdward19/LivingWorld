using System.Globalization;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Objects;

/// <summary>#320: lê o bloco <c>Symptoms</c> (sintomas, causas, desmaio) com o caminho do campo em cada erro. Ausente = nulo (o mundo sem sintomas, byte a byte como antes).</summary>
public static partial class SymptomLoader
{
    private const string Root = "Symptoms";
    private static readonly string[] TextKeys = ["sickCall", "rest", "refuse"];

    public static Result<SymptomRules?> Parse(JsonNode? node, Func<string, bool> knownNeed)
    {
        if (node is null) return Result<SymptomRules?>.Ok(null);
        if (node is not JsonObject o) return Fail($"{Root}: precisa ser um objeto {{defs, causes, faint?, texts?}}");
        if (o["defs"] is not JsonArray defsNode || defsNode.Count == 0) return Fail($"{Root}.defs: lista de sintomas obrigatória");
        var defs = new List<SymptomDef>();
        for (int i = 0; i < defsNode.Count; i++)
        {
            string at = $"{Root}.defs[{i}]";
            if (defsNode[i] is not JsonObject d || !Text(d["id"], out var id) || id.Length is 0 or > 24 || !Text(d["name"], out var name) || name.Length is 0 or > 32)
                return Fail($"{at}: {{id (até 24), name (até 32)}}");
            if (defs.Any(x => x.Id == id)) return Fail($"{at}.id: '{id}' repetido");
            Dictionary<string, double>? refuse = null;
            if (d["refuse"] is { } rn)
            {
                if (rn is not JsonObject ro) return Fail($"{at}.refuse: {{necessidade: intensidade 0-100}}");
                refuse = [];
                foreach (var (need, v) in ro.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                {
                    if (!knownNeed(need) || !Number(v, out var above) || above is < 0 or > 100) return Fail($"{at}.refuse.{need}: necessidade conhecida com intensidade 0-100");
                    refuse[need] = above;
                }
            }

            double? rest = null, skip = null;
            if (d["restAbove"] is { } restNode) { if (!Number(restNode, out var r) || r is < 0 or > 100) return Fail($"{at}.restAbove: intensidade 0-100"); rest = r; }
            if (d["skipShiftAbove"] is { } skipNode) { if (!Number(skipNode, out var s) || s is < 0 or > 100) return Fail($"{at}.skipShiftAbove: intensidade 0-100"); skip = s; }
            double walk = 0, work = 0;
            if (d["walkLoss"] is { } wl && (!Number(wl, out walk) || walk is < 0 or > 0.9)) return Fail($"{at}.walkLoss: fração de 0 a 0,9");
            if (d["workLoss"] is { } wk && (!Number(wk, out work) || work is < 0 or > 1)) return Fail($"{at}.workLoss: fração de 0 a 1");
            SortedDictionary<string, double>? drain = null;
            if (d["drain"] is { } dn) // #322: a diarreia esvazia a bexiga e tira a água do corpo
            {
                if (dn is not JsonObject dobj) return Fail($"{at}.drain: {{necessidade: pontos por hora com a intensidade em 100}}");
                drain = new SortedDictionary<string, double>(StringComparer.Ordinal);
                foreach (var (need, v) in dobj.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                {
                    if (!knownNeed(need) || !Number(v, out var perHour) || perHour is <= 0 or > 100) return Fail($"{at}.drain.{need}: necessidade conhecida com 1 a 100 pontos por hora");
                    drain[need] = perHour;
                }
            }

            SortedDictionary<string, double>? yields = null;
            if (d["yields"] is { } yn) // #1147: a fome abaixo da qual o enjoo moderado cede
            {
                if (yn is not JsonObject yo) return Fail($"{at}.yields: {{necessidade: nível 0-100}}");
                yields = new SortedDictionary<string, double>(StringComparer.Ordinal);
                foreach (var (need, v) in yo.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                {
                    if (refuse?.ContainsKey(need) != true || !Number(v, out var line) || line is < 0 or > 100) return Fail($"{at}.yields.{need}: necessidade de refuse com nível 0-100");
                    yields[need] = line;
                }
            }

            SortedDictionary<string, double>? floor = null;
            if (d["floor"] is { } fn) // #837, #971: a fome abaixo da qual nenhum enjoo recusa a comida
            {
                if (fn is not JsonObject fo) return Fail($"{at}.floor: {{necessidade: nível 0-100}}");
                floor = new SortedDictionary<string, double>(StringComparer.Ordinal);
                foreach (var (need, v) in fo.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                {
                    if (refuse?.ContainsKey(need) != true || !Number(v, out var least) || least is < 0 or > 100) return Fail($"{at}.floor.{need}: necessidade de refuse com nível 0-100");
                    floor[need] = least;
                }
            }

            defs.Add(new SymptomDef(id, name, refuse, rest, skip, walk, work, drain, yields, floor));
        }

        if (o["causes"] is not JsonArray causesNode) return Fail($"{Root}.causes: lista de causas obrigatória");
        var causes = new List<SymptomCause>();
        for (int i = 0; i < causesNode.Count; i++)
        {
            string at = $"{Root}.causes[{i}]";
            if (causesNode[i] is not JsonObject c || !Text(c["id"], out var id) || id.Length is 0 or > 32) return Fail($"{at}.id: texto de 1 a 32");
            if (causes.Any(x => x.Id == id)) return Fail($"{at}.id: '{id}' repetido");
            if (c["peak"] is not JsonObject po || po.Count == 0) return Fail($"{at}.peak: {{sintoma: pico 0-100}}");
            var peaks = new List<SymptomPeak>();
            foreach (var (symptom, v) in po.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                if (defs.All(x => x.Id != symptom) || !Number(v, out var peak) || peak is < -100 or > 100) return Fail($"{at}.peak.{symptom}: sintoma de defs com pico de -100 a 100 (negativo: o alívio do remédio, #321)");
                peaks.Add(new SymptomPeak(symptom, peak));
            }

            if (c["need"] is { } needNode)
            {
                if (!Text(needNode, out var need) || !knownNeed(need)) return Fail($"{at}.need: necessidade conhecida");
                if (peaks.Any(p => p.Peak < 0)) return Fail($"{at}.peak: a causa do corpo de agora (need) só tem pico de 0 a 100");
                if (!Number(c["below"], out var below) || below is <= 0 or > 100) return Fail($"{at}.below: nível de 1 a 100 (abaixo dele o sintoma cresce até o pico em 0)");
                causes.Add(new SymptomCause(id, peaks, need, below));
                continue;
            }

            double rise = 0, hold = 0, fall = 0;
            if (c["riseMin"] is { } rn && (!Number(rn, out rise) || rise is < 0 or > 20160)) return Fail($"{at}.riseMin: minutos de 0 a 20160");
            if (c["holdMin"] is { } hn && (!Number(hn, out hold) || hold is < 0 or > 525600)) return Fail($"{at}.holdMin: minutos de 0 a 525600");
            if (c["fallMin"] is { } fn && (!Number(fn, out fall) || fall is < 0 or > 20160)) return Fail($"{at}.fallMin: minutos de 0 a 20160");
            if (rise + hold + fall <= 0) return Fail($"{at}: o episódio precisa durar (riseMin + holdMin + fallMin > 0) ou ter need");
            causes.Add(new SymptomCause(id, peaks, null, 0, (int)rise, (int)hold, (int)fall));
        }

        FaintRules? faint = null;
        if (o["faint"] is { } faintNode)
        {
            var parsed = ParseFaint(faintNode, defs, causes);
            if (!parsed.IsSuccess) return Fail(parsed.Error!);
            faint = parsed.Value;
        }

        VomitRules? vomit = null;
        if (o["vomit"] is { } vomitNode) // #322: vomitar com a náusea forte
        {
            string at = $"{Root}.vomit";
            if (vomitNode is not JsonObject v || !Text(v["from"], out var from) || defs.All(x => x.Id != from)) return Fail($"{at}.from: sintoma de defs");
            if (!Number(v["above"], out var above) || above is < 0 or >= 100) return Fail($"{at}.above: intensidade de 0 a 99");
            if (!Number(v["perHour"], out var perHour) || perHour is < 0 or > 1) return Fail($"{at}.perHour: chance por hora de 0 a 1 (com a intensidade em 100)");
            if (!Text(v["use"], out var use) || use.Length is 0 or > 40) return Fail($"{at}.use: id do uso (o vaso)");
            var vomitTexts = Words(v["texts"], $"{at}.texts", ["vomited", "street", "work", "visit", "label"], out var vomitError);
            if (vomitError is not null) return Fail(vomitError);
            string? relief = null;
            if (v["relief"] is { } reliefNode && (!Text(reliefNode, out relief) || causes.FirstOrDefault(c => c.Id == relief) is not { Need: null })) return Fail($"{at}.relief: causa de episódio (sem need) de causes");
            double outMin = 0;
            if (v["outMin"] is { } outNode && (!Number(outNode, out outMin) || outMin is < 1 or > 30)) return Fail($"{at}.outMin: minutos de 1 a 30");
            vomit = new VomitRules(from, above, perHour, use, vomitTexts, relief, (int)outMin);
        }

        var texts = Words(o["texts"], $"{Root}.texts", TextKeys, out var error);
        if (error is not null) return Fail(error);
        var triggers = ParseTriggers(o, causes);
        if (!triggers.IsSuccess) return Fail(triggers.Error!);
        var (heat, effort, fright, help) = triggers.Value;
        return Result<SymptomRules?>.Ok(new SymptomRules(defs, causes, faint, texts, vomit, heat, effort, fright, help));
    }

    private static Result<FaintRules?> ParseFaint(JsonNode node, List<SymptomDef> defs, List<SymptomCause> causes)
    {
        string at = $"{Root}.faint";
        if (node is not JsonObject f) return Result<FaintRules?>.Fail($"{at}: precisa ser um objeto");
        if (f["from"] is not JsonObject fo || fo.Count == 0) return Result<FaintRules?>.Fail($"{at}.from: {{sintoma: peso 0-2}}");
        var from = new SortedDictionary<string, double>(StringComparer.Ordinal);
        foreach (var (symptom, v) in fo)
        {
            if (defs.All(x => x.Id != symptom) || !Number(v, out var weight) || weight is < 0 or > 2) return Result<FaintRules?>.Fail($"{at}.from.{symptom}: sintoma de defs com peso 0-2");
            from[symptom] = weight;
        }

        if (!Number(f["above"], out var above) || above is < 0 or >= 100) return Result<FaintRules?>.Fail($"{at}.above: nota de 0 a 99");
        if (!Number(f["perHour"], out var perHour) || perHour is < 0 or > 1) return Result<FaintRules?>.Fail($"{at}.perHour: chance por hora de 0 a 1 (com a nota em 100)");
        if (f["downMin"] is not JsonArray down || down.Count != 2 || !Number(down[0], out var downMin) || !Number(down[1], out var downMax) || downMin < 1 || downMax < downMin || downMax > 30)
            return Result<FaintRules?>.Fail($"{at}.downMin: [mínimo, máximo] em minutos, de 1 a 30");
        string? after = null;
        if (f["after"] is { } afterNode && (!Text(afterNode, out after) || causes.FirstOrDefault(c => c.Id == after) is not { Need: null })) return Result<FaintRules?>.Fail($"{at}.after: causa de episódio (sem need) de causes");
        double aid = 3, repeatHours = 24, repeatCount = 2;
        if (f["aidMin"] is { } an && (!Number(an, out aid) || aid is < 0 or > 60)) return Result<FaintRules?>.Fail($"{at}.aidMin: minutos de 0 a 60");
        if (f["repeatHours"] is { } rh && (!Number(rh, out repeatHours) || repeatHours is < 1 or > 720)) return Result<FaintRules?>.Fail($"{at}.repeatHours: horas de 1 a 720");
        if (f["repeatCount"] is { } rc && (!Number(rc, out repeatCount) || repeatCount is < 2 or > 10)) return Result<FaintRules?>.Fail($"{at}.repeatCount: de 2 a 10");
        var texts = Words(f["texts"], $"{at}.texts", ["fainted", "aided", "again"], out var e1);
        var labels = Words(f["labels"], $"{at}.labels", ["fainted", "aiding"], out var e2);
        var poses = Words(f["poses"], $"{at}.poses", ["fainted", "aiding"], out var e3);
        if ((e1 ?? e2 ?? e3) is { } error) return Result<FaintRules?>.Fail(error);
        return Result<FaintRules?>.Ok(new FaintRules(from, above, perHour, (int)Math.Round(downMin), (int)Math.Round(downMax), after,
            (int)aid, (int)repeatHours, (int)repeatCount, texts, labels, poses));
    }

    private static IReadOnlyDictionary<string, string>? Words(JsonNode? node, string at, string[] keys, out string? error)
    {
        error = null;
        if (node is null) return null;
        if (node is not JsonObject o) { error = $"{at}: {{{string.Join(", ", keys)}}}"; return null; }
        var words = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, v) in o)
        {
            if (!keys.Contains(key) || !Text(v, out var text) || text.Length is 0 or > 120) { error = $"{at}.{key}: use {string.Join("|", keys)} com texto de 1 a 120"; return null; }
            words[key] = text;
        }

        return words;
    }

    private static Result<SymptomRules?> Fail(string error) => Result<SymptomRules?>.Fail(error);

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
