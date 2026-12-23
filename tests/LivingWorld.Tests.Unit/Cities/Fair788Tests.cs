using LivingWorld.Api.Visual.Projection;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#788: a feira de sábado se vê: as barracas no largo e quem foi a elas, só enquanto ela está aberta.</summary>
public class Fair788Tests
{
    private const long Hour = WorldMillis.PerHour, Day = 24 * Hour;

    private static LivingScopeState CityOf(WorldState world) =>
        LivingScopeProjector.Build(world, new VisualScope(VisualScopeKind.City, world.ActiveCities().Single().Id.ToString()));

    [Theory]
    [InlineData(275)]
    [InlineData(11)]
    [InlineData(280)]
    public void On_saturday_the_stalls_are_in_the_square_with_who_went_and_on_sunday_there_is_nothing(ulong seed)
    {
        var run = Couple(body: false, 7, seed);
        LivingScopeState? before = null;
        var seen = new HashSet<NpcId>();
        int open = 0;
        bool eight = false;
        Live(run, 7, world =>
        {
            long now = world.CurrentDate.TotalMilliseconds, day = now / Day, hour = now % Day / Hour;
            if (day < 5) return;
            var state = CityOf(world);
            Assert.Equal(day == 5 && hour is >= 7 and < 13, state.Fairs.Count == 1);
            if (before is not null) Assert.Equal(state, LivingDeltaReducer.Apply(before, ScopeDeltaBuilder.Diff(state.Tick, before, state))); // o delta leva a feira que abre, muda e fecha
            before = state;
            var there = world.Npcs.Where(n => FairGround.StallOf(world, n) is not null).ToList();
            if (state.Fairs.Count == 0) { Assert.Empty(there); return; }

            open++;
            var fair = state.Fairs[0];
            eight |= hour == 8;
            Assert.Equal((5 * Day + 7 * Hour, 5 * Day + 13 * Hour), (fair.OpensAtMs, fair.ClosesAtMs));
            Assert.Equal(4, fair.Stalls.Count);
            var good = Assert.Single(fair.Goods);
            var store = world.Workplaces.Single(w => w.Id.Value == fair.Id);
            Assert.Equal((store.Stock.GetValueOrDefault(new(good.ResourceId)), store.Prices[new(good.ResourceId)]), (good.Quantity, good.Price));
            foreach (var npc in there) // quem está na feira está no retrato, numa célula de barraca; o motor segue com ele fora
            {
                seen.Add(npc.Id);
                Assert.True(CareerWork.IsAway(world, npc));
                var drawn = state.Npcs.Single(n => n.Id == npc.Id);
                Assert.Contains(drawn.Location, fair.Stalls.Select(s => s.Cell));
                Assert.Equal("stall", drawn.ActionTarget?.Kind); // virado para a mesa
                Assert.Contains(CityProjector.Build(world, npc.City).Value!.Residents, r => r.Id == npc.Id && fair.Stalls.Any(s => s.Cell == r.Location));
            }

            foreach (var npc in world.Npcs.Where(n => n.IsAlive && CareerWork.IsAway(world, n) && !there.Contains(n) && !DailyCar.OnRoad(world, n))) Assert.DoesNotContain(state.Npcs, n => n.Id == npc.Id); // no turno (ao volante na rua, a #296 o mostra), a caminho ou em outra loja
        });
        Assert.True(open > 0 && eight);
        Assert.NotEmpty(seen);
        Assert.True(seen.Count >= run.World.Food!.Houses.Count(h => h.FairRuns > 0), $"{seen.Count} pessoas vistas na feira"); // toda casa que foi foi vista
    }

    [Fact]
    public void The_stalls_lean_on_the_walls_and_close_no_street_and_no_door()
    {
        var run = Couple(body: false, 7, 275);
        while (run.World.CurrentDate.TotalMilliseconds < 5 * Day + 8 * Hour) run.Host.Cycle(run.Service);
        var world = run.World;
        var fair = Assert.Single(CityOf(world).Fairs);
        var roads = CityOf(world).Roads.ToDictionary(r => r.Cell);
        var doors = world.Buildings.Select(b => PlayerGround.DoorOf(b)).Where(d => d is not null).Select(d => d!.Value.Doorstep).ToHashSet();
        Assert.Equal(fair.Stalls.Count, fair.Stalls.Select(s => s.Cell).Distinct().Count());
        Assert.All(fair.Stalls, stall =>
        {
            Assert.Null(PlayerGround.BuildingIdAt(world, stall.Cell));
            Assert.DoesNotContain(stall.Cell, doors);
            if (roads.TryGetValue(stall.Cell, out var road)) Assert.True(road.Square, $"{stall.Cell} é rua"); // só o largo
            var (dx, dy) = stall.Side switch { 0 => (0, -1), 1 => (1, 0), 2 => (0, 1), _ => (-1, 0) };
            Assert.NotNull(PlayerGround.BuildingIdAt(world, new CellCoord(stall.Cell.X + dx, stall.Cell.Y + dy))); // a mesa na parede: o meio da célula fica livre
        });
    }

    [Fact]
    public void Without_the_number_of_stalls_nobody_and_nothing_shows_and_the_drawing_never_changes_the_world()
    {
        string Week(int? stalls, bool look)
        {
            var run = Couple(body: false, 7, 275, root =>
            {
                var fair = SandboxFixtures.Shopping349(root)["groceries"]!["stores"]![1]!["fair"]!.AsObject();
                if (stalls is null) fair.Remove("stalls");
            });
            Live(run, 7, world =>
            {
                if (!look && stalls is not null) return;
                var state = CityOf(world);
                if (stalls is null) Assert.True(state.Fairs.All(f => f.Stalls.Count == 0) && world.Npcs.All(n => FairGround.StallOf(world, n) is null));
            });
            return WorldSnapshot.Serialize(run.World);
        }

        string plain = Week(4, look: false);
        Assert.Equal(plain, Week(4, look: true)); // olhar não muda o mundo
        Assert.Equal(plain.Replace(",\"Stalls\":4", ""), Week(null, look: true)); // nem o dado do desenho
    }

    /// <summary>O mundo gravado antes da #788 (sem o número de barracas no JSON) reabre e se grava igual, byte por byte.</summary>
    [Fact]
    public void A_world_saved_before_the_issue_reopens_to_the_same_canonical_hash()
    {
        string now = WorldSnapshot.Serialize(Couple(body: false, 7, 275).World), before = now.Replace(",\"Stalls\":4", "");
        Assert.NotEqual(now, before);
        Assert.Equal(before, WorldSnapshot.Serialize(WorldSnapshot.Deserialize(before)));
    }
}
