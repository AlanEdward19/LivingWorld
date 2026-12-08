using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Tectonics;

/// <summary>#310 (ADR-0064): deriva o mapa global da tectônica (<see cref="TectonicMap"/>) das placas. Ordem: placas (sorteadas
/// ou declaradas) → célula de cada placa (Voronoi esférico com borda deformada por ruído) → limites (velocidade relativa:
/// convergente, divergente ou transformante) → crosta continental (núcleo no centro das placas continentais, área pela fração) →
/// idade do fundo oceânico pela distância à dorsal → relevo (margem, interior, colisão, arco, fossa, rifte, ponto quente) →
/// forma, rocha, vulcão e sismo. Puro e determinístico pela semente (fluxo derivado, não toca o sorteio do mapa local).</summary>
public static partial class PlanetTectonics
{
    /// <summary>Chave do fluxo derivado da semente do mapa.</summary>
    public const long StreamKey = 0x7EC7_0310;

    private enum Role : byte { None, Collision, Overriding, Subducting }

    public static TectonicMap Generate(TectonicsRules rules, double radiusKm, ulong seed)
    {
        var rng = new WorldRng(seed).Derive(StreamKey);
        var grid = new SphereGrid(rules.GridLongitudeCells, rules.GridLatitudeCells, radiusKm);
        int n = grid.Count;
        var plates = MakePlates(rules, rng);
        var hotspots = new (double X, double Y, double Z)[rules.HotspotCount];
        for (int h = 0; h < hotspots.Length; h++) hotspots[h] = RandomPoint(rng);

        // célula → placa: o centro mais perto, com a borda deformada pelo ruído de cada placa
        var plate = new int[n];
        var plateNoise = new ulong[plates.Count];
        for (int k = 0; k < plates.Count; k++) plateNoise[k] = rng.DeriveState(100 + k);
        for (int i = 0; i < n; i++)
        {
            int best = 0; double bestScore = double.NegativeInfinity;
            for (int k = 0; k < plates.Count; k++)
            {
                var p = plates[k];
                double near = grid.Dot(i, p.Cx, p.Cy, p.Cz)
                    + (rules.BoundaryWarp > 0 ? rules.BoundaryWarp * grid.Noise(i, plateNoise[k], rules.NoiseScaleKm) : 0);
                if (near > bestScore) { bestScore = near; best = k; }
            }
            plate[i] = best;
        }

        // limites: em cada célula, o vizinho de outra placa com a maior velocidade relativa
        var boundary = new PlateBoundary[n];
        var rate = new double[n];
        var closing = new double[n];
        var partner = new int[n];
        var halfEdge = new double[n];
        Array.Fill(partner, -1);
        Span<int> nb = stackalloc int[8];
        for (int i = 0; i < n; i++)
        {
            int count = grid.Neighbors(i, nb, diagonals: false);
            for (int k = 0; k < count; k++)
            {
                int j = nb[k];
                if (plate[j] == plate[i]) continue;
                var (speed, normal, tangential) = Relative(grid, plates[plate[i]], plates[plate[j]], i, j);
                if (speed <= rate[i] || speed <= 1e-9) continue;
                rate[i] = speed; partner[i] = j; halfEdge[i] = grid.EdgeKm(i, j) / 2; closing[i] = -normal;
                boundary[i] = Math.Abs(normal) >= tangential
                    ? (normal < 0 ? PlateBoundary.Convergent : PlateBoundary.Divergent) : PlateBoundary.Transform;
            }
        }

        // crosta continental: só nas placas continentais, do núcleo para fora até a fração da área
        var continental = new bool[n];
        var score = new double[n];
        ulong coastNoise = rng.DeriveState(1);
        double threshold = double.PositiveInfinity, maxScore = double.NegativeInfinity;
        if (rules.ContinentalFraction > 0)
        {
            var candidates = new List<int>();
            for (int i = 0; i < n; i++)
            {
                var p = plates[plate[i]];
                if (!p.Continental) { score[i] = double.NegativeInfinity; continue; }
                score[i] = grid.Dot(i, p.Cx, p.Cy, p.Cz) + rules.CoastWarp * grid.Noise(i, coastNoise, rules.NoiseScaleKm);
                candidates.Add(i);
                maxScore = Math.Max(maxScore, score[i]);
            }
            candidates.Sort((a, b) => score[a] != score[b] ? score[b].CompareTo(score[a]) : a.CompareTo(b));
            double total = 0, target, area = 0;
            for (int i = 0; i < n; i++) total += grid.CellAreaKm2(i);
            target = total * rules.ContinentalFraction;
            foreach (int i in candidates)
            {
                if (area >= target) break;
                area += grid.CellAreaKm2(i);
                continental[i] = true;
                threshold = score[i];
            }
        }

        // distâncias: da margem para dentro do continente; da dorsal (mesma placa); do limite convergente (mesma placa); de
        // qualquer limite (sismo)
        var marginSources = new List<(int, double, int)>();
        for (int i = 0; i < n; i++)
        {
            if (!continental[i]) continue;
            int count = grid.Neighbors(i, nb);
            double d0 = double.PositiveInfinity;
            for (int k = 0; k < count; k++) if (!continental[nb[k]]) d0 = Math.Min(d0, grid.EdgeKm(i, nb[k]) / 2);
            if (d0 < double.PositiveInfinity) marginSources.Add((i, d0, i));
        }
        var (marginDist, _) = grid.Distance(marginSources, double.PositiveInfinity, (_, c) => continental[c]);
        Func<int, int, bool> samePlate = (s, c) => plate[s] == plate[c];
        var (divDist, divSrc) = grid.Distance(Sources(boundary, halfEdge, PlateBoundary.Divergent), double.PositiveInfinity, samePlate);
        double convReach = Math.Max(Math.Max(rules.CollisionHalfWidthKm, rules.ArcHalfWidthKm), Math.Max(rules.TrenchHalfWidthKm, rules.ArcMaxKm));
        var (convDist, convSrc) = grid.Distance(Sources(boundary, halfEdge, PlateBoundary.Convergent), convReach, samePlate);
        var (seisDist, seisSrc) = grid.Distance(Sources(boundary, halfEdge, null), rules.SeismicBeltKm);

        // idade do fundo oceânico: distância à dorsal da própria placa ÷ meia taxa de abertura (1 cm/ano = 10 km/Ma)
        var age = new double[n];
        for (int i = 0; i < n; i++)
        {
            int s = divSrc[i];
            double opening = s >= 0 ? -closing[s] : 0;
            age[i] = s >= 0 && opening > 0
                ? Math.Min(rules.MaxOceanAgeMyr, divDist[i] / (opening / 2 * 10)) : rules.MaxOceanAgeMyr;
        }

        var elevation = new double[n];
        var landform = new Landform[n];
        var rock = new RockType[n];
        var rockAge = new double[n];
        var volcanic = new bool[n];
        var seismicity = new double[n];
        ulong reliefNoise = rng.DeriveState(2);
        double seismicScale = Math.Max(1, rules.MaxPlateSpeedCmPerYear);
        double floor = -(rules.MaxOceanDepthM + rules.TrenchDepthM);
        for (int i = 0; i < n; i++)
        {
            double e;
            if (continental[i])
            {
                double ramp = Math.Min(1, marginDist[i] / rules.MarginWidthKm);
                e = -rules.ShelfDepthM + (rules.ContinentElevationM + rules.ShelfDepthM) * ramp
                    + rules.InteriorReliefM * grid.Noise(i, reliefNoise, rules.NoiseScaleKm / 2);
            }
            else e = -Math.Min(rules.MaxOceanDepthM, rules.RidgeDepthM + rules.SubsidenceMPerSqrtMyr * Math.Sqrt(age[i]));

            double collision = 0, arc = 0;
            bool trench = false, arcVolcano = false, rift = false, hotspot = false;
            int cs = convSrc[i];
            if (cs >= 0 && closing[cs] > 0)
            {
                double d = convDist[i], r = closing[cs];
                switch (RoleOf(cs, partner[cs], continental, age))
                {
                    case Role.Collision:
                        collision = rules.CollisionUpliftMPerCmPerYear * r * SphereGrid.Falloff(d, rules.CollisionHalfWidthKm);
                        break;
                    case Role.Overriding:
                        arc = rules.ArcUpliftMPerCmPerYear * r * SphereGrid.Falloff(d, rules.ArcHalfWidthKm);
                        arcVolcano = d >= rules.ArcGapKm && d <= rules.ArcMaxKm;
                        break;
                    case Role.Subducting when d < rules.TrenchHalfWidthKm:
                        e -= rules.TrenchDepthM * SphereGrid.Falloff(d, rules.TrenchHalfWidthKm);
                        trench = true;
                        break;
                }
            }
            e += collision + arc;
            int ds = divSrc[i];
            if (continental[i] && ds >= 0 && continental[ds] && closing[ds] < 0 && divDist[i] < rules.RiftHalfWidthKm)
            {
                e -= rules.RiftDepthM * SphereGrid.Falloff(divDist[i], rules.RiftHalfWidthKm);
                rift = true;
            }
            foreach (var (hx, hy, hz) in hotspots)
            {
                double dx = grid.X[i] - hx, dy = grid.Y[i] - hy, dz = grid.Z[i] - hz;
                double d = Math.Sqrt(dx * dx + dy * dy + dz * dz) * radiusKm;
                if (d >= rules.HotspotRadiusKm) continue;
                e += rules.HotspotUpliftM * SphereGrid.Falloff(d, rules.HotspotRadiusKm);
                hotspot = true;
            }
            elevation[i] = Math.Clamp(e, floor, rules.MaxElevationM);

            bool ridge = !continental[i] && ds >= 0 && age[i] <= rules.RidgeMaxAgeMyr;
            volcanic[i] = arcVolcano || rift || hotspot || ridge;
            bool mountains = collision + arc >= rules.MountainUpliftM;
            landform[i] = hotspot ? Landform.Hotspot : trench ? Landform.Trench : arcVolcano ? Landform.VolcanicArc
                : mountains ? Landform.MountainBelt : rift ? Landform.Rift : ridge ? Landform.MidOceanRidge
                : !continental[i] ? Landform.OceanBasin : elevation[i] <= 0 ? Landform.ContinentalShelf : Landform.Lowland;
            rock[i] = volcanic[i] || !continental[i] ? RockType.Igneous : mountains ? RockType.Metamorphic : RockType.Sedimentary;
            double core = maxScore > threshold ? Math.Clamp((score[i] - threshold) / (maxScore - threshold), 0, 1) : 1;
            rockAge[i] = !continental[i] ? age[i] : volcanic[i] ? 0 : rules.CratonAgeMyr * core; // fundo: a idade da crosta; vulcão em terra: ativo

            int ss = seisSrc[i];
            if (ss >= 0)
            {
                double weight = boundary[ss] == PlateBoundary.Divergent ? rules.DivergentSeismicShare : 1;
                seismicity[i] = weight * Math.Min(1, rate[ss] / seismicScale) * SphereGrid.Falloff(seisDist[i], rules.SeismicBeltKm);
            }
        }

        var areas = new double[plates.Count];
        for (int i = 0; i < n; i++) areas[plate[i]] += grid.CellAreaKm2(i);
        var plateList = plates.Select((p, k) => new TectonicPlate(k, p.Cx, p.Cy, p.Cz, p.Wx, p.Wy, p.Wz, p.Continental, areas[k])).ToArray();
        return new TectonicMap(grid.Width, grid.Height, radiusKm, plateList, hotspots, plate, continental, elevation, boundary, rate,
            landform, rock, rockAge, volcanic, seismicity);
    }

