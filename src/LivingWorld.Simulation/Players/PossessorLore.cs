using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>#209: o que <see cref="Possessor"/> já aprendeu do mundo das pessoas que possui: nomes (pessoas), casas (famílias) e
/// ofícios (tipos de local de trabalho). Listas ordenadas. Canônico: decide o que a oferta esconde e o que conta como lacuna.</summary>
public sealed class PossessorMemory
{
    public string Possessor { get; set; } = "";
    public List<long> Names { get; set; } = [];
    public List<long> Homes { get; set; } = [];
    public List<int> Crafts { get; set; } = [];
}

/// <summary>#1447: quem possui o corpo ainda não sabe onde ele mora, ou o que ele faz no trabalho.</summary>
public sealed record BorrowedKnowledge(bool HomeUnknown, bool CraftUnknown);

/// <summary>#209: quem possui não sabe o que a pessoa saberia. A oferta esconde o que falta e traz as escolhas (nomes, portas,
/// serviços); a escolha certa ensina, a errada é uma lacuna: ensina também (alguém corrige) e quem convive estranha
/// (<see cref="PossessionWitness.OnGap"/>). Sem sorteio de resultado: a lacuna é sempre escolha de quem possui. Ligada pelo dado
/// <see cref="PossessionRules.Knowledge"/>; o personagem próprio (não é possuído) sabe tudo.</summary>
public static class PossessorLore
{
    /// <summary>#1447: o que falta a quem possui o corpo para se achar na cidade; nulo no personagem próprio, que sabe tudo o que é dele. É o único lugar que
    /// decide isso para o mapa: o sucesso da possessão (#1462) entra aqui, e o cliente só lê a resposta.</summary>
    public static BorrowedKnowledge? Borrowed(WorldState world, Npc body) =>
        RulesFor(world, body) is null ? null : new(HomeUnknown(world, body), CraftUnknown(world, body));

    public const string NameVerb = "name:", HomeVerb = "home", CraftVerb = "make";

    /// <summary>A regra que vale para o corpo agora, ou nula (desligada, sem possuidor, personagem próprio).</summary>
    internal static PossessionKnowledge? RulesFor(WorldState world, Npc body) =>
        world.Players.Enabled && world.Players.Possession.Knowledge is { } rules && body.ControllerId is { } possessor
        && body.PlayerCharacterOf != possessor ? rules : null;

    private static PossessorMemory? MemoryOf(WorldState world, Npc body) => world.Possession?.LoreOf(body.ControllerId!);

    // --- nomes ---

    /// <summary>O corpo conhece <paramref name="other"/> e quem o possui ainda não sabe o nome? (De quem o corpo não conhece, não saber é normal.)</summary>
    public static bool NameUnknown(WorldState world, Npc body, Npc other) =>
        RulesFor(world, body) is not null && other.Id != body.Id && Acquainted(world, body, other)
        && !Has(MemoryOf(world, body)?.Names, other.Id.Value);

    /// <summary>O corpo conhece <paramref name="other"/>: mora com ele, é parente ou já tem relação.</summary>
    public static bool Acquainted(WorldState world, Npc body, Npc other) =>
        (body.Household is { } home && other.Household == home) || body.Spouse == other.Id
        || body.MotherId == other.Id || body.FatherId == other.Id || other.MotherId == body.Id || other.FatherId == body.Id
        || SocialInteractions.Acquainted(world, body, other);

    /// <summary>Como quem possui o corpo vê <paramref name="other"/>: o nome, ou "alguém que ela conhece".</summary>
    public static string NameFor(WorldState world, Npc body, Npc other) =>
        NameUnknown(world, body, other) ? Format(RulesFor(world, body)!.Text("someone"), body, other) : other.Name;

    /// <summary>Uma frase do motor sobre <paramref name="other"/> sem o nome que quem possui ainda não sabe.</summary>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(text))]
    internal static string? Mask(WorldState world, Npc body, Npc other, string? text) =>
        text is not null && NameUnknown(world, body, other) ? text.Replace(other.Name, NameFor(world, body, other)) : text;

    internal static IReadOnlyList<SocialOption>? Mask(WorldState world, Npc body, Npc other, IReadOnlyList<SocialOption>? options) =>
        options?.Select(o => o with { Name = Mask(world, body, other, o.Name), Reason = Mask(world, body, other, o.Reason), FreeAtText = Mask(world, body, other, o.FreeAtText) }).ToList();

