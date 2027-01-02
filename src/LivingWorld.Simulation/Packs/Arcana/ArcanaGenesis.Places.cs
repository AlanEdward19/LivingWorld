using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace LivingWorld.Simulation.Packs.Arcana;

/// <summary>#1371: o que cada lugar é: prédio, planta, móveis, nome e aparência; e a sociedade com os nomes deste mundo.</summary>
public static partial class ArcanaGenesis
{
    private static void Build(JsonObject root, JsonObject study, JsonObject recipe, Layout layout, Draw draw, ArcanaEdits edits)
    {
        bool own = edits.Own;
        var places = layout.Places;
        var bank = recipe["Names"]!.AsObject();
        var names = Named(root, bank, places, draw, own);
        var society = study["Society"] as JsonObject;
        if (!own && society is not null) Rename(society, bank, places, names, draw);
        if (own && society is not null) Keep(society, places, names);
        foreach (var place in places)
            if (edits.Say.TryGetValue(place.Role, out var given)) names[place.Role] = given;

        var works = Child(root, "Workplaces", () => new JsonArray()).AsArray();
        foreach (var place in places)
            works.Add(new JsonObject
            {
                ["LocationTypeId"] = place.Type,
                ["X"] = place.X,
                ["Y"] = place.Y,
                ["Orientation"] = place.Turn,
                ["MaxVacancies"] = Int(place.Rule, "hands"),
                ["Treasury"] = place.Rule["treasury"]!.DeepClone(),
                ["Stock"] = Larder(root, recipe, place),
                ["Prices"] = new JsonObject(),
            });
        if (root["LocationTypeIds"] is JsonArray { Count: > 0 } types)
            foreach (var place in places)
                if (types.All(t => Number(t) != place.Type)) types.Add(place.Type);
        var labels = Child(root, "Descriptors", () => new JsonObject()).AsObject();
        foreach (string list in new[] { "LocationType", "BuildingType" })
        {
            var known = Child(labels, list, () => new JsonArray()).AsArray();
            foreach (var place in places)
            {
                foreach (var old in known.Where(k => Int(k!, "Id") == place.Type).ToList()) known.Remove(old);
                known.Add(new JsonObject { ["Id"] = place.Type, ["Name"] = names[place.Role] });
            }
        }

        Furnish(root, recipe, places);
        Invite(root, recipe, places);
        Hide(study, layout, bank, draw, edits);
        if (society is not null) Rails(society, recipe, layout, bank, draw);
        if (society is not null) edits.Apply(society, places.ToDictionary(p => p.Role, p => p.Type));
        if (society is not null) Livelihood(root, society, recipe, layout, bank, draw.Late, names, edits);
        if (study["Desks"] is null) study["Desks"] = recipe["Desks"]!.DeepClone();
        Look(root, layout, society);
        Beasts(root, recipe, layout);
        if (society is not null) Orphans(root, society);
        People(root, study, recipe, layout, draw.Late, edits.Families ?? Int(recipe, "Families"));
    }

    /// <summary>O nome de cada lugar: o que o cenário já lhe dá, com <c>Names: own</c>; senão um do banco, sem repetir.</summary>
    private static Dictionary<string, string> Named(JsonObject root, JsonObject bank, IReadOnlyList<Place> places, Draw draw, bool own)
    {
        var known = (root["Descriptors"]?["LocationType"] as JsonArray ?? []).Where(d => d?["Name"] is not null).DistinctBy(d => Int(d!, "Id")).ToDictionary(d => Int(d!, "Id"), d => Text(d!["Name"]));
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var tails = draw.Shuffled(bank["schoolTail"]!.AsArray().Select(Text));
        foreach (var place in places)
            names[place.Role] = own && known.TryGetValue(place.Type, out var given) ? given
                : bank[place.Role] is { } list ? (IsLate(place.Rule) ? draw.Late : draw).Text(list) : $"{draw.Text(bank["schoolHead"])} {Pop(tails)}";
        return names;
    }

    private static T Pop<T>(List<T> list)
    {
        var item = list[^1];
        list.RemoveAt(list.Count - 1);
        return item;
    }

    /// <summary>Os lugares levam o nome que a sociedade escrita à mão já lhes dá.</summary>
    private static void Keep(JsonObject society, IReadOnlyList<Place> places, Dictionary<string, string> names)
    {
        foreach (var school in (society["Schools"] as JsonArray ?? []).OfType<JsonObject>())
            if (places.FirstOrDefault(p => p.Type == Int(school, "Place")) is { } place && school["Name"] is { } name) names[place.Role] = Text(name);
        if (society["Council"] is JsonObject council && council["Name"] is { } title) names["council"] = Text(title);
        if (society["Council"]?["PrisonName"] is { } prison) names["prison"] = Text(prison);
    }

