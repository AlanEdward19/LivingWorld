using System.Runtime.CompilerServices;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Performance;

namespace LivingWorld.Tests.LongRunning.Performance;

/// <summary>#154: custo da ocupação de prédios a 1.000 e 5.000 pessoas e peso da planta guardada a 10.000.
/// Sozinho na máquina: <see cref="Building.LayoutVersion"/> é do processo inteiro, e outro teste criando mundos em paralelo descarta o
/// cache dos postos a cada hora (1.752 bytes sozinho, 312.342 com o contador mexido ao lado).</summary>
[Trait("Category", "Scenario")]
[Collection(ScalePerformanceCollection.Name)]
public class BuildingOccupancyCostTests
{
    [Fact]
    public void Putting_a_thousand_people_inside_buildings_allocates_what_the_baseline_says() => AssertAllocation(ScaleScenarioFixture.PopulationSmall);

    [Fact]
    [Trait("Category", "Heavy")]
    public void Putting_five_thousand_people_inside_buildings_allocates_what_the_baseline_says() => AssertAllocation(ScaleScenarioFixture.PopulationLarge);

    [Fact]
    [Trait("Category", "Heavy")]
    public void The_stored_layouts_weigh_what_the_baseline_says_at_ten_thousand_people()
    {
        string? failure = BuildingOccupancyCost.Verdict(
            "planta guardada por prédio", CacheBytesPerBuilding(), BuildingOccupancyCost.Recorded().CacheBytesPerBuildingAtTenThousand);
        Assert.True(BuildingOccupancyCost.Recorded().CacheBytesPerBuildingAtTenThousand > 0, "baseline sem peso: regrave");
        Assert.True(failure is null, failure);
    }

    /// <summary>Par de mutação: gerar a planta de novo para cada prédio olhado, como antes do cache, passa da folga.</summary>
    [Fact]
    public void Generating_the_layout_on_every_entry_fails_the_ratchet()
    {
        var (world, _) = ScaleScenarioFixture.CreateWorld(42, ScaleScenarioFixture.PopulationSmall);
        long before = GC.GetAllocatedBytesForCurrentThread();
        BuildingLayoutGenerator.Generate(world.Buildings[0]);
        long oneLayout = GC.GetAllocatedBytesForCurrentThread() - before;

        double recorded = BuildingOccupancyCost.Recorded().ByPopulation[ScaleScenarioFixture.PopulationSmall].BytesPerTick;
        double entriesPerHour = ScaleScenarioFixture.PopulationSmall / 24.0; // cada pessoa entra num prédio ao menos uma vez por dia

        Assert.NotNull(BuildingOccupancyCost.Verdict("sem cache", recorded + entriesPerHour * oneLayout, recorded));
    }

    [Fact]
    [Trait("Category", "Measure")]
    public void Record_building_occupancy_when_explicitly_requested()
    {
        if (Environment.GetEnvironmentVariable(BuildingOccupancyCost.RecordVariable) != "1") return;
        BuildingOccupancyCost.Record(new BuildingOccupancyCost.Baseline(
            new SortedDictionary<int, BuildingOccupancyCost.Cost>
            {
                [ScaleScenarioFixture.PopulationSmall] = BuildingOccupancyCost.Measure(ScaleScenarioFixture.PopulationSmall),
                [ScaleScenarioFixture.PopulationLarge] = BuildingOccupancyCost.Measure(ScaleScenarioFixture.PopulationLarge),
            },
            Math.Round(CacheBytesPerBuilding())));
    }

    private static void AssertAllocation(int population)
    {
        string? failure = BuildingOccupancyCost.Verdict(
            $"ocupação a {population}", BuildingOccupancyCost.Measure(population).BytesPerTick, BuildingOccupancyCost.Recorded().ByPopulation[population].BytesPerTick);
        Assert.True(failure is null, failure);
    }

    /// <summary>O mundo já nasce com o cache cheio: as mesmas plantas são montadas de novo, à parte, e pesadas.</summary>
    private static double CacheBytesPerBuilding()
    {
        var (world, _) = ScaleScenarioFixture.CreateWorld(42, 10_000);
        var layouts = new CachedBuildingLayout[world.Buildings.Count];
        long before = GC.GetTotalMemory(forceFullCollection: true);
        Fill(layouts, world);
        long after = GC.GetTotalMemory(forceFullCollection: true);
        GC.KeepAlive(world);
        GC.KeepAlive(layouts);
        return (double)(after - before) / layouts.Length;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Fill(CachedBuildingLayout[] layouts, WorldState world)
    {
        for (int i = 0; i < layouts.Length; i++) layouts[i] = new CachedBuildingLayout(BuildingLayoutGenerator.Generate(world.Buildings[i]));
    }
}
