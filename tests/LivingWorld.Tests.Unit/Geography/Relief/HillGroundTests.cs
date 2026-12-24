using LivingWorld.Api.World;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Resolvers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Founding;
using LivingWorld.Simulation.Cities.Layout;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Mining;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Unit.Economy.Mining;

namespace LivingWorld.Tests.Unit.Geography.Relief;

/// <summary>#308: ninguém passa pelo poço, pelo monte de rejeito nem pelo morro em cima da gruta; cada um dorme no seu lugar; o chão dos
/// prédios da encosta não abre vão nem enterra parede.</summary>
public class HillGroundTests
{
    /// <summary>A vila com a mina aberta e o monte já grande.</summary>
    private static (WorldState World, MineCut Shaft) Dug()
    {
        var (world, _) = MountainVillage.Load();
        for (int turn = 0; turn < 40; turn++) MountainVillage.Shift(world, 6);
        var shaft = world.Mines!.Of(MountainVillage.MineOf(world).Id.Value)!.OpenShaft!;
        Assert.True(shaft.SpoilCells > 0, "a mina marcou o chão do monte");
        Assert.True(MineSpoil.RadiusM(shaft) > 1, $"o monte tem {MineSpoil.RadiusM(shaft):F2} m de raio");
        return (world, shaft);
    }

    [Fact]
    public void Nobody_works_inside_the_spoil_heap_nor_walks_through_it_to_the_face()
    {
        var (world, shaft) = Dug();
        var mine = MountainVillage.MineOf(world);
        var building = world.FindBuilding(mine.Building!.Value)!;
        var stands = WorkStands.StandsOf(world, building, mine);
        Assert.NotEmpty(stands);
        var heap = new CellCoord(shaft.SpoilX, shaft.SpoilY);
        double clear = MineSpoil.RadiusM(shaft) / WorldScale.CellMeters + 0.25;
        var (_, door) = PlayerGround.DoorOf(building)!.Value;
        foreach (var stand in stands)
        {
            Assert.False(world.Mines!.Keeps(stand), $"posto {stand} no chão da mina");
            Assert.True(MineSpoil.Distance(heap, stand, stand) >= clear, $"posto {stand} dentro do monte em {heap}");
            Assert.True(MineSpoil.Distance(heap, door, stand) >= clear, $"da soleira {door} ao posto {stand} atravessa o monte em {heap}");
            Assert.True(MineSpoil.Distance(shaft.Cell, door, stand) > 0.7, $"da soleira {door} ao posto {stand} passa por cima do poço {shaft.Cell}");
        }
    }

