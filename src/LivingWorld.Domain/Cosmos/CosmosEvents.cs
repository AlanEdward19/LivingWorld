using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Cosmos;

/// <summary>#688 (ADR-0067): o que acontece entre dois instantes, como função pura da semente, da geometria e do dado. Sem estado: a mesma
/// janela dá sempre a mesma lista, e a lista de uma janela é a soma das partes dela. O raro (impacto, tempestade, supernova, fim de mundo) é
/// sorteado por século, então perguntar por um dia ou por dez anos custa quase o mesmo.</summary>
public sealed class CosmosEvents
{
    public const double DayMs = 86_400_000;
    private const long CenturyMs = 3_155_760_000_000; // 100 anos julianos

    private readonly CosmosWorld _world;
    private readonly CosmosEventRules _rules;
    private readonly Dictionary<long, IReadOnlyList<Castaway>> _fled = [];
    private IReadOnlyList<Shower>? _showers;

    internal CosmosEvents(CosmosWorld world)
    {
        _world = world;
        _rules = world.Rules.Events;
    }

    private readonly record struct Shower(string Id, string? Name, string? SourceId, double OrbitTurns, Vec3 Radiant, double Rate, double HalfWidthDays);

    private long Day(double day) => (long)Math.Round(day * _world.DayMs);

    /// <summary>Os eventos que tocam a janela [<paramref name="from"/>, <paramref name="to"/>), do que começa antes para o que começa depois.</summary>
    /// <param name="wanted">Filtro por tipo: o que ficar de fora nem é calculado. Nulo = todos.</param>
    /// <param name="orders">#1179: as ordens dadas às viagens neste mundo.</param>
    public IReadOnlyList<CosmosEvent> Window(long from, long to, Predicate<CosmosEventKind>? wanted = null, IReadOnlyList<VoyageOrder>? orders = null)
    {
        var found = new List<CosmosEvent>();
        if (to <= from) return found;
        bool On(CosmosEventKind kind) => wanted is null || wanted(kind);
        if (_rules.Eclipses && (On(CosmosEventKind.SolarEclipse) || On(CosmosEventKind.LunarEclipse))) Eclipses.Collect(_world.Home, _world.World, from, to, found);
        if (On(CosmosEventKind.Comet)) Comets(from, to, found);
        if (On(CosmosEventKind.MeteorShower)) MeteorShowers(from, to, found);
        if (On(CosmosEventKind.Impact)) Impacts(from, to, found);
        if (On(CosmosEventKind.SolarStorm)) Storms(from, to, found);
        if (On(CosmosEventKind.Supernova)) Supernovae(from, to, found);
        if (On(CosmosEventKind.WorldEnd)) Ends(from, to, found);
        if (On(CosmosEventKind.Arrival)) Arrivals(from, to, found, orders);
        found.RemoveAll(e => !On(e.Kind) || e.EndMs < from || e.StartMs >= to);
        found.Sort((a, b) => a.StartMs != b.StartMs ? a.StartMs.CompareTo(b.StartMs) : string.CompareOrdinal(a.Id, b.Id));
        return found;
    }

    /// <summary>A maior antecedência com que um impacto (sorteado ou declarado) ou um fim declarado se deixa ver: quem procura avisos numa janela
    /// tem de olhar este tanto além dela.</summary>
    public long LongestWarningMs
    {
        get
        {
            var r = _rules.Impacts;
            double entry = ImpactPhysics.EntryVelocityKmS(r.VelocityKmS, _world.World.EscapeKmS), days = 0;
            long longest = Notice(Impact("", null, 0, 0, 0, ImpactPhysics.DiameterM(r.MaxEnergyMt, r.DensityKgM3, entry), r.DensityKgM3, entry, 0));
            foreach (var d in r.Declared)
                longest = Math.Max(longest, Notice(Impact("", null, 0, 0, 0, d.DiameterM, d.DensityKgM3 ?? r.DensityKgM3, d.VelocityKmS ?? entry, d.WarningDays)));
            foreach (var d in _rules.Ends.Declared) days = Math.Max(days, d.WarningDays);
            return Math.Max(longest, (long)(days * _world.DayMs));

            static long Notice(CosmosEvent e) => e.StartMs - e.Data.WarningMs!.Value;
        }
    }

