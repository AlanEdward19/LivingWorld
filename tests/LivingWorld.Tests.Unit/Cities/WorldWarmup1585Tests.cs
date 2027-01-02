using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1585: as contas feitas de antemão ao abrir o mundo são as mesmas que a primeira leitura faria, e não mudam o mundo.</summary>
public class WorldWarmup1585Tests
{
    [Fact]
    public void A_warmed_world_is_the_same_world_with_the_same_homes_and_bays()
    {
        var (warm, cold) = (CarBays1418Tests.World("bairro-das-horas"), CarBays1418Tests.World("bairro-das-horas"));
        string before = WorldSnapshot.CanonicalHash(warm);
        WorldWarmup.Run(warm);
        Assert.Equal(before, WorldSnapshot.CanonicalHash(warm));
        Assert.NotEmpty(warm.Buildings);
        Assert.Equal(cold.Buildings.Select(b => CarBays.For(cold, b)), warm.Buildings.Select(b => CarBays.For(warm, b)));
        foreach (var (one, other) in warm.Buildings.Zip(cold.Buildings))
            Assert.Equal(HomeFurniture.Of(other, cold.ObjectCatalog!), HomeFurniture.Of(one, warm.ObjectCatalog!));
    }
}
