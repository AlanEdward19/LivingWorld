using LivingWorld.Domain.Tectonics;

namespace LivingWorld.Tests.Unit.Geography.Tectonics;

/// <summary>#310 (ADR-0064): placas por semente ou declaradas → relevo de continente, terra e mar, vulcão e sismo só onde a
/// tectônica diz. Os controles com duas placas declaradas (centros em −90° e +90° na linha do equador; limites em 0° e 180°)
/// isolam cada caso: convergência levanta, divergência abre, sem placa vizinha nada acontece.</summary>
public sealed class PlanetTectonicsTests
{
    private const double EarthKm = 6371;
    private const int Equator = 45;      // linha logo ao sul do equador (lat −1°) na grade 180 × 90
    private const int WestOfZero = 89;   // lon −1°: lado da placa A no limite de 0°
    private const int EastOfZero = 90;   // lon +1°: lado da placa B

    private static readonly TectonicsRules Clean = TectonicsRules.Earth with { HotspotCount = 0, BoundaryWarp = 0, InteriorReliefM = 0 };

    /// <summary>A em −90°, B em +90°; <paramref name="headingA"/> 90 = leste (as duas se encontram em 0° e se afastam em 180°).</summary>
    private static TectonicsRules TwoPlates(bool continentalA, bool continentalB, double fraction, double speed = 2, double headingA = 90) =>
        Clean with
        {
            ContinentalFraction = fraction,
            Plates =
            [
                new PlateRules { CenterLonDeg = -90, SpeedCmPerYear = speed, HeadingDeg = headingA, Continental = continentalA },
                new PlateRules { CenterLonDeg = 90, SpeedCmPerYear = speed, HeadingDeg = headingA + 180, Continental = continentalB },
            ],
        };

    private static int At(TectonicMap map, int col, int row = Equator) => row * map.Width + col;

    [Fact]
    public void One_plate_has_no_boundary_mountain_belt_volcano_or_quake_while_twelve_plates_do()
    {
        var single = PlanetTectonics.Generate(Clean with { PlateCount = 1 }, EarthKm, 42);
        var earth = PlanetTectonics.Generate(TectonicsRules.Earth, EarthKm, 42);

        var cells = Enumerable.Range(0, single.CellCount).ToList();
        Assert.All(cells, i => Assert.Equal(PlateBoundary.None, single.BoundaryAt(i)));
        Assert.All(cells, i => Assert.Contains(single.LandformAt(i), new[] { Landform.OceanBasin, Landform.ContinentalShelf, Landform.Lowland }));
        Assert.DoesNotContain(cells, single.IsVolcanic);
        Assert.All(cells, i => Assert.Equal(0, single.Seismicity(i)));
        Assert.True(cells.Max(single.ElevationM) <= Clean.ContinentElevationM, "sem limite de placa, nada sobe acima do continente");

        // controle: o mesmo motor com 12 placas tem cordilheira, arco, vulcão e sismo (a asserção acima mede alguma coisa)
        Assert.Contains(cells, i => earth.LandformAt(i) == Landform.MountainBelt);
        Assert.Contains(cells, i => earth.LandformAt(i) == Landform.VolcanicArc);
        Assert.Contains(cells, earth.IsVolcanic);
        Assert.Contains(cells, i => earth.Seismicity(i) > 0);
        Assert.True(cells.Max(earth.ElevationM) > 4000);
    }

    [Fact]
    public void Converging_continents_raise_a_mountain_belt_and_diverging_ones_open_a_rift()
    {
        var map = PlanetTectonics.Generate(TwoPlates(true, true, 1), EarthKm, 1);
        foreach (int col in new[] { WestOfZero, EastOfZero })
        {
            int i = At(map, col);
            Assert.Equal(PlateBoundary.Convergent, map.BoundaryAt(i));
            Assert.Equal(Landform.MountainBelt, map.LandformAt(i));
            Assert.Equal(RockType.Metamorphic, map.RockAt(i));
            Assert.False(map.IsVolcanic(i), "colisão de continentes não faz arco vulcânico");
            Assert.True(map.ElevationM(i) > Clean.ContinentElevationM + 2000, $"col {col}: {map.ElevationM(i)} m");
        }
        Assert.Equal(Clean.ContinentElevationM, map.ElevationM(At(map, 45)), 6); // longe do limite: o continente, sem ruído
        foreach (int col in new[] { 0, 179 })
        {
            int i = At(map, col);
            Assert.Equal(PlateBoundary.Divergent, map.BoundaryAt(i));
            Assert.Equal(Landform.Rift, map.LandformAt(i));
            Assert.True(map.IsVolcanic(i));
            Assert.True(map.ElevationM(i) < Clean.ContinentElevationM);
        }

        // controle: as mesmas placas andando ao contrário trocam os lados (rifte em 0°, cordilheira em 180°)
        var reversed = PlanetTectonics.Generate(TwoPlates(true, true, 1, headingA: 270), EarthKm, 1);
        Assert.Equal(Landform.Rift, reversed.LandformAt(At(reversed, WestOfZero)));
        Assert.Equal(Landform.MountainBelt, reversed.LandformAt(At(reversed, 0)));
    }

