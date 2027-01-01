using System.Globalization;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Objects;

/// <summary>#298: lê o bloco <c>Shopping</c> (as compras de comida da casa, o fornecedor das lojas, a torneira) com o caminho do campo em cada erro. Ausente = nulo (nada disso roda).</summary>
public static partial class ShoppingLoader
{
    private const string Root = "Shopping";
    private static readonly string[] TextKeys = ["goSell", "sold", "goBig", "goTopUp", "noBuy", "stored", "ordered", "delivered", "broke", "fixed", "basic", "tab", "tabPaid", "lent", "refused", "repaid", "asked", "noAnswer", "lendUse", "refuseUse",
        "goFair", "goStore", "storedFrom", "eatOutEmpty", "eatOutTime", "eatOutTired", "eatOutCost", "eatOutTight", "ateOut", "noMeal", "lunchbox", "lunchBought", "lunchMissed"];

    /// <param name="objects">os objetos do catálogo (o alimento e a refeição precisam de descritor)</param>
    /// <param name="spoilage">o bloco <c>Spoilage</c> (as compras de comida guardam na geladeira e no freezer: sem ele, não há conta da comida)</param>
    /// <param name="needs">os ids das necessidades do cenário além das quatro de sempre (o que a refeição de fora pode dar); nulo: só as quatro</param>
    public static Result<ShoppingRules?> Parse(JsonNode? node, IReadOnlyList<ObjectDescriptor> objects, SpoilageRules? spoilage, IReadOnlyCollection<string>? needs = null)
    {
        if (node is null) return Result<ShoppingRules?>.Ok(null);
        if (node is not JsonObject o) return Fail($"{Root}: precisa ser um objeto {{groceries?, supply?, tap?, texts?, shortfall?, mealsOut?}}");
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
            double hungryBelow = 0; // #404: a fome com a despensa vazia não espera a cama
            if (g["hungryBelow"] is { } hb && (!Number(hb, out hungryBelow) || hungryBelow is < 0 or > 100)) return Fail($"{at}.hungryBelow: fome de 0 a 100");
            double firstBelow = 0; // #475: a compra devida antes do cuidado que pode esperar
            if (g["firstBelowDays"] is { } fb && (!Number(fb, out firstBelow) || firstBelow < 0 || firstBelow > big.BelowDays)) return Fail($"{at}.firstBelowDays: dias de 0 até big.belowDays");
            double aloneAge = 0; // #694: a casa só de menores
            if (g["aloneMinAgeYears"] is { } al && (!Number(al, out aloneAge) || aloneAge < 0 || aloneAge > age)) return Fail($"{at}.aloneMinAgeYears: anos de 0 até minAgeYears");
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

            if (Stores(g, (int)loc, needs, out var stores, out double minuteCost, out double shelfWear) is { } e3) return Fail(e3); // #349
            groceries = new GroceryRules((int)res, (int)meal, perDay, (int)loc, big, top!, (int)walk, (int)slack, (int)age, hungerAbove, (int)retry, delivery, waitRain, hungryBelow, firstBelow, stores, minuteCost, shelfWear, (int)aloneAge);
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

        ShortfallRules? shortfall = null;
        if (o["shortfall"] is { } sfn)
        {
            if (Shortfall(sfn, groceries, spoilage, Resource, out shortfall) is { } error) return Fail(error);
        }

        MealsOutRules? mealsOut = null;
        if (o["mealsOut"] is { } mn && MealsOut(mn, groceries, needs, Resource, out mealsOut) is { } wrong) return Fail(wrong); // #349

        return Result<ShoppingRules?>.Ok(new ShoppingRules(groceries, supply, tap, texts, shortfall, mealsOut));
    }

