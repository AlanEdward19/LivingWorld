using System.Text.Json.Nodes;
using LivingWorld.Domain.Atmosphere;
using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Shared;
using LivingWorld.Domain.Tectonics;

namespace LivingWorld.Simulation.Climate;

/// <summary>#311: troca a climatologia escrita da cidade pela que o planeta dá ao lugar dela. Só com <c>Planet.Atmosphere</c>; a lista que
/// o cenário escreve à mão continua valendo. Roda uma vez, ao carregar: o resultado fica nas regras do mundo (e no snapshot).</summary>
public static class CityClimatology
{
    /// <summary>Anos do gerador para achar a média e o desvio do índice de safra deste clima.</summary>
    private const int CropYears = 200;

    /// <summary>O furacão explica no máximo esta parte da chuva do mês; o resto sempre chove sem ele.</summary>
    private const double MaxTropicalShare = 0.9;

    /// <param name="authored">O bloco <c>Climate.Weather</c> do cenário, para saber o que foi escrito à mão.</param>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(climate))]
    public static ClimateRules? Apply(ClimateRules? climate, ulong seed, WorldCalendar calendar, JsonObject? authored)
    {
        if (climate?.Weather is not { Planet: { Tectonics: { } tectonics, Atmosphere: { } atmosphere } planet } weather) return climate;
        if (PlanetClimates.Of(planet, seed) is not { } state) return climate;
        if (WorldPlace.In(state, weather) is not { } at) return climate; // o carregador do mapa já recusou este cenário
        var place = PlanetTectonics.Site(state.Map, tectonics, at.LatitudeDeg, at.LongitudeDeg).Value! with { LatitudeDeg = at.LatitudeDeg, LongitudeDeg = at.LongitudeDeg };
        weather = weather with { LatitudeDeg = at.LatitudeDeg }; // o sol e a estação são os do lugar

        bool Written(string field) => authored?.Any(p => string.Equals(p.Key, field, StringComparison.OrdinalIgnoreCase)) == true;
        var c = SiteClimatology.Of(state.Climate, place.LatitudeDeg, place.LongitudeDeg, place.ElevationM, calendar);
        IReadOnlyList<double> Pick(string field, IReadOnlyList<double> written, double[] derived) =>
            Written(field) ? written : SiteClimatology.CalendarOrder(derived, weather.LatitudeDeg);
        var site = SiteClimatology.SiteOf(state.Climate, place.LatitudeDeg, place.LongitudeDeg, place.ElevationM, []) with
        {
            SeasonsFromPlanet = !Written(nameof(WeatherRules.MeanTempC)),
        };
        (bool CycloneNear, double RainMm, double WindMs)[] stormDays = [];
        if (atmosphere.Storms is { } storms)
        {
            (var share, var tropical, stormDays) = PlanetStorms.Expected(state.WeatherFor(calendar), storms, site, calendar);
            site = site with { CycloneShare = SiteClimatology.CalendarOrder(share, weather.LatitudeDeg) };
            // o furacão que passa soma a chuva dele à do dia: a comum é a do lugar menos essa, senão a costa dos furacões chove demais
            for (int m = 0; m < 12; m++)
                c.RainMmPerMonth[m] -= Math.Min(MaxTropicalShare * c.RainMmPerMonth[m], tropical[m] * 365 / calendar.MonthsPerYear);
        }

        bool ownAir = !Written(nameof(WeatherRules.WindRoseFrom)) && !Written(nameof(WeatherRules.WindAdvectionC)) && !Written(nameof(WeatherRules.WarmWindFromDeg));
        weather = weather with
        {
            Site = site,
            MeanTempC = Pick(nameof(WeatherRules.MeanTempC), weather.MeanTempC, c.MeanTempC),
            DiurnalRangeC = Pick(nameof(WeatherRules.DiurnalRangeC), weather.DiurnalRangeC, c.DiurnalRangeC),
            WetDaysPerMonth = Pick(nameof(WeatherRules.WetDaysPerMonth), weather.WetDaysPerMonth, c.WetDaysPerMonth),
            RainMmPerMonth = Pick(nameof(WeatherRules.RainMmPerMonth), weather.RainMmPerMonth, c.RainMmPerMonth),
            AnomalySdC = Pick(nameof(WeatherRules.AnomalySdC), weather.AnomalySdC, c.AnomalySdC),
            WindMs = Pick(nameof(WeatherRules.WindMs), weather.WindMs, c.WindMs),
            // rosa, advecção e direção do ar quente são um conjunto: ou tudo do planeta, ou tudo do cenário
            WindRoseFrom = ownAir ? c.WindRoseFrom : weather.WindRoseFrom,
            WindAdvectionC = ownAir ? SiteClimatology.CalendarOrder(c.WindAdvectionC, weather.LatitudeDeg) : weather.WindAdvectionC,
            WarmWindFromDeg = ownAir ? SiteClimatology.CalendarOrder(c.WarmWindFromDeg, weather.LatitudeDeg) : weather.WarmWindFromDeg,
        };
        if (!Written(nameof(WeatherRules.CropIndexMean)) && !Written(nameof(WeatherRules.CropIndexSd)))
        {
            var (mean, sd) = CropIndex(climate, weather, calendar, stormDays);
            weather = weather with { CropIndexMean = mean, CropIndexSd = sd };
        }
        return climate with { Weather = weather };
    }

