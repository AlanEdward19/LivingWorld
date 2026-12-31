using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#684: a cerca do quintal barra o passo do jogador pela mesma regra e pelo mesmo dado dos moradores; o quintal tem portão, a máscara do cliente
/// diz o mesmo e de todo lugar cercado se sai. O controle é o mesmo mundo com <c>StreetRules.OpenYards</c>.</summary>
public class YardGate684Tests
{
    private static readonly (int Dx, int Dy)[] Sides = [(1, 0), (-1, 0), (0, 1), (0, -1)];

    public static TheoryData<string, ulong> Towns => new() { { "grande-metropole", 1 }, { "grande-metropole", 7 }, { "cidade-media", 4242 }, { "vila-pequena", 2 } };

    private static List<(long Building, LotView Lot)> Lots(WorldState world) =>
        [.. world.ActiveCities().SelectMany(city => CityStreets.Placed(world, city)
            .Select(p => (p.Building.Id.Value, CityStreets.LotOf(world, city, p.Building, p.Origin, p.Croft)))).Where(l => l.Item2.Croft.Count > 0)];

    private static string? Refusal(WorldState world, CellCoord from, CellCoord to) =>
        PlayerGround.GroundRefusal(world, 0, null, from, to, c => PlayerGround.At(world, c));

    private static CellCoord Beside(CellCoord c, (int Dx, int Dy) d) => new(c.X + d.Dx, c.Y + d.Dy);

    [Theory]
    [MemberData(nameof(Towns))]
    public void Every_fenced_side_the_client_draws_refuses_the_step_both_ways_and_only_the_gate_lets_it_through(string period, ulong seed)
    {
        var (world, _) = MenuWorlds.Load(period, seed);
        var (open, _) = MenuWorlds.Load(period, seed, streets: s => s with { OpenYards = true });
        var walker = world.Npcs.First(n => n.IsAlive);
        walker.ExitBuilding();
        int fenced = 0, gates = 0, crossedWithoutRule = 0;
        foreach (var (building, lot) in Lots(world))
        {
            var croft = lot.Croft.ToHashSet();
            var openings = lot.Gates.Select(g => (g.Cell, g.To)).ToHashSet();
            Assert.NotEmpty(openings); // todo quintal tem portão
            Assert.All(openings, g => Assert.Contains(g.Cell, croft));
            foreach (var cell in croft)
                foreach (var side in Sides)
                {
                    var next = Beside(cell, side);
                    if (croft.Contains(next) || PlayerGround.BuildingIdAt(world, next) is not null || !world.Map.TryGetCell(next, out _)) continue;
                    if (openings.Contains((cell, next)))
                    {
                        Assert.True(Refusal(world, cell, next) is null && Refusal(world, next, cell) is null, $"portão fechado em {cell}→{next} (prédio {building})");
                        gates++;
                        continue;
                    }
                    Assert.Contains("cerca", Refusal(world, cell, next));
                    Assert.Contains("cerca", Refusal(world, next, cell));
                    Assert.Contains("cerca", PlayerGround.Step(world, walker, next, cell).Error);
                    fenced++;
                    if (Refusal(open, cell, next) is null && Refusal(open, next, cell) is null) crossedWithoutRule++;
                }
        }
        Assert.True(fenced > 50 && gates > 0, $"{fenced} lados, {gates} portões");
        Assert.Equal(fenced, crossedWithoutRule); // sem a regra, todos esses passos atravessam
    }

    [Theory]
    [MemberData(nameof(Towns))]
    public void The_mask_the_client_reads_says_what_the_step_says_around_the_yards(string period, ulong seed)
    {
        var (world, _) = MenuWorlds.Load(period, seed);
        const int Radius = 6, Side = 2 * Radius + 1;
        int refused = 0;
        foreach (var (_, lot) in Lots(world).Take(12))
        {
            var center = lot.Croft[0];
            var mask = PlayerGround.Mask(world, 0, null, center, Radius);
            for (int j = 0; j < Side; j++)
                for (int i = 0; i < Side; i++)
                    for (int bit = 0; bit < 9; bit++)
                    {
                        if (bit == 4) continue;
                        var from = new CellCoord(center.X - Radius + i, center.Y - Radius + j);
                        var refusal = Refusal(world, from, new CellCoord(from.X + bit % 3 - 1, from.Y + bit / 3 - 1));
                        Assert.Equal(refusal is null, (mask[j * Side + i] & (1 << bit)) != 0);
                        if (refusal?.Contains("cerca") == true) refused++;
                    }
        }
        Assert.True(refused > 100, $"{refused}");
    }

