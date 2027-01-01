using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Cultures;

/// <summary>Efeitos de um alvo, já ligados aos índices dos eixos. Só leitura; lido na decisão sem alocar.</summary>
public sealed class CultureTarget
{
    internal int[] Axes = [];
    internal double[] Weights = [];
}

/// <summary>Uma experiência com o payload já resolvido: o que o campo guarda e o empurrão por eixo.</summary>
public sealed record CultureShock(CultureShockSubject Subject, int Field, string? Source, int[] Push);

public enum CultureShockSubject : byte { Npc, City, Workplace }

/// <summary><see cref="CultureRules"/> validadas e ligadas a índices (#115). Todo valor é um inteiro em <c>[0, <see cref="Scale"/>]</c>,
/// fração da faixa do eixo, na ordem de <see cref="CultureRules.Axes"/>: conta exata, sem depender de cultura nem de máquina.</summary>
public sealed class CultureModel
{
    /// <summary>A faixa inteira de um eixo em unidades internas (100 por ponto da escala 0–100).</summary>
    public const int Scale = 10_000;
    private const int PerPoint = Scale / 100;
    private const double TraitMid = 50;

    private static readonly string[] TraitNames =
    [
        nameof(Personality.Extroversion), nameof(Personality.Agreeableness), nameof(Personality.Conscientiousness),
        nameof(Personality.EmotionalStability), nameof(Personality.Openness), nameof(Personality.Ambition), nameof(Personality.Loyalty),
        nameof(Personality.Altruism), nameof(Personality.Impulsivity), nameof(Personality.RiskAversion),
    ];

    private readonly int[] _norm;
    private readonly double[][] _temperament;
    private readonly Dictionary<int, int[]> _initial = [];
    private readonly Dictionary<string, CultureTarget> _targets = new(StringComparer.Ordinal);
    private readonly CultureTarget?[] _decisions = new CultureTarget?[Enum.GetValues<ActionType>().Length];
    private readonly CultureShock?[] _shocks;

    public CultureRules Rules { get; }
    public int AxisCount => _norm.Length;

    /// <summary>A norma da época. Só leitura: quem precisa guardar copia (<see cref="InitialOf"/>).</summary>
    public int[] Norm => _norm;

    public CultureTarget? AidGive { get; }
    public CultureTarget? VocationPressure { get; }
    public CultureTarget? Separation { get; }
    public CultureTarget? SpouseShare { get; }
    public CultureTarget? PossessionBelief { get; }

    /// <summary>Teto do empurrão da experiência por eixo por ano, em unidades internas.</summary>
    public int MaxExperience => (int)Math.Round(Rules.MaxExperiencePerYear * PerPoint);

    private CultureModel(CultureRules rules)
    {
        Rules = rules;
        _norm = new int[rules.Axes.Count];
        _temperament = new double[rules.Axes.Count][];
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < rules.Axes.Count; i++)
        {
            var axis = rules.Axes[i];
            index[axis.Id] = i;
            _norm[i] = ToUnits(axis, axis.Default);
            _temperament[i] = new double[TraitNames.Length];
            foreach (var (trait, weight) in axis.Temperament ?? new Dictionary<string, double>())
                _temperament[i][Array.IndexOf(TraitNames, trait)] = weight;
        }

        foreach (var profile in rules.Cultures)
        {
            var values = (int[])_norm.Clone();
            foreach (var (axis, value) in profile.Values) values[index[axis]] = ToUnits(rules.Axes[index[axis]], value);
            _initial[profile.Culture] = values;
        }

        foreach (var group in rules.Effects.GroupBy(e => e.Target, StringComparer.Ordinal))
        {
            var target = new CultureTarget
            {
                Axes = group.Select(e => index[e.Axis]).ToArray(),
                // z = 1 na distância de meia faixa: o peso do cenário é "o que muda a meia faixa da norma"
                Weights = group.Select(e => e.Weight / (Scale / 2)).ToArray(),
            };
            _targets[group.Key] = target;
            if (group.Key.StartsWith(CultureTargets.DecisionPrefix, StringComparison.Ordinal))
                _decisions[(int)Enum.Parse<ActionType>(group.Key[CultureTargets.DecisionPrefix.Length..])] = target;
        }
        AidGive = TargetOf(CultureTargets.AidGive);
        VocationPressure = TargetOf(CultureTargets.VocationPressure);
        Separation = TargetOf(CultureTargets.Separation);
        SpouseShare = TargetOf(CultureTargets.SpouseShare);
        PossessionBelief = TargetOf(CultureTargets.PossessionBelief);

