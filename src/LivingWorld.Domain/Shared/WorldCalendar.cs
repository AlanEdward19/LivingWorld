namespace LivingWorld.Domain.Shared;

/// <summary>Calendário de um cenário: nada no motor assume o calendário gregoriano
/// (docs/domain/time-and-ticks.md). A hora tem sempre 3.600.000 ms de mundo; o tick avança Δ ms (ADR-0050).</summary>
public sealed record WorldCalendar(int HoursPerDay, int DaysPerMonth, int MonthsPerYear)
{
    public long HoursPerMonth => (long)HoursPerDay * DaysPerMonth;
    public long HoursPerYear => HoursPerMonth * MonthsPerYear;

    /// <summary>#282 (AD-293): a semana é um quarto do mês, em dias inteiros (as fases da lua: nova, quarto, cheia, quarto). Com o mês
    /// derivado da lunação (#309, <c>PlanetAstronomy.Calendar</c>) a semana sai do planeta: na Terra, 30 ÷ 4 = 7; lua de 40 dias,
    /// mês de 38, semana de 9. Derivada, nunca gravada (fora do snapshot e do hash).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int DaysPerWeek => Math.Max(1, DaysPerMonth / 4);

    /// <summary>#282 (AD-293): o dia da semana (0 até <see cref="DaysPerWeek"/> − 1) do dia <paramref name="day"/> do mundo; o dia 0 do
    /// mundo é o primeiro da semana, e a semana corre sem recomeçar no mês.</summary>
    public int WeekdayOf(long day)
    {
        int week = DaysPerWeek;
        return (int)(((day % week) + week) % week);
    }
}
