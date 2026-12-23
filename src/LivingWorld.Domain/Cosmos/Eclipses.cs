using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Cosmos;

/// <summary>#688: eclipses do planeta do mundo pela geometria dos cones de sombra (o método dos elementos de Bessel, em 3D). A cada lunação em
/// que a lua passa perto do nodo, procura o instante em que o eixo da sombra chega mais perto do centro. A lua anda na órbita média, sem as
/// perturbações do Sol: o instante pode errar até <see cref="ToleranceHours"/> h contra as efemérides (evecção e equação anual, ~1,5°).</summary>
public static class Eclipses
{
    /// <summary>Tolerância declarada do instante, no sistema Terra–Lua real.</summary>
    public const double ToleranceHours = 6;

    /// <summary>A atmosfera alarga a sombra da Terra em ~1/85 (Danjon); entra só no eclipse lunar.</summary>
    private const double AirShadow = 1.0 + 1.0 / 85;

    private readonly record struct Shadow(double Miss, double Along, double Umbra, double Penumbra, Vec3 Axis, Vec3 Moon, Vec3 Sun);

    public static void Collect(PlanetarySystem system, CelestialBody planet, long from, long to, List<CosmosEvent> into)
    {
        if (system.Star.Kind != StarKind.Star) return;
        foreach (var moon in system.Bodies)
        {
            if (moon.ParentId != planet.Id) continue;
            var o = moon.Orbit;
            double rate = 1.0 / o.PeriodMs - 1.0 / planet.Orbit.PeriodMs; // voltas de fase por ms
            if (rate <= 0) continue;
            double month = 1 / rate, elongation0 = o.MeanLongitudeTurns(0) - planet.Orbit.MeanLongitudeTurns(0) - 0.5; // sol visto do planeta: +180°
            double reach = 0.045 * month; // equação do centro da lua e do sol, com folga
            // meias lunações inteiras: par = nova (sol), ímpar = cheia (lua)
            long first = (long)Math.Ceiling(2 * ((from - reach * 2) * rate + elongation0)), last = (long)Math.Floor(2 * ((to + reach * 2) * rate + elongation0));
            for (long half = first; half <= last; half++)
            {
                double mean = (half / 2.0 - elongation0) * month;
                bool solar = half % 2 == 0;
                if (FarFromNode(system, planet, moon, (long)mean) || Find(system, planet, moon, mean, reach, solar) is not { } found) continue;
                if (found.EndMs >= from && found.StartMs < to) into.Add(found with { Id = $"{(solar ? "solar" : "lunar")}-{moon.Id}-{half / 2}" });
            }
        }
    }

    /// <summary>Recusa barata: a lua longe demais do plano para a sombra tocar qualquer coisa.</summary>
    private static bool FarFromNode(PlanetarySystem system, CelestialBody planet, CelestialBody moon, long ms)
    {
        var o = moon.Orbit;
        double argument = o.MeanLongitudeTurns(ms) - o.NodeTurns(ms), sinI = DeterministicMath.SinTurns(o.InclinationDeg / 360);
        double height = sinI * (Math.Abs(DeterministicMath.SinTurns(CosmosMath.Wrap(argument))) - 0.2) * o.SemiMajorAxisKm;
        double sun = planet.Orbit.PeriapsisKm;
        return height > 1.3 * (planet.RadiusKm + moon.RadiusKm + o.SemiMajorAxisKm * (system.Star.RadiusKm + planet.RadiusKm) / sun);
    }

    private static Shadow At(PlanetarySystem system, CelestialBody planet, CelestialBody moon, double t, bool solar)
    {
        long ms = (long)Math.Round(t);
        var sun = planet.Orbit.PositionKm(ms) * -1;
        var at = moon.Orbit.PositionKm(ms);
        double sunR = system.Star.RadiusKm;
        if (solar)
        {
            var ray = at - sun;
            double far = ray.Length, along = -at.Dot(ray) / far;
            var axis = ray * (1 / far);
            return new Shadow((at + axis * along).Length, along, moon.RadiusKm - along * (sunR - moon.RadiusKm) / far,
                moon.RadiusKm + along * (sunR + moon.RadiusKm) / far, axis, at, sun);
        }
        else
        {
            double far = sun.Length, body = planet.RadiusKm * (planet.Atmosphere is null ? 1 : AirShadow);
            var axis = sun * (-1 / far);
            double along = at.Dot(axis);
            return new Shadow((at - axis * along).Length, along, body - along * (sunR - planet.RadiusKm) / far,
                body + along * (sunR + planet.RadiusKm) / far, axis, at, sun);
        }
    }

    private static CosmosEvent? Find(PlanetarySystem system, CelestialBody planet, CelestialBody moon, double mean, double reach, bool solar)
    {
        double lo = mean - reach, hi = mean + reach;
        for (int i = 0; i < 40 && hi - lo > 1000; i++) // a distância ao eixo tem um só mínimo perto da sizígia
        {
            double a = lo + (hi - lo) * 0.382, b = hi - (hi - lo) * 0.382;
            if (At(system, planet, moon, a, solar).Miss < At(system, planet, moon, b, solar).Miss) hi = b; else lo = a;
        }
        double peak = (lo + hi) / 2;
        var s = At(system, planet, moon, peak, solar);
        if (s.Along <= 0) return null;
        return solar ? Solar(system, planet, moon, peak, reach, s) : Lunar(system, planet, moon, peak, reach, s);
    }

