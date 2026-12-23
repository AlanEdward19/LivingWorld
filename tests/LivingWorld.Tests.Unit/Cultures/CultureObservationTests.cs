using LivingWorld.Domain.Cultures;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cultures;
using LivingWorld.Simulation.Observation;
using static LivingWorld.Tests.Unit.Cultures.CultureWorlds;

namespace LivingWorld.Tests.Unit.Cultures;

/// <summary>#115: ler a cultura (rota e observatório) mostra o perfil, a cultura da maioria e a distância, e não muda o mundo.</summary>
public class CultureObservationTests
{
    private static (WorldState World, string A, string B) TwoPeoples()
    {
        var world = Empty(1, CultureRules.Medieval.With((1, "coletivismo", 90), (2, "coletivismo", 10)));
        var (a, b) = (AddCity(world, 2, 2), AddCity(world, 8, 8));
        // começam em 90 e 10; num ano de contato já se aproximam um pouco
        for (int i = 0; i < 5; i++) { AddPerson(world, a, 30, 1); AddPerson(world, b, 30, 2); }
        Years(world, 1);
        return (world, a.Id.ToString(), b.Id.ToString());
    }

    [Fact]
    public void The_query_shows_each_citys_profile_and_the_distance_between_them_without_touching_the_world()
    {
        var (world, a, b) = TwoPeoples();
        string before = WorldSnapshot.CanonicalHash(world);
        var view = CultureQuery.Of(world).Value!;

        Assert.Equal([1, 2], view.Cultures.Select(c => c.Id));
        var (one, two) = (view.Cities.Single(c => c.CityId == a), view.Cities.Single(c => c.CityId == b));
        Assert.Equal((1, 2), (one.Culture, two.Culture));
        Assert.True(one.Values["coletivismo"] > 70 && two.Values["coletivismo"] < 30);
        var there = Assert.Single(one.Neighbours);
        var back = Assert.Single(two.Neighbours);
        Assert.Equal((b, a, there.Distance), (there.CityId, back.CityId, back.Distance));
        Assert.True(there.Distance > 0);
        Assert.Equal(before, WorldSnapshot.CanonicalHash(world));
        Assert.False(CultureQuery.Of(Empty(1, null)).IsSuccess);
    }

    [Fact]
    public void The_observatory_gains_culture_keys_only_with_the_block()
    {
        var (world, a, _) = TwoPeoples();
        var sample = new CivilizationObserver(world, new YearEventTally(world)).Sample(world);
        Assert.Equal(2, sample.World["cultures"]);
        var city = sample.Cities.Single(c => c.Id == a).Metrics;
        Assert.Equal(1, city["culture"]);
        Assert.True(city["culture_axis_coletivismo"] > 70 && city["culture_distance_neighbours"] > 0);

        var plain = Empty(1, null);
        AddCity(plain, 2, 2);
        var none = new CivilizationObserver(plain, new YearEventTally(plain)).Sample(plain);
        Assert.DoesNotContain(none.World.Keys.Concat(none.Cities.SelectMany(c => c.Metrics.Keys)), k => k.StartsWith("culture"));
    }
}
