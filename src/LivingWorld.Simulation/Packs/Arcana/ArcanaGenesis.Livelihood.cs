using System.Text.Json.Nodes;

namespace LivingWorld.Simulation.Packs.Arcana;

/// <summary>#1371: o que faz o povo viver lá dentro: postos e salários, oficinas, chaves andantes e a jornada de quem chega de fora. Tudo sai da receita; o que a sociedade já diz vence.</summary>
public static partial class ArcanaGenesis
{
    private static void Livelihood(JsonObject root, JsonObject society, JsonObject recipe, Layout layout, JsonObject bank, Draw draw, IReadOnlyDictionary<string, string> names, ArcanaEdits edits)
    {
        if (recipe["Livelihood"] is not JsonObject life) return;
        var places = layout.Places.ToDictionary(p => p.Role, StringComparer.Ordinal);
        if (society["Trades"] is null)
        {
            var trades = life["Trades"]!.DeepClone().AsObject();
            trades["Council"] = places.TryGetValue("council", out var council) ? council.Type : 0;
            // onde a vida custa mais, o posto paga mais: dois terços do menor salário do cenário, e o resto acompanha
            int lowest = (root["WageByProfession"] as JsonObject ?? []).Select(w => (int)(w.Value!.GetValue<double>() * 2 / 3)).DefaultIfEmpty(0).Min(), common = Math.Max(1, Int(trades, "Wage")), dear = Math.Max(1, lowest / common);
            foreach (string field in new[] { "Wage", "LessonPay" }) trades[field] = Int(trades, field) * dear;
            foreach (string list in new[] { "Posts", "Wares" })
                trades[list] = new JsonArray([.. trades[list]!.AsArray().OfType<JsonObject>().Where(p => places.ContainsKey(Text(p["Place"]))).Select(p =>
                {
                    var made = p.DeepClone().AsObject();
                    made["Place"] = places[Text(p["Place"])].Type;
                    if (made["Price"] is not null) made["Price"] = Int(made, "Price") * dear;
                    return (JsonNode)made;
                })]);
            society["Trades"] = trades;
        }

        if (society["Crafts"] is null) society["Crafts"] = Crafts(root, society, life, places);
        if (society["Gallery"] is null)
        {
            var gallery = life["Gallery"]!.DeepClone().AsObject();
            gallery["Walls"] = new JsonArray([.. gallery["Walls"]!.AsArray().Select(Text).Where(places.ContainsKey).Select(r => (JsonNode)places[r].Type)]);
            society["Gallery"] = gallery;
        }

        if (society["Journey"] is null) society["Journey"] = life["Journey"]!.DeepClone();
        if (society["Waykeys"] is null) society["Waykeys"] = Waykeys(root, life, layout, bank, draw, names, edits);
    }

    /// <summary>A peça que o mundo tem e a loja que a faz. O miolo da varinha é o da sociedade, cada um de uma fera; a madeira, a do cenário, se ele a tem.</summary>
    private static JsonArray Crafts(JsonObject root, JsonObject society, JsonObject life, Dictionary<string, Place> places)
    {
        var made = new JsonArray();
        var kits = (root["Extraordinary"]?["Study"]?["Kits"] as JsonArray ?? []).Select(k => Text(k!["Artifact"])).ToHashSet(StringComparer.Ordinal);
        var of = life["CoreOf"]!.AsObject();
        var beasts = of.Select(c => Text(c.Value)).Distinct(StringComparer.Ordinal).ToList();
        int wood = (root["Descriptors"]?["Resource"] as JsonArray ?? []).FirstOrDefault(r => r?["Name"] is { } n && Text(n) == "Madeira") is { } known ? Int(known, "Id") : 0;
        foreach (var (key, rule) in life["Crafts"]!.AsObject())
        {
            string? artifact = key == "robes" ? society["Robes"]?["Name"] is { } robe ? Text(robe) : null : kits.Contains(key) ? key : null;
            if (artifact is null || !places.TryGetValue(Text(rule!["Place"]), out var place)) continue;
            var craft = new JsonObject { ["Artifact"] = artifact, ["Place"] = place.Type, ["PerDay"] = Int(rule, "PerDay"), ["Keep"] = Int(rule, "Keep") };
            if (wood > 0 && rule["Resource"] is null) craft["Resource"] = wood;
            craft["Parts"] = rule["Parts"]?.DeepClone() ?? new JsonArray([.. (society["Wands"]?["Cores"] as JsonArray ?? []).Select((core, i) => (JsonNode)new JsonObject
            {
                ["Name"] = Text(core), ["Beast"] = of[Text(core)] is { } beast ? Text(beast) : beasts[i % beasts.Count], // o miolo que quem criou o mundo inventou também vem de alguma
            })]);
            made.Add(craft);
        }

        return made;
    }