    /// <summary>A safra é medida contra o normal do próprio lugar: roda o gerador neste clima e tira a média e o desvio do índice cru
    /// (a mesma conta de <c>weather-diag calib</c>), com os ciclones e furacões que passam por ele: a chuva do furacão está fora da normal do
    /// mês, então sem ela aqui todo ano da costa dos furacões contaria como chuvoso demais.</summary>
    private static (double Mean, double Sd) CropIndex(ClimateRules climate, WeatherRules rules, WorldCalendar cal,
        (bool CycloneNear, double RainMm, double WindMs)[] storms)
    {
        var rng = new WorldRng(180);
        var row = new WeatherRegionRow();
        double sum = 0, squares = 0;
        int year = cal.DaysPerMonth * cal.MonthsPerYear, samples = 0;
        for (int y = 0; y < CropYears; y++)
        {
            ulong ys = rng.DeriveState(y);
            WeatherGenerator.NewYear(climate, row, WeatherGenerator.Read(ref ys).TempNormal, WeatherGenerator.Read(ref ys).TempNormal, y == 0);
            for (int d = 0; d < Math.Min(year, rules.CropFactorMonth * cal.DaysPerMonth); d++)
            {
                double doy = rules.SeasonalDay(d + 0.5, year); // o ano da safra começa no meio do inverno do lugar
                WeatherGenerator.PlanetDay? planet = null;
                if (storms.Length > 0)
                {
                    int at = y * year % storms.Length + (int)doy;
                    double share = rules.Site!.CycloneShare.Count == 12 ? Math.Clamp(rules.Interpolate(rules.Site.CycloneShare, doy, cal.DaysPerMonth, cal.MonthsPerYear), 0, 1) : 0;
                    planet = new(storms[at].CycloneNear, storms[(at + storms.Length - 1) % storms.Length].CycloneNear, share, storms[at].RainMm, storms[at].WindMs);
                }
                ulong shared = rng.DeriveState(1_000_000L + (long)y * year + d), local = rng.DeriveState(1_000_000_000L + (long)y * year + d);
                ulong windShared = rng.DeriveState(2_000_000_000L + (long)y * year + d), windLocal = rng.DeriveState(3_000_000_000L + (long)y * year + d);
                WeatherGenerator.Step(rules, row, WeatherGenerator.Read(ref shared), WeatherGenerator.Read(ref local), doy, cal.DaysPerMonth,
                    cal.MonthsPerYear, y == 0 && d == 0, WeatherGenerator.ReadWind(ref windShared), WeatherGenerator.ReadWind(ref windLocal), planet: planet);
            }
            double index = WeatherGenerator.CropIndex(rules, row);
            sum += index; squares += index * index; samples++;
        }
        double mean = sum / samples;
        return (mean, Math.Max(0.05, Math.Sqrt(Math.Max(0, squares / samples - mean * mean))));
    }
}