    [Fact]
    public void Faster_convergence_raises_higher_mountains()
    {
        double Peak(double speed)
        {
            var map = PlanetTectonics.Generate(TwoPlates(true, true, 1, speed), EarthKm, 1);
            return map.ElevationM(At(map, WestOfZero));
        }
        Assert.True(Peak(2) > Peak(1) + 500, $"2 cm/ano {Peak(2)} × 1 cm/ano {Peak(1)}");
        Assert.Equal(Clean.ContinentElevationM, Peak(0), 6);
    }

    [Fact]
    public void Ocean_sinks_under_continent_with_a_trench_and_a_volcanic_arc_on_the_continent()
    {
        var map = PlanetTectonics.Generate(TwoPlates(true, false, 0.6), EarthKm, 1);
        int arc = At(map, WestOfZero), trench = At(map, EastOfZero), basin = At(map, 135);
        Assert.True(map.IsContinental(arc));
        Assert.False(map.IsContinental(trench));
        Assert.Equal(Landform.VolcanicArc, map.LandformAt(arc));
        Assert.True(map.IsVolcanic(arc));
        Assert.True(map.ElevationM(arc) > Clean.ContinentElevationM + 1000);
        Assert.Equal(Landform.Trench, map.LandformAt(trench));
        Assert.False(map.IsVolcanic(trench), "o vulcão fica na placa de cima, não na fossa");
        Assert.True(map.ElevationM(trench) < map.ElevationM(basin) - 1000, $"fossa {map.ElevationM(trench)} × fundo {map.ElevationM(basin)}");
    }

    [Fact]
    public void Spreading_ocean_is_young_and_shallow_at_the_ridge_and_deepens_with_the_square_root_of_age()
    {
        var map = PlanetTectonics.Generate(TwoPlates(false, false, 0, headingA: 270), EarthKm, 1);
        int ridge = At(map, EastOfZero);
        Assert.Equal(PlateBoundary.Divergent, map.BoundaryAt(ridge));
        Assert.Equal(Landform.MidOceanRidge, map.LandformAt(ridge));
        Assert.True(map.IsVolcanic(ridge));
        Assert.True(map.RockAgeMyr(ridge) <= Clean.RidgeMaxAgeMyr);
        for (int col = EastOfZero; col < EastOfZero + 8; col++) // até ~100 Ma, antes do teto de profundidade
        {
            int here = At(map, col), next = At(map, col + 1);
            Assert.True(map.RockAgeMyr(next) > map.RockAgeMyr(here), $"col {col}: idade não cresce");
            Assert.True(map.ElevationM(next) < map.ElevationM(here), $"col {col}: fundo não afunda");
            Assert.Equal(-(Clean.RidgeDepthM + Clean.SubsidenceMPerSqrtMyr * Math.Sqrt(map.RockAgeMyr(here))), map.ElevationM(here), 6);
        }
        // 4 cm/ano de abertura = 20 km/Ma de cada lado: a célula a ~111 km tem ~5,6 Ma
        Assert.Equal(111.2 / 20, map.RockAgeMyr(ridge), 1);
    }

