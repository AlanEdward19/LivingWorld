using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>ADR-0073: quem viajava voando por cima de uma casa e é interrompido (preso, ferido, ou o jogador toma o corpo) cai até a rua; nunca vai parar
/// dentro da casa.</summary>
public class PowerStopFlightTests
{
    private static readonly string Wings = Power("asas", "\"movement.flight:4\", \"movement.ascend:30:10:5\"", extra: "\"Energy\": { \"Max\": 1000, \"Start\": 1 }");

    /// <summary>A pessoa no meio da viagem, no ponto em que passa por cima de um prédio; ela saiu de uma casa ou da rua (<paramref name="street"/>).</summary>
    internal static (PowerArena A, CellCoord Roof, double Height) OverAHouse(bool street, string? wings = null, string block = "")
    {
        var a = Of(3, wings ?? Wings, "asas", player: false, block: block);
        var doors = a.World.Buildings.Where(b => b.Position is not null).Select(b => PlayerGround.DoorOf(b)!.Value.Door).ToList();
        var starts = street ? a.World.Buildings.Where(b => b.Position is not null).Select(b => PlayerGround.DoorOf(b)!.Value.Doorstep).Where(c => PowerMobility.ObstacleM(a.World, c) <= 0).ToList() : doors;
        var (from, to) = starts.SelectMany(f => doors.Select(t => (f, t))).First(p => PowerMobility.FlightPlan(a.World, a.Hero, p.f, p.t) is { } plan
            && Enumerable.Range(0, plan.Cells.Count).Any(i => plan.HeightsM[i] > 0 && PowerMobility.ObstacleM(a.World, plan.Cells[i]) > 0));
        Place(a.World, a.Hero, from);
        a.Fast(Fine);
        var (cells, heights) = PowerMobility.FlightPlan(a.World, a.Hero, from, to)!.Value;
        int over = Enumerable.Range(0, cells.Count).First(i => heights[i] > 0 && PowerMobility.ObstacleM(a.World, cells[i]) > 0);
        long now = a.World.CurrentDate.TotalMilliseconds;
        a.Hero.SetCurrentActionAtMs(ActionType.Travel, now - 1000L * over);
        a.Hero.SetTravelLeg(to, now + 1000L * (cells.Count - 1 - over));
        Assert.Equal(cells[over], PlayerGround.PoseOf(a.World, a.Hero));
        Assert.Equal(heights[over], PowerMobility.HeightM(a.World, a.Hero), 3);
        return (a, cells[over], heights[over]);
    }

