using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Astronomy;

/// <summary>#309 (ADR-0062): o que o planeta e a lua (<see cref="PlanetRules"/>) produzem — calendário, declinação do sol, luz do
/// dia por latitude e data, amplitude da estação, fase da lua, luar e maré. Puro e determinístico: só + − × ÷, raiz (exata no
/// IEEE) e o cosseno de <see cref="DeterministicMath"/> (AD-108).</summary>
public static class PlanetAstronomy
{
    /// <summary>Inclinação do planeta em que as climatologias dos cenários foram medidas (a Terra): a estação de outro planeta é a
    /// da climatologia escalada pela razão das inclinações.</summary>
    public const double ClimatologyTiltDeg = 23.44;

    /// <summary>Meses do ano num planeta sem lua (sem mês natural, o ano em doze partes: convenção).</summary>
    public const int MonthsWithoutMoon = 12;

    private const double TwoPi = 6.283185307179586;

    /// <summary>O calendário que o planeta impõe: horas do dia = dia solar; meses = quantas lunações cabem no ano; dias do mês = o
    /// ano dividido pelos meses (arredondados; o ano do calendário é uma órbita).</summary>
    public static WorldCalendar Calendar(PlanetRules planet)
    {
        int hours = Math.Max(1, (int)Math.Round(planet.DayHours, MidpointRounding.AwayFromZero));
        int months = planet.Moon is { } moon
            ? Math.Max(1, (int)Math.Round(planet.YearDays / moon.SynodicPeriodDays, MidpointRounding.AwayFromZero))
            : MonthsWithoutMoon;
        int days = Math.Max(1, (int)Math.Round(planet.YearDays / months, MidpointRounding.AwayFromZero));
        return new WorldCalendar(hours, days, months);
    }

    /// <summary>Longitude do sol, em voltas a partir do solstício de dezembro, no dia <paramref name="dayOfYear"/> de um ano de
    /// calendário de <paramref name="daysInYear"/> dias (o ano do calendário é uma órbita). Com excentricidade, a equação do centro
    /// adianta a longitude perto do periélio.</summary>
    public static double SolarLongitudeTurns(PlanetRules planet, double dayOfYear, int daysInYear)
    {
        double realDay = dayOfYear * planet.YearDays / daysInYear;
        double turns = (realDay + planet.SolsticeLeadDays) / planet.YearDays;
        if (planet.Eccentricity > 0)
        {
            double e = planet.Eccentricity, mean = (realDay - planet.PerihelionDay) / planet.YearDays;
            turns += (2 * e * DeterministicMath.SinTurns(mean) + 1.25 * e * e * DeterministicMath.SinTurns(2 * mean)) / TwoPi;
        }
        return turns;
    }

    /// <summary>Declinação do sol (voltas; positiva = sol sobre o hemisfério norte).</summary>
    public static double DeclinationTurns(PlanetRules planet, double dayOfYear, int daysInYear) =>
        -planet.AxialTiltDeg / 360.0 * DeterministicMath.CosTurns(SolarLongitudeTurns(planet, dayOfYear, daysInYear));

    /// <summary>Horas de sol na latitude e no dia do ano, na escala de um dia de 24 h (os consumidores convertem para as horas do
    /// calendário): o arco do sol acima do horizonte, cos H = −tg φ · tg δ, arco-cosseno por bisseção. Acima do círculo polar o
    /// resultado satura em 0 (noite polar) ou 24 (sol da meia-noite).</summary>
    public static double DaylightHours(PlanetRules planet, double latitudeDeg, double dayOfYear, int daysInYear)
    {
        double declTurns = DeclinationTurns(planet, dayOfYear, daysInYear);
        double latTurns = Math.Clamp(latitudeDeg, -89.0, 89.0) / 360.0;
        double tanLat = DeterministicMath.SinTurns(latTurns) / DeterministicMath.CosTurns(latTurns);
        double tanDecl = DeterministicMath.SinTurns(declTurns) / DeterministicMath.CosTurns(declTurns);
        double c = Math.Clamp(-tanLat * tanDecl, -1.0, 1.0);
        double lo = 0, hi = 0.5;
        for (int i = 0; i < 40; i++)
        {
            double mid = (lo + hi) / 2;
            if (DeterministicMath.CosTurns(mid) > c) lo = mid; else hi = mid;
        }
        return 48.0 * (lo + hi) / 2;
    }

