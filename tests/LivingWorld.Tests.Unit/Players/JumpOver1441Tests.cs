using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Shared.Cities;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1441 e #1448: o pulo sobe o que o corpo pode, passa por cima da cerca do quintal, e quem empurra algo ouve o que o barra.</summary>
public class JumpOver1441Tests(ITestOutputHelper output)
{
    private static Npc Rested(WorldState world, double age)
    {
        var who = world.Npcs.Where(n => n.IsAlive && n.ControllerId is null).OrderBy(n => Math.Abs(n.AgeYears(world.CurrentDate) - age)).ThenBy(n => n.Id.Value).First();
        who.SetHealth(100);
        who.SetSleep(100, world.CurrentDate.TotalHours);
        return who;
    }

    [Fact]
    public void How_high_he_jumps_comes_from_the_body()
    {
        var (world, _) = MenuWorlds.Load("vila-pequena", 2);
        var (child, adult) = (Rested(world, 7), Rested(world, 28));
        double small = PlayerJump.RiseM(world, child), grown = PlayerJump.RiseM(world, adult);
        output.WriteLine($"criança {child.Height:0.00} m, {child.Weight:0} kg, músculo {child.MuscleMass:0.0}: {small:0.00} m, {PlayerJump.AirMs(world, child)} ms; adulto {adult.Height:0.00} m, {adult.Weight:0} kg, músculo {adult.MuscleMass:0.0}: {grown:0.00} m, {PlayerJump.AirMs(world, adult)} ms");
        Assert.InRange(small, 0.15, grown - 0.05);
        Assert.InRange(grown, 0.3, 0.6);
        Assert.Equal(grown, 9.81 * Math.Pow(PlayerJump.AirMs(world, adult) / 1000.0, 2) / 8, 2);

        var here = adult.CurrentLocation;
        adult.SetFine(new FinePose(here.X * FinePose.PerCell + 500, here.Y * FinePose.PerCell + 500, 1000, 0, world.CurrentDate.TotalMilliseconds, Run: true));
        Assert.True(PlayerJump.RiseM(world, adult) > grown * 1.1, "o embalo ajuda a subir");
        adult.SetSleep(20, world.CurrentDate.TotalHours);
        adult.SetHealth(50);
        Assert.True(PlayerJump.RiseM(world, adult) < grown, "cansado e ferido, menos");
    }

    [Theory]
    [InlineData("grande-metropole", 1, 7)]
    [InlineData("grande-metropole", 1, 28)]
    [InlineData("vila-pequena", 2, 7)]
    [InlineData("vila-pequena", 2, 28)]
    public void In_a_jump_he_clears_the_yard_fence_and_on_foot_he_is_told_it_is_there(string period, ulong seed, int age)
    {
        var (world, _) = MenuWorlds.Load(period, seed);
        var who = Rested(world, age);
        var service = new PlayerService(new PlayerAbsenceTests.AllEvents());
        Assert.True(service.Incarnate(world, who.Id, "alan").IsSuccess);
        var fences = (from city in world.ActiveCities()
                      from placed in CityStreets.Placed(world, city)
                      from cell in CityStreets.LotOf(world, city, placed.Building, placed.Origin, placed.Croft).Croft
                      from side in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }
                      let next = new CellCoord(cell.X + side.Item1, cell.Y + side.Item2)
                      where PlayerGround.StepRefusal(world, who, cell, next)?.Contains("cerca") == true
                      select (From: cell, To: next, Side: side)).Take(40).ToList();
        Assert.True(fences.Count >= 10, $"{fences.Count} cercas");
        foreach (var (from, to, side) in fences)
        {
            Place(world, who, from);
            who.SetSleep(100, world.CurrentDate.TotalHours);
            who.SetFine(new FinePose(from.X * FinePose.PerCell + 500 + side.Item1 * 490, from.Y * FinePose.PerCell + 500 + side.Item2 * 490, side.Item1 * 1000, side.Item2 * 1000, world.CurrentDate.TotalMilliseconds));
            Assert.Contains("cerca", PlayerGround.Barrier(world, who));
            who.Jump(0, 0, world.CurrentDate.TotalMilliseconds); // o pulo de antes já acabou
            var jump = service.Jump(world, "alan");
            Assert.True(jump.IsSuccess, jump.Error);
            Assert.Null(PlayerGround.StepRefusal(world, who, from, to));
            Assert.Null(PlayerGround.Barrier(world, who));
            who.Jump(0, 0, world.CurrentDate.TotalMilliseconds);
            Assert.NotNull(PlayerGround.StepRefusal(world, who, from, to));
        }
    }

    /// <summary>A parede não se pula.</summary>
    [Fact]
    public void A_wall_is_not_jumped()
    {
        var (world, _) = MenuWorlds.Load("vila-pequena", 2);
        var who = Rested(world, 28);
        var home = world.Buildings.First(b => b.Position is not null && PlayerGround.DoorOf(b) is not null);
        var door = PlayerGround.DoorOf(home)!.Value;
        var way = (X: door.Door.X - door.Doorstep.X, Y: door.Door.Y - door.Doorstep.Y);
        var from = new CellCoord(door.Doorstep.X + way.Y, door.Doorstep.Y + way.X); // ao lado da soleira
        var into = new CellCoord(from.X + way.X, from.Y + way.Y);
        Place(world, who, from);
        who.Jump(world.CurrentDate.TotalMilliseconds + 500, 0, world.CurrentDate.TotalMilliseconds);
        Assert.Contains("parede", PlayerGround.StepRefusal(world, who, from, into));
    }
}
