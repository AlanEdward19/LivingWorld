using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1369: o elevador que atende: em todo prédio alto da Campina do Poente chega-se a ele andando, ele leva a cada andar e traz de volta ao térreo.</summary>
[Trait("Speed", "Slow")]
public sealed class Lifts1369Tests(ITestOutputHelper output)
{
    private const int Museum = 100;
    private static readonly CellCoord[] Around = [new(0, 0), new(1, 0), new(-1, 0), new(0, 1), new(0, -1), new(1, 1), new(-1, -1), new(1, -1), new(-1, 1)];

    /// <summary>As células a que se chega de <paramref name="from"/> andando, sem parede, móvel nem gente no meio.</summary>
    private static HashSet<CellCoord> Walk(WorldState w, Building house, int floor, CellCoord from, HashSet<CellCoord> busy)
    {
        var seen = new HashSet<CellCoord> { from };
        var next = new Queue<CellCoord>([from]);
        while (next.TryDequeue(out var at))
            foreach (var d in Around)
            {
                var to = new CellCoord(at.X + d.X, at.Y + d.Y);
                if (seen.Contains(to) || busy.Contains(to) || PlayerGround.At(w, to, floor)?.Building.Id != house.Id
                    || PlayerGround.TerrainRefusal(w, floor, house.Id, at, to, c => PlayerGround.At(w, c, floor)) is not null) continue;
                seen.Add(to);
                next.Enqueue(to);
            }
        return seen;
    }

    private static HashSet<CellCoord> Furniture(WorldState w, Building house, int floor)
    {
        var origin = house.Position!.Value;
        return [.. HomeFurniture.Of(house, w.ObjectCatalog!).Where(p => p.Spot?.Floor == floor && w.ObjectCatalog!.Find(p.Id) is not null)
            .SelectMany(p => FurnitureBody.Of(w.ObjectCatalog!.Find(p.Id)!, p.Spot!.Value.Cell, p.Spot.Value.Facing).Cells)
            .Select(c => new CellCoord(origin.X + c.X, origin.Y + c.Y))];
    }

    private static (CellCoord Cabin, int Floors) LiftOf(Building b)
    {
        var layout = BuildingLayoutCache.Of(b).Layout;
        var local = Assert.Single(layout.FloorLayouts.Select(f => Assert.Single(f.Cells, c => c.Material == BuildingMaterial.Stair).Cell).Distinct());
        return (new CellCoord(b.Position!.Value.X + local.X, b.Position.Value.Y + local.Y), layout.Floors);
    }

    /// <summary>O Beto Alencar conduzido, no mundo da campanha, à hora pedida do primeiro dia.</summary>
    private static (WorldState World, Npc Beto, PlayerService Service) Campaign(int hours)
    {
        var (world, clock) = WorkPlaces1369Tests.Load();
        for (int h = 0; h < hours; h++) clock.Tick(world);
        var service = new PlayerService(new Players.PlayerAbsenceTests.AllEvents());
        var beto = world.AliveNpcIndex.Alive.First(n => n.Name == "Beto Alencar");
        Assert.True(service.Incarnate(world, beto.Id, "alan").IsSuccess);
        return (world, beto, service);
    }

    private static void Put(WorldState w, Npc npc, CellCoord at)
    {
        npc.SetCurrentAction(ActionType.Idle, w.CurrentDate.TotalHours);
        npc.ExitBuilding();
        npc.MoveTo(at, w.CurrentDate.TotalHours);
    }

