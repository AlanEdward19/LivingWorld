using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Cities;

/// <summary>#204: a visita de lazer a outra cidade. Quem tem curiosidade pelo bairro denso (aversão negativa, AD-192), hora livre e dinheiro
/// sobrando vai ver o bairro de que ouviu falar, paga cama e comida lá e volta. Números escolhidos: <c>docs/domain/city-visits.md</c>.</summary>
public sealed record CityVisitRules
{
    /// <summary>Idade a partir da qual se viaja sozinho a passeio.</summary>
    public int MinAgeYears { get; init; } = 16;

    /// <summary>Horas de caminho (só a ida) além das quais ninguém vai a passeio.</summary>
    public int MaxWalkHours { get; init; } = 8;

    /// <summary>A pessoa pensa no assunto num dia em cada tantos (o dia dela sai do id).</summary>
    public int ThinkEveryDays { get; init; } = 7;

    /// <summary>Noites que a visita dura no máximo e as horas que ela precisa ter lá para valer a ida.</summary>
    public int MaxNights { get; init; } = 2;
    public int MinHoursThere { get; init; } = 3;

    /// <summary>Vontade (curiosidade × fama × gosto por sair, menos o caminho) a partir da qual vai.</summary>
    public double GoAbove { get; init; } = 0.05;

    /// <summary>Quanto cada hora de caminho (só a ida) tira da vontade.</summary>
    public double WalkHourCost { get; init; } = 0.01;

    /// <summary>Conhecidos que moram lá, ou que já foram, para o bairro ser falado de vez; caso de crime de que ouviu falar conta como notícia do lugar.</summary>
    public int KnownByContacts { get; init; } = 3;

    /// <summary>Casas de bairro denso com que o bairro tem a fama inteira. A casa conta pela parte do caminho entre a sujeira da casa típica
    /// (<see cref="StreetRules.HygieneReference"/>) e a do bairro denso (<see cref="StreetRules.DenseSqualor"/>): o bairro que só começa a apinhar tem fama pequena.</summary>
    public int FullFameHouses { get; init; } = 4;

    /// <summary>Dias que a visita passada tira a novidade (some aos poucos) e em que quem voltou ainda conta a quem conhece.</summary>
    public int NoveltyDays { get; init; } = 180;

    /// <summary>Dias de comida da casa que o dinheiro guarda antes de sobrar, e a parte do que sobra que a pessoa aceita gastar.</summary>
    public int SpareFoodDays { get; init; } = 60;
    public double PurseShare { get; init; } = 0.1;

    /// <summary>A cama na casa de uma família custa o preço de tantas refeições no mercado de lá.</summary>
    public int NightMeals { get; init; } = 2;

    /// <summary>Déficit de fome ou sede (0–100) com que quem vai a caminho desiste (o mesmo que o motor chama de crítico).</summary>
    public int GiveUpDeficit { get; init; } = 80;

    public static CityVisitRules Default { get; } = new();
}

public sealed partial record StreetRules
{
    /// <summary>#204: visita de lazer a outra cidade; nulo = ninguém viaja a passeio (como antes).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CityVisitRules? CityVisits { get; init; }
}
