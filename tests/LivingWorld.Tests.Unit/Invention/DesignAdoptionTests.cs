using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Observation;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Invention;

/// <summary>#175: o que uma cultura e uma cidade "têm" sai de quem sabe fazer e das peças que existem, e se perde com eles.</summary>
public class DesignAdoptionTests
{
    internal static readonly IReadOnlyList<DesignPart> Hull =
        [new(PartShape.Box, 3000, 800, 400, 40, 1, 0, JointKind.Fixed, -1, 0, 0, 0)];

    private static (WorldState World, Npc Npc, Design Design) Knowing(long atTick = 50)
    {
        var (world, _) = ScenarioRunner.Create(1, costWeights: ScenarioRunner.RegionalCostWeights);
        var npc = world.Npcs.First(n => n.IsAlive && n.Household is not null);
        var design = Design.Create(Hull, npc.Id.Value, atTick, 0, 0, DesignOrigin.Invented);
        world.Invention!.AddDesign(design);
        world.Invention.Learn(new KnownDesign(npc.Id.Value, design.Id, 1000, DesignOrigin.Invented, atTick));
        return (world, npc, design);
    }

    private static CultureDesignView? View(WorldState world, Npc of, int design, long from = 0) =>
        CultureTechnologyQuery.Of(world, of.Culture, from).Value!.SingleOrDefault(v => v.DesignId == design);

    private static double Metric(WorldState world) =>
        new CivilizationObserver(world, new YearEventTally(world, 5)).Sample(world).World["technologies"];

    [Fact]
    public void A_culture_has_what_someone_of_it_knows_or_keeps()
    {
        var (world, npc, design) = Knowing();
        InventionSystem.AddItem(world, npc, design, 100, 60);

        var view = View(world, npc, design.Id)!;

        Assert.Equal((1, 1, 1, false), (view.Knowers, view.Cities, view.Items, view.Lost));
        Assert.Equal(("crossing", "Invented", npc.Id.Value, 50L), (view.Function, view.Origin, view.InventorId, view.DiscoveredAtTick));
        Assert.Null(View(world, npc, design.Id, from: 51));
        Assert.Contains(design.Id, DesignAdoption.ByCity(world)[npc.City]);
        Assert.Equal(1, Metric(world));
    }

    [Fact]
    public void When_the_last_who_knew_dies_and_the_last_piece_is_gone_the_culture_no_longer_has_it()
    {
        var (world, npc, design) = Knowing();
        InventionSystem.AddItem(world, npc, design, 100, 60);

        InventionIntake.Forget(world, npc.Id.Value, 100);
        Assert.Equal((0, 1), View(world, npc, design.Id) is { } kept ? (kept.Knowers, kept.Items) : default); // a peça ainda está lá

        world.Invention!.Items.Clear();
        InventionIntake.BuryIfLost(world, design.Id, 200, npc.Id.Value);

        var lost = View(world, npc, design.Id)!;
        Assert.Equal((true, 200L, 0, 0), (lost.Lost, lost.LostTick, lost.Knowers, lost.Items));
        Assert.Empty(DesignAdoption.OfCulture(world, npc.Culture));
        Assert.Empty(DesignAdoption.ByCity(world));
        Assert.Equal(0, Metric(world));
    }

    [Fact]
    public void The_culture_of_a_lost_design_outlives_its_inventor()
    {
        var (world, npc, design) = Knowing();
        InventionIntake.Forget(world, npc.Id.Value, 100);
        world.RemoveNpc(npc.Id); // arquivo frio

        var other = world.Npcs.First(n => n.Culture == npc.Culture);
        Assert.True(View(world, other, design.Id)!.Lost);
        Assert.NotNull(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)).Invention!.Tombstones.Single(t => t.DesignId == design.Id).Culture);
    }

    [Fact]
    public void Who_moves_takes_the_knowledge_to_the_other_city()
    {
        var (world, npc, design) = Knowing();
        var other = new LivingWorld.Domain.Cities.City(world.NextCityId(), new CellCoord(8, 8), 0, null, LivingWorld.Domain.Cities.AggregatePopulationPool.Empty);
        world.AddCity(other);
        var before = npc.City;

        npc.JoinCity(other.Id);

        var byCity = DesignAdoption.ByCity(world);
        Assert.Contains(design.Id, byCity[other.Id]);
        Assert.False(byCity.ContainsKey(before));
    }
}
