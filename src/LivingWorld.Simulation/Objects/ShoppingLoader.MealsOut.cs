using System.Text.Json.Nodes;
using LivingWorld.Domain.Objects;

namespace LivingWorld.Simulation.Objects;

// #349: as outras lojas do bairro (groceries.stores, minuteCost, shelfWear) e a comida de fora (mealsOut), com o caminho do campo em cada erro.
public static partial class ShoppingLoader
{
    private static string? Stores(JsonObject g, int market, IReadOnlyCollection<string>? needs, out IReadOnlyList<GroceryStore>? stores, out double minuteCost, out double shelfWear)
    {
        const string root = Root + ".groceries";
        stores = null;
        shelfWear = 0;
        if (Within(g["minuteCost"], $"{root}.minuteCost", 0, 100, out minuteCost, optional: true) is { } e1) return e1;
        if (Within(g["shelfWear"], $"{root}.shelfWear", 0, 0.9, out shelfWear, optional: true) is { } e2) return e2;
        if (g["stores"] is not { } node) return null;
        if (node is not JsonArray array) return $"{root}.stores: lista de {{locationType, walkMin, freshOnly?, shelfWear?, fair?}}";
        var list = new List<GroceryStore>();
        for (int i = 0; i < array.Count; i++)
        {
            string at = $"{root}.stores[{i}]";
            if (array[i] is not JsonObject s) return $"{at}: objeto";
            if (Within(s["locationType"], $"{at}.locationType", 0, 100000, out var type) is { } t) return t;
            if ((int)type == market || list.Any(x => x.LocationType == (int)type)) return $"{at}.locationType: {(int)type} já é um lugar da lista";
            if (Within(s["walkMin"], $"{at}.walkMin", 0, 240, out var walk) is { } w) return w;
            if (Within(s["shelfWear"], $"{at}.shelfWear", 0, 0.9, out var wear, optional: true) is { } sw) return sw;
            if (Flag(s["freshOnly"], $"{at}.freshOnly", out bool freshOnly) is { } fo) return fo;
            FairRun? fair = null;
            if (s["fair"] is { } fn)
            {
                if (fn is not JsonObject f) return $"{at}.fair: {{nearMin, belowDays, targetDays, stayMin, stalls}}";
                if (!freshOnly) return $"{at}.fair: exige freshOnly (a ida à feira é pelo fresco)";
                if (Within(f["nearMin"], $"{at}.fair.nearMin", 1, 240, out var near) is { } f1) return f1;
                if (Within(f["belowDays"], $"{at}.fair.belowDays", 0.1, 60, out var below) is { } f2) return f2;
                if (Within(f["targetDays"], $"{at}.fair.targetDays", 0.1, 90, out var target) is { } f3) return f3;
                if (target <= below) return $"{at}.fair.targetDays: acima de belowDays";
                if (Within(f["stayMin"], $"{at}.fair.stayMin", 1, 240, out var stay) is { } f4) return f4;
                if (Within(f["stalls"], $"{at}.fair.stalls", 0, 24, out var stalls, optional: true) is { } f5) return f5;
                if (Sellers(f["sellers"], $"{at}.fair.sellers", needs, (int)stalls, out var sellers) is { } f6) return f6;
                fair = new FairRun((int)near, below, target, (int)stay, (int)stalls, sellers);
            }

            list.Add(new GroceryStore((int)type, (int)walk, freshOnly, wear, fair));
        }

        stores = list.Count == 0 ? null : list;
        return null;
    }