    // ---- sorteio por século ----

    /// <summary>Os sorteios de um tipo raro cujo instante cai em [from, to): chave estável (século e ordem), instante e RNG próprio.</summary>
    private IEnumerable<(string Key, long AtMs, ulong Rng)> Rare(long salt, double perCentury, long from, long to)
    {
        if (perCentury <= 0) yield break;
        for (long century = FloorDiv(from, CenturyMs); century * CenturyMs < to; century++)
        {
            ulong seed = CosmosMath.Mix(CosmosMath.Mix(_world.Seed, salt), century), count = seed;
            int n = CosmosMath.Poisson(ref count, perCentury);
            for (int i = 0; i < n; i++)
            {
                ulong rng = CosmosMath.Mix(seed, i + 1L);
                long at = century * CenturyMs + (long)(WorldRng.NextDouble(ref rng) * CenturyMs);
                if (at >= from && at < to) yield return ($"{century}-{i}", at, rng);
            }
        }
    }

    private static long FloorDiv(long a, long b) => a >= 0 ? a / b : -((-a + b - 1) / b);

    // ---- cometas ----

    private void Comets(long from, long to, List<CosmosEvent> into)
    {
        var home = _world.Home;
        long half = (long)(300 * DayMs), step = (long)(2 * DayMs);
        foreach (var comet in home.Bodies)
        {
            if (comet.Kind != BodyKind.Comet || comet.ParentId is not null || comet.AbsoluteMagnitude is not { } absolute) continue;
            var o = comet.Orbit;
            // nem encostado no planeta (0,05 UA) no periélio daria para ver
            if (absolute + 10 * CosmosMath.Log10(o.PeriapsisKm / CosmosMath.AuKm) - 6.5 > _rules.NakedEyeMagnitude) continue;
            double Brightness(long ms)
            {
                var at = o.PositionKm(ms);
                double sun = at.Length / CosmosMath.AuKm, seen = (at - _world.World.Orbit.PositionKm(ms)).Length / CosmosMath.AuKm;
                return absolute + 5 * CosmosMath.Log10(Math.Max(1e-6, seen)) + 10 * CosmosMath.Log10(sun);
            }
            double phase = o.M0Deg / 360;
            long reach = Math.Min(half, o.PeriodMs / 2);
            for (long n = (long)Math.Ceiling((double)(from - reach) / o.PeriodMs + phase); (n - phase) * o.PeriodMs <= (double)to + reach; n++)
            {
                long perihelion = (long)Math.Round((n - phase) * o.PeriodMs), peak = perihelion, first = long.MaxValue, last = long.MinValue;
                double best = double.MaxValue;
                for (long t = perihelion - reach; t <= perihelion + reach; t += step)
                {
                    double m = Brightness(t);
                    if (m < best) (best, peak) = (m, t);
                    if (m < _rules.NakedEyeMagnitude) { first = Math.Min(first, t); last = Math.Max(last, t); }
                }
                if (first > last) continue;
                into.Add(new CosmosEvent($"comet-{comet.Id}-{n}", CosmosEventKind.Comet, _world.WorldBodyId, first, last, null, null, best,
                    new CosmosEventData { PeakMs = peak, Name = comet.Name, SourceId = comet.Id }));
            }
        }
    }

    // ---- chuvas de meteoros ----

