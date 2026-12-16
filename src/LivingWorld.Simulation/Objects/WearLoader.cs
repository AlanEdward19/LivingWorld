using System.Globalization;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Objects;

/// <summary>#424: lê o bloco <c>Wear</c> (os móveis que gastam pelo uso) com o caminho do campo em cada erro. Ausente = nulo (nenhum móvel gasta, como antes).</summary>
public static class WearLoader
{
    private const string Root = "Wear";
    private static readonly string[] TextKeys = ["broke", "fixed", "blocked"];

    /// <param name="objects">Os objetos do catálogo (a peça e os usos precisam existir).</param>
    /// <param name="knownMoment">O momento do humor existe com o gatilho <c>wear</c>.</param>
    /// <param name="storage">#428: o objeto é peça de guarda de <c>Spoilage.storage</c> (pode gastar pelas horas ligada, <c>run: on</c>).</param>
    public static Result<WearRules?> Parse(JsonNode? node, IReadOnlyList<ObjectDescriptor> objects, Func<string, bool> knownMoment, Func<string, bool>? storage = null)
    {
        if (node is null) return Result<WearRules?>.Ok(null);
        if (node is not JsonObject o || o["items"] is not JsonArray list || list.Count == 0) return Fail($"{Root}.items: lista de objetos que gastam pelo uso");
        var items = new List<WearItem>();
        for (int i = 0; i < list.Count; i++)
        {
            string at = $"{Root}.items[{i}]";
            if (list[i] is not JsonObject it || !Text(it["object"], out var obj) || objects.FirstOrDefault(x => x.Id == obj) is not { } descriptor) return Fail($"{at}.object: objeto de Objects");
            if (items.Any(x => x.Object == obj)) return Fail($"{at}.object: '{obj}' repetido");
            if (!Text(it["name"], out var name) || name.Length is 0 or > 48) return Fail($"{at}.name: a parte que gasta, texto de 1 a 48");
            var uses = new List<string>(); // vazia: nenhum uso gasta a peça (o controle sem uso)
            if (it["uses"] is not JsonArray ua) return Fail($"{at}.uses: lista dos usos do objeto que o gastam");
            foreach (var u in ua)
                if (!Text(u, out var use) || descriptor.Uses?.Any(x => x.Id == use && x.Action is null) != true) return Fail($"{at}.uses: '{u}' não é uso (sem ação do motor) de {obj}");
                else uses.Add(use);
            bool sleep = it["sleep"] is JsonValue sv && sv.TryGetValue(out bool sb) && sb;
            if (sleep && !descriptor.UsePoints.Any(p => p.Action == (int)ActionType.Sleep)) return Fail($"{at}.sleep: {obj} não é cama (sem ponto de dormir)");
            if (!Number(it["lifeHours"], out var life) || life is < 1 or > 1_000_000) return Fail($"{at}.lifeHours: horas de uso da vida, de 1 a 1000000");
            if (!Number(it["wornAt"], out var wornAt) || wornAt is <= 0 or > 2) return Fail($"{at}.wornAt: a fração da vida em que a peça fica gasta, de 0 a 2");
            double breaks = 0;
            if (it["breakPerHour"] is { } bn && (!Number(bn, out breaks) || breaks is < 0 or > 1)) return Fail($"{at}.breakPerHour: chance de 0 a 1 por hora de uso no fim da vida");
            double start = 0;
            if (it["startAge"] is { } stn && (!Number(stn, out start) || start is < 0 or > 2)) return Fail($"{at}.startAge: a idade máxima da peça de partida, de 0 a 2 vidas");
            if (Effect(it["worn"], $"{at}.worn", knownMoment, out var worn) is { } wornError) return Fail(wornError);
            if (Effect(it["broken"], $"{at}.broken", knownMoment, out var broken) is { } brokenError) return Fail(brokenError);
            double repairHours = 0, repairTo = 0, cost = 0;
            if (breaks > 0)
            {
                if (it["repair"] is not JsonObject r || !Number(r["hours"], out repairHours) || repairHours is < 0 or > 2000) return Fail($"{at}.repair.hours: a peça que quebra pede o conserto (horas de 0 a 2000)");
                if (!Number(r["cost"], out cost) || cost is < 0 or > 1_000_000 || cost != Math.Floor(cost)) return Fail($"{at}.repair.cost: moedas inteiras de 0 a 1000000");
                if (r["to"] is { } tn && (!Number(tn, out repairTo) || repairTo is < 0 or > 2)) return Fail($"{at}.repair.to: o desgaste depois do conserto, de 0 a 2");
            }

            string? run = null; // #428: o tempo ligado também gasta
            if (it["run"] is { } rnode)
            {
                if (!Text(rnode, out var r) || r is not (WearItem.Lit or WearItem.On)) return Fail($"{at}.run: {WearItem.Lit} (horas com a luz acesa) ou {WearItem.On} (horas da guarda gelando)");
                if (r == WearItem.Lit && descriptor.Light is null) return Fail($"{at}.run: {obj} não tem luz");
                if (r == WearItem.On && storage?.Invoke(obj) != true) return Fail($"{at}.run: {obj} não é peça de guarda de Spoilage.storage");
                run = r;
            }

            Dictionary<string, string>? own = null;
            if (it["texts"] is { } itn)
            {
                if (itn is not JsonObject ito) return Fail($"{at}.texts: {{broke?, fixed?, blocked?}}");
                own = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var (key, v) in ito.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                    if (!TextKeys.Contains(key) || !Text(v, out var text) || text.Length is 0 or > 160) return Fail($"{at}.texts.{key}: chave {string.Join("|", TextKeys)} com texto de 1 a 160");
                    else own[key] = text;
            }

            items.Add(new WearItem(obj, name, uses, life, wornAt, breaks, start, worn, broken, repairHours, (long)cost, repairTo, sleep, run, own));
        }

        Dictionary<string, string>? texts = null;
        if (o["texts"] is { } tnode)
        {
            if (tnode is not JsonObject to) return Fail($"{Root}.texts: {{broke, fixed, blocked}}");
            texts = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, v) in to.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                if (!TextKeys.Contains(key) || !Text(v, out var text) || text.Length is 0 or > 160) return Fail($"{Root}.texts.{key}: chave {string.Join("|", TextKeys)} com texto de 1 a 160");
                else texts[key] = text;
        }

