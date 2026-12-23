using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>#690: que instantes do passado seguem gravados. Só depende do calendário e da idade: dois mundos iguais guardam os mesmos,
/// tenham sido vividos abertos ou parados.</summary>
public static class InstantGrid
{
    public static bool IsDayTurn(WorldCalendar calendar, long tick) => tick % calendar.HoursPerDay == 0;
    public static bool IsMonthTurn(WorldCalendar calendar, long tick) => tick % calendar.HoursPerMonth == 0;

    public static bool Keeps(WorldCalendar calendar, InstantRules rules, long tick, long now)
    {
        long age = now - tick;
        return age <= (long)rules.DailyDays * calendar.HoursPerDay || tick % calendar.HoursPerYear == 0
            || (IsMonthTurn(calendar, tick) && age <= (long)rules.MonthlyYears * calendar.HoursPerYear);
    }

    /// <summary>O instante a que volta quem parte sem escolher a hora exata (o poder de uma pessoa): a virada de mês, ou a de ano quando o
    /// destino é velho demais ou anterior à separação da linha. Esses existem em qualquer mundo, aberto ou parado.</summary>
    public static long Aim(WorldCalendar calendar, InstantRules rules, long tick, long now, long divergeTick)
    {
        long month = tick - tick % calendar.HoursPerMonth;
        return month > divergeTick && now - month <= (long)rules.MonthlyYears * calendar.HoursPerYear ? month : tick - tick % calendar.HoursPerYear;
    }
}