    /// <summary>Quem desce e quem sobe no limite convergente: continente × continente colide; oceano desce sob continente;
    /// entre oceanos desce o mais velho (mais denso; empate: o de índice menor).</summary>
    private static Role RoleOf(int self, int other, bool[] continental, double[] age)
    {
        if (continental[self] && continental[other]) return Role.Collision;
        if (continental[self]) return Role.Overriding;
        if (continental[other]) return Role.Subducting;
        if (age[self] != age[other]) return age[self] > age[other] ? Role.Subducting : Role.Overriding;
        return self < other ? Role.Subducting : Role.Overriding;
    }

    private static IEnumerable<(int, double, int)> Sources(PlateBoundary[] boundary, double[] halfEdge, PlateBoundary? kind)
    {
        for (int i = 0; i < boundary.Length; i++)
            if (boundary[i] != PlateBoundary.None && (kind is null || boundary[i] == kind)) yield return (i, halfEdge[i], i);
    }

    /// <summary>Velocidade de <paramref name="b"/> em relação a <paramref name="a"/> no ponto da célula i (cm/ano): módulo,
    /// componente na direção de i para j (positiva = afastando) e componente ao longo do limite.</summary>
    private static (double Speed, double Normal, double Tangential) Relative(SphereGrid g, Plate a, Plate b, int i, int j)
    {
        double px = g.X[i], py = g.Y[i], pz = g.Z[i];
        double wx = b.Wx - a.Wx, wy = b.Wy - a.Wy, wz = b.Wz - a.Wz;
        double vx = wy * pz - wz * py, vy = wz * px - wx * pz, vz = wx * py - wy * px;
        double dx = g.X[j] - px, dy = g.Y[j] - py, dz = g.Z[j] - pz;
        double radial = dx * px + dy * py + dz * pz;
        dx -= radial * px; dy -= radial * py; dz -= radial * pz;
        double len = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        double normal = (vx * dx + vy * dy + vz * dz) / len;
        double speed = Math.Sqrt(vx * vx + vy * vy + vz * vz);
        double tangential = Math.Sqrt(Math.Max(0, speed * speed - normal * normal));
        return (speed, normal, tangential);
    }