    private void MeteorShowers(long from, long to, List<CosmosEvent> into)
    {
        var o = _world.World.Orbit;
        foreach (var s in _showers ??= BuildShowers())
        {
            double nu = s.OrbitTurns - o.ApsisTurns(0), e = o.Eccentricity;
            double anomaly = CosmosMath.Atan2Turns(Math.Sqrt(1 - e * e) * DeterministicMath.SinTurns(CosmosMath.Wrap(nu)), e + DeterministicMath.CosTurns(CosmosMath.Wrap(nu)));
            double phase = anomaly - e * DeterministicMath.SinTurns(anomaly) / CosmosMath.TwoPi - o.M0Deg / 360;
            long half = (long)(s.HalfWidthDays * DayMs);
            for (long n = (long)Math.Ceiling((double)(from - half) / o.PeriodMs - phase); (n + phase) * o.PeriodMs < (double)to + half; n++)
            {
                long peak = (long)Math.Round((n + phase) * o.PeriodMs);
                into.Add(new CosmosEvent($"shower-{s.Id}-{n}", CosmosEventKind.MeteorShower, _world.WorldBodyId, peak - half, peak + half, null, null, s.Rate,
                    new CosmosEventData { PeakMs = peak, Name = s.Name, SourceId = s.SourceId, Radiant = [s.Radiant.X, s.Radiant.Y, s.Radiant.Z] }));
            }
        }
    }

    private List<Shower> BuildShowers()
    {
        var rules = _rules.Showers;
        var showers = new List<Shower>();
        foreach (var d in rules.Declared)
        {
            double c = DeterministicMath.CosTurns(d.RadiantLatDeg / 360);
            var radiant = new Vec3(c * DeterministicMath.CosTurns(d.RadiantLonDeg / 360), c * DeterministicMath.SinTurns(d.RadiantLonDeg / 360), DeterministicMath.SinTurns(d.RadiantLatDeg / 360));
            showers.Add(new Shower(d.Id, d.Name, null, d.SolarLongitudeDeg / 360 + 0.5, radiant, d.Rate, d.HalfWidthDays)); // o planeta está do lado oposto ao sol
        }
        if (rules.FromComets)
            foreach (var comet in _world.Home.Bodies)
                if (comet.Kind == BodyKind.Comet && comet.ParentId is null) FromComet(rules, comet, showers);
        return showers;
    }

    /// <summary>Onde a órbita do cometa passa perto da do planeta fica a trilha de poeira: cada mínimo local dentro do limite é uma chuva por ano.</summary>
    private void FromComet(MeteorShowerRules rules, CelestialBody comet, List<Shower> into)
    {
        const int Steps = 4000;
        var (o, p) = (comet.Orbit, _world.World.Orbit);
        double node = o.NodeTurns(0), peri = o.ApsisTurns(0) - node, limit = rules.MaxOrbitDistanceAu * CosmosMath.AuKm;
        double nearest = p.PeriapsisKm - limit, farthest = p.SemiMajorAxisKm * (1 + p.Eccentricity) + limit;
        Vec3 Comet(int i) => o.AtAnomaly((double)i / Steps, node, peri);
        Vec3 Planet(double turns)
        {
            double r = p.SemiMajorAxisKm * (1 - p.Eccentricity * p.Eccentricity) / (1 + p.Eccentricity * DeterministicMath.CosTurns(CosmosMath.Wrap(turns - p.ApsisTurns(0))));
            return new Vec3(r * DeterministicMath.CosTurns(turns), r * DeterministicMath.SinTurns(turns), 0);
        }
        double Gap(int i)
        {
            var at = Comet((i + Steps) % Steps);
            return at.Length < nearest || at.Length > farthest ? double.MaxValue : (at - Planet(CosmosMath.Atan2Turns(at.Y, at.X))).Length;
        }
        double before = Gap(-1), here = Gap(0);
        int found = 0;
        for (int i = 0; i < Steps; i++)
        {
            double after = Gap(i + 1);
            if (here < limit && here <= before && here < after)
            {
                var at = Comet(i);
                double turns = CosmosMath.Atan2Turns(at.Y, at.X), gm = CosmosMath.G * _world.Home.Star.MassKg / 1e9;
                Vec3 Speed(Vec3 along, double r, double a) => along.Unit() * Math.Sqrt(gm * (2 / r - 1 / a));
                var dust = Speed(Comet((i + 1) % Steps) - Comet((i + Steps - 1) % Steps), at.Length, o.SemiMajorAxisKm);
                var planet = Speed(Planet(CosmosMath.Wrap(turns + 1e-4)) - Planet(CosmosMath.Wrap(turns - 1e-4)), Planet(turns).Length, p.SemiMajorAxisKm);
                into.Add(new Shower($"{comet.Id}-{++found}", comet.Name, comet.Id, turns, ((dust - planet) * -1).Unit(),
                    rules.RateAtContact * CosmosMath.Exp(-here / CosmosMath.AuKm / rules.RateFalloffAu), rules.HalfWidthDays));
            }
            (before, here) = (here, after);
        }
    }

