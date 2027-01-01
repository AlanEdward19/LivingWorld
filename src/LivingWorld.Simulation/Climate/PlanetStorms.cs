using LivingWorld.Domain.Atmosphere;
using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Climate;

/// <summary>#311: a ponte entre as tempestades do planeta e o tempo da cidade. O ciclone que o mapa do planeta mostra em cima dela faz
/// chover; o furacão que passa traz chuva e vento. Sem planeta com atmosfera, nada disto roda.</summary>
public static class PlanetStorms
{
    /// <summary>Anos sorteados para medir quantos dias de cada mês têm ciclone por perto e quanta chuva é de furacão.</summary>
    private const int ShareYears = 12;

    public static WeatherGenerator.PlanetDay? DayOf(WorldState world, long day, double dayOfYear)
    {
        if (world.ClimateRules.Weather is not { Site: not null, Planet.Atmosphere.Storms: not null } rules) return null;
        return PlanetClimates.Of(world) is { } planet ? DayOf(planet.WeatherFor(world.Calendar), rules, world.Calendar, day, dayOfYear) : null;
    }

    internal static WeatherGenerator.PlanetDay DayOf(PlanetWeather weather, WeatherRules rules, WorldCalendar calendar, long day, double dayOfYear)
    {
        var (site, storms) = (rules.Site!, rules.Planet!.Atmosphere!.Storms!);
        var (near, rain, wind) = Passing(weather, storms, site, day, calendar.HoursPerDay);
        double share = site.CycloneShare.Count == 12
            ? Math.Clamp(rules.Interpolate(site.CycloneShare, dayOfYear, calendar.DaysPerMonth, calendar.MonthsPerYear), 0, 1) : 0;
        bool before = Passing(weather, storms, site, day - 1, calendar.HoursPerDay).CycloneNear;
        return new WeatherGenerator.PlanetDay(near, before, share, rain, wind);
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
                if (!storm.Tropical)
                {
                    near |= km <= fix.RadiusKm;
                    if (rules.Gale is { } gale) wind = Math.Max(wind, gale.CycloneWindAt(fix, km)); // #966
                    continue;
                }
                if (km > 2 * fix.RadiusKm) continue;
                wind = Math.Max(wind, WindFrom(rules, fix, km));
                rain += rules.TropicalRainMmPerMs * fix.WindMs * DeterministicMath.Exp(-km / rules.RainFalloffKm) * Storm.StepHours / 24;
            }
        return (near, rain, wind);
    }

    /// <summary>O vento de uma tempestade tropical a <paramref name="km"/> do centro: cai a partir do anel do olho como r^-expoente (Holland
    /// 1980; #875); a chuva cai mais depressa.</summary>
    private static double WindFrom(StormRules rules, StormFix fix, double km)
    {
        double ring = Math.Max(1, km / rules.EyeRingKm), calm = km > fix.RadiusKm ? 2 - km / fix.RadiusKm : 1;
        return fix.WindMs * calm * DeterministicMath.Exp(-rules.WindFalloff * DeterministicMath.Log(ring));
    }

    /// <summary>#317: o vento (m/s) das tempestades no lugar em cada uma das <paramref name="hours"/> horas a partir de
    /// <paramref name="from"/>, pela mesma conta do dia (<see cref="Passing"/>); nulo se em nenhuma ele chega a <paramref name="atLeastMs"/>.</summary>
    internal static double[]? WindsFrom(PlanetWeather weather, PlanetSite site, long from, int hours, double atLeastMs)
    {
        if (weather.Storms is not { } rules) return null;
        double radiusKm = weather.Climate.Geography.RadiusM / 1000, kmPerDeg = radiusKm * Math.PI / 180;
        double[]? winds = null;
        bool strong = false;
        foreach (var storm in weather.StormsBetween(from, from + hours))
        {
            if (storm.PeakWindMs * (storm.Tropical ? 1 : rules.Gale?.CycloneWindShare ?? 0) < atLeastMs) continue;
            double reach = storm.Tropical ? 2 : 1; // em raios
            for (int h = 0; h < hours; h++)
            {
                if (storm.At(from + h) is not { } fix || Math.Abs(fix.LatDeg - site.LatitudeDeg) * kmPerDeg > reach * fix.RadiusKm) continue;
                double km = Storm.DistanceKm(fix.LatDeg, fix.LonDeg, site.LatitudeDeg, site.LongitudeDeg, radiusKm);
                if (km > reach * fix.RadiusKm) continue;
                double wind = storm.Tropical ? WindFrom(rules, fix, km) : rules.Gale!.CycloneWindAt(fix, km);
                winds ??= new double[hours];
                winds[h] = Math.Max(winds[h], wind);
                strong |= wind >= atLeastMs;
            }
        }
        return strong ? winds : null;
    }

    /// <summary>Por mês do ano do calendário: parte dos dias com ciclone das latitudes médias sobre o lugar e a chuva que os furacões trazem
    /// num dia médio (mm).</summary>
    /// <param name="Days">O que passou pelo lugar em cada dia sorteado, a partir de 1º de janeiro: <see cref="ShareYears"/> anos.</param>
    public static (double[] CycloneShare, double[] TropicalRainMm, (bool CycloneNear, double RainMm, double WindMs)[] Days) Expected(PlanetWeather weather, StormRules rules, PlanetSite site, WorldCalendar calendar)
    {
        double[] days = new double[12], rain = new double[12];
        int year = calendar.DaysPerMonth * calendar.MonthsPerYear, total = ShareYears * year;
        var passed = new (bool CycloneNear, double RainMm, double WindMs)[total];
        for (int day = 0; day < total; day++)
        {
            var (near, mm, _) = passed[day] = Passing(weather, rules, site, day, calendar.HoursPerDay);
            int m = (int)(day % year * 12L / year);
            if (near) days[m]++;
            rain[m] += mm;
        }
        for (int m = 0; m < 12; m++) { days[m] /= total / 12.0; rain[m] /= total / 12.0; }
        return (days, rain, passed);
    }
}
