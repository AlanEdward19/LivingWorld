using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Cognition.Aspirations;

/// <summary>#148: o que a pessoa quer da vida, em termos do que o motor já sabe fazer: cada meta usa a regra que existe (o aprendizado do ofício, o negócio
/// próprio, o cortejo, a emigração, a invenção), sem copiá-la.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AspirationGoal>))]
public enum AspirationGoal : byte
{
    /// <summary>Habilidade do próprio ofício até <see cref="AspirationType.Target"/>.</summary>
    Mastery,

    /// <summary>Ser dono de uma oficina.</summary>
    Workshop,

    /// <summary>Casar e ter <see cref="AspirationType.Target"/> filhos vivos.</summary>
    Family,

    /// <summary>Juntar <see cref="AspirationType.Target"/> salários de um mês.</summary>
    Savings,

    /// <summary>Viver noutra cidade.</summary>
    Move,

    /// <summary>Fazer funcionar uma coisa inventada por ela.</summary>
    Invention,
}

/// <summary>#148: um tipo de aspiração, dado do cenário. O quanto a pessoa a quer é <see cref="Base"/> mais o temperamento, o que a casa valoriza e o que ela viveu;
/// nada é sorteado fora disso além de um pouco de acaso (<see cref="AspirationCatalog.ChoiceNoise"/>).</summary>
public sealed record AspirationType(string Id, string Name, AspirationGoal Goal)
{
    public double Base { get; init; }

    /// <summary>Peso de cada traço (nome do traço da personalidade), vezes (traço − 50) / 50.</summary>
    public IReadOnlyDictionary<string, double> Traits { get; init; } = new Dictionary<string, double>();

    /// <summary>Peso do que ela viveu (<see cref="LifeEventKind"/>), vezes a força da lembrança mais forte daquele tipo (0..1).</summary>
    public IReadOnlyDictionary<LifeEventKind, double> Lived { get; init; } = new Dictionary<LifeEventKind, double>();

    /// <summary>Peso de um adulto da casa que já vive a meta (o mestre, o dono, o casado com filhos): a criação. Vezes <see cref="AspirationCatalog.FamilyWeight"/>.</summary>
    public double Home { get; init; }

    /// <summary>Peso de um conhecido de fora da casa que já a alcançou (a inveja, a admiração).</summary>
    public double Envy { get; init; }

    public int MinAgeYears { get; init; } = 14;
    public int MaxAgeYears { get; init; } = 60;

    /// <summary>A meta em número, no sentido de cada <see cref="Goal"/>.</summary>
    public double Target { get; init; } = 1;

    /// <summary>Anos sem chegar lá até desistir.</summary>
    public double GiveUpYears { get; init; } = 10;

    /// <summary>Horas a mais no posto, todo dia de turno: pratica, produz e ganha na proporção (a fome, a sede e o sono interrompem como sempre).</summary>
    public int ExtraHours { get; init; }

    /// <summary>Quanto a decisão que já existe pesa a mais para quem quer isto: a chance do mês de abrir oficina, de partir ou de tentar inventar vezes
    /// (1 + isto); no cortejo, a exigência dividida por (1 + isto).</summary>
    public double Push { get; init; }

    /// <summary>Quanto ela adia o casamento por isto: a chance de deixar passar o ano em que procuraria par, enquanto a persegue (0 = não adia, 1 =
    /// não casa; o aprendiz de 1563 não podia casar).</summary>
    public double MarryLater { get; init; }
}

/// <summary>#148: as aspirações do cenário. Bloco ausente ou sem tipos: ninguém aspira a nada e o mundo é o de sempre, byte a byte.</summary>
public sealed record AspirationCatalog(IReadOnlyList<AspirationType> Types)
{
    /// <summary>De quantos em quantos dias a pessoa pesa a própria vida, no despertar que já teria.</summary>
    public int ReviewDays { get; init; } = 30;

    /// <summary>O quanto o que a casa valoriza pesa (0 = nada, 1 = o peso inteiro de <see cref="AspirationType.Home"/>).</summary>
    public double FamilyWeight { get; init; } = 0.5;

    /// <summary>Quanto alguém precisa querer algo para persegui-lo: abaixo disto, vive o dia.</summary>
    public double MinPull { get; init; } = 0.5;

    public double ChoiceNoise { get; init; } = 0.3;

    /// <summary>Quanto outra meta precisa ser mais querida que a atual para tomar o lugar dela.</summary>
    public double ChangeMargin { get; init; } = 0.4;

    /// <summary>Meses sem querer nada depois de um desfecho.</summary>
    public int RestMonths { get; init; } = 6;

    /// <summary>Pontos que o desfecho move na ambição (alcançou sobe, desistiu desce); 0 = a personalidade não muda.</summary>
    public int PersonalityShift { get; init; } = 2;

