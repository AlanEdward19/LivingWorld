using System.Globalization;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Objects;

/// <summary>#298: lê o bloco <c>Shopping</c> (as compras de comida da casa, o fornecedor das lojas, a torneira) com o caminho do campo em cada erro. Ausente = nulo (nada disso roda).</summary>
public static class ShoppingLoader
{
    private const string Root = "Shopping";
    private static readonly string[] TextKeys = ["goBig", "goTopUp", "noBuy", "stored", "ordered", "delivered", "broke", "fixed"];

    /// <param name="objects">os objetos do catálogo (o alimento e a refeição precisam de descritor)</param>
    /// <param name="spoilage">o bloco <c>Spoilage</c> (as compras de comida guardam na geladeira e no freezer: sem ele, não há conta da comida)</param>
    public static Result<ShoppingRules?> Parse(JsonNode? node, IReadOnlyList<ObjectDescriptor> objects, SpoilageRules? spoilage)
    {
        if (node is null) return Result<ShoppingRules?>.Ok(null);
        if (node is not JsonObject o) return Fail($"{Root}: precisa ser um objeto {{groceries?, supply?, tap?, texts?}}");
        bool Resource(double id) => objects.Any(x => x.ResourceId == (int)id);
        GroceryRules? groceries = null;
        if (o["groceries"] is { } gn)
        {
            const string at = Root + ".groceries";
            if (spoilage is null) return Fail($"{at}: precisa do bloco Spoilage (a compra é guardada na despensa, na geladeira e no freezer)");
            if (gn is not JsonObject g) return Fail($"{at}: {{resource, mealResource, perMemberPerDay, locationType, big, topUp, ...}}");
            if (!Number(g["resource"], out var res) || !Resource(res)) return Fail($"{at}.resource: recurso com descritor em Objects");
            if (!Number(g["mealResource"], out var meal) || !Resource(meal)) return Fail($"{at}.mealResource: recurso com descritor em Objects");
            if (!Number(g["perMemberPerDay"], out var perDay) || perDay is <= 0 or > 100) return Fail($"{at}.perMemberPerDay: unidades por morador por dia, acima de 0 até 100");
            if (!Number(g["locationType"], out var loc) || loc < 0) return Fail($"{at}.locationType: o tipo de lugar que vende");
            if (Run(g["big"], $"{at}.big", out var big) is { } e1) return Fail(e1);
            if (Run(g["topUp"], $"{at}.topUp", out var top) is { } e2) return Fail(e2);
            if (big!.TargetDays <= big.BelowDays || top!.TargetDays <= top.BelowDays) return Fail($"{at}: targetDays acima de belowDays em cada ida");
            double walk = 10, slack = 30, age = 16, hungerAbove = 40, retry = 30;
            if (g["walkMin"] is { } wn && (!Number(wn, out walk) || walk is < 1 or > 240)) return Fail($"{at}.walkMin: minutos de 1 a 240");
            if (g["slackMin"] is { } sn && (!Number(sn, out slack) || slack is < 0 or > 240)) return Fail($"{at}.slackMin: minutos de 0 a 240");
            if (g["minAgeYears"] is { } an && (!Number(an, out age) || age is < 0 or > 120)) return Fail($"{at}.minAgeYears: anos de 0 a 120");
            if (g["leaveHungerAbove"] is { } hn && (!Number(hn, out hungerAbove) || hungerAbove is < 0 or > 100)) return Fail($"{at}.leaveHungerAbove: fome de 0 a 100");
            if (g["retryMin"] is { } rn && (!Number(rn, out retry) || retry is < 1 or > 1440)) return Fail($"{at}.retryMin: minutos de 1 a 1440");
            GroceryDelivery? delivery = null;
            if (g["delivery"] is { } dn)
            {
                if (dn is not JsonObject d || !Number(d["fee"], out var fee) || !Number(d["hours"], out var hours) || !Number(d["belowDays"], out var below)
                    || fee is < 0 or > 100000 || hours is <= 0 or > 72 || below is <= 0 or > 30)
                    return Fail($"{at}.delivery: {{fee: 0 a 100000, hours: acima de 0 até 72, belowDays: acima de 0 até 30}}");
                delivery = new GroceryDelivery((long)fee, hours, below);
            }

            GroceryRainWait? waitRain = null;
            if (g["waitRain"] is { } wr)
            {
                if (wr is not JsonObject w || !Number(w["aboveDays"], out var above) || !Number(w["freshAboveDays"], out var freshAbove) || above is < 0 or > 30 || freshAbove is < 0 or > 30)
                    return Fail($"{at}.waitRain: {{aboveDays: 0 a 30, freshAboveDays: 0 a 30}}");
                waitRain = new GroceryRainWait(above, freshAbove);
            }

            groceries = new GroceryRules((int)res, (int)meal, perDay, (int)loc, big, top!, (int)walk, (int)slack, (int)age, hungerAbove, (int)retry, delivery, waitRain);
        }

        var supply = new List<SupplyRule>();
        if (o["supply"] is { } supplyNode)
        {
            if (supplyNode is not JsonArray sa) return Fail($"{Root}.supply: lista de {{locationType, resource, keep, everyDays, unitCost, hour?}}");
            for (int i = 0; i < sa.Count; i++)
            {
                string at = $"{Root}.supply[{i}]";
                if (sa[i] is not JsonObject s) return Fail($"{at}: objeto");
                if (!Number(s["locationType"], out var loc) || loc < 0) return Fail($"{at}.locationType: o tipo de lugar que recebe");
                if (!Number(s["resource"], out var res) || res is < 1 or > 100000) return Fail($"{at}.resource: id de recurso de 1 a 100000");
                if (!Number(s["keep"], out var keep) || keep is < 1 or > 100000) return Fail($"{at}.keep: unidades de 1 a 100000");
                if (!Number(s["everyDays"], out var every) || every is < 1 or > 365) return Fail($"{at}.everyDays: dias de 1 a 365");
                if (!Number(s["unitCost"], out var cost) || cost is < 0 or > 100000) return Fail($"{at}.unitCost: moedas de 0 a 100000");
                double hour = 6;
                if (s["hour"] is { } hn && (!Number(hn, out hour) || hour is < 0 or > 23)) return Fail($"{at}.hour: hora de 0 a 23");
                supply.Add(new SupplyRule((int)loc, (int)res, (long)keep, every, (long)cost, (int)hour));
            }
        }

        TapRule? tap = null;
        if (o["tap"] is { } tn)
        {
            if (tn is not JsonObject t || !Number(t["resource"], out var res) || !Resource(res) || !Number(t["keepPerMember"], out var keep) || keep is < 1 or > 100000)
                return Fail($"{Root}.tap: {{resource (com descritor), keepPerMember: 1 a 100000}}");
            tap = new TapRule((int)res, (long)keep);
        }

        IReadOnlyDictionary<string, string>? texts = null;
        if (o["texts"] is { } textsNode)
        {
            if (textsNode is not JsonObject tx) return Fail($"{Root}.texts: {{{string.Join(", ", TextKeys)}}}");
            var words = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, v) in tx)
            {
                if (!TextKeys.Contains(key) || !Text(v, out var text) || text.Length is 0 or > 140) return Fail($"{Root}.texts.{key}: use {string.Join("|", TextKeys)} com texto de 1 a 140");
                words[key] = text;
            }

