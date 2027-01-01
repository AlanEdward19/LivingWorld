using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Multiverse;

/// <summary>O que a permanência longe do próprio universo faz com a pessoa (#1172).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SignatureEffectKind>))]
public enum SignatureEffectKind
{
    /// <summary>Pontos de saúde por dia, sem matar (<see cref="SignatureRules.HealthFloor"/>).</summary>
    Health,
    /// <summary>Pontos de sono por dia.</summary>
    Sleep,
    /// <summary>Chance por dia de o corpo apagar de repente.</summary>
    Lapse,
    /// <summary>Horas de vida a mais que cada objeto de poder trazido de fora perde por dia.</summary>
    Objects,
    /// <summary>Desgaste por dia do universo em que está.</summary>
    Strain,
}

/// <summary>Um efeito, a partir do nível <paramref name="From"/> (0 a 1); no nível 1 faz <paramref name="Amount"/> inteiro, e antes disso a parte do nível.</summary>
public sealed record SignatureEffect(SignatureEffectKind Kind, double From, double Amount);

/// <summary>Um poder que se tem ou um objeto que se leva e que esconde ou acalma a assinatura.</summary>
public sealed record SignatureSuppressor
{
    public string? Power { get; init; }
    public int? Resource { get; init; }

    /// <summary>Quanto do efeito some (1 = todo).</summary>
    public double Effect { get; init; } = 1;

    /// <summary>Quanto do rastro some: quem lê assinaturas não vê o que falta ver (1 = nada se lê).</summary>
    public double Trace { get; init; }

    /// <summary>Protege também quem está a até tantos metros de quem o tem; zero = só quem o tem.</summary>
    public double RadiusM { get; init; }

    /// <summary>A cada tantos dias gasta uma unidade do objeto; zero = não gasta.</summary>
    public int UnitDays { get; init; }

    /// <summary>O que o poder cobra por dia de quem o tem, escrito como o custo de um poder. Quem não pode pagar fica sem ele nesse dia.</summary>
    public IReadOnlyList<string> Costs { get; init; } = [];
}

/// <summary>Quem lê assinaturas: por um poder, por um objeto na mão, ou por saber atravessar.</summary>
public sealed record SignatureReaders
{
    public IReadOnlyList<string> Powers { get; init; } = [];
    public IReadOnlyList<int> Resources { get; init; } = [];

    /// <summary>Quem tem um poder que atravessa universos também lê.</summary>
    public bool Crossers { get; init; } = true;
}

/// <summary>#1172: a assinatura do universo de origem (bloco <c>Multiverse.Signature</c>). Nulo = ninguém estranha o lugar. Os números são escolha do modelo: um universo de outra
/// semente pesa inteiro, a linha irmã pesa pelos anos desde que se separou, e quem é de casa não pesa nada.</summary>
public sealed record SignatureRules
{
    public static SignatureRules Default { get; } = new();

    /// <summary>O quanto difere um universo de outra semente (0 a 1).</summary>
    public double Foreign { get; init; } = 1;

    /// <summary>O quanto a linha irmã difere por ano desde a separação, até <see cref="SisterMax"/>.</summary>
    public double SisterPerYear { get; init; } = 0.02;
    public double SisterMax { get; init; } = 0.6;

    /// <summary>Dias sem sentir nada.</summary>
    public int StartDays { get; init; } = 30;

    /// <summary>Dias até o nível máximo, para a diferença inteira.</summary>
    public int FullDays { get; init; } = 360;

    /// <summary>Dias em casa que curam o nível máximo.</summary>
    public int HealDays { get; init; } = 60;

    /// <summary>Parte das pessoas que nunca sente nada.</summary>
    public double ImmuneShare { get; init; } = 0.2;

    /// <summary>O quanto o ritmo varia de pessoa para pessoa: de 1 menos isto a 1 mais isto.</summary>
    public double Spread { get; init; } = 0.4;

    /// <summary>A saúde abaixo da qual a permanência já não tira nada.</summary>
    public int HealthFloor { get; init; } = 20;

    public IReadOnlyList<SignatureEffect> Effects { get; init; } =
    [
        new(SignatureEffectKind.Sleep, 0.15, 20), new(SignatureEffectKind.Objects, 0.3, 24), new(SignatureEffectKind.Lapse, 0.4, 0.05),
        new(SignatureEffectKind.Strain, 0.5, 0.0005), new(SignatureEffectKind.Health, 0.6, 3),
    ];