    [Fact]
    public void The_route_goes_around_the_heap_and_the_pit()
    {
        var (world, shaft) = Dug();
        int reach = shaft.SpoilCells + 4, compared = 0;
        foreach (var centre in new[] { shaft.Cell, new CellCoord(shaft.SpoilX, shaft.SpoilY) })
            foreach (var (dx, dy) in new[] { (1, 0), (0, 1), (1, 1), (1, -1) })
            {
                var a = new CellCoord(centre.X - dx * reach, centre.Y - dy * reach);
                var b = new CellCoord(centre.X + dx * reach, centre.Y + dy * reach);
                if (world.Map.Geology!.IndexOf(a) < 0 || world.Map.Geology.IndexOf(b) < 0 || HillGround.Takes(world, a) || HillGround.Takes(world, b)) continue;
                var path = StreetRoutes.PathOf(world, a, b);
                Assert.Equal((a, b), (path[0], path[^1]));
                Assert.True(!path.Any(cell => world.Mines!.Keeps(cell)), $"de {a} a {b}, poço {shaft.Cell}, monte ({shaft.SpoilX}, {shaft.SpoilY}) de {shaft.SpoilCells}: "
                    + string.Join(" ", path.Select(c => $"{c.X},{c.Y}{(world.Mines!.Keeps(c) ? "*" : BuildingGroundIndex.Covered(world, c) ? "#" : "")}")));
                for (int i = 1; i < path.Count; i++)
                {
                    Assert.True(Math.Max(Math.Abs(path[i].X - path[i - 1].X), Math.Abs(path[i].Y - path[i - 1].Y)) <= 1, $"salto de {path[i - 1]} a {path[i]}");
                    foreach (var side in new[] { new CellCoord(path[i].X, path[i - 1].Y), new CellCoord(path[i - 1].X, path[i].Y) }) // um passo em diagonal não raspa a quina
                        Assert.False(world.Mines!.Keeps(side), $"de {path[i - 1]} a {path[i]} pela quina da mina {side}");
                }
                compared++;
            }
        Assert.True(compared >= 4);
    }

    /// <summary>#660 com #308: em volta da mina anda-se em diagonal, sem raspar a quina dela; a ida gravada de hora em hora segue a escada.
    /// Controle: a rota do chão, sem a volta, passa pela mina.</summary>
    [Fact]
    public void The_way_around_the_mine_is_walked_in_diagonal_steps_and_the_hourly_one_in_stairs()
    {
        var (world, shaft) = Dug();
        int reach = shaft.SpoilCells + 4, compared = 0, crossed = 0, slanted = 0;
        foreach (var centre in new[] { shaft.Cell, new CellCoord(shaft.SpoilX, shaft.SpoilY) })
            for (int dx = -reach; dx <= reach; dx += 2)
                foreach (int side in new[] { -reach, reach })
                {
                    CellCoord a = new(centre.X + dx, centre.Y + side), b = new(centre.X - dx / 2, centre.Y - side);
                    if (world.Map.Geology!.IndexOf(a) < 0 || world.Map.Geology.IndexOf(b) < 0 || HillGround.Takes(world, a) || HillGround.Takes(world, b)) continue;
                    var walked = StreetRoutes.PathOf(world, a, b);
                    var stairs = StreetRoutes.PathOf(world, a, b, stairs: true);
                    if (walked[^1] != b || stairs[^1] != b) continue;
                    compared++;
                    if (StreetRoutes.GroundPathOf(world, a, b).Any(world.Mines!.Keeps)) crossed++;
                    Assert.DoesNotContain(stairs, world.Mines!.Keeps);
                    Assert.DoesNotContain(walked, world.Mines!.Keeps);
                    Assert.True(walked.Count <= stairs.Count, $"de {a} a {b}: {walked.Count} células, a escada tem {stairs.Count}");
                    for (int i = 1; i < walked.Count; i++)
                    {
                        if (walked[i].X == walked[i - 1].X || walked[i].Y == walked[i - 1].Y) continue;
                        slanted++;
                        Assert.False(world.Mines!.Keeps(new(walked[i].X, walked[i - 1].Y)) || world.Mines.Keeps(new(walked[i - 1].X, walked[i].Y)),
                            $"de {walked[i - 1]} a {walked[i]} pela quina da mina");
                    }
                    // a volta dos prédios (o caminho até o posto) também não entra na mina
                    Assert.DoesNotContain(StreetRoutes.AroundBuildings(world, walked), world.Mines!.Keeps);
                }
        Assert.True(compared >= 6 && crossed > 0 && slanted > 0, $"{compared} idas, {crossed} pela mina sem a volta, {slanted} passos em diagonal");
    }

    [Fact]
    public void There_is_always_free_ground_all_around_the_mine_and_no_building_takes_it()
    {
        var (world, shaft) = Dug();
        var mines = world.Mines!;
        var bar = new LotBar(null, [], null, mines);
        foreach (var cell in mines.Kept)
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    var beside = new CellCoord(cell.X + dx, cell.Y + dy);
                    Assert.True(world.Map.TryGetCell(beside, out var ground) && !ground.HasWater, $"{beside}, encostada na mina, não se pisa");
                    Assert.False(BuildingGroundIndex.Covered(world, beside), $"prédio em {beside}, encostado na mina");
                    Assert.True(bar.Covers(beside));
                }
        // a casa sem lote também não: a busca começa em volta do monte
        var city = world.Cities.First();
        var heap = new LivingWorld.Domain.Cities.Spatial.CityBounds(new CellCoord(shaft.SpoilX, shaft.SpoilY), 1, 1);
        for (int id = 91_000; id < 91_020; id++)
        {
            var house = new Building(new BuildingId(id), city.Id, 1, 0);
            var plan = BuildingFootprintGenerator.Generate(house).Select(c => c.Cell).ToList();
            var at = OverflowPlacer.ResolveOverflowPosition(world, city, heap, house.Id, plan)!.Value;
            Assert.DoesNotContain(plan, c => mines.KeepsClear(new CellCoord(at.X + c.X, at.Y + c.Y)));
        }
    }

    [Fact]
    public void The_mine_never_takes_the_entrance_nor_the_inside_of_a_cave()
    {
        var (world, _) = Dug();
        var g = world.Map.Geology!;
        Assert.NotEmpty(g.Caves);
        foreach (var cave in g.Caves)
        {
            var entrance = new[] { cave.Mouth, new CellCoord((cave.Mouth.X + cave.Front.X) / 2, (cave.Mouth.Y + cave.Front.Y) / 2), cave.Front };
            foreach (var cell in entrance)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                        Assert.False(MineSpoil.FreeAround(world, null, new CellCoord(cell.X + dx, cell.Y + dy), []), $"mina encostada na entrada {cell}");
            foreach (var cell in cave.Beds.Concat(cave.Ways.SelectMany(way => way)))
                Assert.False(MineSpoil.FreeAround(world, null, cell, []), $"mina sobre a galeria, em {cell}");
        }
        foreach (var cell in world.Mines!.Kept) Assert.Null(g.CaveAt(cell));
    }

    [Fact]
    public void Whoever_goes_to_a_place_closed_in_by_mines_stops_at_the_edge()
    {
        var (world, _) = MountainVillage.Load();
        var middle = world.Map.Cells.Select(c => c.Coord).First(c => Enumerable.Range(-10, 21).All(dy => Enumerable.Range(-10, 21).All(dx =>
            world.Map.TryGetCell(new CellCoord(c.X + dx, c.Y + dy), out var ground) && !ground.HasWater && !BuildingGroundIndex.Covered(world, ground.Coord) && !HillGround.Takes(world, ground.Coord))));
        var ledger = world.MineBook();
        var mine = ledger.Open(MountainVillage.MineOf(world).Id.Value);
        for (int dy = -2; dy <= 2; dy++)
            for (int dx = -2; dx <= 2; dx++)
                if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == 2) ledger.Add(mine, new MineCut { X = middle.X + dx, Y = middle.Y + dy, Shaft = true });
        var away = new CellCoord(middle.X + 9, middle.Y + 1);
        foreach (var (from, to, edge) in new[] { (away, middle, 3), (away, new CellCoord(middle.X + 2, middle.Y), 3), (middle, away, 1) })
        {
            var path = StreetRoutes.PathOf(world, from, to);
            Assert.Equal(from, path[0]);
            Assert.DoesNotContain(path, ledger.Keeps);
            Assert.Equal(edge, Apart(path[^1], middle)); // a última célula livre antes do anel, de um lado ou do outro
            for (int i = 1; i < path.Count; i++) Assert.Equal(1, Apart(path[i], path[i - 1]));
        }
    }

    [Fact]
    public void The_driven_body_does_not_step_into_the_mine_but_whoever_is_there_can_leave()
    {
        var (world, shaft) = Dug();
        var npc = world.Npcs.First(n => n.IsAlive);
        var heap = new CellCoord(shaft.SpoilX, shaft.SpoilY);
        foreach (var taken in new[] { shaft.Cell, heap })
        {
            Assert.True(MineSpoil.Blocks(world, taken));
            var outside = taken;
            while (MineSpoil.Blocks(world, outside)) outside = new CellCoord(outside.X + 1, outside.Y);
            var edge = new CellCoord(outside.X - 1, outside.Y);
            Assert.Contains("mina", PlayerGround.StepRefusal(world, npc, outside, edge));
            Assert.Null(PlayerGround.StepRefusal(world, npc, edge, outside));
        }
    }

    [Fact]
    public void Nothing_is_built_and_no_tree_grows_on_the_mine_ground()
    {
        var (world, shaft) = Dug();
        var heap = new CellCoord(shaft.SpoilX, shaft.SpoilY);
        Assert.True(new LotBar(null, [], null, world.Mines).Covers(heap));
        Assert.False(new LotBar(null, []).Covers(heap));
        foreach (var cell in world.Mines!.Kept)
        {
            Assert.False(BuildingGroundIndex.Covered(world, cell));
            Assert.Null(PlayerNature.TreeAt(world, cell));
            Assert.True(HillGround.Takes(world, cell));
        }
    }

    /// <summary>No passo fino a hora tem centenas de ticks: a árvore sob o poço novo some no tick seguinte, como no mundo reaberto, não na virada da hora.</summary>
    [Fact]
    public void A_shaft_opened_in_the_middle_of_the_hour_clears_its_trees_at_the_next_fine_step()
    {
        var (world, clock) = MountainVillage.Load();
        clock.Run(world, 1, 2000);
        long hour = world.CurrentDate.TotalHours;
        var tree = world.Map.Cells.Select(c => c.Coord).First(c => PlayerNature.TreeAt(world, c) is not null);
        var ledger = world.MineBook();
        ledger.Add(ledger.Open(MountainVillage.MineOf(world).Id.Value), new MineCut { X = tree.X, Y = tree.Y, Shaft = true });
        clock.Run(world, 1, 2000);
        Assert.Equal(hour, world.CurrentDate.TotalHours);
        Assert.Null(PlayerNature.TreeAt(world, tree));
    }

    [Fact]
    public void Each_cave_bed_is_one_body_away_from_the_next_and_reached_from_the_mouth()
    {
        foreach (var g in new[] { MountainVillage.Load().World.Map.Geology!, ReliefMapTests.MapOf(0).Geology!, ReliefMapTests.MapOf(1).Geology! })
            foreach (var cave in g.Caves)
            {
                for (int i = 0; i < cave.Beds.Length; i++)
                {
                    var way = cave.Ways[i];
                    Assert.Equal((cave.Mouth, cave.Beds[i]), (way[0], way[^1]));
                    Assert.All(way, cell => Assert.NotNull(g.CaveAt(cell)));
                    for (int k = 1; k < way.Length; k++) Assert.Equal(1, Math.Abs(way[k].X - way[k - 1].X) + Math.Abs(way[k].Y - way[k - 1].Y));
                    Assert.True(Apart(cave.Beds[i], cave.Mouth) >= 1, "ninguém dorme na boca");
                    for (int j = 0; j < i; j++) Assert.True(Apart(cave.Beds[i], cave.Beds[j]) >= 2, $"{cave.Beds[i]} e {cave.Beds[j]}");
                }
                Assert.False(g.IsWater(cave.Front));
            }
    }

    [Fact]
    public void The_homeless_sleep_one_per_place_until_the_caves_are_full()
    {
        var (world, _) = MountainVillage.Load();
        var g = world.Map.Geology!;
        var cave = g.Caves.First(c => c.Beds.Length > 0);
        var near = g.Caves.Where(c => Between(c.Mouth, cave.Front) * WorldScale.CellMeters <= g.Spec.Rules.Subsoil!.CaveShelterReachM).Sum(c => c.Beds.Length);
        var people = world.Npcs.Where(n => n.IsAlive).ToList();
        foreach (var npc in people)
        {
            if (world.FindHousehold(npc.Household!.Value) is { IsHomeless: false } home) home.Evict(0);
            npc.MoveTo(cave.Front, 0);
        }
        var taken = new HashSet<CellCoord>();
        int outside = 0;
        foreach (var npc in people)
        {
            var rest = RestPlaceResolver.Resolve(world, npc);
            if (rest.Kind != RestPlaceKind.Cave) { outside++; continue; }
            Assert.NotNull(g.BedAt(rest.Location));
            Assert.True(taken.Add(rest.Location), $"dois em {rest.Location}");
            npc.MoveTo(rest.Location, 0);
            Assert.Equal(rest.Location, RestPlaceResolver.Resolve(world, npc).Location); // chegou: fica
        }
        Assert.NotEmpty(taken);
        Assert.True(taken.Count <= near);
        if (people.Count > near) Assert.True(outside > 0, "gruta cheia: o resto fica ao relento");
    }

    [Fact]
    public void Who_goes_to_the_cave_enters_by_the_mouth_and_leaves_by_it()
    {
        var (world, _) = MountainVillage.Load();
        var g = world.Map.Geology!;
        var cave = g.Caves.First(c => c.Beds.Length > 1);
        var village = MountainVillage.MineOf(world).Location;
        var inside = cave.Ways[1];
        var into = StreetRoutes.PathOf(world, village, cave.Beds[1]);
        Assert.Equal(inside, into.TakeLast(inside.Length)); // da boca em diante, só pela galeria
        Assert.Contains(cave.Front, into);
        Assert.DoesNotContain(cave.Mouth, into.SkipLast(inside.Length)); // entra uma vez só
        var back = StreetRoutes.PathOf(world, cave.Beds[1], village);
        Assert.Equal(Enumerable.Reverse(inside), back.Take(inside.Length));
        var across = StreetRoutes.PathOf(world, cave.Beds[0], cave.Beds[1]);
        Assert.All(across, cell => Assert.NotNull(g.CaveAt(cell))); // de um lugar a outro, sem sair
    }

    [Theory]
    [InlineData(0, 0), InlineData(1, 0), InlineData(0, 1)] // encostados; com uma célula entre eles a leste; e ao sul
    public void Neighbouring_buildings_on_the_slope_leave_no_gap_and_are_not_buried(int gapX, int gapY)
    {
        var (world, _) = MountainVillage.Load();
        var g = world.Map.Geology!;
        var slope = world.Map.Cells.Select(c => c.Coord).First(c => c.X > 20 && c.Y > 20 && c.X < g.Width - 40 && c.Y < g.Height - 40
            && Enumerable.Range(-6, 30).All(dy => Enumerable.Range(-6, 30).All(dx => !g.IsWater(new(c.X + dx, c.Y + dy)) && !g.IsTerrace(new(c.X + dx, c.Y + dy))))
            && Math.Abs(g.HeightM(new(c.X + 12, c.Y)) - g.HeightM(c)) > 1.5);
        var city = world.Cities.First();
        var first = new Building(new BuildingId(90_001), city.Id, 1, 0, slope, 0);
        var plan = BuildingFootprintGenerator.Generate(first);
        int width = plan.Max(c => c.Cell.X) + 1, depth = plan.Max(c => c.Cell.Y) + 1;
        var beside = gapY > 0 ? new CellCoord(slope.X, slope.Y + depth + gapY) : new CellCoord(slope.X + width + gapX, slope.Y);
        var second = new Building(new BuildingId(90_002), city.Id, 1, 0, beside, 0);
        world.AddBuilding(first);
        world.AddBuilding(second);

        var corners = ReliefEndpoints.Corners(world, g);
        foreach (var building in new[] { first, second })
        {
            var cells = BuildingFootprintGenerator.Generate(building).Select(c => new CellCoord(building.Position!.Value.X + c.Cell.X, building.Position.Value.Y + c.Cell.Y)).ToList();
            var heights = cells.SelectMany(c => new[] { At(c.X, c.Y), At(c.X + 1, c.Y), At(c.X, c.Y + 1), At(c.X + 1, c.Y + 1) }).ToList();
            Assert.Equal(heights.Min(), heights.Max(), 3); // todo canto da planta no mesmo patamar: sem vão nem parede enterrada
            Assert.InRange(heights[0], cells.Min(c => g.HeightM(c)) - 2, cells.Max(c => g.HeightM(c)) + 2); // e perto do chão de antes
        }

        float At(int x, int y) => corners[y * (g.Width + 1) + x];
    }

    [Fact]
    public void The_relief_is_levelled_again_when_a_plant_grows_without_a_new_building()
    {
        var (world, _) = MountainVillage.Load();
        var g = world.Map.Geology!;
        var slope = world.Map.Cells.Select(c => c.Coord).First(c => c.X > 20 && c.Y > 20 && c.X < g.Width - 40 && c.Y < g.Height - 40 && !g.IsWater(c) && !g.IsTerrace(c)
            && Math.Abs(g.HeightM(new(c.X + 10, c.Y)) - g.HeightM(c)) > 2);
        var house = new Building(new BuildingId(90_003), world.Cities.First().Id, 1, 0, slope, 0);
        world.AddBuilding(house);
        string before = ReliefEndpoints.Of(world).Version;
        Assert.Same(ReliefEndpoints.Of(world), ReliefEndpoints.Of(world));
        int count = world.Buildings.Count;
        var plan = BuildingFootprintGenerator.Generate(house);
        int east = plan.Max(c => c.Cell.X);
        house.Edit = new HomeEdit { Cells = [.. plan.Where(c => c.Cell.X == east).Select(c => new CellCoord(east + 1, c.Cell.Y))] }; // a obra do morador: mesma contagem
        house.Edit.Touch();
        Building.TouchLayoutVersion();
        Assert.Equal(count, world.Buildings.Count);
        Assert.NotEqual(before, ReliefEndpoints.Of(world).Version);
    }

    private static int Apart(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
    private static double Between(CellCoord a, CellCoord b) => MineSpoil.Distance(a, b, b);
}