    public LifeEventImpact Achieved { get; init; } = new(70, Joy: 0.6);
    public LifeEventImpact Abandoned { get; init; } = new(50, Grief: 0.15, Shame: 0.25, Anger: 0.1);

    private static readonly string[] TraitNames =
        ["Extroversion", "Agreeableness", "Conscientiousness", "EmotionalStability", "Openness", "Ambition", "Loyalty", "Altruism", "Impulsivity", "RiskAversion"];

    /// <summary>O valor de um traço pelo nome que o dado usa (um dos <see cref="TraitNames"/>).</summary>
    public static int TraitOf(LivingWorld.Domain.Population.Personality p, string name) => name switch
    {
        "Extroversion" => p.Extroversion,
        "Agreeableness" => p.Agreeableness,
        "Conscientiousness" => p.Conscientiousness,
        "EmotionalStability" => p.EmotionalStability,
        "Openness" => p.Openness,
        "Ambition" => p.Ambition,
        "Loyalty" => p.Loyalty,
        "Altruism" => p.Altruism,
        "Impulsivity" => p.Impulsivity,
        "RiskAversion" => p.RiskAversion,
        _ => throw new ArgumentException($"traço desconhecido: {name}", nameof(name)),
    };

    public Result<AspirationCatalog> Validate()
    {
        if (Types is null) return Fail("Types: obrigatório");
        if (ReviewDays is < 1 or > 365) return Fail("ReviewDays: fora de [1,365]");
        if (!In(FamilyWeight, 0, 1)) return Fail("FamilyWeight: fora de [0,1]");
        if (!In(MinPull, 0, 10)) return Fail("MinPull: fora de [0,10]");
        if (!In(ChoiceNoise, 0, 10)) return Fail("ChoiceNoise: fora de [0,10]");
        if (!In(ChangeMargin, 0, 10)) return Fail("ChangeMargin: fora de [0,10]");
        if (RestMonths is < 0 or > 120) return Fail("RestMonths: fora de [0,120]");
        if (PersonalityShift is < 0 or > 20) return Fail("PersonalityShift: fora de [0,20]");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < Types.Count; i++)
        {
            var t = Types[i];
            if (t is null) return Fail($"Types[{i}]: vazio");
            if (string.IsNullOrWhiteSpace(t.Id) || t.Id.Contains('|')) return Fail($"Types[{i}].Id: obrigatório, sem '|'");
            if (!seen.Add(t.Id)) return Fail($"Types[{i}].Id: '{t.Id}' repetido");
            string at = $"Types[{t.Id}]";
            if (string.IsNullOrWhiteSpace(t.Name)) return Fail($"{at}.Name: obrigatório");
            if (!Enum.IsDefined(t.Goal)) return Fail($"{at}.Goal: desconhecido");
            if (t.Traits is null || t.Lived is null) return Fail($"{at}.Traits/Lived: não podem ser nulos");
            foreach (var (trait, weight) in t.Traits)
            {
                if (Array.IndexOf(TraitNames, trait) < 0) return Fail($"{at}.Traits.{trait}: traço desconhecido (use {string.Join(", ", TraitNames)})");
                if (!In(weight, -10, 10)) return Fail($"{at}.Traits.{trait}: fora de [-10,10]");
            }
            foreach (var (kind, weight) in t.Lived)
                if (!In(weight, -10, 10)) return Fail($"{at}.Lived.{kind}: fora de [-10,10]");
            if (!In(t.Base, -10, 10)) return Fail($"{at}.Base: fora de [-10,10]");
            if (!In(t.Home, -10, 10)) return Fail($"{at}.Home: fora de [-10,10]");
            if (!In(t.Envy, -10, 10)) return Fail($"{at}.Envy: fora de [-10,10]");
            if (t.MinAgeYears < 0 || t.MaxAgeYears < t.MinAgeYears) return Fail($"{at}.MinAgeYears/MaxAgeYears: faixa inválida");
            if (!In(t.Target, 0, 1_000_000) || t.Target <= 0) return Fail($"{at}.Target: precisa ser maior que zero");
            if (!In(t.GiveUpYears, 0.1, 100)) return Fail($"{at}.GiveUpYears: fora de [0.1,100]");
            if (t.ExtraHours is < 0 or > 6) return Fail($"{at}.ExtraHours: fora de [0,6]");
            if (!In(t.Push, 0, 100)) return Fail($"{at}.Push: fora de [0,100]");
            if (!In(t.MarryLater, 0, 1)) return Fail($"{at}.MarryLater: fora de [0,1]");
        }
        return Result<AspirationCatalog>.Ok(this);
    }

    private static bool In(double value, double min, double max) => value >= min && value <= max; // NaN fica fora

    private static Result<AspirationCatalog> Fail(string why) => Result<AspirationCatalog>.Fail($"Aspirations.{why}");
}
