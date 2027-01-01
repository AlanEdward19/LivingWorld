using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Behavior;

/// <summary>#149: o turno que acompanha a luz: dura <c>DaylightShare</c> do dia claro do motor, entre <c>MinHours</c> e <c>MaxHours</c>.</summary>
public sealed record RhythmSeason(double DaylightShare, int MinHours, int MaxHours);

/// <summary>#149: um dia do calendário social. Cai nos dias da semana (<c>Weekdays</c>, de 0) ou do mês (<c>DaysOfMonth</c>, de 1), em <c>Month</c>
/// (de 1) ou em todos; vale para as culturas de <c>CultureIds</c>, ou para todo mundo. <c>Works</c> falso: ninguém tem turno. Entre
/// <c>FromHour</c> e <c>ToHour</c> o tempo livre pesa mais para o largo, a banca, a casa do conhecido ou a própria. <c>Builders</c>: quantos parentes e vizinhos,
/// além dos de sempre (<c>StreetRules.HelpersMax</c>), vão ao mutirão de cada casa em obra nesse dia.</summary>
public sealed record SocialDay(string Id, string Name)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<int>? Weekdays { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<int>? DaysOfMonth { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? Month { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<int>? CultureIds { get; init; }
    public bool Works { get; init; } = true;
    public double FromHour { get; init; } = 9;
    public double ToHour { get; init; } = 20;
    public double Square { get; init; }
    public double Market { get; init; }
    public double Friend { get; init; }
    public double Home { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Builders { get; init; }

    public bool FallsOn(WorldCalendar calendar, long day)
    {
        if (Weekdays is { } week)
        {
            int weekday = calendar.WeekdayOf(day);
            for (int i = 0; i < week.Count; i++) if (week[i] == weekday) return InMonth(calendar, day);
        }
        if (DaysOfMonth is { } dates)
        {
            int date = (int)(((day % calendar.DaysPerMonth) + calendar.DaysPerMonth) % calendar.DaysPerMonth) + 1;
            for (int i = 0; i < dates.Count; i++) if (dates[i] == date) return InMonth(calendar, day);
        }
        return false;
    }

    private bool InMonth(WorldCalendar calendar, long day)
    {
        if (Month is not { } month) return true;
        long year = (long)calendar.DaysPerMonth * calendar.MonthsPerYear;
        return (int)((((day % year) + year) % year) / calendar.DaysPerMonth) + 1 == month;
    }

    public bool For(int culture)
    {
        if (CultureIds is not { } cultures) return true;
        for (int i = 0; i < cultures.Count; i++) if (cultures[i] == culture) return true;
        return false;
    }
}

public enum CustomKind { Wedding, Funeral, Christening, Lesson }

public enum CustomPlace { Home, Square }

/// <summary>#149: o costume que reúne gente: <c>AfterDays</c> dias depois do fato, às <c>FromHour</c>, por <c>Hours</c> horas, na casa ou no largo. São chamados
/// os da casa e os parentes de primeiro grau, quem gosta deles (afeto de <c>MinAffection</c> para cima) e os vizinhos a até <c>NeighborCells</c>, até <c>MaxGuests</c>.</summary>
public sealed record SocialCustom(CustomKind Kind, int AfterDays, double FromHour, int Hours, CustomPlace Place, double MinAffection, int NeighborCells, int MaxGuests);

/// <summary>#149: o calendário social em dado (<c>Rhythm.Calendar</c>). Ausente: ninguém folga junto nem se reúne por costume, byte a byte o de antes.</summary>
public sealed record SocialCalendar
{
    public IReadOnlyList<SocialDay> Days { get; init; } = [];
    public IReadOnlyList<SocialCustom> Customs { get; init; } = [];