    /// <summary>#360 (AD-306): o bloco <c>shortfall</c> (o aperto de dinheiro): o básico barato, o fiado e o pedido de ajuda.</summary>
    private static string? Shortfall(JsonNode node, GroceryRules? groceries, SpoilageRules? spoilage, Func<double, bool> resource, out ShortfallRules? rules)
    {
        const string at = Root + ".shortfall";
        rules = null;
        if (groceries is null) return $"{at}: precisa de groceries (o aperto é o da lista de comida da casa)";
        if (node is not JsonObject s) return $"{at}: {{basic, tab?, ask?, keepDays?, untilIncome?}}";
        if (!Number(s["basic"], out var basic) || !resource(basic) || (int)basic == groceries.Resource || spoilage?.Item((int)basic) is not { } item || item.Serves != groceries.Resource)
            return $"{at}.basic: recurso com descritor em Objects e item em Spoilage que serve no prato a comida da lista (serves = groceries.resource)";
        if (item.Share > 0) return $"{at}.basic: o básico é mantimento seco (share 0 no Spoilage: não estraga nem ocupa a geladeira)";
        double keep = 2;
        if (s["keepDays"] is { } kn && (!Number(kn, out keep) || keep is < 0 or > 30)) return $"{at}.keepDays: dias de 0 a 30";
        ShortfallTab? tab = null;
        if (s["tab"] is { } tn)
        {
            if (tn is not JsonObject t || !Number(t["limit"], out var limit) || !Number(t["graceDays"], out var grace) || limit is < 1 or > 100000 || grace is < 1 or > 365)
                return $"{at}.tab: {{limit: moedas de 1 a 100000, graceDays: dias de 1 a 365}}";
            tab = new ShortfallTab((long)limit, grace);
        }

        ShortfallAsk? ask = null;
        if (s["ask"] is { } an)
        {
            if (an is not JsonObject a) return $"{at}.ask: {{minAffection, days, everyHours, share, accept: {{base, altruism, affection, trust, favor, kin}}, graceDays, gratitude, debt, repaidTrust, lateTrust, answerHours?}}";
            string? Field(JsonObject from, string key, string where, double min, double max, out double value) =>
                Number(from[key], out value) && value >= min && value <= max ? null : $"{where}.{key}: número de {min.ToString(CultureInfo.InvariantCulture)} a {max.ToString(CultureInfo.InvariantCulture)}";
            if (Field(a, "minAffection", $"{at}.ask", 0, 100, out var minAffection) is { } e1) return e1;
            if (Field(a, "days", $"{at}.ask", 0.5, 60, out var days) is { } e2) return e2;
            if (Field(a, "everyHours", $"{at}.ask", 1, 720, out var every) is { } e3) return e3;
            if (Field(a, "share", $"{at}.ask", 0.01, 1, out var share) is { } e4) return e4;
            if (a["accept"] is not JsonObject acc) return $"{at}.ask.accept: {{base, altruism, affection, trust, favor, kin}} (pesos da chance de emprestar)";
            var w = new double[6];
            string[] keys = ["base", "altruism", "affection", "trust", "favor", "kin"];
            for (int i = 0; i < keys.Length; i++)
                if (Field(acc, keys[i], $"{at}.ask.accept", -1, 1, out w[i]) is { } e5) return e5;
            if (Field(a, "graceDays", $"{at}.ask", 1, 365, out var grace) is { } e6) return e6;
            if (Field(a, "gratitude", $"{at}.ask", 0, 100, out var gratitude) is { } e7) return e7;
            if (Field(a, "debt", $"{at}.ask", 0, 100, out var debt) is { } e8) return e8;
            if (Field(a, "repaidTrust", $"{at}.ask", 0, 100, out var repaid) is { } e9) return e9;
            if (Field(a, "lateTrust", $"{at}.ask", -100, 0, out var late) is { } e10) return e10;
            double answer = 0;
            if (a["answerHours"] is not null && Field(a, "answerHours", $"{at}.ask", 0.25, 72, out answer) is { } e11) return e11; // o corpo do jogador também é pedido; sem resposta no prazo, recusa
            ask = new ShortfallAsk(minAffection, days, every, share, w[0], w[1], w[2], w[3], w[4], w[5], grace, gratitude, debt, repaid, late, answer);
        }

        ShortfallUntilIncome? untilIncome = null;
        if (s["untilIncome"] is { } un) // #350 (AD-309): a compra planejada até a renda
        {
            double extra = 0;
            if (un is not JsonObject u || u["extraDays"] is { } en && (!Number(en, out extra) || extra is < 0 or > 30)) return $"{at}.untilIncome: {{extraDays?: dias de 0 a 30 além da linha da compra grande}}";
            bool waitCovered = false;
            if (u["waitCovered"] is { } wc && (wc is not JsonValue wv || !wv.TryGetValue(out waitCovered))) return $"{at}.untilIncome.waitCovered: verdadeiro ou falso (no aperto, com a comida até a renda, a ida espera)";
            bool lean = false;
            if (u["lean"] is { } ln && (ln is not JsonValue lv || !lv.TryGetValue(out lean))) return $"{at}.untilIncome.lean: verdadeiro ou falso (no aperto, a comida até a renda sem a linha da compra grande, em fresco, se o dinheiro paga)";
            untilIncome = new ShortfallUntilIncome(extra, waitCovered, lean);
        }

        rules = new ShortfallRules((int)basic, tab, ask, keep, untilIncome);
        return null;
    }

    private static string? Run(JsonNode? node, string at, out GroceryRun? run)
    {
        run = null;
        if (node is not JsonObject r) return $"{at}: {{belowDays, targetDays, stayMin, everyDays?, freshBelowDays?, freshOnly?, minGapDays?, earlyHours?}}";
        if (!Number(r["belowDays"], out var below) || below is < 0 or > 60) return $"{at}.belowDays: dias de 0 a 60";
        if (!Number(r["targetDays"], out var target) || target is <= 0 or > 90) return $"{at}.targetDays: dias acima de 0 até 90";
        if (!Number(r["stayMin"], out var stay) || stay is < 1 or > 240) return $"{at}.stayMin: minutos de 1 a 240";
        double every = 0, freshBelow = 0;
        if (r["everyDays"] is { } en && (!Number(en, out every) || every is < 0 or > 60)) return $"{at}.everyDays: dias de 0 (sem ritmo) a 60";
        if (r["freshBelowDays"] is { } fn && (!Number(fn, out freshBelow) || freshBelow is < 0 or > 60)) return $"{at}.freshBelowDays: dias de 0 a 60";
        bool freshOnly = false;
        if (r["freshOnly"] is { } fo && (fo is not JsonValue fv || !fv.TryGetValue(out freshOnly))) return $"{at}.freshOnly: verdadeiro ou falso";
        double gap = 0;
        if (r["minGapDays"] is { } gn && (!Number(gn, out gap) || gap is < 0 or > 30)) return $"{at}.minGapDays: dias de 0 a 30";
        double early = 0;
        if (r["earlyHours"] is { } hn && (!Number(hn, out early) || early is < 0 or > 72)) return $"{at}.earlyHours: horas de 0 (só no vencimento) a 72";
        run = new GroceryRun(below, target, (int)stay, every, freshBelow, freshOnly, gap, early);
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
