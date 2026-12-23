using LivingWorld.Domain.Cosmos;
using static LivingWorld.Tests.Unit.Cosmos.CosmosFixtures;

namespace LivingWorld.Tests.Unit.Cosmos;

/// <summary>#688: os eventos do céu por janela: datas reais (catálogo de eclipses da NASA), taxas publicadas e a janela como função pura.</summary>
public sealed class CosmosEventsTests
{
    private const long Hour = 3_600_000, Year = 31_557_600_000;

    private static long At(string utc) => (long)(DateTime.Parse(utc, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal) - Epoch).TotalMilliseconds;

    private static IReadOnlyList<CosmosEvent> Of(CosmosWorld w, CosmosEventKind kind, long from, long to) => w.Events.Window(from, to, k => k == kind);

    private static CosmosWorld With(Func<CosmosEventRules, CosmosEventRules> change, ulong seed = 1)
    {
        var rules = SolarRules();
        return CosmosFixtures.Of(rules with { Events = change(rules.Events) }, seed, SolarPlanet());
    }

    [Theory]
    [InlineData(CosmosEventKind.SolarEclipse, "2017-08-21 18:26")]
    [InlineData(CosmosEventKind.SolarEclipse, "2019-07-02 19:24")]
    [InlineData(CosmosEventKind.SolarEclipse, "2020-12-14 16:14")]
    [InlineData(CosmosEventKind.SolarEclipse, "2023-04-20 04:18")]
    [InlineData(CosmosEventKind.SolarEclipse, "2024-04-08 18:18")]
    [InlineData(CosmosEventKind.SolarEclipse, "2026-08-12 17:47")]
    [InlineData(CosmosEventKind.SolarEclipse, "2027-08-02 10:08")]
    [InlineData(CosmosEventKind.LunarEclipse, "2018-07-27 20:23")]
    [InlineData(CosmosEventKind.LunarEclipse, "2019-01-21 05:13")]
    [InlineData(CosmosEventKind.LunarEclipse, "2022-05-16 04:13")]
    [InlineData(CosmosEventKind.LunarEclipse, "2025-03-14 07:00")]
    public void Real_eclipses_fall_on_their_date_within_the_declared_tolerance(CosmosEventKind kind, string utc)
    {
        long at = At(utc);
        var found = Of(SolarWorld(), kind, at - 3 * Day, at + 3 * Day);
        var e = Assert.Single(found);
        Assert.True(Math.Abs(e.Data.PeakMs - at) <= Eclipses.ToleranceHours * Hour, $"{utc}: {(e.Data.PeakMs - at) / (double)Hour:0.0} h de diferença");
        Assert.InRange(e.EndMs - e.StartMs, Hour / 2, 7 * Hour);
        Assert.InRange(e.Data.PeakMs, e.StartMs, e.EndMs);
    }

    [Fact]
    public void Twenty_years_have_about_as_many_eclipses_as_the_catalog()
    {
        var w = SolarWorld();
        // 2001 a 2020 no catálogo da NASA: 44 solares e 46 lunares (com os penumbrais)
        Assert.InRange(Of(w, CosmosEventKind.SolarEclipse, At("2001-01-01"), At("2021-01-01")).Count, 40, 48);
        Assert.InRange(Of(w, CosmosEventKind.LunarEclipse, At("2001-01-01"), At("2021-01-01")).Count, 41, 51);
    }

    [Fact]
    public void The_shadow_point_is_where_the_eclipse_is_deepest()
    {
        var w = SolarWorld();
        foreach (var e in Of(w, CosmosEventKind.SolarEclipse, 0, 10 * Year).Where(e => e.Data.Type is "total" or "annular"))
        {
            var moon = w.Home.Find(e.Data.SourceId!)!;
            double there = Eclipses.CoveredAt(w.Home, w.World, moon, e.Lat!.Value, e.Lon!.Value, e.Data.PeakMs);
            Assert.Equal(e.Magnitude, there, 3);
            Assert.True(Eclipses.CoveredAt(w.Home, w.World, moon, -e.Lat.Value, e.Lon.Value + 180, e.Data.PeakMs) == 0, "do outro lado do mundo é noite");
        }
    }

    [Fact]
    public void Halley_returns_in_2061_and_its_dust_is_the_may_and_october_showers()
    {
        var w = SolarWorld();
        var halley = Assert.Single(Of(w, CosmosEventKind.Comet, At("2055-01-01"), At("2067-01-01")), e => e.Data.SourceId == "home_halley");
        Assert.InRange(halley.Data.PeakMs, At("2061-05-01"), At("2061-10-01"));
        Assert.True(halley.Magnitude < 3, $"magnitude {halley.Magnitude}");

        var showers = Of(w, CosmosEventKind.MeteorShower, At("2023-01-01"), At("2024-01-01"));
        // data do pico e taxa zenital publicadas pela IMO; a taxa sai só da distância entre as órbitas
        void Near(string comet, string date, double rate) =>
            Assert.Contains(showers, s => s.Data.SourceId == comet && Math.Abs(s.Data.PeakMs - At(date)) < 5 * Day && Math.Abs(s.Magnitude / rate - 1) < 0.25);
        Near("home_halley", "2023-05-07", 50); // Eta Aquáridas
        Near("home_halley", "2023-10-22", 20); // Oriônidas
        Near("home_swift-tuttle", "2023-08-13", 100); // Perseidas
        Assert.Contains(showers, s => s.Data.SourceId == "home_tempel-tuttle" && Math.Abs(s.Data.PeakMs - At("2023-11-18")) < 5 * Day); // Leônidas
        Assert.All(showers, s => Assert.Equal(1, Math.Sqrt(s.Data.Radiant!.Sum(v => v * v)), 9));
    }

