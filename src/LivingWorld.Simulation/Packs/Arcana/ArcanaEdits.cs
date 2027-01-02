using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Packs.Arcana;

/// <summary>#1371: o que quem cria o mundo mudou no mundo mágico (os campos do bloco <c>Arcana</c>). O que ele não disse continua sendo sorteado, e mudar uma coisa não desloca o sorteio das outras.</summary>
internal sealed record ArcanaEdits(bool Enabled = false, bool Own = false)
{
    internal const int MaxName = 40, MaxMotto = 80, MinHouses = 2, MaxHouses = 8, MaxPieces = 5, MaxWorth = 100_000, MaxFare = 1000, MaxEvery = 120, MaxFamilies = 9;
    internal static readonly string[] KinFields = ["Old", "Mixed", "First", "Outside"];
    private static readonly string[] Fields = ["Enabled", "Names", "Say", "Shops", "Houses", "Coin", "Kin", "Train", "Families"];

    /// <summary>O nome de cada coisa, pela chave da receita (<c>wands</c>, <c>street</c>, <c>line</c>).</summary>
    public IReadOnlyDictionary<string, string> Say { get; init; } = new Dictionary<string, string>();
    /// <summary>As lojas opcionais que o mundo tem de ter.</summary>
    public IReadOnlyList<string> Shops { get; init; } = [];
    /// <summary>As casas de cada escola: nome, traço e lema.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<(string Name, string Trait, string Motto)>> Houses { get; init; } = new Dictionary<string, IReadOnlyList<(string, string, string)>>();
    /// <summary>As peças do dinheiro, da maior para a menor; vazio: sorteadas.</summary>
    public IReadOnlyList<(string Name, string Plural, int Worth)> Coin { get; init; } = [];
    public IReadOnlyDictionary<string, string> Kin { get; init; } = new Dictionary<string, string>();
    public int? Fare { get; init; }
    public int? EveryMinutes { get; init; }
    /// <summary>Quantas famílias vivem só no mundo mágico; nulo: as da receita.</summary>
    public int? Families { get; init; }

    private sealed class Wrong(string message) : Exception(message);

    internal static Result<ArcanaEdits> Read(JsonNode? node)
    {
        if (node is null) return Result<ArcanaEdits>.Ok(new ArcanaEdits());
        try { return Result<ArcanaEdits>.Ok(Parse(Object(node, ArcanaPackBlock.Key, Fields), ArcanaGenesis.Recipe())); }
        catch (Wrong wrong) { return Result<ArcanaEdits>.Fail(wrong.Message); }
        catch (InvalidOperationException) { return Result<ArcanaEdits>.Fail($"{ArcanaPackBlock.Key}: há um texto com letra quebrada"); } // meio par Unicode no nome de um campo
    }

