using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Population;

namespace LivingWorld.Simulation.Players;

/// <summary>Os dez traços de personalidade que o jogador quis fixar (AD-197t); o que ficar nulo o motor sorteia pelo mundo.</summary>
public sealed record CharacterTraits(
    int? Extroversion = null, int? Agreeableness = null, int? Conscientiousness = null, int? EmotionalStability = null,
    int? Openness = null, int? Ambition = null, int? Loyalty = null, int? Altruism = null, int? Impulsivity = null, int? RiskAversion = null)
{
    internal Personality Over(Personality drawn) => new(
        Extroversion ?? drawn.Extroversion, Agreeableness ?? drawn.Agreeableness, Conscientiousness ?? drawn.Conscientiousness,
        EmotionalStability ?? drawn.EmotionalStability, Openness ?? drawn.Openness, Ambition ?? drawn.Ambition, Loyalty ?? drawn.Loyalty,
        Altruism ?? drawn.Altruism, Impulsivity ?? drawn.Impulsivity, RiskAversion ?? drawn.RiskAversion);

    internal IEnumerable<(string Name, int? Value)> All() =>
    [
        ("Extroversion", Extroversion), ("Agreeableness", Agreeableness), ("Conscientiousness", Conscientiousness),
        ("EmotionalStability", EmotionalStability), ("Openness", Openness), ("Ambition", Ambition), ("Loyalty", Loyalty),
        ("Altruism", Altruism), ("Impulsivity", Impulsivity), ("RiskAversion", RiskAversion),
    ];
}

/// <summary>A aparência que o jogador quis (AD-197t): altura em metros e os genes em [0,100] (pele, cabelo, ondulação, corpo =
/// porte/arcabouço, olhos, rosto) e o traje (0 a <see cref="Appearance.OutfitCount"/> − 1). O que ficar nulo o motor sorteia.</summary>
public sealed record CharacterLook(
    double? HeightM = null, int? SkinTone = null, int? HairTone = null, int? HairCurl = null, int? Build = null,
    int? EyeTone = null, int? FaceShape = null, int? Outfit = null);

/// <summary>O lugar da pessoa na cidade: <see cref="Newcomer"/> (recém-chegado, de fora do mundo ou de <see cref="FromCityId"/>) ou
/// um laço com <see cref="RelativeId"/>: <see cref="Child"/> (filho/filha dele e do cônjuge, se vivo), <see cref="Sibling"/> (irmão:
/// mesmos pais), <see cref="Spouse"/> (cônjuge: ele tem de estar livre e aceitar) ou <see cref="Relative"/> (parente agregado à casa,
/// com vínculo, sem laço genealógico). AD-197t2, laços de sangue que passam por <see cref="ViaId"/>: <see cref="Grandchild"/> (filho
/// de um filho do parente), <see cref="Nephew"/> (filho de um irmão dele), <see cref="Uncle"/> (irmão do pai ou da mãe dele: via = o pai
/// ou a mãe) e <see cref="Cousin"/> (filho de um irmão do pai ou da mãe dele: via = esse tio). #220 (AD-369), laços pelo casamento
/// registrado: <see cref="SiblingInLaw"/> (cunhado: irmão do cônjuge dele, via = o cônjuge; ou cônjuge de um irmão dele, via = o irmão),
/// <see cref="ParentInLaw"/> (sogro: pai ou mãe do cônjuge dele, no lugar vazio do registro), <see cref="ChildInLaw"/> (genro ou nora:
/// casa com um filho dele, via = o filho), <see cref="StepChild"/> (enteado: filho só do cônjuge dele) e <see cref="StepParent"/>
/// (padrasto ou madrasta: casa com o pai ou a mãe dele, via = quem casa).</summary>
public sealed record CharacterRole(string Kind = CharacterRole.Newcomer, long? RelativeId = null, Guid? FromCityId = null, long? ViaId = null)
{
    public const string Newcomer = "newcomer", Child = "child", Grandchild = "grandchild", Sibling = "sibling", Nephew = "nephew",
        Uncle = "uncle", Cousin = "cousin", Spouse = "spouse", Relative = "relative", SiblingInLaw = "sibling-in-law",
        ParentInLaw = "parent-in-law", ChildInLaw = "child-in-law", StepChild = "step-child", StepParent = "step-parent";
    public static readonly IReadOnlyList<string> Kinds =
        [Newcomer, Child, Grandchild, Sibling, Nephew, Uncle, Cousin, Spouse, Relative, SiblingInLaw, ParentInLaw, ChildInLaw, StepChild, StepParent];

    /// <summary>Papéis em que o laço passa por um parente intermediário (<see cref="ViaId"/>).</summary>
    public static bool NeedsVia(string kind) => kind is Grandchild or Nephew or Uncle or Cousin or SiblingInLaw or ChildInLaw or StepParent;
}

/// <summary>#1369: chega já com uma vida dupla: <see cref="HiddenLife.Vigilant"/> ou <see cref="HiddenLife.Outlaw"/>, e o nome do mascarado (nulo: o povo lhe dá um); <see cref="Spares"/>: prometeu não matar.</summary>
public sealed record CharacterPersona(string Side, string? Name = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Spares = false)
{
    public string? Problem() => Side is not (HiddenLife.Vigilant or HiddenLife.Outlaw) ? $"persona.side: use {HiddenLife.Vigilant} ou {HiddenLife.Outlaw}"
        : DoubleLife.NameProblem(Name) is { } wrong ? $"persona.name: {wrong}" : null;
}

/// <summary>Tudo o que o jogador escolhe ao criar a pessoa (AD-197t): cidade e o resto opcional. O que não vier o motor sorteia pelo
/// mundo, pela chave (jogador, <see cref="Seed"/>): a mesma escolha dá a mesma pessoa na prévia, ao criar e no replay. Vai inteira
/// para o <c>players.log</c>.</summary>
public sealed record CharacterSpec(
    Guid CityId, string? Name = null, Sex? Sex = null, int? AgeYears = null, long Seed = 0, int? ProfessionId = null,
    CharacterTraits? Traits = null, int? Health = null, long? Money = null, CharacterLook? Look = null, CharacterRole? Role = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<CharacterPower>? Powers = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CharacterPersona? Persona = null)
{
    /// <summary>#1368: com quantos poderes alguém pode chegar.</summary>
    public const int MaxPowers = 12;

    /// <summary>Por que a lista de poderes não serve, sem olhar o catálogo nem o mundo; ou nulo.</summary>
    public string? PowersProblem()
    {
        if (Powers is not { Count: > 0 } chosen) return null;
        if (chosen.Count > MaxPowers) return $"powers: no máximo {MaxPowers} por pessoa";
        if (chosen.Any(p => p is null || string.IsNullOrEmpty(p.Id) || string.IsNullOrEmpty(p.Origin))) return "powers: cada um com id e origin";
        return chosen.DistinctBy(p => p.Id, StringComparer.Ordinal).Count() < chosen.Count ? "powers: o mesmo poder foi escolhido duas vezes" : null;
    }
}

/// <summary>#1368: um poder com que a pessoa já chega, e a origem dele. <see cref="Parcel"/> é o que o mundo precisa receber para o ter: quem o preenche é o
/// servidor, do catálogo, e vai com a escolha para o registro. <see cref="Mastery"/> (#1435): o nível de domínio com que chega; nulo: o motor decide pela origem.</summary>
public sealed record CharacterPower(string Id, string Origin,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JsonObject? Parcel = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Mastery = null);
