using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Cosmos;

/// <summary>#688 (ADR-0067): a leitura do universo de um mundo: o bloco <see cref="CosmosRules"/> mais a semente, o planeta e o calendário
/// do mundo. Guarda só o que se refaz (o sistema de casa e a lei de massa); toda estrela é gerada quando alguém pergunta. Imutável.</summary>
public sealed class CosmosWorld
{
    /// <summary>Endereço do buraco negro do centro da galáxia.</summary>
    public const string CoreId = "core";

    private readonly MassLaw _masses;
    private readonly List<(StarAddress Address, Star Star, DeclaredSystem Data)> _declared = [];
    private readonly PlanetRules _planet;
    private readonly WorldCalendar _calendar;
    private readonly double _siteLongitudeDeg;

    /// <param name="siteLongitudeDeg">Longitude em que o mundo está de verdade (#311); nula = a pedida pela tectônica.</param>
    public CosmosWorld(CosmosRules rules, ulong worldSeed, PlanetRules planet, WorldCalendar calendar, double? siteLongitudeDeg = null)
    {
        Rules = rules;
        Seed = rules.Seed ?? worldSeed;
        UniverseId = rules.UniverseId ?? $"u-{CosmosMath.Mix(Seed, 0x1D):x16}";
        _planet = planet;
        _calendar = calendar;
        _siteLongitudeDeg = siteLongitudeDeg ?? planet.Tectonics?.SiteLongitudeDeg ?? 0;
        _masses = new MassLaw(rules.Stars);
        Declare(rules.Home);
        if (rules.Galaxy.CentralBlackHoleSolarMasses > 0)
            Declare(new DeclaredSystem
            {
                Id = CoreId,
                PositionLy = [0, 0, 0],
                Star = new StarSpec { Kind = StarKind.BlackHole, MassSolar = rules.Galaxy.CentralBlackHoleSolarMasses, AgeGyr = rules.Stars.OldestGyr },
                Bodies = [],
            });
        foreach (var system in rules.Systems) Declare(system);
        Home = Build(_declared[0].Star, rules.Home);
        World = Home.Bodies.First(b => b.Id == WorldBodyId);
    }

    public CosmosRules Rules { get; }
    public ulong Seed { get; }
    public string UniverseId { get; }
    public PlanetarySystem Home { get; }

    /// <summary>O planeta do mundo.</summary>
    public CelestialBody World { get; }

    /// <summary>O que acontece no céu deste universo, por janela de tempo.</summary>
    public CosmosEvents Events => _events ??= new CosmosEvents(this);
    private CosmosEvents? _events;
    public string WorldBodyId => $"{Rules.Home.Id}_{Rules.Home.World.Id}";
    public long DayMs => HomePlanet.DayMs(_calendar);

    private void Declare(DeclaredSystem system)
    {
        var pos = new Vec3(system.PositionLy[0], system.PositionLy[1], system.PositionLy[2]);
        var address = new StarAddress(SectorCoord.Of(pos, Rules.Galaxy.SectorLy), -1, system.Id);
        var spec = system.Star;
        ulong seed = CosmosMath.Mix(CosmosMath.Mix(Seed, 0xDEC), _declared.Count), rng = seed;
        var star = spec.Kind switch
        {
            // idade zero: a sequência principal da massa, e o que o dado declara por cima
            StarKind.Star => Stars.Evolve(Rules.Stars, address, pos, spec.MassSolar, 0, ref rng),
            StarKind.BlackHole => Stars.BlackHole(address, pos, spec.MassSolar, spec.AgeGyr, spec.AccretionPerYear),
            _ => Stars.Remnant(Rules.Stars, address, pos, spec.Kind, spec.MassSolar, spec.AgeGyr, spec.AgeGyr, ref rng),
        };
        if (spec.Kind != StarKind.BlackHole && (spec.TempK is not null || spec.RadiusSolar is not null))
        {
            double temp = spec.TempK ?? star.TempK, radius = spec.RadiusSolar ?? star.RadiusSolar;
            star = star with { TempK = temp, RadiusSolar = radius, LuminositySolar = Stars.Glow(radius, temp) };
            if (spec.Kind == StarKind.Star) star = star with { Class = Stars.ClassOf(Rules.Stars, temp) };
        }
        _declared.Add((address, star with { AgeGyr = spec.AgeGyr, Seed = seed }, system));
    }