    // ---- impactos ----

    /// <summary>Quantas vezes mais impactos que a Terra o planeta do mundo leva: alvo maior e gravidade que puxa mais.</summary>
    private double ImpactShare()
    {
        double far = _rules.Impacts.VelocityKmS * _rules.Impacts.VelocityKmS, escape = _world.World.EscapeKmS, size = _world.World.RadiusKm / CosmosMath.EarthRadiusKm;
        return size * size * (1 + escape * escape / far) / (1 + 11.186 * 11.186 / far);
    }

    private void Impacts(long from, long to, List<CosmosEvent> into)
    {
        var r = _rules.Impacts;
        double entry = ImpactPhysics.EntryVelocityKmS(r.VelocityKmS, _world.World.EscapeKmS);
        double perCentury = 100 * r.PerYearAbove1Kt * CosmosMath.Pow(r.MinEnergyMt * 1000, -r.Exponent) * ImpactShare();
        foreach (var (key, at, state) in Rare(0x1A7, perCentury, from, to))
        {
            ulong rng = state;
            double energy = Math.Min(r.MaxEnergyMt, r.MinEnergyMt * CosmosMath.Pow(1 - WorldRng.NextDouble(ref rng), -1 / r.Exponent));
            var (lat, lon) = Anywhere(ref rng);
            into.Add(Impact($"impact-{key}", null, at, lat, lon, ImpactPhysics.DiameterM(energy, r.DensityKgM3, entry), r.DensityKgM3, entry, 0));
        }
        foreach (var d in r.Declared)
            into.Add(Impact($"impact-{d.Id}", d.Name, Day(d.AtDay), d.Lat, d.Lon, d.DiameterM, d.DensityKgM3 ?? r.DensityKgM3, d.VelocityKmS ?? entry, d.WarningDays));
    }

    private CosmosEvent Impact(string id, string? name, long at, double lat, double lon, double diameterM, double density, double speed, double warningDays)
    {
        var r = _rules.Impacts;
        double energy = ImpactPhysics.EnergyMt(diameterM, density, speed);
        bool ground = diameterM >= r.AirburstBelowM || _world.World.Atmosphere is null;
        // sem aviso declarado: desde que um asteroide escuro desse tamanho fica visível a olho nu (magnitude 6 a 0,0045 UA por km de diâmetro)
        double seenMs = warningDays > 0 ? warningDays * _world.DayMs : 0.00447 * diameterM / 1000 * CosmosMath.AuKm / speed * 1000;
        double cooling = ImpactPhysics.Curve(r.Effects.CoolingByEnergy, energy);
        var (azimuth, altitude) = Entry(id);
        return new CosmosEvent(id, CosmosEventKind.Impact, _world.WorldBodyId, at, at, lat, lon, energy, new CosmosEventData
        {
            PeakMs = at,
            WarningMs = at - (long)seenMs,
            Name = name,
            Type = ground ? "surface" : "airburst",
            DiameterM = diameterM,
            VelocityKmS = speed,
            CraterKm = ground ? ImpactPhysics.CraterKm(diameterM, density, speed, _world.World.GravityMs2) : null,
            CoolingC = cooling > 0 ? cooling : null,
            EntryAzimuthDeg = azimuth,
            EntryAltitudeDeg = altitude,
        });
    }

    /// <summary>De onde vem o que cai, pelo id: qualquer lado do horizonte, e a altura como nos meteoros (45° é o mais comum).</summary>
    public (double AzimuthDeg, double AltitudeDeg) Entry(string id)
    {
        ulong rng = CosmosMath.Mix(_world.Seed, 0xFA11);
        foreach (char c in id) rng = CosmosMath.Mix(rng, c);
        double azimuth = 360 * WorldRng.NextDouble(ref rng);
        return (Math.Round(azimuth, 1), Math.Round(Math.Clamp(CosmosMath.AsinTurns(Math.Sqrt(WorldRng.NextDouble(ref rng))) * 360, 10, 80), 1));
    }