            texts = words;
        }

        return Result<ShoppingRules?>.Ok(new ShoppingRules(groceries, supply, tap, texts));
    }

    private static string? Run(JsonNode? node, string at, out GroceryRun? run)
    {
        run = null;
        if (node is not JsonObject r) return $"{at}: {{belowDays, targetDays, stayMin, everyDays?, freshBelowDays?, freshOnly?}}";
        if (!Number(r["belowDays"], out var below) || below is < 0 or > 60) return $"{at}.belowDays: dias de 0 a 60";
        if (!Number(r["targetDays"], out var target) || target is <= 0 or > 90) return $"{at}.targetDays: dias acima de 0 até 90";
        if (!Number(r["stayMin"], out var stay) || stay is < 1 or > 240) return $"{at}.stayMin: minutos de 1 a 240";
        double every = 0, freshBelow = 0;
        if (r["everyDays"] is { } en && (!Number(en, out every) || every is < 0 or > 60)) return $"{at}.everyDays: dias de 0 (sem ritmo) a 60";
        if (r["freshBelowDays"] is { } fn && (!Number(fn, out freshBelow) || freshBelow is < 0 or > 60)) return $"{at}.freshBelowDays: dias de 0 a 60";
        bool freshOnly = false;
        if (r["freshOnly"] is { } fo && (fo is not JsonValue fv || !fv.TryGetValue(out freshOnly))) return $"{at}.freshOnly: verdadeiro ou falso";
        run = new GroceryRun(below, target, (int)stay, every, freshBelow, freshOnly);
        return null;
    }

    private static Result<ShoppingRules?> Fail(string error) => Result<ShoppingRules?>.Fail(error);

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
