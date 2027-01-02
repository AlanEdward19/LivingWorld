using LivingWorld.Simulation.Cities;
using LivingWorld.Tests.Shared.Performance;
using Xunit.Abstractions;

namespace LivingWorld.Tests.LongRunning.Performance;

/// <summary>#154: custo da ocupação de prédios a 1.000 e 5.000 pessoas e peso da planta guardada a 10.000. #583: sem outro teste ao lado.
/// O carimbo dos prédios já foi do processo inteiro, e o prédio que outro mundo mexia fazia este refazer as células ocupadas (a noite lia 27.032
/// bytes por hora onde a ocupação gasta 1.802); desde a #1256 cada mundo tem o seu.</summary>
[Collection(ScalePerformanceCollection.Name)]
[Trait("Category", "Scenario")]
public class BuildingOccupancyCostTests(ITestOutputHelper output)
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

    /// <summary>Par de mutação, na mesma janela do mesmo mundo: com o cache a ocupação fica debaixo do teto; com o cache esquecendo cada planta, como antes dele, passa por cima.</summary>
    [Fact]
    public void Generating_the_layout_on_every_entry_fails_the_ratchet()
    {
        double recorded = BuildingOccupancyCost.Recorded().ByPopulation[ScaleScenarioFixture.PopulationSmall].BytesPerTick;
        double with = Window(), without;
        BuildingLayoutCache.DefectForTests = BuildingLayoutCache.Defect.ForgetsEveryRead;
        try { without = Window(); }
        finally { BuildingLayoutCache.DefectForTests = BuildingLayoutCache.Defect.None; }

        output.WriteLine($"bytes por hora: {with:F0} com o cache, {without:F0} sem ele, {recorded:F0} gravados");
        Assert.DoesNotContain("Subiu", BuildingOccupancyCost.Verdict("com cache", with, recorded) ?? "");
        Assert.Contains("Subiu", BuildingOccupancyCost.Verdict("sem cache", without, recorded) ?? "");

        static double Window() => BuildingOccupancyCost.Measure(ScaleScenarioFixture.PopulationSmall, warmupTicks: 24, measuredTicks: 24).BytesPerTick;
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

    /// <summary>O peso das plantas que o próprio mundo guardou, depois de um dia vivido: planta, porta e o que as segura.</summary>
    private double CacheBytesPerBuilding()
    {
        var (world, clock) = ScaleScenarioFixture.CreateWorld(42, 10_000);
        clock.Run(world, 24);
        var stored = world.Buildings.Select(BuildingLayoutCache.StoredFor).OfType<object>().ToList();
        Assert.True(stored.Count > world.Buildings.Count / 2, $"só {stored.Count} de {world.Buildings.Count} prédios tinham planta guardada");
        double each = (double)RetainedSize.Of(stored) / stored.Count;
        output.WriteLine($"{stored.Count} plantas de {world.Buildings.Count} prédios, {each:F0} bytes cada");
        return each;
    }

    /// <summary>A balança pesa certo: um vetor de tamanho conhecido, o que é partilhado uma vez só, e o que está dentro de um struct.</summary>
    [Fact]
    public void The_scale_weighs_each_object_once()
    {
        long array = RetainedSize.Of([new long[100]]);
        Assert.Equal(24 + 800, array);
        var shared = new long[100];
        Assert.Equal(24 + 800 + 24 + 2 * 8, RetainedSize.Of([new object[] { shared, shared }]));
        Assert.Equal(24 + 800 + 24 + 16, RetainedSize.Of([new (long[] Inner, int Other)[] { (shared, 1) }]));
    }
}
