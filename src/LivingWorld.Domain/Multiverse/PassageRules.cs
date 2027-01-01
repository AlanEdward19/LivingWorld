using System.Globalization;
using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Multiverse;

/// <summary>#1166: as etapas de uma travessia, na ordem.</summary>
public enum PassageStep { Prepare, Open, Pass, Arrive }

/// <summary>#1166: o que interrompe uma etapa: ferimento, alguém que segura a pessoa, falta de energia (ou do próprio meio) e desistência.</summary>
public enum BreakCause { Injury, Held, Energy, GiveUp, NoRoom }

/// <summary>#1166: uma travessia que leva tempo (item de <c>Multiverse.Passages</c>): vale para os poderes e objetos que nomeia, ou para qualquer meio se não
/// nomeia nenhum. O meio sem passagem declarada atravessa na hora, como antes. Tudo é dado, validado aqui com o campo no erro.</summary>
public sealed record PassageRules
{
    /// <summary>#1167: a passagem de quem alguém conduz quando o cenário não declara a do meio que ele usa. Para quem joga, atravessar nunca é na hora.</summary>
    public static readonly PassageRules Plain = new()
    {
        Id = "*",
        Prepare = new() { Ms = 5000, LightM = 8, Breaks = new() { Injury = new(), Held = new(), Energy = new() { Refund = true }, GiveUp = new() { Refund = true } } },
        Open = new() { Ms = 3000, LightM = 20, SoundM = 30, Breaks = new() { Injury = new(), Held = new(), Energy = new(), GiveUp = new() } },
        Pass = new() { Ms = 1500, LightM = 20 },
        Arrive = new() { Ms = 4000, LightM = 12, SoundM = 20 },
        Portal = new(),
        Reactions = new() { Flee = 0, Stop = 0, Follow = 0 },
    };

    public string Id { get; init; } = "";
    public IReadOnlyList<string> Powers { get; init; } = [];
    public IReadOnlyList<int> Resources { get; init; } = [];

    /// <summary>A pessoa se concentra (ou a máquina esquenta): nada se abriu ainda.</summary>
    public PassageStage Prepare { get; init; } = new();
    /// <summary>O caminho se abre; no fim, a história cede ou não (<see cref="TravelRules"/>).</summary>
    public PassageStage Open { get; init; } = new();
    /// <summary>Aberto: quem o abriu passa, e quem está ao lado pode ir junto.</summary>
    public PassageStage Pass { get; init; } = new();
    /// <summary>Do outro lado: a tontura de quem chega.</summary>
    public PassageStage Arrive { get; init; } = new();

    /// <summary>Saúde perdida dentro da etapa que já a interrompe.</summary>
    public int HurtFrom { get; init; } = 5;

    /// <summary>Medo (0 a 1) com que quem ninguém conduz desiste; 1 = nunca.</summary>
    public double GiveUpFear { get; init; } = 1;

    public PassageReactions Reactions { get; init; } = new();

    /// <summary>#1453: a passagem aberta por quem alguém conduz fica no mundo como um portal, e só viaja quem o atravessa; nulo = o comum (<see cref="Plain"/>). Quem ninguém conduz vai de onde está.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public PassagePortal? Portal { get; init; }

    /// <summary>A marca no chão dos dois lados; nulo = nenhuma.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public PassageMark? Mark { get; init; }

    /// <summary>O que a passagem arrasta do chão; nulo = nada.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public PassageDrag? Drag { get; init; }

    public PassageStage Stage(PassageStep step) => step switch
    {
        PassageStep.Prepare => Prepare,
        PassageStep.Open => Open,
        PassageStep.Pass => Pass,
        _ => Arrive,
    };