        return Result<WearRules?>.Ok(new WearRules(items, texts));
    }

    private static string? Effect(JsonNode? node, string at, Func<string, bool> knownMoment, out WearEffect effect)
    {
        effect = WearEffect.None;
        if (node is null) return null;
        if (node is not JsonObject e) return $"{at}: {{rate?, slow?, block?, moment?, leakPerHour?}}";
        double rate = 1, slow = 1, leak = 0;
        if (e["rate"] is { } rn && (!Number(rn, out rate) || rate is < 0 or > 2)) return $"{at}.rate: fator de 0 a 2 sobre o que o uso sobe";
        if (e["slow"] is { } sn && (!Number(sn, out slow) || slow is < 0.1 or > 5)) return $"{at}.slow: fator de 0,1 a 5 sobre o tempo do uso";
        bool block = e["block"] is JsonValue bv && bv.TryGetValue(out bool b) && b;
        string? moment = null;
        if (e["moment"] is { } mn)
        {
            if (!Text(mn, out var m) || !knownMoment(m)) return $"{at}.moment: momento de Moods.moments com o gatilho wear";
            moment = m;
        }

        if (e["leakPerHour"] is { } ln && (!Number(ln, out leak) || leak is < 0 or > 1)) return $"{at}.leakPerHour: horas medidas por hora, de 0 a 1";
        effect = new WearEffect(rate, slow, block, moment, leak);
        return null;
    }

    private static Result<WearRules?> Fail(string error) => Result<WearRules?>.Fail(error);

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