    private static readonly string[] Traits = ["Ambition", "Loyalty", "Conscientiousness", "Impulsivity", "Openness", "EmotionalStability", "Altruism", "Extroversion", "Agreeableness"];

    /// <summary>A mesma sociedade com cara própria: escolas, casas, dinheiro, madeiras e nomes são deste mundo; as regras (turmas, provas, leis) são as do pacote.</summary>
    private static void Rename(JsonObject society, JsonObject bank, IReadOnlyList<Place> places, Dictionary<string, string> names, Draw draw)
    {
        var houses = draw.Shuffled(bank["houses"]!.AsArray().Select(h => h!.AsArray()));
        foreach (var school in (society["Schools"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (places.FirstOrDefault(p => p.Type == Int(school, "Place")) is { } place) school["Name"] = names[place.Role];
            school["Letter"] = draw.Text(bank["letter"]);
            var chosen = new JsonArray();
            var taken = new HashSet<string>(StringComparer.Ordinal);
            for (int want = 3 + draw.Next(3), i = houses.Count - 1; i >= 0 && chosen.Count < want; i--)
            {
                if (!taken.Add(Text(houses[i][1]))) continue; // duas casas da mesma escola nunca querem o mesmo traço
                chosen.Add(new JsonObject { ["Id"] = Slug(Text(houses[i][0])), ["Name"] = Text(houses[i][0]), ["Trait"] = Text(houses[i][1]), ["Motto"] = Text(houses[i][2]) });
                houses.RemoveAt(i);
            }

            school["Houses"] = chosen;
        }

        if (society["Coin"] is JsonObject coin)
        {
            var pieces = bank["coins"]!.AsArray()[draw.Next(bank["coins"]!.AsArray().Count)]!.AsArray();
            coin["Pieces"] = new JsonArray([.. pieces.Select(p => (JsonNode)new JsonObject { ["Name"] = Text(p![0]), ["Plural"] = Text(p[1]), ["Worth"] = Int(p, 2) })]);
        }

        if (society["Council"] is JsonObject council) (council["Name"], council["PrisonName"]) = (names["council"], names["prison"]);
        foreach (var (part, list) in new[] { ("Circle", "circle"), ("Paper", "paper"), ("Passages", "powder"), ("Match", "match") })
            if (society[part] is JsonObject named) named["Name"] = draw.Text(bank[list]);
        Legends(society, key => draw.Text(bank[key]));
        if (society["Kin"] is JsonObject kin)
        {
            var words = bank["kin"]!.AsArray()[draw.Next(bank["kin"]!.AsArray().Count)]!;
            (kin["Old"], kin["Mixed"], kin["First"], kin["Outside"]) = (Text(words[0]), Text(words[1]), Text(words[2]), Text(words[3]));
        }

        if (society["Wands"] is not JsonObject wands) return;
        var woods = draw.Shuffled(bank["woods"]!.AsArray().Select(Text));
        wands["Woods"] = new JsonArray([.. draw.Shuffled(Traits).Take(6 + draw.Next(4)).Select(trait => (JsonNode)new JsonObject { ["Name"] = Pop(woods), ["Trait"] = trait })]);
        wands["Cores"] = new JsonArray([.. draw.Shuffled(bank["cores"]!.AsArray().Select(Text)).Take(3 + draw.Next(4)).Select(c => (JsonNode)c)]);
    }

    /// <summary>Os nomes das figuras e das relíquias: a arma é a que serve de varinha; das outras, na ordem do dado, a que traz a voz e a que esconde.</summary>
    internal static void Legends(JsonObject society, Func<string, string?> named)
    {
        if (society["Figures"]?["Head"] is JsonObject head && named("head") is { } title) head["Title"] = title;
        if (society["Figures"]?["Lord"] is JsonObject lord && named("lord") is { } assumed) lord["Assumed"] = assumed;
        if (society["Relics"] is not JsonObject relics) return;
        if (named("relics") is { } tale) relics["Name"] = tale;
        int other = 0;
        foreach (var item in (relics["Items"] as JsonArray ?? []).OfType<JsonObject>())
            if ((item["As"] is not null ? "relic-arm" : other++ switch { 0 => "relic-stone", 1 => "relic-cloak", _ => null }) is { } key && named(key) is { } name) item["Name"] = name;
    }

    /// <summary>As plantas e os móveis dos lugares, e os objetos que eles usam. O que o cenário já declara para o mesmo tipo de lugar vence.</summary>
    private static void Furnish(JsonObject root, JsonObject recipe, IReadOnlyList<Place> places)
    {
        var rooms = Child(root, "Rooms", () => new JsonObject()).AsObject();
        var kinds = Child(rooms, "kinds", () => new JsonArray()).AsArray();
        foreach (var kind in recipe["Kinds"]!.AsArray())
            if (kinds.All(k => Text(k!["id"]) != Text(kind!["id"]))) kinds.Add(kind!.DeepClone());
        var plans = Child(rooms, "plans", () => new JsonObject()).AsObject();
        var shapes = Child(rooms, "shapes", () => new JsonObject()).AsObject();
        var furnishings = Child(root, "Furnishings", () => new JsonObject()).AsObject();
        foreach (var place in places)
        {
            string key = place.Type.ToString(CultureInfo.InvariantCulture);
            plans.TryAdd(key, place.Rule["rooms"]!.DeepClone());
            shapes.TryAdd(key, new JsonObject { ["width"] = place.Width, ["depth"] = place.Depth, ["floors"] = place.Floors });
            furnishings.TryAdd(key, place.Rule["furniture"]!.DeepClone());
            if (place.Floors < 2 || place.Rule["up"] is not JsonArray { Count: > 0 } up) continue;
            plans.TryAdd($"{key}@up", up.DeepClone());
            if (place.Rule["upper"] is { } upper) furnishings.TryAdd($"{key}@up", upper.DeepClone());
        }

        root["objectsFormat"] ??= 1;
        var objects = Child(root, "Objects", () => new JsonArray()).AsArray();
        var known = objects.Select(o => Text(o!["id"])).ToHashSet(StringComparer.Ordinal);
        var needs = NeedsOf(root);
        foreach (var item in recipe["Objects"]!.AsArray().OfType<JsonObject>())
        {
            if (!known.Add(Text(item["id"]))) continue;
            var piece = item.DeepClone().AsObject();
            foreach (var use in piece["uses"]!.AsArray())
            {
                foreach (var spent in use!["consumes"] as JsonArray ?? []) spent!["resource"] = Resource(root, Int(spent, "resource"));
                if (use!["effects"] is not JsonArray { Count: > 0 } effects) continue;
                foreach (var lost in effects.Where(e => !needs.Contains(Text(e!["need"]))).ToList()) effects.Remove(lost);
                if (effects.Count == 0) effects.Add(new JsonObject { ["need"] = "social", ["perHour"] = 4 }); // o mundo sem lazer: a peça ainda faz companhia
            }

            objects.Add(piece);
        }

        if (root["Spoilage"]?["storage"] is JsonArray cold)
            foreach (var store in recipe["Storage"] as JsonArray ?? [])
                if (cold.All(s => Text(s!["object"]) != Text(store!["object"]))) cold.Add(store!.DeepClone());
    }

    /// <summary>As necessidades deste mundo: o efeito numa que ele não tem sai.</summary>
    private static HashSet<string> NeedsOf(JsonObject root) =>
        (root["Needs"] as JsonArray ?? []).Select(n => n?["id"] is { } id ? Text(id) : "").Concat(["hunger", "thirst", "sleep", "social"]).ToHashSet(StringComparer.Ordinal);

    /// <summary>O lugar que também é passatempo (a taverna) entra na lista de que cada morador escolhe o que fazer com o tempo livre, num mundo que tem essa lista.</summary>
    private static void Invite(JsonObject root, JsonObject recipe, IReadOnlyList<Place> places)
    {
        if (root["DayPlan"]?["pastimes"]?["items"] is not JsonArray items) return;
        var needs = NeedsOf(root);
        foreach (var place in places)
        {
            if (place.Rule["pastime"] is not JsonObject model || items.Any(i => Text(i!["id"]) == Text(model["id"]))) continue;
            var item = model.DeepClone().AsObject();
            item["outing"]!["store"] = place.Type;
            if (item["outing"]!["effects"] is JsonArray effects) foreach (var lost in effects.Where(e => !needs.Contains(Text(e!["need"]))).ToList()) effects.Remove(lost);
            items.Add(item);
        }
    }

    /// <summary>O que quem não tem magia não acha, no lugar em que o terreno caiu. O que o cenário já esconde fica.</summary>
    private static void Hide(JsonObject study, Layout layout, JsonObject bank, Draw draw, ArcanaEdits edits)
    {
        var hidden = Child(study, "Hidden", () => new JsonArray()).AsArray();
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, at) in layout.Hidden)
        {
            if (!names.TryGetValue(key, out var name))
            {
                name = edits.Own ? Text(bank[key]!.AsArray()[0]) : (key is "hamlet" or "reserve" ? draw.Late : draw).Text(bank[key]);
                names[key] = name = edits.Say.GetValueOrDefault(key, name);
            }

            hidden.Add(new JsonObject { ["Name"] = name, ["X"] = at.X, ["Y"] = at.Y, ["Width"] = at.Width, ["Height"] = at.Height });
            if (key == "hamlet" && layout.Meet is { } meet) hidden[^1]!["Meet"] = new JsonArray(meet.X, meet.Y);
        }
    }