    /// <summary>Os nomes entre os quais escolher (o certo entre eles), sempre os mesmos para o mesmo par: gente viva da cidade, do
    /// mesmo sexo, de idade perto e de outro nome. Só lê; sai da semente do mundo.</summary>
    public static IReadOnlyList<Npc> NameChoices(WorldState world, Npc body, Npc other)
    {
        if (RulesFor(world, body) is not { } rules) return [];
        int age = other.AgeYears(world.CurrentDate);
        string purpose = $"possessor-name-{body.Id.Value}-{other.Id.Value}";
        var picked = world.AliveNpcIndex.Alive
            .Where(n => n.Id != other.Id && n.Id != body.Id && n.City == other.City && n.Sex == other.Sex && n.Name != other.Name)
            .OrderBy(n => Math.Abs(n.AgeYears(world.CurrentDate) - age) / 10).ThenBy(n => world.Rng.DrawFor(purpose, n.Id.Value)).ThenBy(n => n.Id.Value)
            .DistinctBy(n => n.Name).Take(rules.NameChoices - 1).ToList();
        picked.Add(other);
        return picked.OrderBy(n => world.Rng.DrawFor(purpose, n.Id.Value)).ThenBy(n => n.Id.Value).ToList();
    }

    /// <summary>Chama <paramref name="other"/> pelo nome de <paramref name="named"/>: certo, aprende; errado, a pessoa corrige e estranha.</summary>
    internal static (bool Right, string Note) CallByName(WorldState world, TickContext ctx, Npc body, Npc other, Npc named)
    {
        var rules = RulesFor(world, body)!;
        bool right = named.Name == other.Name;
        string note = Format(rules.Text(right ? "nameRight" : "nameWrong"), body, other, named.Name);
        Learn(world, body).Names.AddSorted(other.Id.Value);
        if (!right) PossessionWitness.OnGap(world, ctx, body, rules.NameDeviation, other);
        return (right, note);
    }

    // --- casa ---

    /// <summary>Quem possui ainda não sabe qual é a casa do corpo? Estar dentro dela já é saber.</summary>
    public static bool HomeUnknown(WorldState world, Npc body) =>
        RulesFor(world, body) is not null && body.Household is { } home && world.FindHousehold(home)?.Dwelling is { } dwelling
        && !Has(MemoryOf(world, body)?.Homes, home.Value) && !InsideHome(world, body, dwelling);

    private static bool InsideHome(WorldState world, Npc body, BuildingId dwelling) => PlayerGround.InsideBuilding(world, body) == dwelling.Value;

    /// <summary>Uma moradia (de quem for) à frente de quem não sabe onde o corpo mora: as portas todas oferecem o mesmo.</summary>
    internal static bool UnsureDoor(WorldState world, Npc body, BuildingId building)
    {
        if (!HomeUnknown(world, body)) return false;
        foreach (var h in world.Households)
            if (h.Dwelling == building && !h.IsEmpty) return true;
        return false;
    }

    /// <summary>Escolheu a porta como sendo a de casa (ou tocou a campainha dela): certo ou errado, já sabe um pouco mais.</summary>
    internal static (bool Right, string Note) ChooseHome(WorldState world, TickContext ctx, Npc body, BuildingId building, bool ringing)
    {
        var rules = RulesFor(world, body)!;
        bool own = world.FindHousehold(body.Household!.Value)?.Dwelling == building;
        if (own) Learn(world, body).Homes.AddSorted(body.Household.Value.Value);
        bool right = own && !ringing;
        if (!right) PossessionWitness.OnGap(world, ctx, body, rules.HomeDeviation, null);
        return (right, Format(rules.Text(right ? "homeRight" : own ? "ringOwn" : "homeWrong"), body, body));
    }

    // --- ofício ---

    /// <summary>O corpo tem ofício com produto e quem o possui ainda não sabe o que ele faz lá?</summary>
    public static bool CraftUnknown(WorldState world, Npc body) =>
        RulesFor(world, body) is not null && Craft(world, body) is { } craft && !Has(MemoryOf(world, body)?.Crafts, craft.Type);

    /// <summary>O local de trabalho do corpo e o que ele produz (a receita do cenário); nulo sem emprego ou sem produto.</summary>
    private static (int Type, IReadOnlyDictionary<int, long> Outputs)? Craft(WorldState world, Npc body) =>
        body.Employer is { } employer && world.FindWorkplace(employer) is { } place
        && world.EconomyCatalog.Recipes.TryGetValue(place.LocationType.Id, out var recipe) && recipe.Outputs.Count > 0
            ? (place.LocationType.Id, recipe.Outputs) : null;

