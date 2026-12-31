using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Naming;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cultures;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Naming;
using LivingWorld.Simulation.Population.Naming;

namespace LivingWorld.Api.Visual.Observable;

/// <summary>#61: o texto de cada denominação, para a tela. O que a LLM propôs e o motor aceitou; senão uma palavra feita das sílabas da própria
/// cultura e do token (ADR-0014): igual toda vez que se pergunta, diferente em cada cultura. Nada daqui volta ao motor.</summary>
public static class EmergentNames
{
    public const string Composed = "composed";

    private const string Trade = "trade:", Design = "design:", Technology = "technology:", Lineage = "lineage:",
        Remedy = "remedy:", Culture = "culture:", Ideology = "ideology:", Organization = "organization:";

    /// <summary>Para que serve a peça, por função de <see cref="DesignView"/>. Função nova entra aqui; sem frase, só se diz de quantas partes é.</summary>
    private static readonly IReadOnlyDictionary<string, string> Uses = new Dictionary<string, string>
    {
        ["crossing"] = "atravessar a água",
        ["carry"] = "levar coisas consigo",
        ["haul"] = "puxar carga por terra",
        ["signal"] = "se fazer ouvir de longe",
        ["air"] = "ir pelo ar",
    };

    /// <summary>O que cada categoria de técnica faz; a que não está aqui é dita sem inventar para que serve.</summary>
    private static readonly IReadOnlyDictionary<string, string> Techniques = new Dictionary<string, string>
    {
        ["mobility"] = "um jeito novo de encurtar a viagem", // #175: só em mundo salvo com a técnica por cidade
        [LivingWorld.Simulation.Cities.Streets.PavingTechnique.Category] = "um jeito novo de calçar a rua",
        [LivingWorld.Simulation.Cities.Streets.BridgeDecision.Category] = "um jeito novo de atravessar o rio",
        [LivingWorld.Simulation.Cities.Wells.WellTechnique.Category] = "um jeito novo de cavar poço",
        [LivingWorld.Domain.Population.Body.ContraceptionRules.FertilityControlCategory] = "um jeito novo de não engravidar",
    };

    /// <summary>O texto de todas as denominações, na ordem em que foram dadas.</summary>
    public static IReadOnlyList<(Denomination Given, string Text, string Source)> All(WorldState world, PresentationNames names)
    {
        Denomination[] given = [.. world.Denominations?.Items ?? []]; // cópia: há rota que lê fora da trava do laço
        var syllables = new Dictionary<int, IReadOnlyList<string>>();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var all = new List<(Denomination, string, string)>(given.Length);
        foreach (var one in given)
        {
            if (!syllables.TryGetValue(one.Culture, out var sounds)) syllables[one.Culture] = sounds = CultureNaming.Of(world, new CultureId(one.Culture)).Syllables;
            string word = Word(sounds, one.Token, taken);
            taken.Add(word);
            if (world.NameLabels?.GetValueOrDefault(one.LabelKey) is { } label) all.Add((one, label.Text, label.Source));
            else all.Add((one, TradeOf(one) is { } id && names.Profession(id) is { } trade ? trade : word, Composed));
        }
        return all;
    }

    /// <summary>Como a primeira cultura que o conheceu chama este design; nulo se ninguém lhe deu nome.</summary>
    public static string? OfDesign(WorldState world, PresentationNames names, int designId)
    {
        if (world.Denominations is null) return null;
        string entity = world.Invention?.Chemistry?.Find(designId) is not null ? Denominating.OfRemedy(designId) : Denominating.OfDesign(world, designId);
        foreach (var (given, text, _) in All(world, names)) if (given.Entity == entity) return text;
        return null;
    }

