using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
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

/// <summary>#1462: o acesso de quem possui à mente da pessoa agora, para a tela: o modo da posse, o nível com nome, os pontos (0 a 100), quanto falta para o
/// seguinte, o que este nível dá, o que o seguinte dá e como chegar lá.</summary>
public sealed record MindAccessView(string Mode, string Level, string Name, double Access, string Reach,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Next = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] double? NextAt = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? How = null);

/// <summary>#1447: quem possui o corpo ainda não sabe onde ele mora, ou o que ele faz no trabalho.</summary>
public sealed record BorrowedKnowledge(bool HomeUnknown, bool CraftUnknown);

/// <summary>#209, revista na #1462 (decisões do dono de 2026-12-31): o que quem conduz um corpo sabe do mundo dele. São duas perguntas. <b>O corpo sabe?</b>
/// Família, colegas, vizinhos de porta e quem ele já encontrou, pelo nome; os outros, pelo ofício, pela vizinhança ou pela aparência. <b>Quem conduz alcança?</b>
/// O personagem próprio, sempre. Numa pessoa possuída, conforme o êxito e o modo da posse (<see cref="LevelOf"/>), que saem da disputa de vontade já existente
/// (<see cref="PossessionContest"/>), sem estado novo; o que ele já aprendeu num corpo (<see cref="PossessorMemory"/>) fica com ele. Não há o que adivinhar; um
/// nome errado, escrito à mão, ainda levanta suspeita. Vale em todo mundo, sem chave.</summary>
public static class PossessorLore
{
    /// <summary>#1447: o que falta a quem possui o corpo para se achar na cidade; nulo no personagem próprio, que sabe tudo o que é dele. É o único lugar que
    /// decide isso para o mapa: o sucesso da possessão (#1462) entra aqui, e o cliente só lê a resposta.</summary>
    public static BorrowedKnowledge? Borrowed(WorldState world, Npc body) =>
        RulesFor(world, body) is null ? null : new(HomeUnknown(world, body), CraftUnknown(world, body));

    public const string NameVerb = "name:";

    /// <summary>Células entre as casas: até a primeira, vizinho de porta (sabe-se o nome); até a segunda, gente da redondeza (conhece-se de vista).</summary>
    private const int NextDoorCells = 12, AroundCells = 40, SightCells = 40;

    internal static PossessionKnowledge Texts(WorldState world) => world.Players.Possession.Knowledge ?? PossessionKnowledge.Default;

    /// <summary>As regras do alcance para o corpo agora, ou nulas (sem jogador, sem quem conduza, personagem próprio).</summary>
    internal static PossessionKnowledge? RulesFor(WorldState world, Npc body) =>
        world.Players.Enabled && PossessorOf(world, body) is { } possessor && body.PlayerCharacterOf != possessor ? Texts(world) : null;

    /// <summary>O jogador que conduz o corpo, ou o que conduz quem o possui por poder.</summary>
    private static string? PossessorOf(WorldState world, Npc body) => body.ControllerId
        ?? (ControlMechanic.IsPossessed(world, body) && world.CarrierOf(body.Id)?.PossessedBy is { } owner ? world.FindNpc(owner)?.ControllerId : null);

    // --- o alcance ---

    /// <summary>Como a pessoa é possuída: plena (administrador), em corpo trocado, de quem cedeu de vez, por poder ou comum.</summary>
    internal static string ModeOf(WorldState world, Npc body, long tick) =>
        body.ControlMode == PossessionMode.Full ? MindAccessRules.Full
        : world.Extraordinary.Enabled && world.CarrierOf(body.Id)?.BodySwapPartner is not null ? MindAccessRules.Swap
        : PossessionContest.On(world) && body.Will is { Controlled: true } && PossessionContest.Resistance(world, body, tick) < PossessionContest.Rules(world).ResumeWill ? MindAccessRules.Yielded
        : ControlMechanic.IsPossessed(world, body) ? MindAccessRules.Power : MindAccessRules.Common;

    /// <summary>Pontos de acesso (0 a 100): a parte do controle na disputa de vontade, entre o piso e o teto do modo. Só lê.</summary>
    internal static double AccessOf(WorldState world, Npc body)
    {
        long tick = world.CurrentDate.TotalHours;
        var limits = Texts(world).AccessRules.LimitsOf(ModeOf(world, body, tick));
        double control = PossessionContest.Control(world, body, tick), against = PossessionContest.Resistance(world, body, tick);
        return Math.Clamp(control + against <= 0 ? 0 : 100 * control / (control + against), limits.Floor, limits.Cap);
    }

