using System.Globalization;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Simulation.Climate;

namespace LivingWorld.Api.Cosmos;

/// <summary>#688: a forma das respostas de <c>/cosmos/*</c>. Unidades: anos-luz na galáxia; km, kg, graus, kPa, K e ms dentro do sistema;
/// massa, raio e luminosidade de estrela em unidades do Sol.</summary>
public static class CosmosView
{
    /// <param name="Lat">Latitude e longitude (graus) em que o mapa do mundo está no planeta dele (#311).</param>
    public sealed record HomeRef(string SystemId, string BodyId, double[] Pos, double Lat, double Lon);

    public sealed record GalaxyShape(
        string Kind, double RadiusLy, double DiskScaleLy, double DiskHeightLy, double BulgeRadiusLy, int Arms, double ArmPitchDeg, double ArmContrast,
        double ReferenceRadiusLy, double SectorLy, int MaxQueryRadius, double Stars, string? CoreId, string Name);

    public sealed record UniverseView(string UniverseId, string Name, string Seed, long TimeMs, GalaxyShape Galaxy, HomeRef Home);

    public sealed record StarView(
        string Id, double[] Pos, string Class, double TempK, double Radius, double Luminosity, string Kind, double Mass, bool Giant, string? Name);

    public sealed record SectorView(int[] Sector, int R, double SectorLy, bool Truncated, IReadOnlyList<StarView> Systems);

    public sealed record BlackHoleView(
        double HorizonKm, double PhotonSphereKm, double ShadowKm, double LensDeflectionDegAt10Horizons, DiskView? Disk);

    public sealed record DiskView(double InnerKm, double OuterKm, double PeakTempK);

    public sealed record AtmosphereView(
        double Pressure, double SurfaceTempK, double ScaleHeightKm, IReadOnlyList<GasShare> Composition, IReadOnlyList<string> Colors,
        IReadOnlyList<AtmosphereLayer> Layers);

    public sealed record BodyView(
        string Id, string? ParentId, string Kind, string? Name, double A, double E, double I, double Node, double Peri, double M0, long PeriodMs,
        long NodePeriodMs, long ApsisPeriodMs, double RadiusKm, double MassKg, double Gravity, double Insolation, double EquilibriumTempK, bool Habitable,
        long RotationMs, double Rotation0Deg, double AxialTiltDeg, double AxisAzimuthDeg, long AxisPeriodMs, double? AbsoluteMagnitude,
        AtmosphereView? Atmosphere, RingSystem? Rings, Civilization? Civilization);

    public sealed record EventView(
        string Id, string Kind, string BodyId, long StartMs, long EndMs, double? Lat, double? Lon, double Magnitude, CosmosEventData Data);

    public sealed record EventsView(long FromMs, long ToMs, IReadOnlyList<EventView> Events);

    public sealed record ZoneView(double InnerKm, double OuterKm);

    public sealed record SystemView(
        string Id, string? Name, StarView Star, double AgeGyr, BlackHoleView? BlackHole, ZoneView HabitableZone, IReadOnlyList<BodyView> Bodies,
        IReadOnlyList<AsteroidBelt> Belts);

    public static UniverseView Universe(CosmosWorld cosmos, long timeMs, WorldPlace place)
    {
        var g = cosmos.Rules.Galaxy;
        return new UniverseView(cosmos.UniverseId, CelestialNames.Universe(cosmos), cosmos.Seed.ToString(CultureInfo.InvariantCulture), timeMs,
            new GalaxyShape(g.Kind, g.RadiusLy, g.DiskScaleLy, g.DiskHeightLy, g.BulgeRadiusLy, g.Arms, g.ArmPitchDeg, g.ArmContrast, g.ReferenceRadiusLy,
                g.SectorLy, g.MaxQueryRadius, Domain.Cosmos.Galaxy.EstimatedStars(g), g.CentralBlackHoleSolarMasses > 0 ? CosmosWorld.CoreId : null, CelestialNames.Galaxy(cosmos)),
            new HomeRef(cosmos.Home.Id, cosmos.WorldBodyId, Pos(cosmos.Home.Star.PosLy), Math.Round(place.LatitudeDeg, 4), Math.Round(place.LongitudeDeg, 4)));
    }

