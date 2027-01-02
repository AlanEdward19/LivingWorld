using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Climate;

/// <summary>#1504: o pedaço do mapa com tempo próprio: chove e fica nublado mais do que em volta, e quem está na rua sente.</summary>
public sealed class WeatherPlace1504Tests
{
    private static readonly WeatherPlace Harbour = new() { X = 0, Y = 0, Width = 1, Depth = 1, WetDays = 1.7, Rain = 2.2 };

    private static (int Wet, double Mm, int Drought, int Heavy) Years(WeatherPlace? place)
    {
        var rules = WeatherRules.Default;
        var row = new WeatherRegionRow();
        var rng = new WorldRng(42);
        int wet = 0, drought = 0, heavy = 0;
        double mm = 0;
        for (int d = 0; d < 20 * 360; d++)
        {
            ulong shared = rng.DeriveState(d), local = rng.DeriveState(1_000_000 + d);
            WeatherGenerator.Step(rules, row, WeatherGenerator.Read(ref shared), WeatherGenerator.Read(ref local), d % 360 + 0.5, 30, 12, d == 0, place: place);
            if (row.Wet) wet++;
            mm += row.PrecipTenths / 10.0;
            if (row.PrecipTenths >= rules.HeavyRainMm * 10) heavy++;
            if (row.RainAvgTenths < rules.DroughtBelowRatio * row.NormalAvgTenths) drought++;
        }
        return (wet, mm, drought, heavy);
    }

    [Fact]
    public void It_rains_on_more_days_and_more_in_all_and_the_usual_rain_of_the_place_is_no_drought_and_no_flood()
    {
        var (plain, rainy) = (Years(null), Years(Harbour));
        Assert.InRange(rainy.Wet / (double)plain.Wet, 1.55, 1.85);
        Assert.InRange(rainy.Mm / plain.Mm, 1.95, 2.45);
        Assert.True(rainy.Heavy > plain.Heavy * 1.7, $"{rainy.Heavy} dias de chuva forte contra {plain.Heavy}");
        Assert.True(rainy.Drought <= plain.Drought, $"{rainy.Drought} dias de seca contra {plain.Drought}");
        Assert.Equal(plain, Years(new WeatherPlace { Width = 1, Depth = 1 })); // sem nada declarado, o dia é o mesmo
    }

    private static (WorldState World, WorldClock Clock) World(params WeatherPlace[] places) =>
        ScenarioRunner.Create(4, initialPopulation: 5, climateRules: ClimateRules.Default with { Enabled = true, Weather = WeatherRules.Default with { Places = places.Length == 0 ? null : places } });

    [Fact]
    public void Only_the_regions_inside_change_and_there_people_would_rather_stay_in()
    {
        var (plain, a) = World();
        var centre = plain.ActiveCities().First().Location;
        var cells = plain.Map.Regions.First(r => r.Cells.Contains(centre)).Cells;
        int inside = plain.Map.Regions.First(r => r.Cells.Contains(centre)).Id.Value;
        var (rainy, b) = World(Harbour with { X = cells.Min(c => c.X), Y = cells.Min(c => c.Y), Width = cells.Max(c => c.X) - cells.Min(c => c.X) + 1, Depth = cells.Max(c => c.Y) - cells.Min(c => c.Y) + 1 });
        double before = 0, after = 0;
        long cloudBefore = 0, cloudAfter = 0;
        for (int day = 0; day < 240; day++)
        {
            a.Run(plain, 24);
            b.Run(rainy, 24);
            before += WeatherNow.OutingDiscomfort(plain, centre);
            after += WeatherNow.OutingDiscomfort(rainy, centre);
            cloudBefore += WeatherNow.CloudPm(plain, WeatherNow.RowAt(plain, centre)!);
            cloudAfter += WeatherNow.CloudPm(rainy, WeatherNow.RowAt(rainy, centre)!);
            foreach (var row in plain.Weather!.Regions.Where(r => r.Region != inside))
                Assert.Equal((row.PrecipTenths, row.MeanCenti, row.SoilPm), (rainy.Weather!.Regions.First(r => r.Region == row.Region) is var other ? (other.PrecipTenths, other.MeanCenti, other.SoilPm) : default));
        }
        Assert.True(after > before * 1.4, $"{after:0} contra {before:0}");
        Assert.True(cloudAfter > cloudBefore * 1.2, $"{cloudAfter} contra {cloudBefore}");
        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(rainy));
        b.Run(rainy, 24 * 20);
        World(Harbour).Clock.Run(reopened, 24 * 20);
        Assert.Equal(WorldSnapshot.CanonicalHash(rainy), WorldSnapshot.CanonicalHash(reopened)); // reabre igual
    }

    [Theory]
    [InlineData("""{"X":0,"Y":0,"Width":0,"Depth":5}""", "Places[0].Width")]
    [InlineData("""{"X":0,"Y":0,"Width":5,"Depth":5,"WetDays":9}""", "Places[0].WetDays")]
    [InlineData("""{"X":0,"Y":0,"Width":5,"Depth":5,"Rain":0}""", "Places[0].Rain")]
    public void A_wrong_place_says_which_field(string place, string field)
    {
        var loaded = WorldRulesScenarioLoader.LoadClimate("{\"Climate\":{\"Enabled\":true,\"Weather\":{\"Places\":[" + place + "]}}}");
        Assert.False(loaded.IsSuccess);
        Assert.Contains(field, loaded.Error);
    }
}
