using System.Text.Json.Nodes;

namespace LivingWorld.Simulation.Packs.Arcana;

/// <summary>#1371: as famílias que só vivem no mundo mágico: casa própria na vila escondida, o dom de família e um posto nas lojas. Entram como famílias autoradas comuns, no fim da lista, para
/// ninguém do cenário mudar de número.</summary>
public static partial class ArcanaGenesis
{
    private const int Grown = 18, Generation = 20;

    private static void People(JsonObject root, JsonObject study, JsonObject recipe, Layout layout, Draw draw, int most)
    {
        if (recipe["Hamlet"] is not JsonObject hamlet || layout.Homes.Count == 0 || study["Folk"]?["Power"] is not { } gift) return;
        var professions = (root["ProfessionIds"] as JsonArray ?? []).Select(p => Number(p) ?? 0).ToList();
        if (professions.Count == 0) return;
        var families = Child(root, "AuthoredHouseholds", () => new JsonArray()).AsArray();
        var taken = families.SelectMany(f => f?["Members"] as JsonArray ?? []).Select(m => m?["Name"] is { } n ? Text(n) : "").ToHashSet(StringComparer.Ordinal);
        Queue<string> Bank(string field) => new(draw.Shuffled(hamlet[field]!.AsArray().Select(Text).Where(n => !taken.Contains(n))));
        Queue<string> women = Bank("Women"), men = Bank("Men");
        // sem salário do cenário quem paga é a loja (Society.Trades); só se todo ofício tiver salário fica o primeiro
        int trade = professions.Find(p => root["WageByProfession"]?[p.ToString(System.Globalization.CultureInfo.InvariantCulture)] is null) is var unpaid and not 0 ? unpaid : professions[0];
        int learn = Int(root, "TradeMinAgeYears");
        var posts = Posts(root, layout);
        var towns = (root["Settlements"] as JsonArray ?? []).OfType<JsonObject>().Where(t => t["Name"] is not null).ToList();
        bool looks = root["Appearance"] is JsonObject;
        var kinds = draw.Shuffled(hamlet["Families"]!.AsArray().Select(f => f!.AsObject()));
        for (int h = 0; h < Math.Min(most, layout.Homes.Count); h++)
        {
            var kind = kinds[h % kinds.Count];
            var members = new JsonArray();
            bool couple = kind["Couple"]?.GetValue<bool>() == true;
            int oldest = 0, youngest = int.MaxValue, tone = 15 + draw.Next(70), hair = 20 + draw.Next(60);
            var grown = kind["Adults"]!.AsArray();
            for (int i = 0; i < grown.Count; i++)
            {
                int age = Int(grown[i]!, 1) + draw.Next(Int(grown[i]!, 2) - Int(grown[i]!, 1) + 1);
                if (Person(Text(grown[i]![0]), age) is not { } adult) break;
                (oldest, youngest) = (Math.Max(oldest, age), Math.Min(youngest, age));
                if (couple) adult["Spouse"] = 1 - i;
                if (posts.Count > 0) adult["Workplace"] = posts.Dequeue();
                members.Add(adult);
            }

            if (members.Count < grown.Count) return; // acabaram os nomes
            int children = kind["Children"] is JsonArray range ? Int(range, 0) + draw.Next(Int(range, 1) - Int(range, 0) + 1) : 0;
            for (int i = 0, last = youngest - Generation; i < children && last >= 1; i++)
            {
                int age = Math.Max(1, last - draw.Next(5));
                last = age - 2;
                if (age >= Grown || Person(draw.Flag() ? "Female" : "Male", age) is not { } child) continue;
                for (int p = 0; p < grown.Count; p++) child[Text(grown[p]![0]) == "Female" ? "Mother" : "Father"] = p;
                members.Add(child);
            }

            var home = layout.Homes[h];
            var family = new JsonObject
            {
                ["Home"] = new JsonObject { ["X"] = home.X, ["Y"] = home.Y, ["Orientation"] = home.Turn, ["OrAnyLot"] = true, ["Plan"] = Cottage(root, hamlet) },
                ["Members"] = members,
            };
            // a cidade mais perto, a mesma das lojas: casa de uma cidade no chão de outra atropela o limite das duas
            if (towns.MinBy(t => Math.Abs(Int(t, "X") - home.X) + Math.Abs(Int(t, "Y") - home.Y)) is { } near) family["Settlement"] = Text(near["Name"]);
            families.Add(family);

            JsonObject? Person(string sex, int age)
            {
                if (!(sex == "Female" ? women : men).TryDequeue(out var name)) return null;
                var person = new JsonObject { ["Name"] = name, ["Sex"] = sex, ["AgeYears"] = age, ["Powers"] = new JsonArray(gift.DeepClone()) };
                if (age >= learn) person["ProfessionId"] = trade;
                var traits = new JsonObject();
                foreach (string trait in Traits.Append("RiskAversion")) traits[trait] = 25 + draw.Next(56);
                person["Personality"] = traits;
                if (looks)
                    person["Appearance"] = new JsonObject
                    {
                        ["SkinTone"] = Near(tone),
                        ["HairTone"] = age > 60 ? 88 : Near(hair),
                        ["HairCurl"] = draw.Next(101),
                        ["Build"] = 25 + draw.Next(51),
                        ["EyeTone"] = draw.Next(101),
                        ["FaceShape"] = draw.Next(101),
                    };
                return person;
            }

            int Near(int gene) => Math.Clamp(gene - 6 + draw.Next(13), 0, 100);
        }
    }

    /// <summary>Os postos de trabalho abertos, um por lugar de cada vez: nenhuma loja fica com dois enquanto outra não tem ninguém.</summary>
    private static Queue<int> Posts(JsonObject root, Layout layout)
    {
        var works = root["Workplaces"]!.AsArray();
        int first = works.Count - layout.Places.Count; // os lugares mágicos são os últimos da lista
        var queue = new Queue<int>();
        for (int round = 1; ; round++)
        {
            bool any = false;
            for (int i = 0; i < layout.Places.Count; i++)
                if (Int(layout.Places[i].Rule, "hands") >= round) { queue.Enqueue(first + i); any = true; }
            if (!any) return queue;
        }
    }

    /// <summary>A casa da vila escondida: a planta da receita com a primeira peça de cada lista que este mundo tem.</summary>
    private static JsonObject Cottage(JsonObject root, JsonObject hamlet)
    {
        var known = root["Objects"]!.AsArray().Select(o => Text(o!["id"])).ToHashSet(StringComparer.Ordinal);
        var kinds = root["Rooms"]!["kinds"]!.AsArray().Select(k => Text(k!["id"])).ToHashSet(StringComparer.Ordinal);
        var plan = hamlet["Plan"]!.DeepClone().AsObject();
        foreach (var floor in plan["Floors"]!.AsArray())
            foreach (var (letter, choices) in floor!["Rooms"]!.AsObject().ToList()) floor["Rooms"]![letter] = choices!.AsArray().Select(Text).First(kinds.Contains);
        var pieces = new JsonArray();
        foreach (var piece in hamlet["Furniture"]!.AsArray())
            if (piece!["Ids"]!.AsArray().Select(Text).FirstOrDefault(known.Contains) is { } id)
                pieces.Add(new JsonObject { ["Id"] = id, ["Floor"] = Int(piece, "Floor"), ["X"] = Int(piece, "X"), ["Y"] = Int(piece, "Y"), ["Facing"] = Int(piece, "Facing") });
        plan["Furniture"] = pieces;
        return plan;
    }
}