    private static void FallsToTheStreet(PowerArena a, double height)
    {
        Assert.NotEqual(ActionType.Travel, a.Hero.CurrentAction);
        Assert.Equal(height, PowerMobility.HeightM(a.World, a.Hero), 1); // de onde estava
        Assert.Equal(PowerAir.Leap, PowerMobility.AirOf(a.World, a.Hero)!.Kind);
        for (int i = 0; i < 400 && PowerMobility.AirOf(a.World, a.Hero) is not null; i++)
        {
            Assert.Null(PlayerGround.InsideBuilding(a.World, a.Hero));
            a.Fast(Fine);
        }
        Assert.Null(PowerMobility.AirOf(a.World, a.Hero));
        Assert.Equal(0, PowerMobility.ObstacleM(a.World, a.Hero.CurrentLocation));
        Assert.Null(a.Hero.Interior);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Who_is_grabbed_over_a_house_falls_to_the_street(bool street)
    {
        var (a, roof, height) = OverAHouse(street);
        PowerCombat.Grab(a.World, a.Ctx, a.Other, a.Hero, new PowerGrab(1000, 4000));
        Assert.Equal(roof, a.Hero.CurrentLocation);
        FallsToTheStreet(a, height);
    }

    [Fact]
    public void Who_meets_what_weakens_him_over_a_house_falls_to_the_street()
    {
        string frail = Power("asas", string.Join(", ", new[] { "movement.flight:4", "movement.ascend:30:10" }.Select(e => $"\"{e}\"")), extra: "\"IntrinsicVulnerabilities\": [\"brasa\"]") + ", " + Power("dom");
        const string stone = "\"Origins\": { \"Artifacts\": [{ \"Id\": \"aro\", \"Parts\": [{ \"Shape\": \"Cylinder\", \"LengthMm\": 8, \"WidthMm\": 25, \"HeightMm\": 25, \"WallMm\": 3, \"Material\": 1 }], \"Powers\": [\"dom\"], \"LifeHours\": 5000, \"At\": { \"X\": 1, \"Y\": 1 } }], "
            + "\"Emitters\": [{ \"Id\": \"fonte\", \"Type\": \"brasa\", \"Source\": \"artifact:aro\", \"RadiusM\": 3 }] }";
        var (a, roof, height) = OverAHouse(false, frail, stone);
        Assert.Null(a.State.Runtime?.WeakenedBy);
        var origins = a.World.PowerOrigins!;
        a.World.Invention!.Leavings!.RemoveAll(l => l.ItemId == origins.Artifacts[0].ItemId);
        a.World.SetPowerOrigins(origins with { Artifacts = [origins.Artifacts[0] with { BearerId = a.Other.Id.Value }] });
        Place(a.World, a.Other, roof); // quem porta a pedra está na casa por onde ele passa
        PowerEmissions.RefreshAll(a.World, a.Ctx, a.World.Extraordinary.Origins!);
        Assert.Equal("brasa", a.State.Runtime!.WeakenedBy);
        FallsToTheStreet(a, height);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Who_flees_from_a_blow_over_a_house_falls_to_the_street(bool street)
    {
        var (a, _, height) = OverAHouse(street);
        a.Hero.RewritePersonality(Personality.Create(20, 90, 50, 20, 50, 50, 50, 50, 50, 95).Value!);
        a.Hero.SetHealth(30);
        var reaction = PlayerCombat.React(a.World, a.Ctx, a.Hero, a.Other, a.World.CurrentDate.TotalMilliseconds);
        Assert.True(reaction is CombatReaction.Flee or CombatReaction.CallHelp, $"{reaction}"); // tenta fugir pelo ar antes de andar
        FallsToTheStreet(a, height);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Who_sees_a_killing_from_over_a_house_falls_to_the_street_too(bool street)
    {
        var (a, _, height) = OverAHouse(street);
        long now = a.World.CurrentDate.TotalMilliseconds;
        Impacts.LetGo(a.World, a.Ctx, a.Hero, now); // o susto larga tudo, menos o corpo no ar
        FallsToTheStreet(a, height);
    }

    [Fact]
    public void Who_hovers_and_is_struck_stays_in_the_air()
    {
        var (a, _, _) = OverAHouse(street: false);
        var open = PowerMobility.FlightOf(a.World, a.Hero)!.Value.Cells.First(c => PowerMobility.ObstacleM(a.World, c) <= 0);
        Place(a.World, a.Hero, open);
        a.Hero.SetCurrentActionAtMs(ActionType.Idle, a.World.CurrentDate.TotalMilliseconds);
        Assert.True(PowerCommands.Use(a.World, a.Ctx, a.Hero, "asas", null, null, 10).IsSuccess);
        a.Fast(1000);
        double height = PowerMobility.HeightM(a.World, a.Hero);
        Assert.True(height > 0);
        PlayerCombat.React(a.World, a.Ctx, a.Hero, a.Other, a.World.CurrentDate.TotalMilliseconds);
        Assert.Equal(height, PowerMobility.HeightM(a.World, a.Hero), 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_player_who_takes_the_body_over_a_house_falls_to_the_street(bool street)
    {
        var (a, _, height) = OverAHouse(street);
        Assert.True(a.Service.Incarnate(a.World, a.Hero.Id, "alan", PossessionMode.Full).IsSuccess);
        FallsToTheStreet(a, height);
        Assert.True(a.Service.Walk(a.World, "alan", 1000, 0).IsSuccess);
    }

    [Fact]
    public void Who_rises_on_the_ground_stretch_of_a_trip_ends_the_trip_and_goes_up_from_there()
    {
        var (a, _, _) = OverAHouse(street: true);
        long now = a.World.CurrentDate.TotalMilliseconds;
        var to = a.Hero.TravelLegTo!.Value;
        a.Hero.SetCurrentActionAtMs(ActionType.Travel, now);
        a.Hero.SetTravelLeg(to, now + 60_000);
        var here = PlayerGround.PoseOf(a.World, a.Hero);
        Assert.True(PowerConduct.Escape(a.World, a.Ctx, a.Hero, a.Other));
        Assert.NotEqual(ActionType.Travel, a.Hero.CurrentAction);
        a.Fast(3000);
        Assert.Equal(here, PlayerGround.PoseOf(a.World, a.Hero));
        Assert.True(PowerMobility.HeightM(a.World, a.Hero) > 5);
    }

    [Fact]
    public void Who_is_high_on_a_trip_is_in_the_air_for_whatever_asks()
    {
        var (a, _, _) = OverAHouse(street: false);
        Assert.Contains("no ar", PlayerJump.Refusal(a.World, a.Hero));
    }

    [Fact]
    public void Over_open_ground_the_body_comes_straight_down_and_on_the_ground_stretch_nothing_changes()
    {
        var (a, _, _) = OverAHouse(street: false);
        var plan = PowerMobility.FlightOf(a.World, a.Hero)!.Value;
        long started = a.Hero.ActionStartedAtMs, end = a.Hero.TravelLegEndMs;
        int open = Enumerable.Range(0, plan.Cells.Count).First(i => plan.HeightsM[i] > 0 && PowerMobility.ObstacleM(a.World, plan.Cells[i]) <= 0);
        long shift = a.World.CurrentDate.TotalMilliseconds - 1000L * open - started;
        var to = plan.Cells[^1];
        a.Hero.SetCurrentActionAtMs(ActionType.Travel, started + shift);
        a.Hero.SetTravelLeg(to, end + shift);
        Assert.True(PowerMobility.StopFlight(a.World, a.Ctx, a.Hero));
        Assert.Equal((PowerAir.Flight, 0), (PowerMobility.AirOf(a.World, a.Hero)!.Kind, PowerMobility.AirOf(a.World, a.Hero)!.ToCm));
        a.Fast(6000);
        Assert.Null(PowerMobility.AirOf(a.World, a.Hero));

        long now = a.World.CurrentDate.TotalMilliseconds;
        Place(a.World, a.Hero, plan.Cells[0]);
        a.Hero.SetCurrentActionAtMs(ActionType.Travel, now);
        a.Hero.SetTravelLeg(to, now + 60_000);
        Assert.False(PowerMobility.StopFlight(a.World, a.Ctx, a.Hero)); // ainda a pé, saindo de casa
        Assert.Equal(ActionType.Travel, a.Hero.CurrentAction);
    }
}