    private static string? MealsOut(JsonNode node, GroceryRules? groceries, IReadOnlyCollection<string>? needs, Func<double, bool> resource, out MealsOutRules? rules)
    {
        const string at = Root + ".mealsOut";
        rules = null;
        if (groceries is null) return $"{at}: precisa de groceries (come fora quem não tem comida ou tempo em casa)";
        if (node is not JsonObject m) return $"{at}: {{resource, places, hungerBelow, cookMin, slackMin?, tiredBelow?, tiredEveryHours?, pointCoins?, takeaway?, takeawayHoldMin?, lunch?, choresWait?}}";
        if (Within(m["resource"], $"{at}.resource", 1, 100000, out var res) is { } r1) return r1;
        if (!resource(res)) return $"{at}.resource: recurso com descritor em Objects";
        if (Within(m["hungerBelow"], $"{at}.hungerBelow", 0, 100, out var hunger) is { } r2) return r2;
        if (Within(m["cookMin"], $"{at}.cookMin", 0, 600, out var cook) is { } r3) return r3;
        if (Within(m["slackMin"], $"{at}.slackMin", 0, 240, out var slack, optional: true, otherwise: 10) is { } r4) return r4;
        if (Within(m["tiredBelow"], $"{at}.tiredBelow", 0, 100, out var tired, optional: true) is { } r5) return r5;
        if (Within(m["tiredEveryHours"], $"{at}.tiredEveryHours", 0, 720, out var every, optional: true) is { } r6) return r6;
        if (Within(m["pointCoins"], $"{at}.pointCoins", 0, 100, out var point, optional: true) is { } r7) return r7;
        if (Flag(m["takeaway"], $"{at}.takeaway", out bool takeaway) is { } r8) return r8;
        if (Within(m["takeawayHoldMin"], $"{at}.takeawayHoldMin", 0, 1440, out var hold, optional: true) is { } r10) return r10;
        if (Flag(m["choresWait"], $"{at}.choresWait", out bool chores) is { } r9) return r9;
        if (m["places"] is not JsonArray { Count: > 0 } array) return $"{at}.places: lista de {{locationType, walkMin, stayMin, gains, diet}}";
        var places = new List<MealPlace>();
        for (int i = 0; i < array.Count; i++)
        {
            string pat = $"{at}.places[{i}]";
            if (array[i] is not JsonObject p) return $"{pat}: objeto";
            if (Within(p["locationType"], $"{pat}.locationType", 0, 100000, out var type) is { } p1) return p1;
            if (places.Any(x => x.LocationType == (int)type)) return $"{pat}.locationType: {(int)type} já é um lugar da lista";
            if (Within(p["walkMin"], $"{pat}.walkMin", 0, 240, out var walk) is { } p2) return p2;
            if (Within(p["stayMin"], $"{pat}.stayMin", 1, 240, out var stay) is { } p3) return p3;
            if (Within(p["diet"], $"{pat}.diet", 0, 1, out var diet) is { } p4) return p4;
            if (p["gains"] is not JsonArray { Count: > 0 } gainNodes) return $"{pat}.gains: lista de {{need, amount}}";
            var gains = new List<NeedGain>();
            for (int k = 0; k < gainNodes.Count; k++)
            {
                if (gainNodes[k] is not JsonObject gn || !Text(gn["need"], out var need) || !NeedIds.IsBuiltin(need) && needs?.Contains(need) != true) return $"{pat}.gains[{k}].need: necessidade do cenário";
                if (Within(gn["amount"], $"{pat}.gains[{k}].amount", -100, 100, out var amount) is { } p5) return p5;
                gains.Add(new NeedGain(need, amount));
            }

            if (!gains.Any(x => x.Need == "hunger" && x.Amount > 0)) return $"{pat}.gains: a refeição precisa matar a fome (hunger acima de 0)";
            places.Add(new MealPlace((int)type, (int)walk, (int)stay, gains, diet));
        }

        LunchRules? lunch = null;
        if (m["lunch"] is { } ln)
        {
            if (ln is not JsonObject l || l["box"] is not JsonArray box) return $"{at}.lunch: {{box: [{{resource, share}}], packMin}}";
            if (Within(l["packMin"], $"{at}.lunch.packMin", 0, 600, out var pack) is { } l1) return l1;
            var items = new List<LunchItem>();
            for (int k = 0; k < box.Count; k++)
            {
                string bat = $"{at}.lunch.box[{k}]";
                if (box[k] is not JsonObject b) return $"{bat}: {{resource, share}}";
                if (Within(b["resource"], $"{bat}.resource", 1, 100000, out var br) is { } b1) return b1;
                if (!resource(br)) return $"{bat}.resource: recurso com descritor em Objects";
                if (Within(b["share"], $"{bat}.share", 0.01, 1, out var share) is { } b2) return b2;
                items.Add(new LunchItem((int)br, share));
            }

            double? plate = null;
            if (l["plate"] is { } full)
            {
                if (Within(full, $"{at}.lunch.plate", 1, 100, out var points) is { } l3) return l3;
                plate = points;
            }

            lunch = new LunchRules(items, (int)pack, plate);
        }

        rules = new MealsOutRules((int)res, places, hunger, (int)cook, (int)slack, tired, every, point, takeaway, lunch, chores, (int)hold);
        return null;
    }