    [Theory]
    [InlineData(42UL)]
    [InlineData(7UL)]
    [InlineData(1234UL)]
    public void Mountains_volcanoes_and_quakes_sit_only_where_the_plates_say(ulong seed)
    {
        var rules = TectonicsRules.Earth;
        var map = PlanetTectonics.Generate(rules, EarthKm, seed);
        var vectors = Enumerable.Range(0, map.CellCount).Select(map.UnitVector).ToArray();
        int[] boundaries = Enumerable.Range(0, map.CellCount).Where(i => map.BoundaryAt(i) != PlateBoundary.None).ToArray();
        int[] convergent = boundaries.Where(i => map.BoundaryAt(i) == PlateBoundary.Convergent).ToArray();
        double Km((double X, double Y, double Z) a, (double X, double Y, double Z) b) =>
            Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z)) * EarthKm;
        bool Near(int i, int[] set, double km) => set.Any(j => Km(vectors[i], vectors[j]) <= km);
        double belt = Math.Max(rules.CollisionHalfWidthKm, rules.ArcHalfWidthKm);

        for (int i = 0; i < map.CellCount; i++)
        {
            if (map.LandformAt(i) is Landform.MountainBelt or Landform.VolcanicArc or Landform.Trench)
                Assert.True(Near(i, convergent, belt), $"célula {i}: {map.LandformAt(i)} longe de limite convergente");
            if (map.Seismicity(i) > 0)
                Assert.True(Near(i, boundaries, rules.SeismicBeltKm), $"célula {i}: sismo longe de limite de placa");
            if (map.IsVolcanic(i))
                Assert.True(Near(i, boundaries, 1000) || map.Hotspots.Any(h => Km(vectors[i], h) < rules.HotspotRadiusKm),
                    $"célula {i}: vulcão no meio da placa, sem ponto quente");
        }
        Assert.Contains(Enumerable.Range(0, map.CellCount), map.IsVolcanic);
    }

    [Theory]
    [InlineData(42UL)]
    [InlineData(7UL)]
    [InlineData(1234UL)]
    public void Continental_crust_takes_the_declared_share_and_land_is_near_the_earth(ulong seed)
    {
        var map = PlanetTectonics.Generate(TectonicsRules.Earth, EarthKm, seed);
        double continental = 0, all = 0;
        for (int i = 0; i < map.CellCount; i++)
        {
            double w = Math.Cos((map.LatitudeOf(i / map.Width)) * Math.PI / 180);
            all += w;
            if (map.IsContinental(i)) continental += w;
        }
        Assert.Equal(TectonicsRules.Earth.ContinentalFraction, continental / all, 2);
        Assert.InRange(map.LandFraction(), 0.25, 0.42); // Terra: 0,29
        Assert.Contains(Enumerable.Range(0, map.CellCount), i => map.LandformAt(i) == Landform.ContinentalShelf);
    }

    [Fact]
    public void Same_seed_same_planet_other_seed_other_planet_and_the_snapshot_holds()
    {
        var a = PlanetTectonics.Generate(TectonicsRules.Earth, EarthKm, 42);
        var b = PlanetTectonics.Generate(TectonicsRules.Earth, EarthKm, 42);
        var c = PlanetTectonics.Generate(TectonicsRules.Earth, EarthKm, 43);
        Assert.Equal(a.ContentHash(), b.ContentHash());
        Assert.NotEqual(a.ContentHash(), c.ContentHash());
        // snapshot: só +−×÷, raiz e o cosseno determinístico; o mesmo número em qualquer CPU e sistema (AD-108)
        Assert.Equal(GoldenSeed42, a.ContentHash());
    }

    private const ulong GoldenSeed42 = 13737479735780425655UL;

    [Fact]
    public void Planet_radius_sets_how_many_cells_a_belt_spans()
    {
        int Seismic(double radius)
        {
            var map = PlanetTectonics.Generate(TectonicsRules.Earth, radius, 42);
            return Enumerable.Range(0, map.CellCount).Count(i => map.Seismicity(i) > 0);
        }
        Assert.True(Seismic(3390) > Seismic(EarthKm) * 1.3, "faixa de 400 km cobre mais células num planeta menor");
    }

    [Theory]
    [InlineData("PlateCount", "PlateCount: fora")]
    [InlineData("ContinentalFraction", "ContinentalFraction: fora")]
    [InlineData("MaxPlateSpeedCmPerYear", "MinPlateSpeedCmPerYear/MaxPlateSpeedCmPerYear")]
    [InlineData("Grid", "GridLongitudeCells")]
    [InlineData("Plates", "Plates: ContinentalFraction > 0 sem placa continental")]
    [InlineData("AltitudeStepM", "AltitudeStepM: fora")]
    public void Out_of_range_data_names_the_field(string field, string expected)
    {
        var rules = field switch
        {
            "PlateCount" => TectonicsRules.Earth with { PlateCount = 0 },
            "ContinentalFraction" => TectonicsRules.Earth with { ContinentalFraction = 1.5 },
            "MaxPlateSpeedCmPerYear" => TectonicsRules.Earth with { MaxPlateSpeedCmPerYear = 50 },
            "Grid" => TectonicsRules.Earth with { GridLongitudeCells = 4 },
            "Plates" => TwoPlates(false, false, 0.4),
            _ => TectonicsRules.Earth with { AltitudeStepM = 0 },
        };
        Assert.StartsWith(expected, PlanetTectonics.Validate(rules));
        Assert.Null(PlanetTectonics.Validate(TectonicsRules.Earth));
    }
}