    private static (double Lat, double Lon) Anywhere(ref ulong rng)
    {
        double lat = CosmosMath.AsinTurns(2 * WorldRng.NextDouble(ref rng) - 1) * 360;
        return (lat, 360 * WorldRng.NextDouble(ref rng) - 180);
    }

    // ---- tempestades solares ----

    private void Storms(long from, long to, List<CosmosEvent> into)
    {
        var r = _rules.Storms;
        if (_world.Home.Star.Kind != StarKind.Star) return;
        double perCentury = 100 * r.PerYear * CosmosMath.Pow(r.MinNt / r.ReferenceNt, -r.Exponent);
        long longest = (long)(1.5 * r.MeanHours * WorldMillis.PerHour);
        foreach (var (key, at, state) in Rare(0x570, perCentury, from - longest, to))
        {
            ulong rng = state;
            double strength = Math.Min(r.MaxNt, r.MinNt * CosmosMath.Pow(1 - WorldRng.NextDouble(ref rng), -1 / r.Exponent));
            long end = at + (long)(CosmosMath.Range(ref rng, 0.5, 1.5) * r.MeanHours * WorldMillis.PerHour);
            // a ejeção cruza o espaço a ~800 km/s na forte e ~2.400 km/s na de 1859: a labareda avisa horas ou dias antes
            double travel = _world.World.Orbit.SemiMajorAxisKm / (150 + 2.6 * strength) * 1000;
            into.Add(new CosmosEvent($"storm-{key}", CosmosEventKind.SolarStorm, _world.WorldBodyId, at, end, null, null, strength, new CosmosEventData
            {
                PeakMs = at + (end - at) / 4,
                WarningMs = at - (long)travel,
                AuroraLatDeg = Math.Clamp(r.AuroraLatDeg - r.AuroraDegPerNt * strength, 0, 90),
            }));
        }
    }

    // ---- supernovas ----

    private void Supernovae(long from, long to, List<CosmosEvent> into)
    {
        var (r, g) = (_rules.Supernovae, _world.Rules.Galaxy);
        // a estrela declarada que explode aparece aqui quando a luz chega, anos depois
        foreach (var d in _rules.Ends.Declared)
            if (d.Cause == WorldEndCause.Supernova && Target(d.Target) is { } dying)
            {
                var star = dying.System.Star.PosLy;
                double lightYears = (star - _world.Home.Star.PosLy).Length;
                Nova($"supernova-{d.Id}", Day(d.AtDay) + (long)(lightYears * 365.25 * DayMs), star, into);
            }
        long longest = (long)(40 / r.FadePerDay * DayMs);
        foreach (var (key, at, state) in Rare(0x54A, r.PerCentury, from - longest, to))
        {
            ulong rng = state;
            // no disco, onde nascem as estrelas de vida curta; o instante é o da luz chegando
            double radius = Math.Min(g.RadiusLy, -g.DiskScaleLy * (CosmosMath.Log(1 - WorldRng.NextDouble(ref rng)) + CosmosMath.Log(1 - WorldRng.NextDouble(ref rng))));
            double angle = WorldRng.NextDouble(ref rng), height = -g.DiskHeightLy / 3 * CosmosMath.Log(1 - WorldRng.NextDouble(ref rng));
            var pos = new Vec3(radius * DeterministicMath.CosTurns(angle), radius * DeterministicMath.SinTurns(angle), WorldRng.NextDouble(ref rng) < 0.5 ? height : -height);
            Nova($"supernova-{key}", at, pos, into);
        }
    }

