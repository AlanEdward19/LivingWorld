using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Crime;

/// <summary>#1023: as penas que a época tem (<see cref="CourtRules.Penalties"/>): quais existem, quanto dura a cadeia em cada faixa de gravidade e a fração de
/// cada pena nos crimes mais graves. Pena que a época não tem vira a mais próxima que ela tem; repor o que tirou existe sempre. Nulo = as penas de sempre.
/// De onde vêm os números de cada época: <c>docs/domain/court-and-prison.md</c>.</summary>
public sealed record PenaltyRules
{
    /// <summary>Os nomes das penas (os do veredito), da mais leve à mais grave; a posição + 1 é o degrau.</summary>
    public static IReadOnlyList<string> Names { get; } = ["trabalho", "cadeia", "acoite", "banimento", "forca"];

    /// <summary>Os crimes cuja pena não sai da gravidade, e sim da fração do cenário.</summary>
    public static IReadOnlyList<string> GraveCrimes { get; } = ["homicidio", "sequestro", "violencia_sexual", "incendio"];

    /// <summary>As penas que existem, por <see cref="Names"/>.</summary>
    public IReadOnlyList<string> Exists { get; init; } = Names;

    /// <summary>Os dias de cadeia a partir de cada gravidade, em ordem; nulo = de <see cref="CourtRules.JailDaysMin"/> a <see cref="CourtRules.JailDaysMax"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<JailBand>? Jail { get; init; }

    /// <summary>Por crime de <see cref="GraveCrimes"/>, a fração de cada pena; o crime que não está aqui segue a regra dele.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyDictionary<string, GravePenalty>? Gravest { get; init; }

    /// <summary>A época tem a pena deste degrau (0 = repor, sempre).</summary>
    public bool Has(int degree) => degree <= 0 || Exists.Contains(Names[degree - 1]);

    /// <summary>O degrau mais próximo que a época tem; empate, o mais leve. <paramref name="most"/>: sem passar deste (o perdão só alivia).</summary>
    public int Nearest(int degree, int most = 5)
    {
        for (int away = 0; away <= Names.Count; away++)
        {
            if (degree - away >= 0 && degree - away <= most && Has(degree - away)) return degree - away;
            if (degree + away <= Math.Min(most, Names.Count) && Has(degree + away)) return degree + away;
        }

        return 0;
    }

    /// <summary>Os dias de cadeia desta gravidade, ou nulo sem faixas.</summary>
    public int? DaysFor(double gravity)
    {
        if (Jail is not { Count: > 0 } bands) return null;
        int days = bands[0].Days;
        foreach (var band in bands)
            if (gravity >= band.From) days = band.Days;
        return days;
    }

    /// <summary>O primeiro campo errado, com o nome dele, ou nulo.</summary>
    public string? Invalid()
    {
        foreach (string name in Exists)
            if (!Names.Contains(name)) return $"{nameof(Exists)}: não há a pena \"{name}\"; use {string.Join(", ", Names)}";
        JailBand? last = null;
        foreach (var band in Jail ?? [])
        {
            if (!(band.From >= 0 && double.IsFinite(band.From)) || band.Days < 1) return $"{nameof(Jail)}: From não pode ser negativo e Days deve ser >= 1";
            if (last is not null && (band.From <= last.From || band.Days < last.Days)) return $"{nameof(Jail)}: as faixas vão da mais leve à mais grave";
            last = band;
        }

        if (Jail is { Count: 0 }) return $"{nameof(Jail)}: sem nenhuma faixa";
        foreach (var (crime, share) in Gravest ?? new Dictionary<string, GravePenalty>())
        {
            string at = $"{nameof(Gravest)}.{crime}";
            if (!GraveCrimes.Contains(crime)) return $"{at}: use {string.Join(", ", GraveCrimes)}";
            if (share.Execution is not (>= 0 and <= 1)) return $"{at}.Execution: fora de [0,1]";
            if (share.Banishment is not (>= 0 and <= 1) || share.Execution + share.Banishment > 1) return $"{at}.Banishment: fora de [0,1] com Execution";
            if (share.Execution > 0 && !Has(5)) return $"{at}.Execution: a época não tem forca";
            if (share.Banishment > 0 && !Has(4)) return $"{at}.Banishment: a época não tem banimento";
            if (share.JailDays < 0 || share.Execution + share.Banishment < 1 && (share.JailDays < 1 || !Has(2))) return $"{at}.JailDays: o resto das condenações precisa de cadeia, com dias";
        }

        return null;
    }
}

/// <summary>A partir da gravidade <paramref name="From"/>, <paramref name="Days"/> dias de cadeia.</summary>
public sealed record JailBand(double From, int Days);

/// <summary>De cada condenação, a fração da forca e a do banimento; o resto é cadeia por <paramref name="JailDays"/> dias.</summary>
public sealed record GravePenalty(double Execution, double Banishment, int JailDays);