    /// <summary>Os serviços entre os quais escolher: tudo o que os ofícios do mundo produzem. Com um só, não há o que errar.</summary>
    internal static IReadOnlyList<InteractionResource> CraftChoices(WorldState world) =>
        world.EconomyCatalog.Recipes.OrderBy(r => r.Key).SelectMany(r => r.Value.Outputs.Keys).Distinct().Order()
            .Select(id => new InteractionResource(id, 1, 0)).ToList();

    /// <summary>Escolheu o serviço: certo, sabe o ofício e o corpo trabalha; errado, quem está por perto corrige e estranha.</summary>
    internal static (bool Right, string Note) ChooseCraft(WorldState world, TickContext ctx, Npc body, int resourceId)
    {
        var rules = RulesFor(world, body)!;
        var craft = Craft(world, body)!.Value;
        bool right = craft.Outputs.ContainsKey(resourceId);
        if (right) Learn(world, body).Crafts.AddSorted(craft.Type);
        else PossessionWitness.OnGap(world, ctx, body, rules.CraftDeviation, null);
        return (right, Format(rules.Text(right ? "craftRight" : "craftWrong"), body, body));
    }

    /// <summary>Mandar o corpo trabalhar sem saber o que ele faz: a recusa diz como aprender. Nula se sabe.</summary>
    internal static string? WorkRefusal(WorldState world, Npc body) =>
        CraftUnknown(world, body) ? $"{PlayerCommands.Conflict} {Format(RulesFor(world, body)!.Text("craftUnknown"), body, body)}" : null;

    // --- aprender sem errar ---

    /// <summary>O corpo está em casa e quem possui ainda não guardou onde ela é? Lido antes do comando (que pode tirá-lo de lá).</summary>
    internal static bool SeesHome(WorldState world, Npc body) =>
        RulesFor(world, body) is not null && body.Household is { } home && !Has(MemoryOf(world, body)?.Homes, home.Value)
        && world.FindHousehold(home)?.Dwelling is { } dwelling && InsideHome(world, body, dwelling);

    /// <summary>O comando foi aceito e o corpo estava em casa: quem possui passa a saber onde é. Só com comando aceito (o recusado não
    /// muda o mundo nem vai ao registro).</summary>
    internal static void RememberHome(WorldState world, Npc body, bool seen)
    {
        if (seen && body.Household is { } home && RulesFor(world, body) is not null) Learn(world, body).Homes.AddSorted(home.Value);
    }

    /// <summary>A pessoa cedeu à persuasão e lembra uma coisa que falta: onde mora, o que faz, ou o nome de quem lhe é mais próximo.</summary>
    internal static string? Tell(WorldState world, Npc body)
    {
        if (RulesFor(world, body) is not { } rules) return null;
        if (HomeUnknown(world, body))
        {
            Learn(world, body).Homes.AddSorted(body.Household!.Value.Value);
            return Format(rules.Text("toldHome"), body, body);
        }
        if (CraftUnknown(world, body))
        {
            Learn(world, body).Crafts.AddSorted(Craft(world, body)!.Value.Type);
            return Format(rules.Text("toldCraft"), body, body);
        }
        var closest = world.AliveNpcIndex.Alive.Where(n => n.City == body.City && NameUnknown(world, body, n))
            .OrderByDescending(n => PossessionWill.CareFor(world, body, n)).ThenBy(n => n.Id.Value).FirstOrDefault();
        if (closest is null) return null;
        Learn(world, body).Names.AddSorted(closest.Id.Value);
        return Format(rules.Text("toldName"), body, closest, closest.Name);
    }

    /// <summary>A memória do possuidor para escrever: o corpo que ele conduz (ou conduziu) ele sabe quem é.</summary>
    private static PossessorMemory Learn(WorldState world, Npc body)
    {
        var memory = world.PossessionBook().LearnerOf(body.ControllerId!);
        memory.Names.AddSorted(body.Id.Value);
        return memory;
    }

    private static bool Has<T>(List<T>? sorted, T value) => sorted is not null && sorted.BinarySearch(value) >= 0;

    private static void AddSorted<T>(this List<T> sorted, T value)
    {
        int i = sorted.BinarySearch(value);
        if (i < 0) sorted.Insert(~i, value);
    }

    private static string Format(string text, Npc actor, Npc target, string name = "") =>
        text.Replace("{actor}", actor.Name).Replace("{target}", target.Name).Replace("{name}", name);
}
