using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#674 com #210: a vida vem antes da cerca. Perto do fogo se pula a cerca do quintal, o morador e o corpo do jogador pela mesma regra; longe dele, ou
/// com o fogo apagado, volta a valer o portão.</summary>
public class YardEscape674Tests
{
    private static readonly (int Dx, int Dy)[] Sides = [(1, 0), (-1, 0), (0, 1), (0, -1)];

    /// <summary>Uma casa com quintal, um lado de cerca longe do portão dela e uma pessoa da cidade.</summary>
    private static IEnumerable<(LivingWorld.Domain.Cities.Buildings.Building House, CellCoord In, CellCoord Out)> Fences(WorldState world)
    {
        foreach (var city in world.ActiveCities().ToList())
            foreach (var p in CityStreets.Placed(world, city).ToList())
            {
                var lot = CityStreets.LotOf(world, city, p.Building, p.Origin, p.Croft);
                if (lot.Croft.Count == 0 || lot.Gates.Count == 0) continue;
                var croft = lot.Croft.ToHashSet();
                foreach (var cell in lot.Croft.OrderByDescending(c => Math.Abs(c.X - lot.Gates[0].Cell.X) + Math.Abs(c.Y - lot.Gates[0].Cell.Y)))
                {
                    var over = Sides.Select(s => new CellCoord(cell.X + s.Dx, cell.Y + s.Dy))
                        .Where(n => !croft.Contains(n) && world.Map.TryGetCell(n, out var g) && !g.HasWater && !BuildingGroundIndex.Covered(world, n)
                            && StreetRoutes.FenceBetween(world, cell, n) && StreetRoutes.YardOwnerAt(world, n) is null).ToList();
                    if (over.Count == 0) continue;
                    yield return (p.Building, cell, over[0]);
                    break;
                }
            }
    }

    private static Npc Stand(WorldState world, int index, CellCoord at)
    {
        var npc = world.AliveNpcIndex.Alive.ElementAt(index);
        npc.ExitBuilding();
        npc.SetCurrentAction(LivingWorld.Domain.Behavior.ActionType.Idle, world.CurrentDate.TotalHours);
        npc.MoveTo(at, world.CurrentDate.TotalHours);
        return npc;
    }

    private static bool MaskLets(WorldState world, Npc npc, CellCoord from, CellCoord to)
    {
        var mask = PlayerGround.Mask(world, 0, null, from, 2, npc);
        return (mask[2 * 5 + 2] & (1 << ((to.Y - from.Y + 1) * 3 + to.X - from.X + 1))) != 0;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void By_the_fire_the_body_may_jump_the_fence_the_players_as_anyones_and_the_mask_says_so(bool driven)
    {
        var (world, _) = MenuWorlds.Load("cidade-media", 4242);
        world.UseFire(Fire.FireWorlds.Quiet);
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        var (house, inside, outside) = Fences(world).First();
        var npc = Stand(world, 0, inside);
        if (driven) Assert.True(npc.Incarnate("jogador").IsSuccess);

        Assert.Contains("cerca", PlayerGround.Step(world, npc, inside, outside).Error);
        Assert.False(MaskLets(world, npc, inside, outside));

        var fire = Fires.IgniteBuilding(world, ctx, "cozinha", house, 300)!;
        fire.NoticedMs = 1;
        Assert.True(PlayerGround.Step(world, npc, inside, outside).IsSuccess);
        Assert.True(MaskLets(world, npc, inside, outside));
        long pace = PlayerCommands.PaceMs(world, npc, inside, outside), plain = (long)(world.Map.Cost.Base * WorldMillis.PerHour);
        Assert.InRange(pace, 4 * plain, 40 * plain); // pular custa mais que um passo

        // longe do fogo, a cerca de sempre
        var (_, far, over) = Fences(world).MaxBy(f => Math.Abs(f.In.X - inside.X) + Math.Abs(f.In.Y - inside.Y));
        npc.MoveTo(far, world.CurrentDate.TotalHours);
        Assert.Contains("cerca", PlayerGround.Step(world, npc, far, over).Error);

        world.Fire!.Active.Clear(); // apagou
        npc.MoveTo(inside, world.CurrentDate.TotalHours);
        Assert.Contains("cerca", PlayerGround.Step(world, npc, inside, outside).Error);
        Assert.False(MaskLets(world, npc, inside, outside));
    }

    [Fact]
    public void The_flight_from_the_fire_goes_over_the_fence_only_where_the_gate_is_the_longer_way()
    {
        var (world, _) = MenuWorlds.Load("cidade-media", 4242);
        world.UseFire(Fire.FireWorlds.Quiet);
        var npc = Stand(world, 0, Fences(world).First().Out);
        int over = 0, byGate = 0;
        foreach (var (_, inside, outside) in Fences(world))
        {
            var usual = StreetRoutes.PathOf(world, inside, outside);
            Assert.Equal(0, Escape.Fences(world, usual)); // todo dia, pelo portão
            var flight = FireExit.Path(world, npc, inside, outside);
            Assert.Equal((inside, outside), (flight[0], flight[^1]));
            Assert.True(Escape.Steps(world, flight) <= Escape.Steps(world, usual) + 0.01, $"{inside} → {outside}: {Escape.Steps(world, flight):F1} contra {Escape.Steps(world, usual):F1}");
            Assert.DoesNotContain(flight, c => BuildingGroundIndex.Covered(world, c));
            if (Escape.Fences(world, flight) > 0) over++;
            else byGate++;
        }

        Assert.True(over > 5, $"{over} por cima da cerca, {byGate} pelo portão");
    }
}
