namespace LivingWorld.Domain.Multiverse;

/// <summary>Quem sente a linha mudar: um poder, com que força e até que distância.</summary>
public sealed record AlterationPerceiver
{
    public required string Power { get; init; }

    /// <summary>Quanto o sinal parece maior para ele: 2 = nota metade do que os outros precisariam.</summary>
    public double Strength { get; init; } = 1;

    /// <summary>Até quantos metros do que mudou; zero = de qualquer lugar.</summary>
    public double RangeM { get; init; }
}

/// <summary>#1173: o rastro de quem altera uma história que não é a sua (bloco <c>Multiverse.Alteration</c>). Nulo = ninguém repara. Cada acontecimento com alguém de fora soma ao
/// sinal do universo; o tempo o apaga. Os números são escolha do modelo.</summary>
public sealed record AlterationRules
{
    public static AlterationRules Default { get; } = new();

    /// <summary>Uma vida que ele tirou ou salvou.</summary>
    public double Life { get; init; } = 1;

    /// <summary>Um filho que nasce dele.</summary>
    public double Birth { get; init; } = 0.5;

    /// <summary>Outro fato em que ele entrou, vezes a significância do fato.</summary>
    public double Deed { get; init; } = 0.3;

    /// <summary>A significância abaixo da qual o acontecimento é da vida de todo dia e não altera nada.</summary>
    public double DeedFrom { get; init; } = 0.4;

    /// <summary>A chegada dele por uma passagem.</summary>
    public double Crossing { get; init; } = 0.15;

    /// <summary>Um objeto de poder que ele trouxe e deixou ao partir.</summary>
    public double LeftObject { get; init; } = 0.4;

    /// <summary>Cada dia de alguém inteiramente estranho ao lugar; a assinatura escondida (#1172) não conta.</summary>
    public double Presence { get; init; } = 0.001;

    /// <summary>O quanto pesa mais mexer com quem é marcante, vezes a raiz de quantos fatos a história guarda dele.</summary>
    public double Notable { get; init; } = 0.5;

    /// <summary>O que resta do rastro de um ato que ninguém viu.</summary>
    public double Unseen { get; init; } = 0.5;

    /// <summary>O que cada testemunha acrescenta, vezes a raiz de quantas são.</summary>
    public double Witness { get; init; } = 0.4;

    /// <summary>O quanto o sinal se apaga por dia.</summary>
    public double FadePerDay { get; init; } = 0.004;

    /// <summary>O sinal a partir do qual dá para notar.</summary>
    public double Threshold { get; init; } = 1;

    /// <summary>Dias até alguém sentir: só a época, a cidade e o tamanho.</summary>
    public int DelayDays { get; init; } = 5;

    /// <summary>Dias, depois disso, até saber o lugar e a pessoa.</summary>
    public int PreciseDays { get; init; } = 30;

    public IReadOnlyList<AlterationPerceiver> Perceivers { get; init; } = [];

    public string? UnknownPower(IReadOnlySet<string> powers)
    {
        for (int i = 0; i < Perceivers.Count; i++)
            if (!powers.Contains(Perceivers[i].Power)) return $"Multiverse.Alteration.Perceivers[{i}].Power: poder desconhecido '{Perceivers[i].Power}'";
        return null;
    }

    public string? Validate()
    {
        const string at = "Multiverse.Alteration";
        foreach (var (name, value) in new[]
        {
            ("Life", Life), ("Birth", Birth), ("Deed", Deed), ("DeedFrom", DeedFrom), ("Crossing", Crossing), ("LeftObject", LeftObject), ("Presence", Presence),
            ("Notable", Notable), ("Unseen", Unseen), ("Witness", Witness), ("FadePerDay", FadePerDay),
        })
            if (!(value is >= 0 and <= 10)) return $"{at}.{name}: de 0 a 10";
        if (!(Threshold is > 0 and <= 1000)) return $"{at}.Threshold: maior que 0, até 1000";
        if (DelayDays is < 0 or > 3600) return $"{at}.DelayDays: de 0 a 3600";
        if (PreciseDays is < 0 or > 3600) return $"{at}.PreciseDays: de 0 a 3600";
        if (Perceivers is null) return $"{at}.Perceivers: lista";
        for (int i = 0; i < Perceivers.Count; i++)
        {
            if (Perceivers[i] is not { } one) return $"{at}.Perceivers[{i}]: objeto";
            if (string.IsNullOrWhiteSpace(one.Power)) return $"{at}.Perceivers[{i}].Power: nome do poder";
            if (!(one.Strength is > 0 and <= 100)) return $"{at}.Perceivers[{i}].Strength: maior que 0, até 100";
            if (!(one.RangeM is >= 0 and <= 40_000_000)) return $"{at}.Perceivers[{i}].RangeM: de 0 a 40000000";
        }
        return null;
    }
}