    private static ArcanaEdits Parse(JsonObject block, JsonObject recipe)
    {
        const string Key = ArcanaPackBlock.Key;
        bool enabled = false;
        if (block["Enabled"] is { } on && !(on is JsonValue flag && flag.TryGetValue(out enabled))) throw new Wrong($"{Key}.Enabled: verdadeiro ou falso");
        string names = block["Names"] is { } who ? Said(who, $"{Key}.Names") : "seed";
        if (names is not ("seed" or "own")) throw new Wrong($"{Key}.Names: use seed ou own");

        var titles = recipe["Titles"]!.AsObject();
        var say = new Dictionary<string, string>(StringComparer.Ordinal);
        if (block["Say"] is { } said)
            foreach (var (what, name) in Object(said, $"{Key}.Say", [.. titles.Select(t => t.Key)])) say[what] = Said(name, $"{Key}.Say.{what}");

        var extras = recipe["Places"]!.AsArray().Where(ArcanaGenesis.IsExtra).ToDictionary(p => (string)p!["role"]!, p => p!["at"]!.ToJsonString(), StringComparer.Ordinal);
        var shops = new List<string>();
        foreach (var entry in List(block["Shops"], $"{Key}.Shops", 0, extras.Count))
        {
            string shop = Said(entry, $"{Key}.Shops");
            if (!extras.TryGetValue(shop, out var spot)) throw new Wrong($"{Key}.Shops: use {string.Join(", ", extras.Keys)}");
            if (shops.Find(s => extras[s] == spot) is { } taken) throw new Wrong($"{Key}.Shops: {titles[taken]} e {titles[shop]} ficam no mesmo lugar da rua; escolha uma");
            shops.Add(shop);
        }

        var houses = new Dictionary<string, IReadOnlyList<(string, string, string)>>(StringComparer.Ordinal);
        if (block["Houses"] is { } schools)
            foreach (var (school, list) in Object(schools, $"{Key}.Houses", ["school", "college"])) houses[school] = Halls(list, $"{Key}.Houses.{school}", recipe["Traits"]!.AsObject());

        var kin = new Dictionary<string, string>(StringComparer.Ordinal);
        if (block["Kin"] is { } words)
            foreach (var (field, word) in Object(words, $"{Key}.Kin", KinFields)) kin[field] = Said(word, $"{Key}.Kin.{field}");

        int? fare = null, every = null;
        if (block["Train"] is { } ride)
        {
            var train = Object(ride, $"{Key}.Train", ["Price", "EveryMinutes"]);
            int least = Least(recipe);
            if (train["Price"] is { } price) fare = Whole(price, $"{Key}.Train.Price", 0, MaxFare);
            if (train["EveryMinutes"] is { } minutes) every = Whole(minutes, $"{Key}.Train.EveryMinutes", least, MaxEvery);
        }

        return new ArcanaEdits(enabled, names == "own")
        {
            Say = say,
            Shops = shops,
            Houses = houses,
            Coin = Money(block["Coin"], $"{Key}.Coin"),
            Kin = kin,
            Fare = fare,
            EveryMinutes = every,
            Families = block["Families"] is { } count ? Whole(count, $"{Key}.Families", 0, MaxFamilies) : null
        };
    }

    /// <summary>O menor ciclo em que a ida e a volta cabem.</summary>
    internal static int Least(JsonObject recipe) => (int)recipe["Line"]!["RideSeconds"]! * 2 / 60 + 1;

    private static List<(string, string, string)> Halls(JsonNode? node, string at, JsonObject traits)
    {
        var halls = new List<(string Name, string Trait, string Motto)>();
        foreach (var entry in List(node, at, MinHouses, MaxHouses))
        {
            string where = $"{at}[{halls.Count}]";
            var hall = Object(entry, where, ["Name", "Trait", "Motto"]);
            string name = Said(hall["Name"], $"{where}.Name"), trait = Said(hall["Trait"], $"{where}.Trait");
            if (!traits.ContainsKey(trait)) throw new Wrong($"{where}.Trait: use {string.Join(", ", traits.Select(t => t.Key))}");
            if (halls.Exists(h => ArcanaGenesis.Slug(h.Name) == ArcanaGenesis.Slug(name)) || ArcanaGenesis.Slug(name).Trim('-').Length == 0) throw new Wrong($"{where}.Name: cada casa tem um nome só dela, com letras");
            if (halls.Exists(h => h.Trait == trait)) throw new Wrong($"{where}.Trait: outra casa desta escola já chama quem tem {traits[trait]}");
            halls.Add((name, trait, hall["Motto"] is { } motto && !(motto is JsonValue said && said.GetValueKind() == System.Text.Json.JsonValueKind.String && Plain(said) == "") ? Said(motto, $"{where}.Motto", MaxMotto) : ""));
        }

        return halls;
    }

    private static List<(string, string, int)> Money(JsonNode? node, string at)
    {
        var pieces = new List<(string Name, string Plural, int Worth)>();
        if (node is null) return pieces;
        foreach (var entry in List(node, at, 1, MaxPieces))
        {
            string where = $"{at}[{pieces.Count}]";
            var piece = Object(entry, where, ["Name", "Plural", "Worth"]);
            string name = Said(piece["Name"], $"{where}.Name");
            pieces.Add((name, piece["Plural"] is { } many ? Said(many, $"{where}.Plural") : name + "s", Whole(piece["Worth"], $"{where}.Worth", 1, MaxWorth)));
        }

        pieces.Sort((a, b) => b.Worth.CompareTo(a.Worth));
        if (pieces[^1].Worth != 1) throw new Wrong($"{at}: a menor peça vale 1");
        if (pieces.DistinctBy(p => p.Worth).Count() != pieces.Count) throw new Wrong($"{at}: duas peças não podem valer o mesmo");
        return pieces;
    }

