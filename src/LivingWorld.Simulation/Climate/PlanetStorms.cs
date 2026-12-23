using LivingWorld.Domain.Atmosphere;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Climate;

/// <summary>#311: a ponte entre as tempestades do planeta e o tempo da cidade. O ciclone que o mapa do planeta mostra em cima dela faz
/// chover; o furacão que passa traz chuva e vento. Sem planeta com atmosfera, nada disto roda.</summary>
public static class PlanetStorms
{
    /// <summary>Anos sorteados para medir quantos dias de cada mês têm ciclone por perto.</summary>
    private const int ShareYears = 12;

    /// <summary>Quanto o dia com ciclone por perto chove mais do que a média (vezes a chance), no máximo.</summary>
    private const double MaxWetFactor = 2.0;

    public static WeatherGenerator.PlanetDay? DayOf(WorldState world, long day, double dayOfYear)
    {
        if (world.ClimateRules.Weather is not { Site: { } site, Planet.Atmosphere.Storms: { } storms } rules) return null;
        if (PlanetClimates.Of(world) is not { } planet) return null;
        var weather = planet.WeatherFor(world.Calendar);
        var (near, rain, wind) = Passing(weather, storms, site, day, world.Calendar.HoursPerDay);
        double share = site.CycloneShare.Count == 12
            ? Math.Clamp(rules.Interpolate(site.CycloneShare, dayOfYear, world.Calendar.DaysPerMonth, world.Calendar.MonthsPerYear), 0, 1) : 0;
        return new WeatherGenerator.PlanetDay(WetFactor(near, share), rain, wind);
    }

    /// <summary>A chance de chuva do mês não muda: o que os dias com ciclone ganham, os dias sem ele perdem.</summary>
    internal static double WetFactor(bool near, double share)
    {
        if (share is <= 0.01 or >= 0.99) return 1;
        double with = Math.Min(MaxWetFactor, 1 / share), without = (1 - share * with) / (1 - share);
        return near ? with : without;
    }

    /// <summary>O que passa pela cidade no dia, olhando de 6 em 6 horas.</summary>
    internal static (bool CycloneNear, double RainMm, double WindMs) Passing(PlanetWeather weather, StormRules rules, PlanetSite site, long day, int hoursPerDay)
    {
        double from = (double)day * hoursPerDay, radiusKm = weather.Climate.Geography.RadiusM / 1000, rain = 0, wind = 0;
        bool near = false;
        foreach (var storm in weather.StormsBetween(from, from + hoursPerDay))
            for (double hour = from; hour < from + hoursPerDay; hour += Storm.StepHours)
            {
                if (storm.At(hour) is not { } fix) continue;
                double km = Storm.DistanceKm(fix.LatDeg, fix.LonDeg, site.LatitudeDeg, site.LongitudeDeg, radiusKm);
                if (!storm.Tropical) { near |= km <= fix.RadiusKm; continue; }
                if (km > 2 * fix.RadiusKm) continue;
                // o vento cai com a distância a partir do anel do olho (~50 km) como r^-0,6 (Holland 1980); a chuva cai mais depressa
                double ring = Math.Max(1, km / 50), calm = km > fix.RadiusKm ? 2 - km / fix.RadiusKm : 1;
                wind = Math.Max(wind, fix.WindMs * calm * DeterministicMath.Exp(-0.6 * DeterministicMath.Log(ring)));
                rain += rules.TropicalRainMmPerMs * fix.WindMs * DeterministicMath.Exp(-km / 150) * Storm.StepHours / 24;
            }
        return (near, rain, wind);
    }

    /// <summary>Por mês do ano do calendário, parte dos dias com ciclone das latitudes médias sobre o lugar.</summary>
    public static double[] CycloneShare(PlanetWeather weather, StormRules rules, PlanetSite site, WorldCalendar calendar)
    {
        var days = new double[12];
        int year = calendar.DaysPerMonth * calendar.MonthsPerYear, total = ShareYears * year;
        for (int day = 0; day < total; day++)
            if (Passing(weather, rules, site, day, calendar.HoursPerDay).CycloneNear) days[(int)(day % year * 12L / year)]++;
        for (int m = 0; m < 12; m++) days[m] /= total / 12.0;
        return days;
    }
}