    /// <summary>Seno da altura do sol na latitude, no dia do ano e na hora (em voltas do dia: 0 = meia-noite, 0,5 = meio-dia solar): sen h = sen φ · sen δ +
    /// cos φ · cos δ · cos H. Negativo = abaixo do horizonte. É também a fração da luz a pino que chega a um chão plano.</summary>
    public static double SunHeightSin(PlanetRules planet, double latitudeDeg, double dayOfYear, int daysInYear, double dayTurns)
    {
        double declination = DeclinationTurns(planet, dayOfYear, daysInYear), latitude = latitudeDeg / 360;
        return DeterministicMath.SinTurns(latitude) * DeterministicMath.SinTurns(declination)
            + DeterministicMath.CosTurns(latitude) * DeterministicMath.CosTurns(declination) * DeterministicMath.CosTurns(dayTurns - 0.5);
    }

    /// <summary>Quanto da estação da climatologia vale neste planeta: a razão das inclinações (0 = sem estação; 1 = a da Terra).</summary>
    public static double SeasonalAmplitude(PlanetRules planet) => planet.AxialTiltDeg / ClimatologyTiltDeg;

    /// <summary>Fase da lua em voltas (0 = nova, 0,25 = quarto crescente, 0,5 = cheia) depois de <paramref name="days"/> dias
    /// solares do começo do mundo; sem lua, 0.</summary>
    public static double MoonPhaseTurns(PlanetRules planet, double days)
    {
        if (planet.Moon is not { } moon) return 0;
        double phase = moon.PhaseAtEpoch + days / moon.SynodicPeriodDays;
        return phase - Math.Floor(phase);
    }

    /// <summary>Fração iluminada do disco da lua (0 na nova, 1 na cheia): a luz da noite; sem lua, 0.</summary>
    public static double MoonLight(PlanetRules planet, double days) =>
        planet.Moon is null ? 0 : (1 - DeterministicMath.CosTurns(MoonPhaseTurns(planet, days))) / 2;

    /// <summary>Amplitude da maré do dia relativa à de sizígia (1 na lua nova e cheia, (L−1)/(L+1) nas quartas, L = maré lunar ÷
    /// solar): a maré de águas vivas e mortas segue a lua, duas vezes por lunação.</summary>
    public static double TideRange(PlanetRules planet, double days)
    {
        if (planet.Moon is not { } moon) return 1;
        double l = moon.TideRatio, c = DeterministicMath.CosTurns(2 * MoonPhaseTurns(planet, days));
        return Math.Sqrt(l * l + 1 + 2 * l * c) / (l + 1);
    }

    /// <summary>Nível da maré (−1 baixa-mar de sizígia a +1 preamar de sizígia) no instante <paramref name="days"/>: maré
    /// semidiurna do sol (duas por dia solar, a preamar ao meio-dia e à meia-noite) somada à da lua (duas por dia lunar, a preamar
    /// com a lua no meridiano), na razão <see cref="MoonRules.TideRatio"/>.</summary>
    public static double TideLevel(PlanetRules planet, double days)
    {
        double sunHour = days - Math.Floor(days) - 0.5;
        double sun = DeterministicMath.CosTurns(2 * sunHour);
        if (planet.Moon is not { } moon) return sun;
        double moonHour = sunHour - MoonPhaseTurns(planet, days);
        return (moon.TideRatio * DeterministicMath.CosTurns(2 * moonHour) + sun) / (moon.TideRatio + 1);
    }

    /// <summary>Planeta fisicamente possível para o motor; nulo = válido, senão o campo e o limite.</summary>
    public static string? Validate(PlanetRules planet)
    {
        if (!(planet.RadiusKm is > 100 and <= 100_000)) return "RadiusKm: fora de (100, 100000]";
        if (!(planet.DayHours is >= 6 and <= 240)) return "DayHours: fora de [6, 240]";
        if (!(planet.YearDays is >= 10 and <= 100_000)) return "YearDays: fora de [10, 100000]";
        if (!(planet.AxialTiltDeg is >= 0 and <= 90)) return "AxialTiltDeg: fora de [0, 90]";
        if (!(planet.Eccentricity is >= 0 and < 0.5)) return "Eccentricity: fora de [0, 0,5)";
        if (!double.IsFinite(planet.PerihelionDay) || !double.IsFinite(planet.SolsticeLeadDays)) return "PerihelionDay/SolsticeLeadDays: inválido";
        if (planet.Moon is { } moon)
        {
            if (!(moon.SynodicPeriodDays is >= 1 and <= 10_000)) return "Moon.SynodicPeriodDays: fora de [1, 10000]";
            if (!(moon.TideRatio is >= 0 and <= 1000)) return "Moon.TideRatio: fora de [0, 1000]";
            if (!double.IsFinite(moon.PhaseAtEpoch)) return "Moon.PhaseAtEpoch: inválido";
        }
        return null;
    }
}