    private static JsonObject Object(JsonNode? node, string at, string[] fields)
    {
        if (node is not JsonObject block) throw new Wrong($"{at}: precisa ser um objeto");
        foreach (var (field, _) in block)
            if (!fields.Contains(field)) throw new Wrong($"{at}.{field}: campo desconhecido");
        return block;
    }

    private static JsonArray List(JsonNode? node, string at, int least, int most)
    {
        if (node is null && least == 0) return [];
        return node is JsonArray list && list.Count >= least && list.Count <= most ? list : throw new Wrong($"{at}: precisa ser uma lista de {least} a {most}");
    }

    private static string Said(JsonNode? node, string at, int most = MaxName) =>
        node is JsonValue value && value.GetValueKind() == System.Text.Json.JsonValueKind.String && Plain(value) is { } text && text.Trim() is { Length: > 0 } clean && clean.Length <= most && !clean.Any(char.IsControl) ? clean : throw new Wrong($"{at}: texto de 1 a {most} letras");

    /// <summary>O texto, ou nulo se o JSON traz meio par Unicode, que o leitor recusa com exceção.</summary>
    private static string? Plain(JsonValue value)
    {
        try { return value.GetValue<string>(); }
        catch (InvalidOperationException) { return null; }
    }

    private static int Whole(JsonNode? node, string at, int least, int most) =>
        node is JsonValue value && value.TryGetValue(out int number) && number >= least && number <= most ? number : throw new Wrong($"{at}: inteiro de {least} a {most}");

    // --- no mundo ---

    /// <summary>Os nomes e as regras escritos pela pessoa entram por cima do sorteio (ou do que o cenário já dizia).</summary>
    internal void Apply(JsonObject society, IReadOnlyDictionary<string, int> types)
    {
        var schools = (society["Schools"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        foreach (var school in schools)
            foreach (string role in new[] { "school", "college" })
            {
                if (!types.TryGetValue(role, out int type) || (int?)school["Place"] != type) continue;
                if (Say.TryGetValue(role, out var name)) school["Name"] = name;
                if (Houses.TryGetValue(role, out var halls)) school["Houses"] = Halls(halls, school["Houses"] as JsonArray ?? [], schools.Where(s => s != school).SelectMany(s => s["Houses"] as JsonArray ?? []).Select(h => (string)h!["Id"]!));
            }

        foreach (var (part, field, key) in new[] { ("Council", "Name", "council"), ("Council", "PrisonName", "prison"), ("Circle", "Name", "circle"), ("Paper", "Name", "paper"), ("Passages", "Name", "powder"),
            ("Match", "Name", "match"), ("Line", "Name", "line"), ("Line", "Platform", "platform") })
            if (society[part] is JsonObject named && Say.TryGetValue(key, out var title)) named[field] = title;
        ArcanaGenesis.Legends(society, key => Say.GetValueOrDefault(key));
        if (society["Coin"] is JsonObject coin && Coin.Count > 0)
            coin["Pieces"] = new JsonArray([.. Coin.Select(p => (JsonNode)new JsonObject { ["Name"] = p.Name, ["Plural"] = p.Plural, ["Worth"] = p.Worth })]);
        if (society["Kin"] is JsonObject kin)
            foreach (var (field, word) in Kin) kin[field] = word;
        if (society["Line"] is not JsonObject line) return;
        if (Fare is { } fare) line["Price"] = fare;
        if (EveryMinutes is { } every) line["EveryMinutes"] = every;
    }

    /// <summary>A casa na mesma posição guarda o id que já tinha: quem o cenário pôs nela continua nela. O id é um só entre todas as escolas.</summary>
    private static JsonArray Halls(IReadOnlyList<(string Name, string Trait, string Motto)> halls, JsonArray before, IEnumerable<string> others)
    {
        var made = new JsonArray();
        var taken = new HashSet<string>(others, StringComparer.Ordinal);
        for (int i = 0; i < halls.Count; i++)
        {
            string id = i < before.Count && before[i]?["Id"] is { } old ? (string)old! : ArcanaGenesis.Slug(halls[i].Name);
            while (!taken.Add(id)) id += "-2";
            var hall = new JsonObject { ["Id"] = id, ["Name"] = halls[i].Name, ["Trait"] = halls[i].Trait };
            if (halls[i].Motto.Length > 0) hall["Motto"] = halls[i].Motto;
            made.Add(hall);
        }

        return made;
    }
}