    /// <summary><paramref name="at"/>: o caminho do item, para o erro.</summary>
    public string? Validate(string at)
    {
        if (string.IsNullOrWhiteSpace(Id) || Id.Length > 60) return $"{at}.Id: de 1 a 60 letras";
        if (Id == Plain.Id && this != Plain) return $"{at}.Id: '{Id}' é a da passagem comum";
        if (Powers is null || Powers.Any(string.IsNullOrWhiteSpace)) return $"{at}.Powers: lista de ids de poder";
        if (Resources is null || Resources.Any(r => r < 1)) return $"{at}.Resources: lista de recursos";
        foreach (var step in Enum.GetValues<PassageStep>())
            if (Stage(step) is not { } stage) return $"{at}.{step}: objeto obrigatório quando declarado";
            else if (stage.Validate($"{at}.{step}", step) is { } error) return error;
        if (HurtFrom is < 1 or > 100) return $"{at}.HurtFrom: de 1 a 100";
        if (!(GiveUpFear is > 0 and <= 1)) return $"{at}.GiveUpFear: acima de 0 até 1";
        if (Reactions is null) return $"{at}.Reactions: objeto obrigatório quando declarado";
        return Reactions.Validate($"{at}.Reactions") ?? Mark?.Validate($"{at}.Mark") ?? Drag?.Validate($"{at}.Drag") ?? Portal?.Validate($"{at}.Portal");
    }
}

/// <summary>Uma etapa: quanto dura, o que cobra ao começar (a mesma linguagem dos custos de um poder), de que distância se percebe e o que acontece
/// quando algo a interrompe.</summary>
public sealed record PassageStage
{
    public const int MaxMs = 86_400_000;

    /// <summary>Quanto dura, em ms de mundo.</summary>
    public int Ms { get; init; }
    public IReadOnlyList<string> Costs { get; init; } = [];

    /// <summary>A que distância (m) a luz se vê: só quem está acordado e sem parede no caminho.</summary>
    public double LightM { get; init; }
    /// <summary>A que distância (m) o som se ouve: atravessa parede, não acorda ninguém.</summary>
    public double SoundM { get; init; }
    /// <summary>A que distância (m) o chão treme: até quem dorme sente.</summary>
    public double TremorM { get; init; }

    /// <summary>Causa sem consequência declarada não interrompe esta etapa.</summary>
    public PassageBreaks Breaks { get; init; } = new();

    [JsonIgnore] public double ReachM => Math.Max(LightM, Math.Max(SoundM, TremorM));

    internal string? Validate(string at, PassageStep step)
    {
        if (Ms is < 0 or > MaxMs) return $"{at}.Ms: de 0 a {MaxMs}";
        if (Costs is null) return $"{at}.Costs: lista";
        foreach (var (field, meters) in new[] { (nameof(LightM), LightM), (nameof(SoundM), SoundM), (nameof(TremorM), TremorM) })
            if (!(meters is >= 0 and <= 2000)) return $"{at}.{field}: de 0 a 2000";
        if (Breaks is null) return $"{at}.Breaks: objeto obrigatório quando declarado";
        bool there = step == PassageStep.Arrive, before = step is PassageStep.Prepare or PassageStep.Open;
        if (there && Costs.Count > 0) return $"{at}.Costs: quem já chegou não paga mais nada";
        if (there && (Breaks.Energy ?? Breaks.GiveUp) is not null) return $"{at}.Breaks: quem já chegou só é interrompido por Injury e Held";
        if (Breaks.Energy is null && (before || Costs.Count > 0)) return $"{at}.Breaks.Energy: obrigatório, porque o custo ou o meio pode faltar";
        foreach (var cause in Enum.GetValues<BreakCause>())
            if (Breaks.Of(cause)?.Validate($"{at}.Breaks.{cause}", step) is { } error) return error;
        return null;
    }
}

