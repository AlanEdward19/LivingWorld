namespace LivingWorld.Domain.Cultures;

/// <summary>Preset medieval de cultura (#115): os 11 eixos de <c>docs/domain/society.md</c> como dado. É o único arquivo do motor que
/// conhece o nome de um eixo (teste de arquitetura); o cenário pode trocar todos. As magnitudes são suposição declarada do preset,
/// não medida histórica: o sentido segue o que a literatura descreve (ameaça e escassez → normas mais rígidas e coletivas).</summary>
public static class MedievalCulture
{
    private const string Individualism = "individualismo", Collectivism = "coletivismo", Militarism = "militarismo",
        Religiosity = "religiosidade", Commercialism = "comercialismo", Tradition = "tradicao", Openness = "abertura",
        Authority = "autoritarismo", Equality = "igualitarismo", Science = "ciencia", Magic = "magia";

    private const string DeathSource = "NpcDeath";

    public static IReadOnlyList<CultureAxis> Axes { get; } =
    [
        new(Individualism, 35, Temperament: Traits(("Ambition", 0.6), ("Loyalty", -0.4), ("Agreeableness", -0.3))),
        new(Collectivism, 65, Temperament: Traits(("Altruism", 0.6), ("Loyalty", 0.5), ("Agreeableness", 0.3))),
        new(Militarism, 45, Temperament: Traits(("RiskAversion", -0.6), ("Agreeableness", -0.5))),
        new(Religiosity, 75, Temperament: Traits(("Conscientiousness", 0.4), ("Openness", -0.3))),
        new(Commercialism, 40, Temperament: Traits(("Ambition", 0.7), ("Altruism", -0.2))),
        new(Tradition, 75, Temperament: Traits(("Openness", -0.7), ("Conscientiousness", 0.4), ("RiskAversion", 0.3))),
        new(Openness, 30, Temperament: Traits(("Openness", 0.8), ("Extroversion", 0.3))),
        new(Authority, 65, Temperament: Traits(("Openness", -0.4), ("Agreeableness", -0.3), ("Conscientiousness", 0.3))),
        new(Equality, 30, Temperament: Traits(("Altruism", 0.5), ("Agreeableness", 0.4))),
        new(Science, 25, Temperament: Traits(("Openness", 0.7))),
        new(Magic, 40, Temperament: Traits(("Openness", 0.3), ("EmotionalStability", -0.3))),
    ];

    public static IReadOnlyList<CultureEffect> Effects { get; } =
    [
        new(CultureTargets.AidGive, Collectivism, 0.8),
        new(CultureTargets.AidGive, Individualism, -0.4),
        new(CultureTargets.VocationPressure, Tradition, 0.8),
        new(CultureTargets.VocationPressure, Openness, -0.3),
        new(CultureTargets.Separation, Tradition, -0.8),
        new(CultureTargets.Separation, Religiosity, -0.6),
        new(CultureTargets.Separation, Individualism, 0.5),
        new(CultureTargets.SpouseShare, Equality, 0.6),
        new(CultureTargets.PossessionBelief, Religiosity, 0.8),
        new(CultureTargets.PossessionBelief, Magic, 0.6),
        new(CultureTargets.PossessionBelief, Science, -0.6),
        new(CultureTargets.DecisionPrefix + "Work", Commercialism, 0.10),
        new(CultureTargets.DecisionPrefix + "Socialize", Collectivism, 0.10),
        new(CultureTargets.DecisionPrefix + "Socialize", Individualism, -0.05),
        new(CultureTargets.DecisionPrefix + "Steal", Collectivism, -0.20),
        new(CultureTargets.DecisionPrefix + "Steal", Religiosity, -0.20),
    ];

    public static IReadOnlyList<CultureExperience> Experiences { get; } =
    [
        new("OutbreakStarted", "city:2", Push((Religiosity, 1.5), (Openness, -1.5))),
        new("Starvation", "npc:0", Push((Collectivism, 0.5), (Authority, 0.5), (Tradition, -0.5)), DeathSource),
        new("Dehydration", "npc:0", Push((Collectivism, 0.5), (Authority, 0.5)), DeathSource),
        new("Homicide", "npc:0", Push((Authority, 1.0), (Openness, -0.5)), DeathSource),
        new("TheftCommitted", "npc:0", Push((Authority, 0.1), (Collectivism, -0.1))),
        new("WorkplaceBankrupt", "npc:1", Push((Commercialism, -1.0), (Collectivism, 0.5))),
        new("VentureFounded", "npc:1", Push((Commercialism, 0.5), (Individualism, 0.3))),
    ];

    private static Dictionary<string, double> Traits(params (string Trait, double Weight)[] entries) => Push(entries);

    private static Dictionary<string, double> Push(params (string Key, double Value)[] entries)
    {
        var map = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (key, value) in entries) map[key] = value;
        return map;
    }
}