    [Fact]
    public void Every_lift_of_the_campaign_is_reached_on_foot_and_serves_every_floor()
    {
        var (world, beto, service) = Campaign(0);
        var bad = new List<string>();
        int count = 0;
        foreach (var b in world.Buildings.Where(b => b.Position is not null && b.CompletedAtTick <= world.CurrentDate.TotalHours
            && world.ObjectCatalog!.Rooms!.HasElevator(BuildingLayoutCache.Of(b).Layout.Floors)).OrderBy(b => b.Id.Value))
        {
            count++;
            var (cabin, floors) = LiftOf(b);
            string who = $"prédio {b.Id.Value} (tipo {b.BuildingTypeId}, {floors} andares)";
            for (int f = 0; f < floors; f++)
            {
                var busy = Furniture(world, b, f);
                if (busy.Contains(cabin)) bad.Add($"{who} andar {f}: móvel na cabine");
                var seen = Walk(world, b, f, f == 0 ? PlayerGround.DoorOf(b)!.Value.Door : cabin, busy);
                if (!seen.Contains(cabin) || seen.Count < 2) bad.Add($"{who} andar {f}: a cabine não se alcança ({seen.Count} células)");
            }
            Put(world, beto, cabin);
            foreach (int f in Enumerable.Range(1, floors - 1).Append(0))
            {
                var ride = service.Interact(world, "alan", "elevator", b.Id.Value, "ride", f);
                if (!ride.IsSuccess) bad.Add($"{who} para o {f}: {ride.Error}");
                else if ((PlayerGround.FloorOf(beto), PlayerGround.PoseOf(world, beto)) != (f, cabin)) bad.Add($"{who} para o {f}: parou no {PlayerGround.FloorOf(beto)}, {PlayerGround.PoseOf(world, beto)}");
            }
        }
        output.WriteLine($"{count} prédios com elevador, {bad.Count} problemas\n{string.Join('\n', bad.Take(60))}");
        Assert.True(count > 50);
        Assert.Empty(bad);
    }

    [Theory]
    [InlineData(14, false)]
    [InlineData(23, true)]
    public void At_the_Lampejo_museum_it_answers_from_beside_and_from_inside_day_and_night_running_or_not(int hour, bool fast)
    {
        var (world, beto, service) = Campaign(hour);
        var museum = world.Buildings.Single(b => b.BuildingTypeId == Museum);
        var (cabin, floors) = LiftOf(museum);
        var beside = Walk(world, museum, 0, PlayerGround.DoorOf(museum)!.Value.Door, Furniture(world, museum, 0))
            .First(c => c != cabin && Math.Abs(c.X - cabin.X) + Math.Abs(c.Y - cabin.Y) == 1
                && PlayerGround.TerrainRefusal(world, 0, museum.Id, c, cabin, x => PlayerGround.At(world, x)) is null);
        foreach (var from in new[] { beside, cabin })
        {
            Put(world, beto, from);
            if (fast) service.Walk(world, "alan", 0, 0, run: true, pace: 100);
            foreach (int f in Enumerable.Range(1, floors - 1).Append(0))
            {
                var offer = Assert.Single(PlayerService.Reach(world, "alan")!, o => o.Kind == "elevator");
                Assert.Equal((museum.Id.Value, cabin.X, cabin.Y), (offer.Id, offer.X, offer.Y));
                Assert.Equal(Enumerable.Range(0, floors).Where(x => x != PlayerGround.FloorOf(beto)), offer.Resources.Select(r => r.ResourceId));
                long before = world.CurrentDate.TotalMilliseconds;
                var ride = service.Interact(world, "alan", "elevator", offer.Id, "ride", f);
                Assert.True(ride.IsSuccess, ride.Error);
                Assert.Equal((f, cabin, before), (PlayerGround.FloorOf(beto), PlayerGround.PoseOf(world, beto), world.CurrentDate.TotalMilliseconds)); // na hora: a viagem não depende do relógio do mundo
            }
        }
    }

    [Fact]
    public void It_does_not_answer_through_a_wall_nor_from_the_street()
    {
        var (world, beto, _) = Campaign(0);
        foreach (var b in world.Buildings.Where(b => b.Position is not null && b.CompletedAtTick <= 0 && world.ObjectCatalog!.Rooms!.HasElevator(BuildingLayoutCache.Of(b).Layout.Floors)).Take(40))
        {
            var (cabin, _) = LiftOf(b);
            foreach (var d in Around.Skip(1))
            {
                var at = new CellCoord(cabin.X + d.X, cabin.Y + d.Y);
                if (PlayerGround.TerrainRefusal(world, 0, b.Id, at, cabin, c => PlayerGround.At(world, c)) is null) continue;
                Put(world, beto, at);
                Assert.DoesNotContain(PlayerService.Reach(world, "alan")!, o => o.Kind == "elevator" && o.Id == b.Id.Value);
            }
        }
    }
}
