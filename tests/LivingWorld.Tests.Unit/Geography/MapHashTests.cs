using LivingWorld.Domain.Geography.Map;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Geography;

/// <summary>Fase 2: hash do mapa é função só da seed — igual para a mesma, diferente entre seeds.
/// O literal preso falha se a geração depender de processo/máquina.</summary>
public class MapHashTests
{
    private static string HashOf(ulong seed) => MapSpatialHash.Compute(ScenarioRunner.Create(seed).World.Map);

    [Fact]
    public void Same_seed_gives_same_map_hash_and_different_seed_differs()
    {
        Assert.Equal(HashOf(42), HashOf(42));
        Assert.NotEqual(HashOf(42), HashOf(43));
    }

    [Fact]
    public void Map_hash_for_seed_42_is_pinned()
    {
        // #214 (AD-343): o mapa da vila de 100 cresceu de 60 para 85 células de lado (~70 por pessoa, casas e ruas em metros)
        Assert.Equal("02660e18cfc60e0a665cfe27f6aff0a63a772d5f077e434543fb64ca78899b7b", HashOf(42));
    }
}
