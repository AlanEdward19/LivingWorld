using System.Reflection;
using System.Runtime.CompilerServices;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#154: a planta guardada por prédio é a planta gerada do zero, os campos de que ela depende não mudam por baixo dela, e
/// ela sai da memória junto com o prédio.</summary>
public class BuildingLayoutCacheTests
{
    /// <summary>Tudo o que a planta de origem e a porta leem do prédio, achado no código compilado dos geradores.</summary>
    private static readonly string[] KeyFields = PropertiesRead.Of<Building>(
        typeof(BuildingLayoutGenerator).GetMethod(nameof(BuildingLayoutGenerator.GenerateBase))!,
        typeof(BuildingFootprintGenerator).GetMethod(nameof(BuildingFootprintGenerator.Generate), [typeof(Building)])!);

    [Fact]
    public void Every_cached_layout_of_the_default_village_is_the_one_generated_from_scratch() =>
        AssertEveryLayoutMatches(ScenarioRunner.Create(42).World);

    [Theory]
    [InlineData("default.json")]
    [InlineData("test-scifi.json")]
    public void Every_cached_layout_of_a_scenario_is_the_one_generated_from_scratch(string scenario)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", scenario)));
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, clock) = loaded.Value;
        clock.Run(world, 3 * world.Calendar.HoursPerDay); // a simulação já entrou em prédios e guardou plantas

        AssertEveryLayoutMatches(world);
    }

    /// <summary>Um campo novo lido pelo gerador aparece aqui sozinho: confira se a planta guardada precisa conferi-lo.</summary>
    [Fact]
    public void The_layout_reads_only_the_known_fields_of_the_building()
    {
        Assert.Equal([nameof(Building.BuildingTypeId), nameof(Building.Id), nameof(Building.Orientation), nameof(Building.Shape)], KeyFields);
        // Par de mutação: o exame acha o campo lido direto, dentro de outro método e dentro de uma lambda.
        Assert.Equal([nameof(Building.City), nameof(Building.CompletedAtTick), nameof(Building.Id)],
            PropertiesRead.Of<Building>(typeof(BuildingLayoutCacheTests).GetMethod(nameof(GeneratorThatReadsMore), BindingFlags.NonPublic | BindingFlags.Static)!));
    }

    private static long GeneratorThatReadsMore(Building building) => building.Id.Value + Older(building);
    private static long Older(Building building) => new[] { building }.Where(b => b.City == default).Sum(b => b.CompletedAtTick);

    [Fact]
    public void Only_the_lot_can_change_a_field_the_layout_depends_on()
    {
        var mutable = KeyFields.Where(IsMutable).ToArray();

        // A orientação muda uma vez, em RecordLot, e a planta guardada confere (teste abaixo). Outro nome aqui: a planta guardada
        // desse prédio ficaria velha; confira o campo em BuildingLayoutCache.EntryOf antes de aceitá-lo.
        Assert.Equal([nameof(Building.Orientation)], mutable);
        Assert.False(typeof(Building).GetProperty(nameof(Building.Orientation))!.SetMethod!.IsPublic);
        // Par de mutação: o mesmo exame acusa um campo que muda de verdade.
        Assert.True(IsMutable(nameof(Building.City)));
        Assert.True(IsMutable(nameof(Building.Edit)));
    }

    [Fact]
    public void A_building_that_gets_its_lot_gets_the_layout_and_the_door_of_the_new_side() => AssertTurnsWithTheLot();

    /// <summary>Par de mutação: com a planta de antes do lote ficando no cache, o teste acima reprova.</summary>
    [Fact]
    public void Keeping_the_layout_of_the_old_side_fails_the_check()
    {
        BuildingLayoutCache.DefectForTests = BuildingLayoutCache.Defect.KeepsTheOldSide;
        try { Assert.ThrowsAny<Xunit.Sdk.XunitException>(AssertTurnsWithTheLot); }
        finally { BuildingLayoutCache.DefectForTests = BuildingLayoutCache.Defect.None; }
    }

    private static void AssertTurnsWithTheLot()
    {
        var building = new Building(new BuildingId(7), new CityId(Guid.Empty), buildingTypeId: 1, completedAtTick: 0);
        int derived = BuildingFootprintGenerator.DerivedOrientation(building.Id, building.BuildingTypeId);
        var before = BuildingLayoutCache.Of(building);

        building.RecordLot(new CellCoord(10, 10), (derived + 90) % 360, croft: 0);

        Assert.NotSame(before, BuildingLayoutCache.Of(building));
        AssertMatches(building);
        Assert.NotEqual(Signature(before.Layout), Signature(BuildingLayoutCache.Of(building).Layout));
        Assert.Equal(LivingWorld.Simulation.Cities.Layout.LotGeometry.DoorOf(BuildingFootprintGenerator.Generate(building)), BuildingLayoutCache.DoorOf(building));
    }

    [Fact]
    public void The_same_building_answers_with_the_same_stored_layout()
    {
        var building = ScenarioRunner.Create(42).World.Buildings[0];
        Assert.Same(BuildingLayoutCache.Of(building), BuildingLayoutCache.Of(building));
        Assert.Same(BuildingLayoutCache.BaseOf(building), BuildingLayoutCache.Of(building)); // sem obra, uma planta só
    }

    /// <summary>A leitura não tranca: muitos fios perguntando pela primeira vez, ou logo depois de o prédio virar de lado, recebem uma planta só.</summary>
    [Fact]
    public void Many_threads_asking_at_once_get_one_layout()
    {
        for (int id = 1; id <= 40; id++)
        {
            var building = new Building(new BuildingId(id), new CityId(Guid.Empty), buildingTypeId: 1, completedAtTick: 0);
            Assert.Single(AskFromManyThreads(building));

            int turned = (BuildingFootprintGenerator.DerivedOrientation(building.Id, building.BuildingTypeId) + 90) % 360;
            building.RecordLot(new CellCoord(10, 10), turned, croft: 0);
            Assert.Single(AskFromManyThreads(building));
            AssertMatches(building);
        }
    }

    private static HashSet<object> AskFromManyThreads(Building building) =>
        new(Enumerable.Range(0, 64).AsParallel().WithDegreeOfParallelism(4).Select(_ => (object)BuildingLayoutCache.Of(building)), ReferenceEqualityComparer.Instance);

    [Fact]
    public void A_removed_building_and_a_discarded_world_leave_the_cache()
    {
        var (world, _) = ScenarioRunner.Create(42);
        var (removed, removedLayout) = CacheAndRemoveOne(world);
        var kept = world.Buildings[0];
        var keptLayout = BuildingLayoutCache.Of(kept);
        var (other, otherLayout) = CacheOneOfAnotherWorld();

        Collect();

        Assert.False(removed.IsAlive, "o prédio removido segue preso");
        Assert.False(removedLayout.IsAlive, "a planta do prédio removido segue no cache");
        Assert.False(other.IsAlive, "o prédio do mundo descartado segue preso");
        Assert.False(otherLayout.IsAlive, "a planta do mundo descartado segue no cache");
        Assert.Same(keptLayout, BuildingLayoutCache.Of(kept));
        GC.KeepAlive(world);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Building, WeakReference Layout) CacheAndRemoveOne(WorldState world)
    {
        var building = new Building(new BuildingId(9_999_999), world.Cities[0].Id, buildingTypeId: 1, completedAtTick: 0);
        world.AddBuilding(building);
        var layout = BuildingLayoutCache.Of(world.FindBuilding(building.Id)!);
        world.RemoveBuilding(building);
        return (new WeakReference(building), new WeakReference(layout));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Building, WeakReference Layout) CacheOneOfAnotherWorld()
    {
        var building = ScenarioRunner.Create(43).World.Buildings[0];
        return (new WeakReference(building), new WeakReference(BuildingLayoutCache.Of(building)));
    }

    private static void Collect()
    {
        for (int i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }

    private static bool IsMutable(string property) =>
        typeof(Building).GetProperty(property, BindingFlags.Public | BindingFlags.Instance)!.GetSetMethod(nonPublic: true) is not null;

    private static void AssertEveryLayoutMatches(WorldState world)
    {
        Assert.NotEmpty(world.Buildings);
        foreach (var building in world.Buildings) AssertMatches(building);
    }

    private static void AssertMatches(Building building)
    {
        var fresh = BuildingLayoutGenerator.Generate(building);
        var cached = BuildingLayoutCache.Of(building);

        Assert.Equal(Signature(fresh), Signature(cached.Layout));
        Assert.Equal(Signature(BuildingLayoutGenerator.GenerateBase(building)), Signature(BuildingLayoutCache.BaseOf(building).Layout));
        for (int floor = 0; floor < fresh.FloorLayouts.Count; floor++)
        {
            var walkable = fresh.FloorLayouts[floor].Cells.Where(c => InteriorWalkability.IsWalkable(c.Material)).ToArray();
            Assert.Equal(walkable, cached.WalkableByFloor[floor]);
            Assert.All(fresh.FloorLayouts[floor].Cells, c => Assert.Equal(walkable.Any(w => w.Cell == c.Cell), cached.IsWalkable(floor, c.Cell)));
            Assert.All(fresh.FloorLayouts[floor].Cells.DistinctBy(c => c.Cell), c => Assert.Equal(c.Material, cached.MaterialAt(floor, c.Cell)));
        }
    }

    private static string Signature(BuildingLayout layout) => string.Join('/', layout.FloorLayouts.Select(floor => string.Join(' ', floor.Cells)));

    private static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "LivingWorld.sln"))) dir = Directory.GetParent(dir)?.FullName;
        return dir ?? throw new InvalidOperationException("LivingWorld.sln não encontrado");
    }
}