    /// <summary>#1027: <c>fair.sellers</c>: quem vende na feira; ausente, nulo.</summary>
    private static string? Sellers(JsonNode? node, string at, IReadOnlyCollection<string>? needs, int stalls, out FairSellerRules? rules)
    {
        rules = null;
        if (node is null) return null;
        if (node is not JsonObject s) return $"{at}: {{minAgeYears, chance, jobless, cut, homesPerStall, perStall, setupMin, minHours, pauseHours, snack, pauseGains, effects, greets, doubt?}}";
        if (stalls < 1) return $"{at}: exige fair.stalls (quem vende fica numa barraca)";
        if (Within(s["minAgeYears"], $"{at}.minAgeYears", 0, 120, out var age) is { } e1) return e1;
        if (Within(s["chance"], $"{at}.chance", 0, 1, out var chance) is { } e2) return e2;
        if (Within(s["jobless"], $"{at}.jobless", 0, 1, out var jobless) is { } e3) return e3;
        if (Within(s["cut"], $"{at}.cut", 0, 1, out var cut) is { } e4) return e4;
        if (Within(s["homesPerStall"], $"{at}.homesPerStall", 1, 1000, out var homes) is { } e12) return e12;
        if (Within(s["perStall"], $"{at}.perStall", 1, 100000, out var per) is { } e5) return e5;
        if (Within(s["setupMin"], $"{at}.setupMin", 0, 240, out var setup) is { } e6) return e6;
        if (Within(s["minHours"], $"{at}.minHours", 0.5, 24, out var least) is { } e7) return e7;
        if (Within(s["pauseHours"], $"{at}.pauseHours", 0.5, 24, out var pause) is { } e8) return e8;
        if (Within(s["snack"], $"{at}.snack", 0, 100, out var snack) is { } e9) return e9;
        if (NeedList(s["pauseGains"], $"{at}.pauseGains", "amount", needs, out var gains) is { } e10) return e10;
        if (NeedList(s["effects"], $"{at}.effects", "perHour", needs, out var effects) is { } e11) return e11;
        if (Within(s["doubt"], $"{at}.doubt", 0, 1, out var doubt, optional: true) is { } e13) return e13;
        bool greets = false;
        if (s["greets"] is { } g && !(g is JsonValue v && v.TryGetValue(out greets))) return $"{at}.greets: verdadeiro ou falso";
        rules = new FairSellerRules((int)age, chance, jobless, cut, (int)homes, (int)per, (int)setup, least, pause, snack,
            gains.Select(x => new NeedGain(x.Need, x.Value)).ToList(), effects.Select(x => new UseEffect(x.Need, x.Value)).ToList(), s["doubt"] is null ? null : doubt, greets);
        return null;
    }

    private static string? NeedList(JsonNode? node, string at, string value, IReadOnlyCollection<string>? needs, out List<(string Need, double Value)> list)
    {
        list = [];
        if (node is null) return null;
        if (node is not JsonArray array) return $"{at}: lista de {{need, {value}}}";
        for (int i = 0; i < array.Count; i++)
        {
            if (array[i] is not JsonObject o || !Text(o["need"], out var need) || !NeedIds.IsBuiltin(need) && needs?.Contains(need) != true) return $"{at}[{i}].need: necessidade do cenário";
            if (Within(o[value], $"{at}[{i}].{value}", -100, 100, out var amount) is { } bad) return bad;
            list.Add((need, amount));
        }

        return null;
    }

    private static string? Within(JsonNode? node, string at, double min, double max, out double value, bool optional = false, double otherwise = 0)
    {
        value = otherwise;
        if (node is null && optional) return null;
        return Number(node, out value) && value >= min && value <= max ? null
            : FormattableString.Invariant($"{at}: número de {min} a {max}");
    }

    private static string? Flag(JsonNode? node, string at, out bool value)
    {
        value = false;
        return node is null || node is JsonValue v && v.TryGetValue(out value) ? null : $"{at}: verdadeiro ou falso";
    }
}
