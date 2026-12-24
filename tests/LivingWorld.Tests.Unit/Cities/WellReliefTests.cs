using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Relief;
using LivingWorld.Simulation.Cities.Wells;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Mining;
using LivingWorld.Tests.Unit.Economy.Mining;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#194 com o relevo e o subsolo do #308: a profundidade é a do lençol da célula, a rocha custa mais, e poço, mina e gruta não disputam o
/// mesmo chão.</summary>
public class WellReliefTests
{
    private static IEnumerable<CellCoord> Dry(MapGeology g)
    {
        for (int y = 0; y < g.Height; y += 3)
            for (int x = 0; x < g.Width; x += 3)
                if (!g.IsWater(new CellCoord(x, y))) yield return new CellCoord(x, y);
    }

    private static Well Put(WorldState world, CellCoord at, int depth)
    {
        var well = new Well { Id = world.Ground!.NextWorkId++, City = world.ActiveCities().First().Id.Value, X = at.X, Y = at.Y, DepthM = depth, Level = 100 };
        (world.Ground.Wells ??= []).Add(well);
        WellSources.Changed(world);
        return well;
    }

    [Fact]
    public void The_depth_is_the_water_table_of_that_cell_and_where_it_lies_too_deep_nobody_digs()
    {
        var (world, _) = MountainVillage.Load();
        var g = world.Map.Geology!;
        var rules = world.StreetRules.Wells!;
        int dug = 0, refused = 0;
        foreach (var cell in Dry(g))
        {
            int needed = rules.BaseDepthM + (int)Math.Ceiling(g.WaterTableM(cell));
            Assert.Equal(needed <= rules.MaxDepthM ? needed : null, WellDecision.DepthAt(world, cell));
            if (needed <= rules.MaxDepthM) dug++; else refused++;
        }
        Assert.True(dug > 100 && refused > 100, $"{dug} dão poço, {refused} não");
    }

    [Fact]
    public void Rock_takes_longer_to_dig_than_soil_metre_by_metre()
    {
        var (world, _) = MountainVillage.Load();
        var g = world.Map.Geology!;
        int perMeter = world.StreetRules.Wells!.HoursPerMeter, rocky = 0;
        foreach (var cell in Dry(g))
        {
            long hours = WellDecision.DigHours(world, cell, 8);
            bool rock = g.RockAt(cell, 7.5) != RockKind.None;
            Assert.True(rock ? hours > 8 * perMeter : hours == 8 * perMeter, $"{cell}: {hours} h");
            Assert.True(WellDecision.DigHours(world, cell, 9) >= hours + perMeter);
            if (rock) rocky++;
        }
        Assert.True(rocky > 100, $"{rocky}");
    }

    [Fact]
    public void Only_the_metres_below_the_water_table_hold_out_in_a_drought()
    {
        var (world, _) = MountainVillage.Load();
        var g = world.Map.Geology!;
        var rules = world.StreetRules.Wells!;
        var cells = Dry(g).Where(c => WellDecision.DepthAt(world, c) is not null).OrderBy(g.WaterTableM).ToList();
        var (low, high) = (cells[0], cells[^1]);
        Assert.True(g.WaterTableM(high) > g.WaterTableM(low) + 5);
        var (valley, slope) = (Put(world, low, WellDecision.DepthAt(world, low)!.Value), Put(world, high, WellDecision.DepthAt(world, high)!.Value));
        Assert.True(slope.DepthM > valley.DepthM + 4);
        // a coluna de água é a mesma, a menos do arredondamento do metro: o fundo do alto não o livra da seca
        Assert.InRange(WellSystem.DryPoint(world, slope) - WellSystem.DryPoint(world, valley), -rules.DryPerMeter, rules.DryPerMeter);
    }

    [Fact]
    public void A_pipe_never_carries_the_spring_uphill()
    {
        var (world, _) = MountainVillage.Load();
        var g = world.Map.Geology!;
        var cells = Dry(g).OrderBy(g.HeightM).ToList();
        Assert.True(WellDecision.RunsDownTo(world, cells[^1], cells[0]));
        Assert.False(WellDecision.RunsDownTo(world, cells[0], cells[^1]));
    }

    [Fact]
    public void No_well_goes_on_a_steep_slope_a_cave_or_a_mine_and_no_mine_opens_on_a_well()
    {
        var (world, clock) = MountainVillage.Load();
        clock.Run(world, 24);
        var g = world.Map.Geology!;
        var mine = MountainVillage.MineOf(world);
        var recipe = MountainVillage.RecipeOf(world);
        var site = MineWorks.Prospect(world, world.Mines, mine.Location, recipe, recipe.Mine!)!.Value;
        Put(world, site, 6);
        var elsewhere = MineWorks.Prospect(world, world.Mines, mine.Location, recipe, recipe.Mine!);
        Assert.True(elsewhere is null || Math.Max(Math.Abs(elsewhere.Value.X - site.X), Math.Abs(elsewhere.Value.Y - site.Y)) > 1, $"{site} e {elsewhere}");
        world.Ground!.Wells!.Clear();
        WellSources.Changed(world);

        MountainVillage.Shift(world, 40);
        var ground = new WellGround(world);
        int mined = 0, steep = 0, free = 0;
        for (int y = 0; y < g.Height; y++)
            for (int x = 0; x < g.Width; x++)
            {
                var cell = new CellCoord(x, y);
                bool mines = world.Mines!.KeepsClear(cell), slope = !g.IsWater(cell) && !g.IsBuildable(cell);
                if (mines) mined++;
                if (slope) steep++;
                if (mines || slope) Assert.False(ground.Free(cell, yards: 0), $"{cell}");
                else if (ground.Free(cell, yards: 0)) free++;
            }
        foreach (var cave in g.Caves)
            foreach (var cell in cave.Beds.Append(cave.Mouth)) Assert.False(ground.Free(cell, yards: 0));
        Assert.True(mined > 0 && steep > 0 && free > 0 && g.Caves.Length > 0, $"{mined} {steep} {free} {g.Caves.Length}");
    }
}