    /// <summary>De que se fala, em palavras: para perguntar o nome e para mostrar ao lado dele. Nulo se a coisa não existe mais.</summary>
    public static string? Describe(WorldState world, PresentationNames names, string entity)
    {
        if (entity.StartsWith(Trade, StringComparison.Ordinal)) return int.TryParse(entity.AsSpan(Trade.Length), out int id) ? names.Profession(id) : null;
        if (entity.StartsWith(Technology, StringComparison.Ordinal))
            return entity.StartsWith(Technology + LivingWorld.Simulation.Cities.Crafts.BuildingCraft.CategoryPrefix, StringComparison.Ordinal) ? "um jeito novo de construir"
                : Techniques.GetValueOrDefault(entity[Technology.Length..].Split(':')[0], "um saber novo");
        if (entity.StartsWith(Lineage, StringComparison.Ordinal))
            return int.TryParse(entity.AsSpan(Lineage.Length), out int lineage) && world.LineageBook?.Find(lineage) is { } split
                ? $"o povo que se separou{(world.Cities.FirstOrDefault(c => c.Id == split.City)?.Name is { } city ? $" em {city}" : "")} depois de gerações sem gente de fora" : null;
        if (NumberAfter(entity, Remedy) is { } remedy)
            return world.Invention?.Chemistry?.Find((int)remedy) is not { } made ? null
                : made.Target == ChemistryRules.Fertility ? "um preparado para não engravidar"
                : world.DiseaseRules.Find(made.Target)?.Name is { Length: > 0 } illness ? $"um preparado contra {illness}" : "um preparado contra uma doença";
        if (NumberAfter(entity, Culture) is { } culture)
            return world.Cultures?.Find((int)culture) is { } people ? $"o povo que nasceu{In(world, people.City)} e passou a viver do próprio jeito" : null;
        if (NumberAfter(entity, Ideology) is { } ideology)
            return world.Cultures?.Ideologies?.Find(i => i.Id == ideology) is { } preached ? $"um jeito de viver pregado{In(world, preached.City)}: {Preached(world, preached)}" : null;
        if (NumberAfter(entity, Organization) is { } organization)
            return world.Organizations?.Find(organization) is { } group ? $"um grupo ({GroupType(world, group.Type)}) fundado{In(world, group.City.Value)}" : null;
        if (!entity.StartsWith(Design, StringComparison.Ordinal) || !int.TryParse(entity.AsSpan(Design.Length), out int design)) return null;
        if (DesignQuery.Of(world, design) is not { IsSuccess: true, Value: { Lost: false } piece }) return null;
        return Piece(piece.Function, piece.Parts.Count);
    }

    /// <summary>A peça em palavras: de quantas partes é e, se a função tem frase, para que serve.</summary>
    public static string Piece(string function, int parts)
    {
        string made = parts == 1 ? "uma peça inteira" : $"uma peça de {parts} partes";
        return Uses.TryGetValue(function, out var use) ? $"{made} para {use}" : made;
    }

    /// <summary>O tipo do grupo como se lê: o nome que o cenário lhe deu ou, sem ele, o identificador em palavras.</summary>
    private static string GroupType(WorldState world, string type) =>
        world.OrganizationRules?.Find(type)?.Name is { Length: > 0 } name ? name : type.Replace('-', ' ').Replace('_', ' ').Trim().ToLowerInvariant();

    private static long? NumberAfter(string entity, string kind) =>
        entity.StartsWith(kind, StringComparison.Ordinal) && long.TryParse(entity.AsSpan(kind.Length), out long id) ? id : null;

    private static string In(WorldState world, Guid? city) => world.Cities.FirstOrDefault(c => c.Id.Value == city)?.Name is { } name ? $" em {name}" : "";

    /// <summary>O que a ideologia quer mais e menos, contra a norma da época, nas palavras do cenário.</summary>
    private static string Preached(WorldState world, Ideology ideology) => CultureQuery.IdeologyOf(world, ideology) is { } view
        ? string.Join(", ", view.Preaches.Select(p => $"{(p.Value >= p.Norm ? "mais" : "menos")} {p.Axis}")) : "";

    private static int? TradeOf(Denomination given) =>
        given.Entity.StartsWith(Trade, StringComparison.Ordinal) && int.TryParse(given.Entity.AsSpan(Trade.Length), out int id) ? id : null;

    private const int ShortestWord = 3;

    /// <summary>Duas sílabas tiradas do token; mais uma a cada vez que a palavra já é de outra coisa.</summary>
    private static string Word(IReadOnlyList<string> syllables, int token, HashSet<string> taken)
    {
        string word = "";
        int left = token;
        for (int n = 1; ; n++)
        {
            word += syllables[left % syllables.Count].ToLowerInvariant();
            left = left / syllables.Count + n;
            if (n >= 2 && word.Length >= ShortestWord && !taken.Contains(word)) return char.ToUpperInvariant(word[0]) + word[1..];
        }
    }
}