    /// <summary>A estrela nova no céu do mundo desde que a luz chega até sumir a olho nu; a que a poeira esconde não é evento.</summary>
    private void Nova(string id, long at, Vec3 pos, List<CosmosEvent> into)
    {
        var r = _rules.Supernovae;
        double distance = Math.Max(1, (pos - _world.Home.Star.PosLy).Length);
        double magnitude = r.AbsoluteMagnitude + 5 * CosmosMath.Log10(distance / 32.6156) + r.ExtinctionPer1000Ly * distance / 1000;
        if (magnitude >= _rules.NakedEyeMagnitude) return;
        long end = at + (long)((_rules.NakedEyeMagnitude - magnitude) / r.FadePerDay * DayMs);
        into.Add(new CosmosEvent(id, CosmosEventKind.Supernova, _world.WorldBodyId, at, end, null, null, magnitude,
            new CosmosEventData { PeakMs = at, Pos = [pos.X, pos.Y, pos.Z], DistanceLy = distance }));
    }

    // ---- fins de mundo ----

    private void Ends(long from, long to, List<CosmosEvent> into)
    {
        var r = _rules.Ends;
        foreach (var d in r.Declared)
        {
            var target = Target(d.Target);
            if (target is null) continue; // recusado no carregamento (WorldEnds.Error)
            into.Add(End($"end-{d.Id}", target.Value.System, target.Value.Body, d.Cause, Day(d.AtDay), d.WarningDays * _world.DayMs));
        }
        foreach (var (end, _, _) in Lost(from, to)) into.Add(end);
    }

    /// <summary>Os fins sorteados da janela, com o mundo que acabou.</summary>
    private IEnumerable<(CosmosEvent End, PlanetarySystem System, CelestialBody Body)> Lost(long from, long to)
    {
        var r = _rules.Ends;
        foreach (var (key, at, state) in Rare(0xE4D, r.PerCentury, from, to))
        {
            ulong rng = state;
            if (Inhabited(ref rng, r.WithinLy) is not { } found) continue;
            yield return (End($"end-{key}", found.System, found.Body, WorldEndCause.GiantImpact, at, CosmosMath.LogRange(ref rng, r.MinWarningDays, r.MaxWarningDays) * DayMs), found.System, found.Body);
        }
    }

    // ---- quem foge ----

    /// <summary>#697: quem chega ao planeta do mundo em [<paramref name="from"/>, <paramref name="to"/>) fugindo de um mundo que acabou. O fim pode
    /// ser de séculos antes: a viagem leva o tempo que a distância pede. #1179: com nave, só quem o caminho e as ordens dadas deixam chegar.</summary>
    public IReadOnlyList<Castaway> Castaways(long from, long to, IReadOnlyList<VoyageOrder>? orders = null)
    {
        var found = Fleeing(from, to, orders);
        found.RemoveAll(c => !c.Arrives || c.EndMs < from || c.EndMs >= to);
        found.Sort((a, b) => a.EndMs != b.EndMs ? a.EndMs.CompareTo(b.EndMs) : string.CompareOrdinal(a.Id, b.Id));
        return found;
    }

    /// <summary>#1179: as viagens em curso no instante, cheguem ou não, na ordem da partida.</summary>
    public IReadOnlyList<Castaway> Underway(long ms, IReadOnlyList<VoyageOrder>? orders = null)
    {
        var found = Fleeing(ms, ms + 1, orders);
        found.RemoveAll(c => c.Voyage.DepartMs > ms || c.EndMs <= ms);
        found.Sort((a, b) => a.Voyage.DepartMs != b.Voyage.DepartMs ? a.Voyage.DepartMs.CompareTo(b.Voyage.DepartMs) : string.CompareOrdinal(a.Id, b.Id));
        return found;
    }