    [Fact]
    public void Rare_events_follow_the_published_rates()
    {
        var w = With(e => e with { Ends = e.Ends with { PerCentury = 0 } }, seed: 7);
        const int Years = 20_000;
        var impacts = Of(w, CosmosEventKind.Impact, 0, Years * Year);
        // Brown et al. 2002: 3,7·E^−0,9 por ano; ≥ 10 kt = 0,466 por ano, ≥ 1 Mt = 0,0074
        Assert.InRange(impacts.Count / (double)Years, 0.466 * 0.95, 0.466 * 1.05);
        Assert.InRange(impacts.Count(i => i.Magnitude >= 1) / (double)Years, 0.0074 * 0.8, 0.0074 * 1.2);
        // Riley 2012: 12% de chance por década de Dst ≤ −850 nT → 0,0128 por ano
        var storms = Of(w, CosmosEventKind.SolarStorm, 0, Years * Year);
        Assert.InRange(storms.Count(s => s.Magnitude >= 850) / (double)Years, 0.0128 * 0.8, 0.0128 * 1.2);
        Assert.InRange(Of(w, CosmosEventKind.Supernova, 0, Years * Year).Count, 20, 200); // a olho nu: 5 a 10 nos últimos mil anos
        Assert.InRange(impacts.Average(i => i.Lat!.Value), -3, 3);
    }

    [Fact]
    public void A_window_is_the_sum_of_its_parts_and_the_same_every_time()
    {
        var a = With(e => e with { Impacts = e.Impacts with { MinEnergyMt = 0.001 }, Storms = e.Storms with { MinNt = 100 } }, seed: 3);
        var whole = a.Events.Window(0, 20 * Year);
        var parts = new Dictionary<string, CosmosEvent>();
        for (long t = 0; t < 20 * Year; t += Year / 3)
            foreach (var e in a.Events.Window(t, Math.Min(20 * Year, t + Year / 3))) parts[e.Id] = e;
        Assert.Equal(whole.Select(e => e.Id).Order(), parts.Keys.Order());
        foreach (var e in whole)
        {
            var again = parts[e.Id];
            Assert.Equal((e.StartMs, e.EndMs, e.Magnitude, e.Lat, e.Lon, e.Data.PeakMs), (again.StartMs, again.EndMs, again.Magnitude, again.Lat, again.Lon, again.Data.PeakMs));
        }
        Assert.Equal(whole.Count, whole.Select(e => e.Id).Distinct().Count());
        Assert.Equal(whole.OrderBy(e => e.StartMs).Select(e => e.StartMs), whole.Select(e => e.StartMs));
        Assert.NotEqual(whole.Where(e => e.Kind == CosmosEventKind.Impact).Select(e => e.StartMs),
            With(e => e with { Impacts = e.Impacts with { MinEnergyMt = 0.001 } }, seed: 4).Events.Window(0, 20 * Year).Where(e => e.Kind == CosmosEventKind.Impact).Select(e => e.StartMs));
    }

    [Fact]
    public void Declared_impact_gets_energy_crater_and_cooling_from_its_size()
    {
        ImpactSpec Rock(string id, double meters, double speed = 20) => new() { Id = id, AtDay = 100.5, Lat = 21.3, Lon = -89.5, DiameterM = meters, VelocityKmS = speed, DensityKgM3 = 2600, WarningDays = 40 };
        var w = With(e => e with { Impacts = e.Impacts with { PerYearAbove1Kt = 0, Declared = [Rock("big", 11_000), Rock("small", 19)] } });
        var found = Of(w, CosmosEventKind.Impact, 100 * Day, 101 * Day);
        var big = found.Single(i => i.Id == "impact-big");
        Assert.Equal((long)(100.5 * Day), big.StartMs);
        Assert.Equal(big.StartMs - 40 * Day, big.Data.WarningMs);
        Assert.Equal((21.3, -89.5), (big.Lat!.Value, big.Lon!.Value));
        Assert.InRange(big.Magnitude, 5e7, 1.5e8); // 10^8 Mt, a escala de Chicxulub
        Assert.InRange(big.Data.CraterKm!.Value, 120, 220); // Chicxulub: ~180 km
        Assert.InRange(big.Data.CoolingC!.Value, 20, 27);
        var small = found.Single(i => i.Id == "impact-small"); // 19 m, como em 2013
        Assert.Equal("airburst", small.Data.Type);
        Assert.InRange(small.Magnitude, 0.3, 0.6); // 440 kt publicados
        Assert.Null(small.Data.CoolingC);
    }

    [Fact]
    public void Blast_falls_with_distance_like_the_published_curve()
    {
        // 1 kt na superfície: 75 kPa a 290 m é o ponto de cruzamento de Collins et al. 2005 (eq. 54): p = 75/4·(1+3) = 75
        Assert.Equal(75, ImpactPhysics.PressureKPa(0.001, 0.29), 6);
        Assert.Equal(75, ImpactPhysics.PressureKPa(1, 2.9), 6); // escala com a raiz cúbica
        Assert.True(ImpactPhysics.PressureKPa(1, 30) < ImpactPhysics.PressureKPa(1, 10));
        Assert.Equal(0, ImpactPhysics.HeatKJ(new ImpactEffectRules(), 1, 3000, 6371)); // atrás do horizonte
    }
}