    private sealed record Plate(double Cx, double Cy, double Cz, double Wx, double Wy, double Wz, bool Continental);

    private static List<Plate> MakePlates(TectonicsRules rules, WorldRng rng)
    {
        var list = new List<Plate>();
        if (rules.Plates is { } declared)
        {
            foreach (var p in declared)
                list.Add(Build(p.CenterLatDeg / 360.0, p.CenterLonDeg / 360.0, p.SpeedCmPerYear, p.HeadingDeg / 360.0, p.Continental));
            return list;
        }
        int continentalPlates = rules.ContinentalFraction > 0
            ? Math.Max(1, (int)Math.Round(rules.PlateCount * rules.ContinentalPlateFraction, MidpointRounding.AwayFromZero)) : 0;
        for (int k = 0; k < rules.PlateCount; k++)
        {
            double z = 2 * rng.NextDouble() - 1, lonTurns = rng.NextDouble() - 0.5;
            double speed = rules.MinPlateSpeedCmPerYear + (rules.MaxPlateSpeedCmPerYear - rules.MinPlateSpeedCmPerYear) * rng.NextDouble();
            double heading = rng.NextDouble();
            list.Add(Build(LatTurns(z), lonTurns, speed, heading, k < continentalPlates));
        }
        return list;
    }