    [Theory]
    [MemberData(nameof(Towns))]
    public void From_every_outdoor_cell_the_body_reaches_the_street_even_with_a_fence_born_around_it(string period, ulong seed)
    {
        var (world, _) = MenuWorlds.Load(period, seed);
        bool Outdoors(CellCoord c) => world.Map.TryGetCell(c, out _) && PlayerGround.BuildingIdAt(world, c) is null;
        var step = world.Buildings.OrderBy(b => b.Id.Value).Select(b => PlayerGround.DoorOf(b)).First(d => d is { } at && Outdoors(at.Doorstep))!.Value.Doorstep;
        var seen = new HashSet<CellCoord> { step };
        var queue = new Queue<CellCoord>([step]);
        while (queue.TryDequeue(out var at))
            foreach (var side in Sides)
                if (Beside(at, side) is var next && !seen.Contains(next) && Outdoors(next) && Refusal(world, next, at) is null)
                {
                    seen.Add(next);
                    queue.Enqueue(next);
                }
        Assert.DoesNotContain(world.Map.Cells, c => Outdoors(c.Coord) && !seen.Contains(c.Coord));
    }

    [Fact]
    public void A_body_left_in_a_strangers_yard_walks_out_by_the_gate_and_the_resident_walks_in()
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 4242);
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        var homes = world.Households.Where(h => h.Dwelling is not null && !h.IsEmpty).ToDictionary(h => h.Dwelling!.Value.Value);
        int walked = 0;
        foreach (var (building, lot) in Lots(world))
        {
            if (!homes.TryGetValue(building, out var home) || walked == 4) continue;
            var resident = world.FindNpc(home.Members.OrderBy(m => m.Value).First())!;
            var stranger = world.Npcs.First(n => n.IsAlive && n.Household is not null && n.Household != home.Id && n.City == resident.City);
            var doorstep = PlayerGround.DoorOf(world.FindBuilding(new(building))!)!.Value.Doorstep;
            var corner = lot.Croft.OrderByDescending(c => Math.Abs(c.X - lot.Gates[0].Cell.X) + Math.Abs(c.Y - lot.Gates[0].Cell.Y)).First();
            Walk(stranger, corner, doorstep);
            Walk(resident, doorstep, corner);
            walked++;

            void Walk(Npc npc, CellCoord from, CellCoord to)
            {
                npc.ExitBuilding();
                npc.MoveTo(from, world.CurrentDate.TotalHours);
                var cells = new List<CellCoord> { from };
                var pose = PlayerWalk.FineOf(world, npc, world.CurrentDate.TotalMilliseconds);
                for (int i = 0; i < 2000 && npc.CurrentLocation != to; i++)
                {
                    pose = PlayerWalk.Approach(world, ctx, npc, pose, to.X * 1000 + 500, to.Y * 1000 + 500, 250).Pose;
                    if (npc.CurrentLocation != cells[^1]) cells.Add(npc.CurrentLocation);
                }
                Assert.Equal(to, npc.CurrentLocation);
                Assert.Contains(lot.Gates, g => cells.Zip(cells.Skip(1)).Any(s => s == (g.Cell, g.To) || s == (g.To, g.Cell)));
                Assert.All(cells.Zip(cells.Skip(1)), s => Assert.Null(Refusal(world, s.First, s.Second)));
            }
        }
        Assert.Equal(4, walked);
    }

    [Theory]
    [MemberData(nameof(Towns))]
    public void The_route_of_a_resident_crosses_the_fence_only_at_the_gate(string period, ulong seed)
    {
        var (world, _) = MenuWorlds.Load(period, seed);
        int routes = 0;
        var lots = Lots(world);
        var far = PlayerGround.DoorOf(world.FindBuilding(new(lots[^1].Building))!)!.Value.Doorstep; // uma ida longa, pela rede de caminhos
        foreach (var (building, lot) in lots)
        {
            var doorstep = PlayerGround.DoorOf(world.FindBuilding(new(building))!)!.Value.Doorstep;
            foreach (var cell in new[] { lot.Croft[0], lot.Croft[^1] })
                foreach (var path in new[] { StreetRoutes.PathOf(world, cell, doorstep), StreetRoutes.PathOf(world, doorstep, cell), StreetRoutes.PathOf(world, lot.Croft[0], lot.Croft[^1]), StreetRoutes.PathOf(world, cell, far), StreetRoutes.PathOf(world, far, doorstep) })
                {
                    routes++;
                    for (int i = 1; i < path.Count; i++)
                        Assert.False(StreetRoutes.FenceBetween(world, path[i - 1], path[i]), $"prédio {building}: {path[i - 1]}→{path[i]}");
                }
        }
        Assert.True(routes > 0);
    }

    [Fact]
    public void Neighbours_still_see_each_other_over_the_fence()
    {
        var (world, _) = MenuWorlds.Load("cidade-media", 4242);
        var lot = Lots(world)[0].Lot;
        var croft = lot.Croft.ToHashSet();
        var (cell, next) = croft.SelectMany(c => Sides.Select(s => (c, Beside(c, s)))).First(e => Refusal(world, e.c, e.Item2)?.Contains("cerca") == true);
        Assert.Null(PlayerGround.TerrainRefusal(world, 0, null, cell, next, c => PlayerGround.At(world, c)));
    }
}