    private static void Rails(JsonObject society, JsonObject recipe, Layout layout, JsonObject bank, Draw draw)
    {
        if (society["Line"] is not null) return;
        var line = recipe["Line"]!;
        static JsonArray Cell((int X, int Y) at) => [at.X, at.Y];
        society["Line"] = new JsonObject
        {
            ["Name"] = draw.Text(bank["line"]),
            ["Platform"] = draw.Text(bank["platform"]),
            ["From"] = Cell(layout.From),
            ["To"] = Cell(layout.To),
            ["Start"] = Cell(layout.Start),
            ["End"] = Cell(layout.End),
            ["EveryMinutes"] = line["EveryMinutes"]!.DeepClone(),
            ["RideSeconds"] = line["RideSeconds"]!.DeepClone(),
            ["Price"] = line["Price"]!.DeepClone(),
            ["School"] = layout.Places.First(p => p.Role == "school").Type,
        };
    }

    /// <summary>A aparência, para o cliente: que feitio cada tipo de prédio tem e a linha do trem.</summary>
    private static void Look(JsonObject root, Layout layout, JsonObject? society)
    {
        var show = Child(root, "Presentation", () => new JsonObject()).AsObject();
        var looks = Child(show, "places", () => new JsonArray()).AsArray();
        foreach (var place in layout.Places)
        {
            if (looks.Any(l => Int(l!, "type") == place.Type)) continue;
            var look = new JsonObject { ["type"] = place.Type, ["kind"] = Text(place.Rule["look"]) };
            if (place.Rule["sign"] is { } sign) look["sign"] = sign.DeepClone();
            if (Text(place.Rule["look"]) == "castle" && Falls(layout, place) is { } fall) look["fall"] = new JsonArray(fall.X, fall.Y);
            looks.Add(look);
        }

        if (society?["Line"] is not JsonObject line || show["rails"] is not null) return;
        var rail = new JsonObject();
        foreach (string field in new[] { "Name", "Platform", "From", "To", "Start", "End", "EveryMinutes", "RideSeconds" }) rail[char.ToLowerInvariant(field[0]) + field[1..]] = line[field]!.DeepClone();
        show["rails"] = new JsonArray(rail);
    }