    /// <summary>Até onde quem conduz alcança; a mente aberta para o personagem próprio e para quem ninguém conduz.</summary>
    public static MindLevel LevelOf(WorldState world, Npc body) =>
        RulesFor(world, body) is { } rules ? rules.AccessRules.LevelAt(AccessOf(world, body)) : MindLevel.Open;

    /// <summary>O alcance para a tela; nulo se a pessoa não é possuída.</summary>
    public static MindAccessView? ViewOf(WorldState world, Npc body)
    {
        if (RulesFor(world, body) is not { } rules) return null;
        double access = AccessOf(world, body);
        string mode = ModeOf(world, body, world.CurrentDate.TotalHours);
        var level = rules.AccessRules.LevelAt(access);
        string Say(string key) => Format(rules.Text(key), body, body);
        string? next = null, how = null;
        if (level != MindLevel.Open)
        {
            string id = Id(level + 1);
            next = $"{Say("level." + id)}: {Say("reach." + id)}";
            how = How(rules, mode, level + 1, body);
        }
        return new MindAccessView(mode, Id(level), Say("level." + Id(level)), Math.Round(access, 1), Say("reach." + Id(level)), next, rules.AccessRules.NextAt(level), how);
    }

    private static string Id(MindLevel level) => level.ToString().ToLowerInvariant();

    private static string How(PossessionKnowledge rules, string mode, MindLevel wanted, Npc body)
    {
        var access = rules.AccessRules;
        double cap = access.LimitsOf(mode).Cap;
        string key = access.LevelAt(cap) >= wanted ? "how" : mode == MindAccessRules.Swap ? "how.swap" : wanted == MindLevel.Open ? "how.open" : "how.beyond";
        return Format(rules.Text(key), body, body).Replace("{level}", rules.Text("level." + Id(wanted)));
    }

    // --- nomes ---

    /// <summary>Quem conduz <paramref name="body"/> não tem o nome de <paramref name="other"/>: o corpo não sabe, ou ele ainda não alcança.</summary>
    public static bool NameUnknown(WorldState world, Npc body, Npc other) =>
        world.Players.Enabled && other.Id != body.Id && PossessorOf(world, body) is not null && (!Acquainted(world, body, other) || Unreached(world, body, other));

    /// <summary>O corpo sabe o nome, e quem o possui ainda não o alcança (nem aprendeu).</summary>
    public static bool Unreached(WorldState world, Npc body, Npc other) =>
        RulesFor(world, body) is not null && other.Id != body.Id && !Has(MemoryOf(world, body)?.Names, other.Id.Value)
        && Acquainted(world, body, other) && LevelOf(world, body) < Needed(body, other);

    /// <summary>A frase de falta de acesso, com o nível que abre e como chegar; nula se não falta nada ao alcance.</summary>
    public static string? UnreachedText(WorldState world, Npc body, Npc other) =>
        Unreached(world, body, other) ? Missing(world, body, Needed(body, other)) : null;

    private static string Missing(WorldState world, Npc body, MindLevel needed)
    {
        var rules = Texts(world);
        return $"{Format(rules.Text("unreached"), body, body)}. {How(rules, ModeOf(world, body, world.CurrentDate.TotalHours), needed, body)}.";
    }

    private static MindLevel Needed(Npc body, Npc other) => Family(body, other) ? MindLevel.Memories : MindLevel.Most;

    internal static bool Family(Npc body, Npc other) =>
        (body.Household is { } home && other.Household == home) || body.Spouse == other.Id
        || body.MotherId == other.Id || body.FatherId == other.Id || other.MotherId == body.Id || other.FatherId == body.Id
        || (body.MotherId is { } mother && other.MotherId == mother) || (body.FatherId is { } father && other.FatherId == father);

    /// <summary>O corpo conhece <paramref name="other"/> pelo nome: é da família ou da casa, trabalha no mesmo lugar, é vizinho de porta ou já tem relação.</summary>
    public static bool Acquainted(WorldState world, Npc body, Npc other) =>
        Family(body, other) || (body.Employer is { } post && other.Employer == post)
        || SocialInteractions.Acquainted(world, body, other) && !(world.Relationships.TryGetValue(new(body.Id, other.Id), out var bond) && bond.Nameless) || HomesApart(world, body, other) <= NextDoorCells;

    /// <summary>Como o corpo chama <paramref name="other"/> numa frase: o nome, ou "a padeira", "um homem alto de cabelo preto".</summary>
    public static string NameFor(WorldState world, Npc body, Npc other)
    {
        if (!NameUnknown(world, body, other)) return other.Name;
        bool seen = Seen(world, body, other);
        return $"{(other.Sex == Sex.Female ? seen ? "a" : "uma" : seen ? "o" : "um")} {Description(world, body, other)}";
    }