    /// <summary>A parte que só dá uma fera que este mundo não tem sai da oficina: sem bicho ou sem chão para a reserva, a loja trabalha só com a matéria, em vez de parar para sempre.</summary>
    private static void Orphans(JsonObject root, JsonObject society)
    {
        var wild = root["Wildlife"] as JsonObject;
        bool on = wild?["Enabled"] is JsonValue lit && lit.TryGetValue(out bool yes) && yes;
        var kinds = on ? (wild!["Species"] as JsonArray ?? []).Select(s => Text(s!["Species"])).ToHashSet(StringComparer.Ordinal) : [];
        foreach (var craft in (society["Crafts"] as JsonArray ?? []).OfType<JsonObject>())
            if (craft["Parts"] is JsonArray parts) craft["Parts"] = new JsonArray([.. parts.Where(p => kinds.Contains(Text(p!["Beast"]))).Select(p => p!.DeepClone())]);
    }

    private static JsonObject Waykeys(JsonObject root, JsonObject life, Layout layout, JsonObject bank, Draw draw, IReadOnlyDictionary<string, string> names, ArcanaEdits edits)
    {
        var rule = life["Waykeys"]!;
        var things = draw.Shuffled(bank["things"]!.AsArray().Select(Text));
        var keys = new JsonArray();
        int number = 0;
        foreach (var pair in rule["Keys"]!.AsArray())
        {
            if (End(Text(pair![0])) is not { } from || End(Text(pair[1])) is not { } to) continue;
            string thing = number == 0 && edits.Say.TryGetValue("things", out var given) ? given : Pop(things);
            var key = new JsonObject { ["Id"] = $"chave-{++number}", ["Thing"] = thing, ["From"] = Spot(from.X, from.Y), ["FromName"] = from.Name, ["To"] = Spot(to.X, to.Y), ["ToName"] = to.Name };
            if (rule["Forms"]?[thing] is { } form) key["Form"] = Text(form);
            keys.Add(key);
        }

        return new JsonObject { ["Name"] = edits.Say.GetValueOrDefault("waykeys") ?? draw.Text(bank["waykeys"]), ["Hours"] = rule["Hours"]!.DeepClone(), ["ReachCells"] = Int(rule, "ReachCells"), ["Keys"] = keys };

        static JsonArray Spot(int x, int y) => [x, y];

        // diante da porta, um passo para o lado: o caminho fica livre
        (int X, int Y, string Name)? End(string role)
        {
            if (role == "hamlet")
                return layout.Homes.Count > 0 ? (layout.Homes[0].X + 1, layout.Homes[0].Turn == 180 ? layout.Homes[0].Y - 2 : layout.Homes[0].Y + 7, edits.Say.GetValueOrDefault("hamlet") ?? HiddenName(root, layout)) : null;
            return layout.Places.FirstOrDefault(p => p.Role == role) is { } place ? (place.X + 1, place.Turn == 180 ? place.Y - 2 : place.Y + place.Depth + 1, names[role]) : null;
        }
    }

    /// <summary>O nome que a vila escondida ganhou neste mundo.</summary>
    private static string HiddenName(JsonObject root, Layout layout)
    {
        var home = layout.Homes[0];
        return (root["Extraordinary"]?["Study"]?["Hidden"] as JsonArray ?? []).FirstOrDefault(h => home.X >= Int(h!, "X") && home.Y >= Int(h!, "Y") && home.X < Int(h!, "X") + Int(h!, "Width") && home.Y < Int(h!, "Y") + Int(h!, "Height")) is { } at
            ? Text(at["Name"]) : "a vila escondida";
    }
}