    /// <summary>Todos os que podem estar no caminho ou chegar na janela. Viagem com ordem se procura pelo fim de que fugiu: a ordem pode a ter
    /// estendido além de qualquer prazo.</summary>
    private List<Castaway> Fleeing(long from, long to, IReadOnlyList<VoyageOrder>? orders)
    {
        var found = new List<Castaway>();
        if (to <= from) return found;
        bool drawn = _rules.Flight.PerEnd > 0;
        foreach (var d in _rules.Ends.Declared)
            if ((drawn || d.Sends > 0) && Target(d.Target) is { } lost)
                foreach (var c in Exodus.Flee(_world, End($"end-{d.Id}", lost.System, lost.Body, d.Cause, Day(d.AtDay), d.WarningDays * _world.DayMs), lost.System, lost.Body, d.Sends))
                    found.Add(Exodus.Fly(_world, c));
        if (drawn && _rules.Ends.PerCentury > 0)
        {
            // quem parte no primeiro aviso pode chegar antes do fim do mundo dele
            long last = FloorDiv(to + (long)(_rules.Ends.MaxWarningDays * DayMs), CenturyMs);
            for (long century = FloorDiv(from - Exodus.LongestMs(_world), CenturyMs); century <= last; century++) found.AddRange(Fled(century));
        }
        if (_rules.Flight.Craft is null) return found;
        foreach (var order in orders ?? [])
        {
            int at = found.FindIndex(c => c.Id == order.Voyage);
            if (at < 0)
            {
                if (_rules.Ends.PerCentury <= 0 || Fled(FloorDiv(order.EndMs, CenturyMs)).FirstOrDefault(c => c.Id == order.Voyage) is not { } far) continue;
                at = found.Count;
                found.Add(far);
            }
            if (!found[at].Ordered) found[at] = Exodus.Fly(_world, found[at], orders);
        }
        return found;
    }

    /// <summary>As fugas dos mundos que acabam num século. Derivado e guardado: a conta de cada ano olha os mesmos séculos.</summary>
    private IReadOnlyList<Castaway> Fled(long century)
    {
        lock (_fled)
        {
            if (_fled.TryGetValue(century, out var known)) return known;
            var all = new List<Castaway>();
            foreach (var (end, system, body) in Lost(century * CenturyMs, (century + 1) * CenturyMs))
                foreach (var c in Exodus.Flee(_world, end, system, body)) all.Add(Exodus.Fly(_world, c));
            return _fled[century] = all;
        }
    }

    internal (PlanetarySystem System, CelestialBody? Body)? Target(string id) =>
        _world.FindBody(id) is { } body ? (body.System, body.Body) : _world.FindSystem(id) is { } system ? (system, null) : null;

    private CosmosEvent End(string id, PlanetarySystem system, CelestialBody? body, WorldEndCause cause, long at, double warningMs)
    {
        Civilization? civilization = body?.Civilization;
        if (body is null)
            foreach (var b in system.Bodies)
                if (b.Civilization is { } life && life.Population > (civilization?.Population ?? 0)) civilization = life;
        string type = cause.ToString();
        return new CosmosEvent(id, CosmosEventKind.WorldEnd, body?.Id ?? system.Id, at, at, null, null, civilization?.Population ?? 0, new CosmosEventData
        {
            PeakMs = at,
            WarningMs = at - (long)warningMs,
            Name = body?.Name ?? system.Name,
            Type = char.ToLowerInvariant(type[0]) + type[1..],
            SourceId = system.Id,
            Pos = [system.Star.PosLy.X, system.Star.PosLy.Y, system.Star.PosLy.Z],
            DistanceLy = (system.Star.PosLy - _world.Home.Star.PosLy).Length,
            Civilization = civilization,
        });
    }

    /// <summary>Um mundo habitado à volta de casa: procura em setores sorteados até achar (ou desiste: galáxia vazia de gente).</summary>
    private (PlanetarySystem System, CelestialBody Body)? Inhabited(ref ulong rng, double withinLy)
    {
        var g = _world.Rules.Galaxy;
        if (_world.Rules.Life.CivilizationChance <= 0) return null;
        for (int tries = 0; tries < 60; tries++)
        {
            var step = new Vec3(CosmosMath.Range(ref rng, -1, 1), CosmosMath.Range(ref rng, -1, 1), CosmosMath.Range(ref rng, -1, 1));
            if (step.Length > 1) continue;
            foreach (var star in _world.StarsIn(SectorCoord.Of(_world.Home.Star.PosLy + step * withinLy, g.SectorLy)))
            {
                if (star.Address.Declared is not null || star.Kind != StarKind.Star || star.Giant || star.AgeGyr < _world.Rules.Life.MinAgeGyr) continue;
                if (!SystemGenerator.HasPeople(_world.Rules.Planets, _world.Rules.Life, star)) continue;
                var system = _world.FindSystem(star.Address.ToString())!;
                foreach (var body in system.Bodies) if (body.Civilization is not null) return (system, body);
            }
        }
        return null;
    }