        _shocks = new CultureShock?[Enum.GetValues<WorldEventKind>().Length];
        foreach (var e in rules.Experiences)
        {
            var push = new int[_norm.Length];
            foreach (var (axis, points) in e.Push) push[index[axis]] = (int)Math.Round(points * PerPoint);
            var (subject, field) = ParseSubject(e.Of)!.Value;
            _shocks[(int)Enum.Parse<WorldEventKind>(e.Event)] = new CultureShock(subject, field, e.Source, push);
        }
    }

    /// <summary>Valida as regras do cenário e as liga; o erro diz o campo.</summary>
    public static Result<CultureModel> Create(CultureRules rules)
    {
        string? error = Validate(rules);
        return error is null ? Result<CultureModel>.Ok(new CultureModel(rules)) : Result<CultureModel>.Fail(error);
    }

    public CultureTarget? TargetOf(string target) => _targets.GetValueOrDefault(target);
    public CultureTarget? DecisionOf(ActionType action) => _decisions[(int)action];
    public CultureShock? ShockOf(WorldEventKind kind) => _shocks[(int)kind];

    /// <summary>Perfil declarado da cultura; sem declaração, a norma da época.</summary>
    public int[] InitialOf(int culture) => (int[])(_initial.GetValueOrDefault(culture) ?? _norm).Clone();

    /// <summary>Fator do alvo para estes valores (1 = na norma da época). Não aloca.</summary>
    public double Multiplier(CultureTarget? target, int[] values)
    {
        if (target is null) return 1;
        double sum = 1;
        for (int i = 0; i < target.Axes.Length; i++)
        {
            int axis = target.Axes[i];
            sum += target.Weights[i] * (values[axis] - _norm[axis]);
        }
        return Math.Max(0, sum);
    }

    /// <summary>O quanto o temperamento desta pessoa a afasta do que lhe ensinam neste eixo, em unidades internas.</summary>
    public int TemperamentOffset(int axis, Personality p)
    {
        ReadOnlySpan<int> traits =
        [
            p.Extroversion, p.Agreeableness, p.Conscientiousness, p.EmotionalStability, p.Openness,
            p.Ambition, p.Loyalty, p.Altruism, p.Impulsivity, p.RiskAversion,
        ];
        double sum = 0;
        var weights = _temperament[axis];
        for (int i = 0; i < traits.Length; i++) sum += weights[i] * (traits[i] - TraitMid) / TraitMid;
        return (int)Math.Round(sum * Rules.TemperamentShift * PerPoint);
    }

    /// <summary>Distância média entre dois perfis, em <c>[0,1]</c> da faixa.</summary>
    public static double Distance(int[] a, int[] b)
    {
        if (a.Length == 0) return 0;
        long sum = 0;
        for (int i = 0; i < a.Length; i++) sum += Math.Abs(a[i] - b[i]);
        return sum / (double)a.Length / Scale;
    }

    /// <summary>Um passo de <paramref name="rate"/> na direção do alvo, preso à faixa.</summary>
    public static int Toward(int value, double target, double rate) =>
        Math.Clamp((int)Math.Round(value + (target - value) * rate), 0, Scale);

    /// <summary>Valor na faixa declarada do eixo (o que a rota e o observatório mostram).</summary>
    public double ToAxisValue(int axis, int units)
    {
        var a = Rules.Axes[axis];
        return a.Min + (a.Max - a.Min) * units / Scale;
    }

    private static int ToUnits(CultureAxis axis, double value) => (int)Math.Round((value - axis.Min) / (axis.Max - axis.Min) * Scale);

    private static (CultureShockSubject Subject, int Field)? ParseSubject(string of)
    {
        var parts = of.Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[1], out int field) || field < 0) return null;
        return parts[0] switch
        {
            "npc" => (CultureShockSubject.Npc, field),
            "city" => (CultureShockSubject.City, field),
            "workplace" => (CultureShockSubject.Workplace, field),
            _ => null,
        };
    }

    private static string? Validate(CultureRules r)
    {
        if (r.Axes.Count == 0) return "Axes: declare ao menos um eixo";
        var axes = new Dictionary<string, CultureAxis>(StringComparer.Ordinal);
        foreach (var a in r.Axes)
        {
            if (string.IsNullOrWhiteSpace(a.Id)) return "Axes[].Id: vazio";
            if (!axes.TryAdd(a.Id, a)) return $"Axes[].Id: '{a.Id}' repetido";
            if (!(a.Max > a.Min)) return $"Axes['{a.Id}'].Max: deve ser maior que Min";
            if (!(a.Default >= a.Min && a.Default <= a.Max)) return $"Axes['{a.Id}'].Default: fora de [{a.Min},{a.Max}]";
            foreach (var trait in a.Temperament?.Keys ?? [])
                if (Array.IndexOf(TraitNames, trait) < 0) return $"Axes['{a.Id}'].Temperament: traço '{trait}' não existe";
        }

        var seen = new HashSet<int>();
        foreach (var c in r.Cultures)
        {
            if (!seen.Add(c.Culture)) return $"Cultures[].Culture: {c.Culture} repetida";
            foreach (var (axis, value) in c.Values)
            {
                if (!axes.TryGetValue(axis, out var a)) return $"Cultures[{c.Culture}].Values: eixo '{axis}' não existe";
                if (!(value >= a.Min && value <= a.Max)) return $"Cultures[{c.Culture}].Values['{axis}']: fora de [{a.Min},{a.Max}]";
            }
        }

        foreach (var e in r.Effects)
        {
            if (!axes.ContainsKey(e.Axis)) return $"Effects[].Axis: eixo '{e.Axis}' não existe";
            bool decision = e.Target.StartsWith(CultureTargets.DecisionPrefix, StringComparison.Ordinal)
                && Enum.GetNames<ActionType>().Contains(e.Target[CultureTargets.DecisionPrefix.Length..], StringComparer.Ordinal);
            if (!decision && !CultureTargets.Named.Contains(e.Target, StringComparer.Ordinal)) return $"Effects[].Target: '{e.Target}' não existe";
            if (!double.IsFinite(e.Weight)) return $"Effects['{e.Target}'].Weight: inválido";
        }

        var events = new HashSet<string>(StringComparer.Ordinal);
        foreach (var x in r.Experiences)
        {
            if (!Enum.GetNames<WorldEventKind>().Contains(x.Event, StringComparer.Ordinal)) return $"Experiences[].Event: '{x.Event}' não existe";
            if (!events.Add(x.Event)) return $"Experiences[].Event: '{x.Event}' repetido";
            if (ParseSubject(x.Of) is null) return $"Experiences['{x.Event}'].Of: use npc:N, city:N ou workplace:N";
            foreach (var axis in x.Push.Keys)
                if (!axes.ContainsKey(axis)) return $"Experiences['{x.Event}'].Push: eixo '{axis}' não existe";
        }

        foreach (var (name, rate) in new[]
        {
            (nameof(r.UpbringingPerYear), r.UpbringingPerYear), (nameof(r.CityPerYear), r.CityPerYear), (nameof(r.PeersPerYear), r.PeersPerYear),
            (nameof(r.DriftPerYear), r.DriftPerYear), (nameof(r.ContactPerYear), r.ContactPerYear), (nameof(r.ReferencePerYear), r.ReferencePerYear),
            (nameof(r.DissonanceTolerance), r.DissonanceTolerance),
        })
            if (!(rate is >= 0 and <= 1)) return $"{name}: fora de [0,1]";
        foreach (var (name, value) in new[]
        {
            (nameof(r.TemperamentShift), r.TemperamentShift), (nameof(r.PersonalSpread), r.PersonalSpread),
            (nameof(r.MaxExperiencePerYear), r.MaxExperiencePerYear), (nameof(r.SplitDistance), r.SplitDistance),
            (nameof(r.DissonanceWeight), r.DissonanceWeight), (nameof(r.DissonanceLeavePerYear), r.DissonanceLeavePerYear), (nameof(r.ContactRangeHours), r.ContactRangeHours),
        })
            if (!(value >= 0)) return $"{name}: deve ser >= 0";
        if (r.Ideologies?.Validate(r.Axes.Count) is { } ideology) return $"Ideologies.{ideology}";
        if (r.Opinions?.Problem() is { } opinion) return $"Opinions.{opinion}";
        if (r.SplitYears < 1) return "SplitYears: deve ser >= 1";
        if (r.SplitMinResidents < 1) return "SplitMinResidents: deve ser >= 1";
        return null;
    }
}
