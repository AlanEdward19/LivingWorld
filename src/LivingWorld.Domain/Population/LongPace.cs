using System.Globalization;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Population;

/// <summary>#1466: um ritmo longo da régua do tempo, depois do pulo. <paramref name="Rung"/>: o degrau (−2, −3…, na ordem do dado);
/// <paramref name="HoursPerSecond"/>: horas de mundo pedidas por segundo real, nulo = o máximo que a máquina aguenta.</summary>
public sealed record LongPace(int Rung, string Label, double? HoursPerSecond)
{
    /// <summary>O primeiro degrau longo: o seguinte ao do pulo (−1).</summary>
    public const int FirstRung = -2;

    /// <summary>A régua de quem não declara a sua (<see cref="TimeRules.LongPaces"/>).</summary>
    public static readonly IReadOnlyList<string> Defaults = ["day", "week", "month", "year", "max"];

    /// <summary>Lê os ritmos do dado no calendário do mundo: <c>day</c>, <c>week</c>, <c>month</c>, <c>year</c>, com um número antes se for mais de um
    /// (<c>3 month</c>), e <c>max</c>.</summary>
    public static Result<IReadOnlyList<LongPace>> Read(IReadOnlyList<string> ids, WorldCalendar calendar)
    {
        var paces = new List<LongPace>(ids.Count);
        foreach (string id in ids)
        {
            string[] parts = id.Split(' ');
            int count = 1;
            if (parts.Length > 2 || (parts.Length == 2 && (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out count) || count < 1))
                || Unit(parts[^1], calendar) is not { } unit || (unit.Hours is null && parts.Length == 2))
                return Result<IReadOnlyList<LongPace>>.Fail($"LongPaces: \"{id}\" não é day, week, month, year (com um número antes, se quiser) nem max");
            paces.Add(new LongPace(FirstRung - paces.Count, unit.Hours is null ? unit.One : $"{count} {(count == 1 ? unit.One : unit.Many)}/s", unit.Hours * count));
        }
        return Result<IReadOnlyList<LongPace>>.Ok(paces);
    }

    private static (string One, string Many, double? Hours)? Unit(string id, WorldCalendar calendar) => id switch
    {
        "day" => ("dia", "dias", calendar.HoursPerDay),
        "week" => ("semana", "semanas", (double)calendar.HoursPerDay * calendar.DaysPerWeek),
        "month" => ("mês", "meses", calendar.HoursPerMonth),
        "year" => ("ano", "anos", calendar.HoursPerYear),
        "max" => ("Máximo", "", null),
        _ => null,
    };
}