    /// <summary>As estrelas do setor e dos vizinhos até <paramref name="radius"/>, do mais perto para o mais longe; ao passar do teto do dado
    /// a lista para num setor inteiro e <c>truncated</c> avisa.</summary>
    public static SectorView Sector(CosmosWorld cosmos, SectorCoord center, int radius, double minLuminosity)
    {
        var around = new List<(int Distance, SectorCoord Sector)>();
        for (int x = -radius; x <= radius; x++)
            for (int y = -radius; y <= radius; y++)
                for (int z = -radius; z <= radius; z++)
                    around.Add((x * x + y * y + z * z, new SectorCoord(center.X + x, center.Y + y, center.Z + z)));
        var stars = new List<StarView>();
        bool truncated = false;
        long looked = 0;
        foreach (var (_, sector) in around.OrderBy(s => s.Distance)) // estável: empate na ordem dos eixos
        {
            if (looked >= cosmos.Rules.Galaxy.MaxStarsPerQuery) { truncated = true; break; }
            foreach (var star in cosmos.StarsIn(sector))
            {
                looked++;
                if (star.LuminositySolar >= minLuminosity) stars.Add(Star(star, CelestialNames.Stands(cosmos, star) ? CelestialNames.System(cosmos, star.Address) : null));
            }
        }
        return new SectorView([center.X, center.Y, center.Z], radius, cosmos.Rules.Galaxy.SectorLy, truncated, stars);
    }

    public static SystemView System(CosmosWorld cosmos, PlanetarySystem system)
    {
        var star = system.Star;
        string name = CelestialNames.System(cosmos, star.Address);
        BlackHoleView? hole = null;
        if (star.Kind == StarKind.BlackHole)
        {
            double horizon = star.RadiusKm;
            hole = new BlackHoleView(horizon, horizon * BlackHoles.PhotonSphereHorizons, horizon * BlackHoles.ShadowHorizons,
                BlackHoles.DeflectionDeg(star.MassSolar, 10 * horizon), star.AccretionPerYear <= 0 ? null
                    : new DiskView(horizon * BlackHoles.InnerDiskHorizons, horizon * system.DiskOuterHorizons, BlackHoles.DiskPeakTempK(star.MassSolar, star.AccretionPerYear)));
        }
        return new SystemView(system.Id, name, Star(star, name), star.AgeGyr, hole,
            new ZoneView(system.HabitableInnerKm, system.HabitableOuterKm), system.Bodies.Select(b => Body(cosmos, system, b)).ToList(), system.Belts);
    }

    public static EventsView Events(CosmosWorld cosmos, IReadOnlyList<CosmosEvent> events, long from, long to) =>
        new(from, to, events.Select(e => new EventView(e.Id, Name(e.Kind), e.BodyId, e.StartMs, e.EndMs, e.Lat, e.Lon, e.Magnitude, Named(cosmos, e.Data))).ToList());

    /// <summary>O cometa do sistema de casa (ou da chuva que ele deixa) com o nome que o corpo tem em <c>/cosmos/systems/home</c>.</summary>
    private static CosmosEventData Named(CosmosWorld cosmos, CosmosEventData data) =>
        data.Name is null && data.SourceId is { } id && cosmos.Home.Find(id) is { Kind: BodyKind.Comet } body ? data with { Name = CelestialNames.Body(cosmos, cosmos.Home, body) } : data;

    private static BodyView Body(CosmosWorld cosmos, PlanetarySystem system, CelestialBody b)
    {
        var o = b.Orbit;
        double distance = system.PlanetOf(b).Orbit.SemiMajorAxisKm;
        return new BodyView(b.Id, b.ParentId, Name(b.Kind), CelestialNames.Body(cosmos, system, b), o.SemiMajorAxisKm, o.Eccentricity, o.InclinationDeg, o.NodeDeg, o.PeriDeg, o.M0Deg,
            o.PeriodMs, o.NodePeriodMs, o.ApsisPeriodMs, b.RadiusKm, b.MassKg, b.GravityMs2, system.Insolation(b), system.EquilibriumTempK(b),
            distance >= system.HabitableInnerKm && distance <= system.HabitableOuterKm,
            b.Spin.RotationMs, b.Spin.Rotation0Deg, b.Spin.TiltDeg, b.Spin.AzimuthDeg, b.Spin.AzimuthPeriodMs, b.AbsoluteMagnitude,
            b.Atmosphere is not { } a ? null : new AtmosphereView(a.PressureKPa, a.SurfaceTempK, a.ScaleHeightKm, a.Composition, a.Colors, a.Layers), b.Rings, b.Civilization);
    }

    private static StarView Star(Star s, string? name) =>
        new(s.Address.ToString(), Pos(s.PosLy), s.Class, s.TempK, s.RadiusSolar, s.LuminositySolar, Name(s.Kind), s.MassSolar, s.Giant, name);

    private static double[] Pos(Vec3 p) => [p.X, p.Y, p.Z];

    private static string Name<T>(T value) where T : struct, Enum
    {
        string text = value.ToString();
        return char.ToLowerInvariant(text[0]) + text[1..];
    }
}