    /// <summary>A água encostada no castelo, ao lado dele e à meia-parede: é nela que cai a cascata.</summary>
    private static (int X, int Y)? Falls(Layout layout, Place at)
    {
        const int Reach = 3;
        int middle = at.Y + at.Depth / 2;
        for (int off = 1; off <= Reach; off++)
            foreach (int x in new[] { at.X + at.Width - 1 + off, at.X - off })
                if (layout.Water.Any(w => w.Contains(x, middle))) return (x, middle);
        return null;
    }

    /// <summary>A receita fala de comida (1) e de água (2); o número de cada uma é o deste cenário.</summary>
    private static int Resource(JsonObject root, int id) => root[id == 1 ? "FoodResourceId" : "WaterResourceId"] is { } own && Number(own) is { } known ? known : id;

    /// <summary>O que o lugar já tem para servir no primeiro dia: o que cada mesa e cada barril pede.</summary>
    private static JsonObject Larder(JsonObject root, JsonObject recipe, Place place)
    {
        var larder = new JsonObject();
        foreach (var piece in (place.Rule["furniture"] as JsonArray ?? []).Concat(place.Floors > 1 ? place.Rule["upper"] as JsonArray ?? [] : []))
            foreach (var use in recipe["Objects"]!.AsArray().First(o => Text(o!["id"]) == Text(piece))!["uses"]!.AsArray())
                foreach (var spent in use!["consumes"] as JsonArray ?? [])
                {
                    string id = Resource(root, Int(spent!, "resource")).ToString(CultureInfo.InvariantCulture);
                    larder[id] = Int(larder, id) + Int(use["place"]!, "keep") * Int(spent!, "quantity");
                }
        return larder;
    }

    private static JsonNode Child(JsonObject parent, string field, Func<JsonNode> make)
    {
        if (parent[field] is { } there) return there;
        var made = make();
        parent[field] = made;
        return made;
    }

    internal static string Slug(string name)
    {
        var text = new StringBuilder();
        foreach (char c in name.Normalize(NormalizationForm.FormD))
            if (char.IsAsciiLetterOrDigit(c)) text.Append(char.ToLowerInvariant(c));
            else if (c is ' ' or '-') text.Append('-');
        return text.ToString();
    }
}