    public IReadOnlyList<SignatureSuppressor> Suppressors { get; init; } = [];
    public SignatureReaders Readers { get; init; } = new();

    /// <summary>O menor nível em que algo se sente; nulo = nada.</summary>
    [JsonIgnore]
    public double? FirstSign => Effects.Count == 0 ? null : Effects.Min(e => e.From);

    /// <summary>O poder que as regras nomeiam e o cenário não tem, com o campo; nulo = nenhum.</summary>
    public string? UnknownPower(IReadOnlySet<string> powers)
    {
        for (int i = 0; i < Suppressors.Count; i++)
            if (Suppressors[i].Power is { } power && !powers.Contains(power)) return $"Multiverse.Signature.Suppressors[{i}].Power: poder desconhecido '{power}'";
        for (int i = 0; i < Readers.Powers.Count; i++)
            if (!powers.Contains(Readers.Powers[i])) return $"Multiverse.Signature.Readers.Powers[{i}]: poder desconhecido '{Readers.Powers[i]}'";
        return null;
    }

    public string? Validate()
    {
        const string at = "Multiverse.Signature";
        foreach (var (name, value) in new[] { ("Foreign", Foreign), ("SisterPerYear", SisterPerYear), ("SisterMax", SisterMax), ("ImmuneShare", ImmuneShare) })
            if (!(value is >= 0 and <= 1)) return $"{at}.{name}: de 0 a 1";
        if (!(Spread is >= 0 and < 1)) return $"{at}.Spread: de 0 a menos de 1";
        if (StartDays is < 0 or > 36_000) return $"{at}.StartDays: de 0 a 36000";
        if (FullDays is < 1 or > 36_000) return $"{at}.FullDays: de 1 a 36000";
        if (HealDays is < 1 or > 36_000) return $"{at}.HealDays: de 1 a 36000";
        if (HealthFloor is < 1 or > 100) return $"{at}.HealthFloor: de 1 a 100";
        if (Effects is null) return $"{at}.Effects: lista";
        for (int i = 0; i < Effects.Count; i++)
        {
            if (Effects[i] is not { } effect) return $"{at}.Effects[{i}]: objeto";
            if (!Enum.IsDefined(effect.Kind)) return $"{at}.Effects[{i}].Kind: Health, Sleep, Lapse, Objects ou Strain";
            if (!(effect.From is >= 0 and <= 1)) return $"{at}.Effects[{i}].From: de 0 a 1";
            double most = effect.Kind switch { SignatureEffectKind.Lapse or SignatureEffectKind.Strain => 1, SignatureEffectKind.Objects => 10_000, _ => 100 };
            if (!(effect.Amount >= 0 && effect.Amount <= most)) return $"{at}.Effects[{i}].Amount: de 0 a {most}";
        }
        if (Suppressors is null) return $"{at}.Suppressors: lista";
        for (int i = 0; i < Suppressors.Count; i++)
        {
            string here = $"{at}.Suppressors[{i}]";
            if (Suppressors[i] is not { } one) return $"{here}: objeto";
            if (one.Power is null == one.Resource is null) return $"{here}: Power ou Resource, um só";
            if (one.Resource is < 1) return $"{here}.Resource: inteiro positivo";
            if (!(one.Effect is >= 0 and <= 1)) return $"{here}.Effect: de 0 a 1";
            if (!(one.Trace is >= 0 and <= 1)) return $"{here}.Trace: de 0 a 1";
            if (!(one.RadiusM is >= 0 and <= 1000)) return $"{here}.RadiusM: de 0 a 1000";
            if (one.UnitDays is < 0 or > 36_000) return $"{here}.UnitDays: de 0 a 36000";
            if (one.UnitDays > 0 && one.Resource is null) return $"{here}.UnitDays: só com Resource";
            if (one.Costs is null) return $"{here}.Costs: lista";
            if (one.Costs.Count > 0 && one.Power is null) return $"{here}.Costs: só com Power";
        }
        if (Readers is null) return $"{at}.Readers: objeto";
        if (Readers.Powers is null) return $"{at}.Readers.Powers: lista";
        if (Readers.Resources is null || Readers.Resources.Any(r => r < 1)) return $"{at}.Readers.Resources: inteiros positivos";
        return null;
    }
}