    /// <summary>As estrelas do setor: as declaradas nele e depois as geradas.</summary>
    public IEnumerable<Star> StarsIn(SectorCoord sector)
    {
        foreach (var (address, star, _) in _declared) if (address.Sector == sector) yield return star;
        int count = Galaxy.Count(Rules.Galaxy, Seed, sector);
        for (int i = 0; i < count; i++) yield return Galaxy.StarAt(Rules, _masses, Seed, sector, i);
    }

    /// <summary>#1179: as estrelas a menos de <paramref name="near"/> anos-luz da reta entre os dois pontos: a que distância da partida, quão perto e a
    /// semente dela. A de onde se parte e a aonde se vai não contam. Derivado e guardado: a mesma rota é perguntada muitas vezes.</summary>
    internal IReadOnlyList<(double Ly, double Apart, ulong Star)> StarsAlong(Vec3 from, Vec3 to, double near)
    {
        lock (_along)
        {
            if (_along.TryGetValue((from, to, near), out var known)) return known;
            if (_along.Count >= 64) _along.Clear();
            return _along[(from, to, near)] = Along(from, to, near);
        }
    }
    private readonly Dictionary<(Vec3, Vec3, double), IReadOnlyList<(double, double, ulong)>> _along = [];

    private List<(double Ly, double Apart, ulong Star)> Along(Vec3 from, Vec3 to, double near)
    {
        const double Doorstep = 0.01; // dentro disso é a própria estrela de saída ou de chegada
        double side = Rules.Galaxy.SectorLy, length = (to - from).Length, reach = near + side * Math.Sqrt(3) / 2;
        var way = (to - from).Unit();
        var found = new List<(double, double, ulong)>();
        var seen = new HashSet<SectorCoord>();
        (double Ly, double Apart) Of(Vec3 p)
        {
            double ly = Math.Clamp((p - from).Dot(way), 0, length);
            return (ly, (p - from - way * ly).Length);
        }
        for (double start = 0; start < length; start += side)
        {
            Vec3 a = from + way * start, b = from + way * Math.Min(length, start + side), pad = new(near, near, near);
            var low = SectorCoord.Of(new Vec3(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z)) - pad, side);
            var high = SectorCoord.Of(new Vec3(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z)) + pad, side);
            for (int x = low.X; x <= high.X; x++)
                for (int y = low.Y; y <= high.Y; y++)
                    for (int z = low.Z; z <= high.Z; z++)
                    {
                        var sector = new SectorCoord(x, y, z);
                        if (!seen.Add(sector) || Of(new Vec3((x + 0.5) * side, (y + 0.5) * side, (z + 0.5) * side)).Apart > reach) continue;
                        foreach (var star in StarsIn(sector))
                            if (Of(star.PosLy) is var (ly, apart) && apart < near && ly > Doorstep && ly < length - Doorstep) found.Add((ly, apart, star.Seed));
                    }
        }
        found.Sort();
        return found;
    }

    /// <summary>Nome declarado do sistema dessa estrela; as geradas não têm.</summary>
    public string? NameOf(StarAddress address)
    {
        if (address.Declared is not null)
            foreach (var known in _declared) if (known.Address == address) return known.Data.Name;
        return null;
    }

    /// <summary>A estrela do endereço, ou nulo se ele não existe neste universo.</summary>
    public Star? FindStar(string id)
    {
        if (StarAddress.Parse(id) is not { } address) return null;
        if (address.Declared is null)
            return address.Index < Galaxy.Count(Rules.Galaxy, Seed, address.Sector) ? Galaxy.StarAt(Rules, _masses, Seed, address.Sector, address.Index) : null;
        foreach (var known in _declared) if (known.Address.Declared == id) return known.Star;
        return null;
    }

    public PlanetarySystem? FindSystem(string id)
    {
        if (id == Home.Id) return Home;
        if (FindStar(id) is not { } star) return null;
        foreach (var known in _declared) if (known.Address.Declared == id) return Build(star, known.Data);
        return Build(star, new DeclaredSystem { Id = id });
    }

    /// <summary>Corpo pelo id do universo (<c>sistema_corpo</c>), com o sistema dele.</summary>
    public (PlanetarySystem System, CelestialBody Body)? FindBody(string id)
    {
        int cut = id.IndexOf('_');
        return cut > 0 && FindSystem(id[..cut]) is { } system && system.Find(id) is { } body ? (system, body) : null;
    }

    private PlanetarySystem Build(Star star, DeclaredSystem data)
    {
        var rules = Rules.Planets;
        string id = data.Id;
        var bodies = new List<CelestialBody>();
        var belts = new List<AsteroidBelt>();
        if (data is HomeSystemRules home)
        {
            var world = HomePlanet.World(rules, home.World, id, star, _planet, _calendar, _siteLongitudeDeg);
            bodies.Add(world);
            if (HomePlanet.Moon(home.World, world, _planet, _calendar) is { } moon) bodies.Add(moon);
        }
        if (data.Bodies is null)
        {
            var made = SystemGenerator.Generate(rules, id, star, star.Seed, bodies.Count > 0 ? bodies[0].Orbit.SemiMajorAxisKm : 0);
            bodies.AddRange(made.Bodies);
            belts.AddRange(made.Belts);
        }
        else
            foreach (var spec in data.Bodies) bodies.Add(Declared(id, star, spec, bodies));
        for (int i = 0; i < data.Belts.Count; i++)
        {
            var b = data.Belts[i];
            belts.Add(new AsteroidBelt($"{id}_{b.Id}", b.Kind, b.InnerKm, b.OuterKm, b.InclinationDeg, b.Count, (uint)CosmosMath.Mix(star.Seed, 900 + i)));
        }
        var system = new PlanetarySystem(id, data.Name, star, bodies, belts, rules, Rules.Stars.DiskOuterHorizons);
        if (data.Bodies is null) // só os corpos da semente; o declarado diz se tem gente, e o mundo tem a gente que o motor simula
            for (int i = 0; i < bodies.Count; i++)
                if (bodies[i].Id != $"{id}_{(data as HomeSystemRules)?.World.Id}" && Civilizations.Of(Rules.Life, system, bodies[i], i) is { } life) bodies[i] = bodies[i] with { Civilization = life };
        return system;
    }

    private static CelestialBody Declared(string systemId, Star star, BodySpec spec, List<CelestialBody> known)
    {
        var parent = spec.Parent is null ? null : known.First(b => b.Id == $"{systemId}_{spec.Parent}");
        long period = KeplerOrbit.PeriodOf(spec.SemiMajorAxisKm, (parent?.MassKg ?? star.MassKg) + spec.MassKg);
        var orbit = new KeplerOrbit(spec.SemiMajorAxisKm, spec.Eccentricity, spec.InclinationDeg, spec.NodeDeg, spec.PeriapsisDeg, spec.MeanAnomalyDeg, period);
        long rotation = spec.RotationHours == 0 ? period : (long)Math.Round(spec.RotationHours * WorldMillis.PerHour);
        return new CelestialBody($"{systemId}_{spec.Id}", parent?.Id, spec.Kind, spec.Name, orbit, spec.RadiusKm, spec.MassKg,
            new BodySpin(spec.AxialTiltDeg, spec.AxisAzimuthDeg, 0, rotation, 0), spec.Atmosphere, spec.Rings, spec.AbsoluteMagnitude, spec.Civilization);
    }
}