    /// <summary>Placa pelo centro (latitude e longitude em voltas) e velocidade no centro: ω = centro × v.</summary>
    private static Plate Build(double latTurns, double lonTurns, double speed, double headingTurns, bool continental)
    {
        double cosLat = DeterministicMath.CosTurns(latTurns), sinLat = DeterministicMath.SinTurns(latTurns);
        double cosLon = DeterministicMath.CosTurns(lonTurns), sinLon = DeterministicMath.SinTurns(lonTurns);
        double cx = cosLat * cosLon, cy = cosLat * sinLon, cz = sinLat;
        double north = speed * DeterministicMath.CosTurns(headingTurns), east = speed * DeterministicMath.SinTurns(headingTurns);
        double vx = north * (-sinLat * cosLon) + east * -sinLon;
        double vy = north * (-sinLat * sinLon) + east * cosLon;
        double vz = north * cosLat;
        return new Plate(cx, cy, cz, cy * vz - cz * vy, cz * vx - cx * vz, cx * vy - cy * vx, continental);
    }

    /// <summary>Latitude (voltas) do ponto de altura z na esfera unitária: arco-seno por bisseção (só seno determinístico).</summary>
    private static double LatTurns(double z)
    {
        double lo = -0.25, hi = 0.25;
        for (int i = 0; i < 50; i++)
        {
            double mid = (lo + hi) / 2;
            if (DeterministicMath.SinTurns(mid) < z) lo = mid; else hi = mid;
        }
        return (lo + hi) / 2;
    }

    private static (double X, double Y, double Z) RandomPoint(WorldRng rng)
    {
        double z = 2 * rng.NextDouble() - 1, lonTurns = rng.NextDouble();
        double r = Math.Sqrt(Math.Max(0, 1 - z * z));
        return (r * DeterministicMath.CosTurns(lonTurns), r * DeterministicMath.SinTurns(lonTurns), z);
    }
}
