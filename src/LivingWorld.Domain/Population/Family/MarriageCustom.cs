using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Population.Family;

/// <summary>Costume do casamento (#192): quando se casa, com que casa e renda, com que dote, e se o jovem serve em casa alheia
/// antes. É dado do mundo e da cultura (<see cref="FamilyRules.Marriage"/>, nulo = desligado; bloco opcional <c>Marriage</c> do
/// cenário), não constante do motor. O padrão descreve o noroeste europeu pré-industrial (Hajnal 1965); fontes, confiança e o que
/// é escolha do modelo estão em <c>docs/domain/late-marriage.md</c>.</summary>
public sealed record MarriageCustomRules
{
    /// <summary>O costume de toda cultura sem um próprio em <see cref="Cultures"/>.</summary>
    public MarriageCustom Common { get; init; } = new();

    /// <summary>Costumes próprios de algumas culturas; nulo = todas seguem <see cref="Common"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<MarriageCustom>? Cultures { get; init; }

    public static MarriageCustomRules Default { get; } = new();

    /// <summary>O costume de uma cultura (o próprio, senão o comum).</summary>
    public MarriageCustom Of(int culture)
    {
        if (Cultures is { } own)
            for (int i = 0; i < own.Count; i++)
                if (own[i].Culture == culture) return own[i];
        return Common;
    }

    /// <summary>Erro que cita o campo, ou nulo.</summary>
    public string? Validate()
    {
        if (Common.Validate("Marriage.Common") is { } common) return common;
        var seen = new HashSet<int>();
        foreach (var c in Cultures ?? [])
        {
            if (c.Culture <= 0) return "Marriage.Cultures: Culture deve ser > 0";
            if (!seen.Add(c.Culture)) return $"Marriage.Cultures: cultura {c.Culture} repetida";
            if (c.Validate($"Marriage.Cultures[{c.Culture}]") is { } error) return error;
        }
        return null;
    }
}

/// <summary>O costume de uma cultura. Os números são do padrão; todos podem ser declarados pelo cenário.</summary>
public sealed record MarriageCustom
{
    /// <summary>Cultura a que o costume pertence (0 no costume comum).</summary>
    public int Culture { get; init; }

    /// <summary>Idade em que a vizinhança acha a mulher e o homem em idade de casar. Antes dela a vontade de cada um cai, na
    /// proporção do que falta desde a maioridade.</summary>
    public int UsualAgeWomen { get; init; } = 25;
    public int UsualAgeMen { get; init; } = 27;

    /// <summary>Quanto casar cedo demais tira da vontade (0 = ninguém repara na idade). Pesa mais no prudente que no impulsivo.</summary>
    public double AgeNormWeight { get; init; } = 0.85;

    /// <summary>O casal tem de ter casa: a que um dos dois chefia, uma vazia da cidade, ou o que a obra da casa custa em dias de
    /// salário. Falso = mora com os pais (família extensa) e casa sem casa própria.</summary>
    public bool OwnHome { get; init; } = true;

    /// <summary>Algum dos dois tem de ter renda: trabalho, ou casa própria com terra.</summary>
    public bool Income { get; init; } = true;

    /// <summary>Meses de gasto de uma casa de dois que o enxoval custa (móveis, panela, roupa de cama, a despensa até a colheita).
    /// 0 = sem enxoval.</summary>
    public double SetupMonths { get; init; } = 9;

    /// <summary>Parte do que os pais têm acima da reserva deles (<see cref="DowryReserveMonths"/>) que vai com o filho ou a filha
    /// no casamento, até somar o que montar casa custa ao casal. 0 = sem dote.</summary>
    public double DowryShare { get; init; } = 0.3;

    /// <summary>Meses de gasto da própria casa que os pais guardam antes de dar o dote.</summary>
    public double DowryReserveMonths { get; init; } = 12;

    /// <summary>Dote da cidade ao casal pobre (#141): parte do que o cofre dela tem acima da reserva (<see cref="DowryReserveMonths"/>
    /// meses de gasto dos moradores) que um casal pode levar no casamento, só até o que lhe falta. 0 = a cidade não dota ninguém.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double TownDowryShare { get; init; }

    /// <summary>Quanto quem não gosta de companhia (pouco extrovertido e pouco agradável) quer menos se casar; 0 = todos querem.</summary>
    public double SingleLifeWeight { get; init; } = 0.7;