    /// <summary>O primeiro erro do dado, com o caminho do campo; nulo se vale.</summary>
    public string? Problem()
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < Days.Count; i++)
        {
            var d = Days[i];
            string at = $"Rhythm.Calendar.Days[{i}]";
            if (string.IsNullOrWhiteSpace(d.Id) || !ids.Add(d.Id)) return $"{at}.Id: vazio ou repetido";
            if (string.IsNullOrWhiteSpace(d.Name)) return $"{at}.Name: vazio";
            if (d.Weekdays is not { Count: > 0 } && d.DaysOfMonth is not { Count: > 0 }) return $"{at}: diga Weekdays ou DaysOfMonth";
            if (d.Weekdays is { } week && week.Any(w => w < 0)) return $"{at}.Weekdays: fora da semana";
            if (d.DaysOfMonth is { } dates && dates.Any(x => x < 1)) return $"{at}.DaysOfMonth: fora do mês";
            if (d.Month is < 1) return $"{at}.Month: fora do ano";
            if (!(d.FromHour >= 0 && d.ToHour > d.FromHour && d.ToHour <= 24)) return $"{at}.FromHour/ToHour: 0 a 24, o começo antes do fim";
            foreach (var (name, pull) in new[] { ("Square", d.Square), ("Market", d.Market), ("Friend", d.Friend), ("Home", d.Home) })
                if (!(pull is >= 0 and <= 1000)) return $"{at}.{name}: 0 a 1000";
            if (d.Builders is < 0 or > 60) return $"{at}.Builders: 0 a 60";
        }
        for (int i = 0; i < Customs.Count; i++)
        {
            var c = Customs[i];
            string at = $"Rhythm.Calendar.Customs[{i}]";
            if (!Enum.IsDefined(c.Kind) || !Enum.IsDefined(c.Place)) return $"{at}.Kind/Place: desconhecido";
            if (Customs.Take(i).Any(o => o.Kind == c.Kind)) return $"{at}.Kind: repetido";
            if (c.AfterDays is < 1 or > 60) return $"{at}.AfterDays: 1 a 60";
            if (!(c.FromHour is >= 0 and < 24)) return $"{at}.FromHour: 0 a 24";
            if (c.Hours is < 1 or > 12) return $"{at}.Hours: 1 a 12";
            if (!(c.MinAffection is >= 0 and <= 100)) return $"{at}.MinAffection: 0 a 100";
            if (c.NeighborCells is < 0 or > 200) return $"{at}.NeighborCells: 0 a 200";
            if (c.MaxGuests is < 1 or > 200) return $"{at}.MaxGuests: 1 a 200";
        }
        return null;
    }

    /// <summary>O que só o calendário do mundo sabe: a semana, o mês e o ano dele.</summary>
    public string? OutOf(WorldCalendar calendar)
    {
        for (int i = 0; i < Days.Count; i++)
        {
            var d = Days[i];
            string at = $"Rhythm.Calendar.Days[{i}]";
            if (d.Weekdays is { } week && week.Any(w => w >= calendar.DaysPerWeek)) return $"{at}.Weekdays: fora da semana do calendário ({calendar.DaysPerWeek} dias)";
            if (d.DaysOfMonth is { } dates && dates.Any(x => x > calendar.DaysPerMonth)) return $"{at}.DaysOfMonth: fora do mês do calendário ({calendar.DaysPerMonth} dias)";
            if (d.Month > calendar.MonthsPerYear) return $"{at}.Month: fora do ano do calendário ({calendar.MonthsPerYear} meses)";
        }
        return null;
    }
}

/// <summary>#149: o costume a que a pessoa foi chamada: onde, de que hora até que hora (ticks) e o fato que o convocou. A pessoa guarda o mais próximo; nulo fora disso (fora do snapshot e do hash).
/// <paramref name="Of"/> e <paramref name="With"/>: quem é celebrado (os noivos, a criança, o morto); 0 = ninguém guardado. <paramref name="Next"/>: o que ela tem depois deste, noutro dia.</summary>
public sealed record Invitation(CustomKind Kind, int X, int Y, long FromTick, long ToTick, long EventId,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] long Of = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] long With = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] Invitation? Next = null)
{
    /// <summary>A festa é por causa de <paramref name="person"/>: sem ele não há festa. O velório é de quem já morreu, e não cai.</summary>
    public bool Needs(long person) => Kind != CustomKind.Funeral && (Of == person || With == person);
}