/// <summary>O que cada causa faz com a etapa.</summary>
public sealed record PassageBreaks
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public PassageBreak? Injury { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public PassageBreak? Held { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public PassageBreak? Energy { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public PassageBreak? GiveUp { get; init; }

    public PassageBreak? Of(BreakCause cause) => cause switch
    {
        BreakCause.Injury => Injury,
        BreakCause.Held => Held,
        BreakCause.Energy => Energy,
        BreakCause.GiveUp => GiveUp,
        _ => null, // sem espaço para o portal: não é o dado que decide, o preço volta sempre
    };
}

/// <summary>A consequência de uma interrupção. Nunca mata sozinha.</summary>
public sealed record PassageBreak
{
    /// <summary>Saúde perdida.</summary>
    public int Injury { get; init; }
    /// <summary>O que a travessia já cobrou volta.</summary>
    public bool Refund { get; init; }
    /// <summary>A passagem já aberta leva a pessoa assim mesmo, e a chegada sai torta. Só em <see cref="PassageStep.Pass"/>.</summary>
    public bool Swept { get; init; }
    /// <summary>Por quanto tempo (ms) ela fica sem poder sair do lugar.</summary>
    public int DazeMs { get; init; }

    internal string? Validate(string at, PassageStep step)
    {
        if (Injury is < 0 or > 100) return $"{at}.Injury: de 0 a 100";
        if (DazeMs is < 0 or > PassageStage.MaxMs) return string.Create(CultureInfo.InvariantCulture, $"{at}.DazeMs: de 0 a {PassageStage.MaxMs}");
        if (Swept && step != PassageStep.Pass) return $"{at}.Swept: só em Pass, com a passagem aberta";
        if (Refund && (Swept || step == PassageStep.Arrive)) return $"{at}.Refund: quem foi levado não recebe de volta";
        return null;
    }
}

/// <summary>O quanto quem percebe tende a cada reação (0 = ninguém faz isso; o temperamento e o laço decidem o resto). Quem não faz nada disso lembra.</summary>
public sealed record PassageReactions
{
    public double Flee { get; init; } = 1;
    public double Stop { get; init; } = 1;
    public double Follow { get; init; } = 1;
    /// <summary>Por quanto tempo (ms) quem alcança segura a pessoa, com a mesma força dos dois.</summary>
    public int HoldMs { get; init; } = 4000;
    /// <summary>Quantos passam junto, no máximo.</summary>
    public int MaxFollowers { get; init; } = 1;

    internal string? Validate(string at)
    {
        foreach (var (field, weight) in new[] { (nameof(Flee), Flee), (nameof(Stop), Stop), (nameof(Follow), Follow) })
            if (!(weight is >= 0 and <= 5)) return $"{at}.{field}: de 0 a 5";
        if (HoldMs is < 1 or > PassageStage.MaxMs) return $"{at}.HoldMs: de 1 a {PassageStage.MaxMs}";
        if (MaxFollowers is < 0 or > 20) return $"{at}.MaxFollowers: de 0 a 20";
        return null;
    }
}

/// <summary>#1453: quanto fica aberto o portal: <see cref="StaysMs"/>, mais até <see cref="MasteryMs"/> com o domínio completo do poder que o abre. Depois que alguém o
/// atravessa, só mais <see cref="AfterMs"/>, dos dois lados.</summary>
public sealed record PassagePortal
{
    public int StaysMs { get; init; } = 25_000;
    public int MasteryMs { get; init; } = 35_000;
    public int AfterMs { get; init; } = 8_000;

    internal string? Validate(string at) =>
        StaysMs is < 1000 or > PassageStage.MaxMs ? $"{at}.StaysMs: de 1000 a {PassageStage.MaxMs}"
        : MasteryMs is < 0 or > PassageStage.MaxMs ? $"{at}.MasteryMs: de 0 a {PassageStage.MaxMs}"
        : AfterMs is < 0 or > PassageStage.MaxMs ? $"{at}.AfterMs: de 0 a {PassageStage.MaxMs}" : null;
}

/// <summary>A marca no chão por onde alguém passou: enquanto dura, atravessar dali é mais fácil (<see cref="Ease"/> sai da dificuldade).</summary>
public sealed record PassageMark
{
    public double RadiusM { get; init; } = 2;
    public int Days { get; init; } = 30;
    public int Ease { get; init; }

    internal string? Validate(string at) =>
        !(RadiusM is > 0 and <= 100) ? $"{at}.RadiusM: acima de 0 até 100"
        : Days is < 1 or > 36_000 ? $"{at}.Days: de 1 a 36000"
        : Ease is < 0 or > 40 ? $"{at}.Ease: de 0 a 40" : null;
}

/// <summary>O que está no chão em volta e vai junto, até <see cref="MaxUnits"/> unidades.</summary>
public sealed record PassageDrag
{
    public double RadiusM { get; init; } = 2;
    public int MaxUnits { get; init; } = 5;

    internal string? Validate(string at) =>
        !(RadiusM is > 0 and <= 100) ? $"{at}.RadiusM: acima de 0 até 100" : MaxUnits is < 1 or > 1000 ? $"{at}.MaxUnits: de 1 a 1000" : null;
}
