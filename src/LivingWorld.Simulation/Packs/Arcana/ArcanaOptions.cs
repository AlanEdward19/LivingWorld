using System.Text.Json.Nodes;

namespace LivingWorld.Simulation.Packs.Arcana;

/// <summary>Uma coisa do mundo mágico que se pode batizar: a chave do bloco, o que ela é e nomes de exemplo. <see cref="Spot"/>: a loja opcional, e o lugar da rua que ela disputa (duas do mesmo lugar não cabem).</summary>
public sealed record ArcanaName(string Key, string Title, IReadOnlyList<string> Examples, string? Spot = null);

public sealed record ArcanaTrait(string Id, string Title);
public sealed record ArcanaHouse(string Name, string Trait, string Motto);
public sealed record ArcanaPiece(string Name, string Plural, int Worth);

/// <summary>As palavras da família: antiga, mista, primeira e de fora.</summary>
public sealed record ArcanaKin(string Old, string Mixed, string First, string Outside);

public sealed record ArcanaLimits(int Name, int Motto, int MinHouses, int MaxHouses, int MaxPieces, int MaxWorth, int Fare, int MaxFare, int Every, int MinEvery, int MaxEvery, int Families, int MaxFamilies);

/// <summary>#1371: o que a tela do criador mostra para editar o mundo mágico, lido da própria receita (<c>scenarios/catalog/arcana.json</c>): a tela não tem lista sua.</summary>
public sealed record ArcanaOptions(IReadOnlyList<ArcanaName> Names, IReadOnlyList<string> Schools, IReadOnlyList<ArcanaTrait> Traits, IReadOnlyList<ArcanaHouse> Houses,
    IReadOnlyList<IReadOnlyList<ArcanaPiece>> Coins, IReadOnlyList<ArcanaKin> Kin, ArcanaLimits Limits)
{
    private static readonly Lazy<ArcanaOptions> Known = new(Make);

    public static ArcanaOptions Current => Known.Value;

    /// <summary>Por que este bloco <c>Arcana</c> não serve; nulo se serve.</summary>
    public static string? ErrorOf(JsonObject block) => ArcanaEdits.Read(block).Error;

    private static ArcanaOptions Make()
    {
        var recipe = ArcanaGenesis.Recipe();
        var bank = recipe["Names"]!.AsObject();
        var spots = recipe["Places"]!.AsArray().Where(ArcanaGenesis.IsExtra).ToDictionary(p => Text(p!["role"]), p => string.Join('-', p!["at"]!.AsArray().Select(n => (int)n!)));
        var schools = bank["schoolTail"]!.AsArray().Select((tail, i) => $"{Text(bank["schoolHead"]![i % bank["schoolHead"]!.AsArray().Count])} {Text(tail)}").ToList();
        var line = recipe["Line"]!;
        return new ArcanaOptions(
            [.. recipe["Titles"]!.AsObject().Select(t => new ArcanaName(t.Key, Text(t.Value), bank[t.Key] is JsonArray list ? [.. list.Select(Text)] : t.Key == "college" ? [.. schools.Skip(schools.Count / 2), .. schools.Take(schools.Count / 2)] : schools, spots.GetValueOrDefault(t.Key)))],
            ["school", "college"],
            [.. recipe["Traits"]!.AsObject().Select(t => new ArcanaTrait(t.Key, Text(t.Value)))],
            [.. bank["houses"]!.AsArray().Select(h => new ArcanaHouse(Text(h![0]), Text(h[1]), Text(h[2])))],
            [.. bank["coins"]!.AsArray().Select(c => (IReadOnlyList<ArcanaPiece>)[.. c!.AsArray().Select(p => new ArcanaPiece(Text(p![0]), Text(p[1]), (int)p[2]!))])],
            [.. bank["kin"]!.AsArray().Select(k => new ArcanaKin(Text(k![0]), Text(k[1]), Text(k[2]), Text(k[3])))],
            new ArcanaLimits(ArcanaEdits.MaxName, ArcanaEdits.MaxMotto, ArcanaEdits.MinHouses, ArcanaEdits.MaxHouses, ArcanaEdits.MaxPieces, ArcanaEdits.MaxWorth, (int)line["Price"]!, ArcanaEdits.MaxFare,
                (int)line["EveryMinutes"]!, ArcanaEdits.Least(recipe), ArcanaEdits.MaxEvery, (int)recipe["Families"]!, ArcanaEdits.MaxFamilies));
    }

    private static string Text(JsonNode? node) => node!.GetValue<string>();
}
