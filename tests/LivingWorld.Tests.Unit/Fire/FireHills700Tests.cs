using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Mining;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Unit.Economy.Mining;

namespace LivingWorld.Tests.Unit.Fire;

/// <summary>O fogo na serra (#210 com o relevo da #308): quem foge dá a volta no poço aberto no caminho e contorna a encosta em vez de escalá-la.</summary>
public class FireHills700Tests
{
    [Fact]
    public void A_shaft_opened_on_the_way_out_turns_the_flight_around_it()
    {
        var (world, _) = MountainVillage.Load();
        int turned = 0;
        foreach (var home in world.Households.Where(h => !h.IsEmpty && h.Dwelling is not null).ToList())
        {
            var house = world.FindBuilding(home.Dwelling!.Value)!;
            var npc = world.FindNpc(home.Members[0])!;
            if (house.Position is not { } at || PlayerGround.DoorOf(house) is not { } door) continue;
            var inside = BuildingLayoutCache.Of(house).WalkableByFloor[0].Select(c => new CellCoord(at.X + c.Cell.X, at.Y + c.Cell.Y)).First();
            var refuge = Refuge(world, door.Doorstep);
            var before = FireExit.Path(world, npc, inside, refuge);
            int step = before.ToList().IndexOf(door.Doorstep) + 5; // já longe da soleira: ela nunca é tomada
            var pit = before[step];
            if (BuildingGroundIndex.Covering(world, pit) is not null || Keeps(world, pit)) continue;

            var ledger = world.MineBook();
            ledger.Add(ledger.Open(MountainVillage.MineOf(world).Id.Value), new MineCut { X = pit.X, Y = pit.Y, Shaft = true });

            var after = FireExit.Path(world, npc, inside, refuge);
            Assert.DoesNotContain(after, c => Keeps(world, c));
            Assert.Equal((before[0], before[^1]), (after[0], after[^1]));
            for (int i = 1; i < after.Count; i++) Assert.True(Math.Max(Math.Abs(after[i].X - after[i - 1].X), Math.Abs(after[i].Y - after[i - 1].Y)) <= 1);
            turned++;
        }

        Assert.True(turned >= 3, $"poços abertos no caminho da fuga: {turned}");
    }

    /// <summary>A volta procurada pela própria fuga (quando a rota de sempre passa por cima de casa) nunca pisa em chão de mina e troca subida por
    /// distância: nenhum desvio custa mais que a reta, e em algum a encosta é contornada.</summary>
    [Fact]
    public void The_detour_of_the_flight_goes_around_the_slope_and_never_over_the_mine()
    {
        var (world, clock) = MountainVillage.Load();
        clock.Run(world, 24 * 60); // a mina já abriu o poço e tem monte
        Assert.NotEmpty(world.Mines!.Kept);
        int around = 0, seen = 0;
        double effort = world.Map.ClimbWeight / world.Map.Cost.Base;
        for (int y = 12; y < world.Map.Height - 12; y += 9)
            for (int x = 12; x < world.Map.Width - 12; x += 9)
            {
                CellCoord from = new(x, y), to = new(x + 9, y);
                if (!Clear(from) || !Clear(to) || FireExit.Around(world, from, to) is not { } path) continue;
                Assert.DoesNotContain(path, c => Keeps(world, c));
                seen++;
                var straight = Enumerable.Range(0, 10).Select(i => new CellCoord(x + i, y)).ToList();
                if (!straight.All(Clear)) continue;
                Assert.True(CostOf(path) <= CostOf(straight) + 0.01, $"{from} → {to}: {CostOf(path):F2} contra {CostOf(straight):F2} em linha reta");
                if (path.Count > straight.Count || ClimbOf(path) < ClimbOf(straight) - 0.5) around++;
            }

        Assert.True(seen > 20 && around > 3, $"{seen} trechos, {around} que contornam a encosta");

        bool Clear(CellCoord c) => world.Map.TryGetCell(c, out var g) && !g.HasWater && !Keeps(world, c) && BuildingGroundIndex.Covering(world, c) is null;
        double HeightOf(CellCoord c) => world.Map.TryGetCell(c, out var g) ? world.Map.ClimbHeight(g) : 0;
        double ClimbOf(IReadOnlyList<CellCoord> path) => Enumerable.Range(1, path.Count - 1).Sum(i => Math.Max(0, HeightOf(path[i]) - HeightOf(path[i - 1])));
        double CostOf(IReadOnlyList<CellCoord> path) => ClimbOf(path) * effort
            + Enumerable.Range(1, path.Count - 1).Sum(i => path[i].X != path[i - 1].X && path[i].Y != path[i - 1].Y ? Math.Sqrt(2) : 1);
    }

    private static bool Keeps(WorldState world, CellCoord cell) => world.Mines?.Keeps(cell) == true;

    /// <summary>Uma célula livre a uns doze passos da porta: para onde se corre.</summary>
    private static CellCoord Refuge(WorldState world, CellCoord door)
    {
        for (int r = 12; r < 40; r++)
            foreach (var (dx, dy) in new[] { (r, 0), (-r, 0), (0, r), (0, -r), (r, r), (-r, -r) })
                if (new CellCoord(door.X + dx, door.Y + dy) is var cell && world.Map.TryGetCell(cell, out var g) && !g.HasWater
                    && BuildingGroundIndex.Covering(world, cell) is null && !Keeps(world, cell)) return cell;
        throw new InvalidOperationException("sem lugar livre em volta da porta");
    }
}