    /// <summary>Quanto o celeiro comum curto (abaixo do que se come até a colheita mais a reserva) tira da vontade de casar: em ano
    /// ruim o casamento espera a colheita. 0 = ninguém olha o celeiro.</summary>
    public double LeanYearWeight { get; init; }

    /// <summary>Meses que o casal prometido espera pela casa e pela renda antes de desistir.</summary>
    public int BetrothalMonths { get; init; } = 24;

    /// <summary>O serviço antes do casamento; nulo = nesta cultura o jovem fica na casa dos pais. O nulo é gravado: ausente, quem
    /// reabre o mundo poria o serviço padrão no lugar.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public ServiceCustom? Service { get; init; } = ServiceCustom.Default;

    internal string? Validate(string field)
    {
        if (UsualAgeWomen is < 0 or > 60) return $"{field}.UsualAgeWomen: fora de [0,60]";
        if (UsualAgeMen is < 0 or > 60) return $"{field}.UsualAgeMen: fora de [0,60]";
        if (!(AgeNormWeight >= 0 && AgeNormWeight <= 1)) return $"{field}.AgeNormWeight: fora de [0,1]";
        if (!(SetupMonths >= 0 && SetupMonths <= 1200)) return $"{field}.SetupMonths: fora de [0,1200]";
        if (!(DowryShare >= 0 && DowryShare <= 1)) return $"{field}.DowryShare: fora de [0,1]";
        if (!(TownDowryShare >= 0 && TownDowryShare <= 1)) return $"{field}.TownDowryShare: fora de [0,1]";
        if (!(DowryReserveMonths >= 0 && DowryReserveMonths <= 1200)) return $"{field}.DowryReserveMonths: fora de [0,1200]";
        if (!(SingleLifeWeight >= 0 && SingleLifeWeight <= 1)) return $"{field}.SingleLifeWeight: fora de [0,1]";
        if (!(LeanYearWeight >= 0 && LeanYearWeight <= 1)) return $"{field}.LeanYearWeight: fora de [0,1]";
        if (BetrothalMonths is < 0 or > 240) return $"{field}.BetrothalMonths: fora de [0,240]";
        return Service?.Validate($"{field}.Service");
    }
}

/// <summary>Serviço antes do casamento (#192): o jovem mora e trabalha anos na casa de outra família, com cama, comida e soldada,
/// por contrato de um ano que não deixa casar (o criado de lavoura inglês; Kussmaul 1981).</summary>
public sealed record ServiceCustom
{
    /// <summary>Idade em que se entra no serviço (de, até).</summary>
    public int FromAge { get; init; } = 15;
    public int ToAge { get; init; } = 24;

    /// <summary>Idade em que quem ainda serve volta à casa dele.</summary>
    public int LeaveAge { get; init; } = 30;

    /// <summary>Chance por ano de o jovem de temperamento médio, de casa cheia e sem trabalho, procurar uma casa para servir.</summary>
    public double Leaning { get; init; } = 0.7;

    /// <summary>Soldada: parte do menor salário do mundo, além de cama e comida.</summary>
    public double WageShare { get; init; } = 0.35;

    /// <summary>Criados que uma casa toma, no máximo.</summary>
    public int MaxPerHouse { get; init; } = 2;

    public static ServiceCustom Default { get; } = new();

    internal string? Validate(string field)
    {
        if (FromAge is < 15 or > 60) return $"{field}.FromAge: fora de [15,60]";
        if (ToAge < FromAge || ToAge > 60) return $"{field}.ToAge: deve estar entre FromAge e 60";
        if (LeaveAge <= ToAge || LeaveAge > 80) return $"{field}.LeaveAge: deve ser > ToAge e <= 80";
        if (!(Leaning >= 0 && Leaning <= 1)) return $"{field}.Leaning: fora de [0,1]";
        if (!(WageShare >= 0 && WageShare <= 1)) return $"{field}.WageShare: fora de [0,1]";
        if (MaxPerHouse is < 1 or > 20) return $"{field}.MaxPerHouse: fora de [1,20]";
        return null;
    }
}

/// <summary>A pessoa serve na casa de outra família (#192): o domicílio de onde veio, desde quando, até quando vale o contrato
/// (antes disso não namora) e até quando a soldada já foi paga.</summary>
public sealed record ServiceState(long Origin, long SinceTick, long BoundUntilTick, long PaidUntilTick);