    /// <summary>O mesmo, como rótulo: o nome, ou a descrição sem artigo e com maiúscula ("Padeira", "Homem alto de cabelo preto").</summary>
    public static string LabelFor(WorldState world, Npc body, Npc other)
    {
        if (!NameUnknown(world, body, other)) return other.Name;
        string text = Description(world, body, other);
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    /// <summary>Uma frase do motor sobre <paramref name="other"/> sem o nome que quem conduz não tem.</summary>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(text))]
    internal static string? Mask(WorldState world, Npc body, Npc other, string? text) =>
        text is not null && NameUnknown(world, body, other) ? text.Replace(other.Name, NameFor(world, body, other)) : text;

    internal static IReadOnlyList<SocialOption>? Mask(WorldState world, Npc body, Npc other, IReadOnlyList<SocialOption>? options) =>
        options?.Select(o => o with { Name = Mask(world, body, other, o.Name), Reason = Mask(world, body, other, o.Reason), FreeAtText = Mask(world, body, other, o.FreeAtText) }).ToList();

    /// <summary>Chama <paramref name="other"/> pelo nome de <paramref name="named"/>, escrito à mão: certo, aprende; errado, a pessoa corrige e estranha.</summary>
    internal static (bool Right, string Note) CallByName(WorldState world, TickContext ctx, Npc body, Npc other, Npc named)
    {
        var rules = Texts(world);
        bool right = named.Name == other.Name;
        string note = Format(rules.Text(right ? "nameRight" : "nameWrong"), body, other, named.Name);
        Learn(world, body).Names.AddSorted(other.Id.Value);
        if (!right) PossessionWitness.OnGap(world, ctx, body, rules.NameDeviation, other, PossessionManner.WrongName);
        return (right, note);
    }

    /// <summary>Perguntou com jeito o nome de quem o corpo conhece: aprende, e a pessoa estranha um pouco.</summary>
    internal static string AskName(WorldState world, TickContext ctx, Npc body, Npc other, string note)
    {
        Learn(world, body).Names.AddSorted(other.Id.Value);
        PossessionWitness.OnGap(world, ctx, body, Texts(world).AccessRules.AskDeviation, other, PossessionManner.AskedName);
        return note;
    }

    /// <summary>Quem está à vista de quem conduz o corpo (até <see cref="SightCells"/>) e de quem ele não tem o nome, como o vê: para o rótulo, o mapa e a ficha.</summary>
    public static IReadOnlyList<InteractionOffer> StrangersAround(WorldState world, Npc body)
    {
        var around = new List<InteractionOffer>();
        var at = body.CurrentLocation;
        foreach (var other in world.AliveNpcIndex.Alive)
            if (other.City == body.City && Math.Max(Math.Abs(other.CurrentLocation.X - at.X), Math.Abs(other.CurrentLocation.Y - at.Y)) <= SightCells && NameUnknown(world, body, other))
                around.Add(new InteractionOffer("person", other.Id.Value, LabelFor(world, body, other), [], other.CurrentLocation.X, other.CurrentLocation.Y, []) { Unnamed = true });
        return around;
    }

    // --- casa ---

    /// <summary>Quem possui ainda não alcança onde o corpo mora? Estar dentro da casa já é saber.</summary>
    public static bool HomeUnknown(WorldState world, Npc body) =>
        RulesFor(world, body) is not null && body.Household is { } home && world.FindHousehold(home)?.Dwelling is { } dwelling
        && !Has(MemoryOf(world, body)?.Homes, home.Value) && LevelOf(world, body) < MindLevel.Memories && !InsideHome(world, body, dwelling);

    /// <summary>Quem possui ainda não alcança o que o corpo faz no trabalho? É o que o nível «Memória quase toda» dá.</summary>
    public static bool CraftUnknown(WorldState world, Npc body) => RulesFor(world, body) is not null && LevelOf(world, body) < MindLevel.Most;

    /// <summary>A frase de falta de acesso à casa; nula se ele sabe.</summary>
    public static string? HomeUnreachedText(WorldState world, Npc body) => HomeUnknown(world, body) ? Missing(world, body, MindLevel.Memories) : null;

    private static bool InsideHome(WorldState world, Npc body, BuildingId dwelling) => PlayerGround.InsideBuilding(world, body) == dwelling.Value;

    /// <summary>O corpo está em casa e quem possui ainda não guardou onde ela é? Lido antes do comando (que pode tirá-lo de lá).</summary>
    internal static bool SeesHome(WorldState world, Npc body) =>
        RulesFor(world, body) is not null && body.Household is { } home && !Has(MemoryOf(world, body)?.Homes, home.Value)
        && world.FindHousehold(home)?.Dwelling is { } dwelling && InsideHome(world, body, dwelling) && LevelOf(world, body) < MindLevel.Memories;

    /// <summary>O comando foi aceito e o corpo estava em casa: quem possui passa a saber onde é. Só com comando aceito (o recusado não
    /// muda o mundo nem vai ao registro).</summary>
    internal static void RememberHome(WorldState world, Npc body, bool seen)
    {
        if (seen && body.Household is { } home && RulesFor(world, body) is not null) Learn(world, body).Homes.AddSorted(home.Value);
    }

    // --- vasculhar a memória ---

    /// <summary>A pessoa cedeu um pouco e lembra uma coisa que falta: onde mora, ou o nome de quem lhe é mais próximo.</summary>
    internal static string? Tell(WorldState world, Npc body)
    {
        if (RulesFor(world, body) is not { } rules) return null;
        if (HomeUnknown(world, body))
        {
            Learn(world, body).Homes.AddSorted(body.Household!.Value.Value);
            return Format(rules.Text("toldHome"), body, body);
        }
        var closest = world.AliveNpcIndex.Alive.Where(n => n.City == body.City && Unreached(world, body, n))
            .OrderByDescending(n => PossessionWill.CareFor(world, body, n)).ThenBy(n => n.Id.Value).FirstOrDefault();
        if (closest is null) return null;
        Learn(world, body).Names.AddSorted(closest.Id.Value);
        return Format(rules.Text("toldName"), body, closest, closest.Name);
    }

    private static PossessorMemory? MemoryOf(WorldState world, Npc body) => world.Possession?.LoreOf(PossessorOf(world, body)!);

    /// <summary>A memória do possuidor para escrever: o corpo que ele conduz (ou conduziu) ele sabe quem é.</summary>
    private static PossessorMemory Learn(WorldState world, Npc body)
    {
        var memory = world.PossessionBook().LearnerOf(PossessorOf(world, body)!);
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

    // --- como se vê quem não se sabe o nome ---

    private static bool Seen(WorldState world, Npc body, Npc other) => TradeOf(world, other) is not null || Acquainted(world, body, other) || HomesApart(world, body, other) <= AroundCells;

    private static string Description(WorldState world, Npc body, Npc other)
    {
        if (TradeOf(world, other) is { } trade) return trade; // o ofício que se exerce na cidade todo mundo vê
        bool she = other.Sex == Sex.Female;
        int age = other.AgeYears(world.CurrentDate);
        string look = Hair(other, age) is { } hair ? $"de cabelo {hair}" : $"de uns {Math.Max(1, age / 10) * 10} anos";
        if (age >= 13 && HomesApart(world, body, other) <= AroundCells && !Unreached(world, body, other)) return $"{(she ? "vizinha" : "vizinho")} {look}";
        string who = age switch
        {
            < 3 => "bebê",
            < 13 => she ? "menina" : "menino",
            < 20 => she ? "moça" : "rapaz",
            < 60 => she ? "mulher" : "homem",
            _ => she ? "senhora" : "senhor",
        };
        string build = age < 13 ? "" : other.Appearance?.Build switch
        {
            < 25 => she ? "magra " : "magro ",
            > 75 => she ? "robusta " : "robusto ",
            _ => "",
        };
        return $"{who} {build}{look}";
    }

    private static string? TradeOf(WorldState world, Npc npc) =>
        world.Careers?.JobOf(npc.Id.Value) is { } job && world.ObjectCatalog?.Careers?.Find(job.Career) is { } career && job.Level < career.Levels.Count
            ? career.Levels[job.Level].TitleFor(npc.Sex).ToLowerInvariant() : null;

    /// <summary>A cor na mesma rampa que o cliente pinta: claro a escuro, e branco com a idade.</summary>
    private static string? Hair(Npc npc, int age) => age >= 65 ? "grisalho" : npc.Appearance?.HairTone switch
    {
        null => null,
        < 38 => "loiro",
        < 63 => "ruivo",
        < 85 => "castanho",
        _ => "preto",
    };

    private static int HomesApart(WorldState world, Npc a, Npc b) =>
        a.City == b.City && HomeAt(world, a) is { } mine && HomeAt(world, b) is { } theirs
            ? Math.Max(Math.Abs(mine.X - theirs.X), Math.Abs(mine.Y - theirs.Y)) : int.MaxValue;

    private static Domain.Geography.CellCoord? HomeAt(WorldState world, Npc npc) =>
        npc.Household is { } id && world.FindHousehold(id) is { IsHomeless: false } home ? home.Location : null;
}