    private static CosmosEvent? Solar(PlanetarySystem system, CelestialBody planet, CelestialBody moon, double peak, double reach, Shadow s)
    {
        double r = planet.RadiusKm;
        if (s.Miss >= r + s.Penumbra) return null;
        var near = s.Moon + s.Axis * s.Along;
        string type = "partial";
        double magnitude;
        Vec3 point;
        if (s.Miss < r)
        {
            point = s.Moon + s.Axis * (s.Along - Math.Sqrt(r * r - s.Miss * s.Miss)); // onde o eixo fura o chão
            double moonSize = moon.RadiusKm / (point - s.Moon).Length, sunSize = system.Star.RadiusKm / (point - s.Sun).Length;
            magnitude = moonSize / sunSize;
            type = magnitude >= 1 ? "total" : "annular";
        }
        else
        {
            point = near.Unit() * r;
            magnitude = Math.Clamp((s.Penumbra - (s.Miss - r)) / (s.Penumbra - s.Umbra), 0, 1);
        }
        double Edge(double t) { var x = At(system, planet, moon, t, true); return x.Miss - r - x.Penumbra; }
        return Made(CosmosEventKind.SolarEclipse, planet, moon, peak, reach, Edge, point, magnitude, type);
    }

    private static CosmosEvent? Lunar(PlanetarySystem system, CelestialBody planet, CelestialBody moon, double peak, double reach, Shadow s)
    {
        double umbral = (s.Umbra + moon.RadiusKm - s.Miss) / (2 * moon.RadiusKm), penumbral = (s.Penumbra + moon.RadiusKm - s.Miss) / (2 * moon.RadiusKm);
        if (penumbral <= 0) return null;
        bool dark = umbral > 0;
        double Edge(double t)
        {
            var x = At(system, planet, moon, t, false);
            return x.Miss - moon.RadiusKm - (dark ? x.Umbra : x.Penumbra);
        }
        return Made(CosmosEventKind.LunarEclipse, planet, moon, peak, reach, Edge, s.Moon, dark ? umbral : penumbral,
            umbral >= 1 ? "total" : dark ? "partial" : "penumbral");
    }

    private static CosmosEvent Made(
        CosmosEventKind kind, CelestialBody planet, CelestialBody moon, double peak, double reach, Func<double, double> edge, Vec3 towards, double magnitude,
        string type)
    {
        double Cross(double outside)
        {
            double inside = peak;
            for (int i = 0; i < 30 && Math.Abs(outside - inside) > 1000; i++)
            {
                double mid = (inside + outside) / 2;
                if (edge(mid) < 0) inside = mid; else outside = mid;
            }
            return inside;
        }
        long at = (long)Math.Round(peak);
        var (lat, lon) = HomePlanet.SurfacePoint(planet.Spin, towards, at);
        return new CosmosEvent("", kind, planet.Id, (long)Cross(peak - reach), (long)Math.Ceiling(Cross(peak + reach)), lat, lon, magnitude,
            new CosmosEventData { PeakMs = at, Type = type, SourceId = moon.Id });
    }

    /// <summary>Quanto do diâmetro da estrela a lua cobre visto de um lugar da superfície (0 = nada, ou é noite lá).</summary>
    public static double CoveredAt(PlanetarySystem system, CelestialBody planet, CelestialBody moon, double lat, double lon, long ms)
    {
        var up = HomePlanet.SurfaceNormal(planet.Spin, lat, lon, ms);
        var here = up * planet.RadiusKm;
        var sun = planet.Orbit.PositionKm(ms) * -1 - here;
        var at = moon.Orbit.PositionKm(ms) - here;
        if (up.Dot(sun) <= 0 || at.Dot(sun) <= 0) return 0;
        double sunSize = system.Star.RadiusKm / sun.Length, moonSize = moon.RadiusKm / at.Length;
        double apart = CosmosMath.AsinTurns(Math.Min(1, at.Unit().Cross(sun.Unit()).Length)) * CosmosMath.TwoPi;
        if (apart >= sunSize + moonSize) return 0;
        // no meio do disco (total ou anular) a magnitude é a razão dos tamanhos, a mesma do evento
        return apart <= Math.Abs(moonSize - sunSize) ? moonSize / sunSize : (sunSize + moonSize - apart) / (2 * sunSize);
    }

    /// <summary>O auge do eclipse visto de um lugar: instante e fração coberta (0 = não se vê dali).</summary>
    public static (long AtMs, double Covered) SeenFrom(PlanetarySystem system, CelestialBody planet, CosmosEvent solar, double lat, double lon)
    {
        if (system.Find(solar.Data.SourceId!) is not { } moon) return (solar.StartMs, 0);
        long best = solar.StartMs, step = Math.Max(1, (solar.EndMs - solar.StartMs) / 100);
        double covered = 0;
        for (long t = solar.StartMs; t <= solar.EndMs; t += step)
            if (CoveredAt(system, planet, moon, lat, lon, t) is var c && c > covered) (best, covered) = (t, c);
        return (best, covered);
    }
}