    // ---- chegadas ----

    private void Arrivals(long from, long to, List<CosmosEvent> into, IReadOnlyList<VoyageOrder>? orders)
    {
        // onde cai quem foge só se sabe no dia: vai para onde houver gente
        foreach (var c in Castaways(from, to, orders))
        {
            var e = Arrival(c.Voyage);
            into.Add(e with { StartMs = c.EndMs, EndMs = c.EndMs, Lat = null, Lon = null, Data = e.Data with { PeakMs = c.EndMs, WarningMs = _rules.Flight.Craft?.Glow is { } glow ? c.Passage!.SeenFromMs(glow, _rules.NakedEyeMagnitude) : null, ShipYears = c.AboardYears, Type = c.End.Data.Type, DiameterM = SizeM(_rules.Flight.Capsule), CraterKm = PitKm(SizeM(_rules.Flight.Capsule), ImpactPhysics.HullKgM3, braked: true) } });
        }
        foreach (var v in _rules.Voyages)
            if (Plan(v) is { } voyage) into.Add(Arrival(voyage, v.Name, v.Lat, v.Lon));
    }

    /// <summary>A maior medida (m) de um objeto; nulo sem ele.</summary>
    public static double? SizeM(IReadOnlyList<DesignPart>? parts)
    {
        double most = 0;
        foreach (var p in parts ?? []) most = Math.Max(most, Math.Max(p.LengthMm, Math.Max(p.SpanY, p.SpanZ)) / 1000.0);
        return most > 0 ? most : null;
    }

    /// <summary>#904: a cova (km) que uma coisa deste tamanho abre neste planeta; nulo sem tamanho.</summary>
    public double? PitKm(double? sizeM, double? densityKgM3 = null, bool braked = false) =>
        sizeM is { } d ? ImpactPhysics.PitKm(d, densityKgM3 ?? _rules.Impacts.DensityKgM3, _world.World.GravityMs2, braked) : null;

    public Voyage? Plan(VoyageSpec v)
    {
        string to = v.To.Length == 0 ? _world.WorldBodyId : v.To;
        long depart = Day(v.DepartDay);
        return Target(v.From) is { } origin && Target(to) is { } destination
            ? new Voyage(v.Id, v.From, to, Exodus.At(origin.System, origin.Body, depart), Exodus.At(destination.System, destination.Body, depart), depart, v.AccelerationG, v.MaxVelocityC) : null;
    }

    public static string ArrivalId(string voyageId) => $"arrival-{voyageId}";

    /// <summary>A chegada de uma viagem como evento, com o lugar da queda (o pedido, ou o da semente para esta viagem).</summary>
    public CosmosEvent Arrival(Voyage voyage, string? name = null, double? lat = null, double? lon = null)
    {
        ulong rng = _world.Seed;
        foreach (char c in voyage.Id) rng = CosmosMath.Mix(rng, c);
        var (anyLat, anyLon) = Anywhere(ref rng);
        var from = Target(voyage.FromId);
        var (azimuth, altitude) = Entry(voyage.Id);
        return new CosmosEvent(ArrivalId(voyage.Id), CosmosEventKind.Arrival, voyage.ToId, voyage.ArriveMs, voyage.ArriveMs, lat ?? anyLat, lon ?? anyLon, voyage.DistanceLy,
            new CosmosEventData
            {
                PeakMs = voyage.ArriveMs,
                Name = name,
                SourceId = voyage.FromId,
                DepartMs = voyage.DepartMs,
                ShipYears = voyage.ShipYears,
                DistanceLy = voyage.DistanceLy,
                Civilization = from?.Body?.Civilization,
                EntryAzimuthDeg = azimuth,
                EntryAltitudeDeg = altitude,
            });
    }
}
